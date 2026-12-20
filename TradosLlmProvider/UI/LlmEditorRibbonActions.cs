using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Sdl.Desktop.IntegrationApi;
using Sdl.Desktop.IntegrationApi.Extensions;
using Sdl.Desktop.IntegrationApi.Extensions.Internal;
using Sdl.FileTypeSupport.Framework.BilingualApi;
using Sdl.LanguagePlatform.TranslationMemory;
using Sdl.TranslationStudioAutomation.IntegrationApi;
using Sdl.TranslationStudioAutomation.IntegrationApi.Presentation.DefaultLocations;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.UI
{
    [RibbonGroup("TradosLlmProviderEditorRibbonGroup", Name = "RibbonGroup_Name", ContextByType = typeof(EditorController))]
    [RibbonGroupLayout(LocationByType = typeof(TranslationStudioDefaultRibbonTabs.HomeRibbonTabLocation))]
    public sealed class LlmEditorRibbonGroup : AbstractRibbonGroup
    {
    }

    [Action("TradosLlmProviderToggleTranslationAction", typeof(EditorController), Name = "ToggleTranslation_Name", Description = "ToggleTranslation_Description")]
    [ActionLayout(typeof(LlmEditorRibbonGroup), 10, DisplayType.Large, "", false)]
    public sealed class ToggleLlmTranslationAction : AbstractViewControllerAction<EditorController>
    {
        private SynchronizationContext _uiContext;
        private WeakRuntimeStateSubscription<ToggleLlmTranslationAction> _stateSubscription;

        ~ToggleLlmTranslationAction()
        {
            DetachRuntimeState();
        }

        public override void Initialize()
        {
            Style = ActionStyle.ToggleButton;
            Enabled = true;
            _uiContext = SynchronizationContext.Current;
            _stateSubscription?.Dispose();
            _stateSubscription = new WeakRuntimeStateSubscription<ToggleLlmTranslationAction>(
                this,
                action => action.OnRuntimeStateChanged());
            UpdatePresentation();
        }

        internal void DetachRuntimeState()
        {
            Interlocked.Exchange(ref _stateSubscription, null)?.Dispose();
        }

        protected override void Execute()
        {
            PluginRuntimeState.ToggleTranslationEnabled();
            try
            {
                StudioTranslationCacheCleaner.ClearAllDocuments(Controller);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider ToggleLlmTranslationAction cache clear failed: " + RibbonTraceSanitizer.FormatException(ex));
            }
        }

        private void OnRuntimeStateChanged()
        {
            RibbonUiThreadMarshaler.Invoke(_uiContext, UpdatePresentation);
        }

        private void UpdatePresentation()
        {
            var enabled = PluginRuntimeState.IsTranslationEnabled;
            var uiLanguage = PluginRuntimeState.ActiveUiLanguage;
            Checked = enabled;
            Text = enabled ? "LLM: ON" : "LLM: OFF";
            ToolTipText = UiLocalization.Get(
                uiLanguage,
                enabled ? "RibbonToggleEnabledTooltip" : "RibbonToggleDisabledTooltip");
            Icon = enabled ? RibbonIconFactory.EnabledIcon : RibbonIconFactory.DisabledIcon;
        }
    }

    [Action("TradosLlmProviderRetranslateAction", typeof(EditorController), Name = "Retranslate_Name", Description = "Retranslate_Description")]
    [ActionLayout(typeof(LlmEditorRibbonGroup), 20, DisplayType.Large, "", false)]
    public sealed class RetranslateActiveSegmentAction : AbstractViewControllerAction<EditorController>
    {
        private static readonly object PendingRetranslatesLock = new object();
        private static readonly ConditionalWeakTable<object, PendingRetranslateHandle> PendingRetranslates =
            new ConditionalWeakTable<object, PendingRetranslateHandle>();

        private sealed class PendingRetranslateHandle
        {
            private int _cancelled;
            private readonly System.Action _cancelAndDetach;

            public PendingRetranslateHandle(System.Action cancelAndDetach)
            {
                _cancelAndDetach = cancelAndDetach;
            }

            public void CancelAndDetach()
            {
                if (Interlocked.Exchange(ref _cancelled, 1) == 0)
                {
                    _cancelAndDetach();
                }
            }
        }

        private SynchronizationContext _uiContext;
        private WeakRuntimeStateSubscription<RetranslateActiveSegmentAction> _stateSubscription;

        ~RetranslateActiveSegmentAction()
        {
            DetachRuntimeState();
        }

        public override void Initialize()
        {
            Icon = RibbonIconFactory.RetranslateIcon;
            _uiContext = SynchronizationContext.Current;
            _stateSubscription?.Dispose();
            _stateSubscription = new WeakRuntimeStateSubscription<RetranslateActiveSegmentAction>(
                this,
                action => action.OnRuntimeStateChanged());
            UpdatePresentation();
        }

        internal void DetachRuntimeState()
        {
            Interlocked.Exchange(ref _stateSubscription, null)?.Dispose();
        }

        protected override void Execute()
        {
            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return;
            }

            IStudioDocument document;
            try
            {
                document = Controller?.ActiveDocument;
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction could not resolve ActiveDocument: " + RibbonTraceSanitizer.FormatException(ex));
                return;
            }

            if (document == null)
            {
                return;
            }

            try
            {
                ExecuteForDocument(document);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction Execute failed: " + RibbonTraceSanitizer.FormatException(ex));
            }
        }

        internal static void ExecuteForDocument(IStudioDocument document)
        {
            if (!PluginRuntimeState.IsTranslationEnabled || document == null)
            {
                return;
            }

            var activePair = document.ActiveSegmentPair;
            if (activePair?.Source == null)
            {
                return;
            }

            if (activePair.Properties != null && activePair.Properties.IsLocked)
            {
                return;
            }

            var targetSegmentId = activePair.Properties?.Id.Id;
            var sourcePlainText = StudioTranslationCacheCleaner.ExtractPlainSourceText(activePair.Source);
            if (string.IsNullOrWhiteSpace(sourcePlainText))
            {
                return;
            }

            ExecuteRetranslate(
                document,
                targetSegmentId,
                sourcePlainText,
                h => document.ActiveSegmentContentIsReady += h,
                h => document.ActiveSegmentContentIsReady -= h,
                h => document.SegmentTranslated += h,
                h => document.SegmentTranslated -= h,
                h => document.ActiveSegmentChanged += h,
                h => document.ActiveSegmentChanged -= h,
                () => document.ActiveSegmentPair?.Properties?.Id.Id,
                document.TryTranslateActiveSegment);
        }

        internal static void ExecuteRetranslate(
            object document,
            string targetSegmentId,
            string sourcePlainText,
            Action<EventHandler> subscribeReady,
            Action<EventHandler> unsubscribeReady,
            Action<EventHandler> subscribeTranslated,
            Action<EventHandler> unsubscribeTranslated,
            Action<EventHandler> subscribeSegmentChanged,
            Action<EventHandler> unsubscribeSegmentChanged,
            Func<string> getCurrentSegmentId,
            System.Action triggerLookup)
        {
            if (!PluginRuntimeState.IsTranslationEnabled || document == null || string.IsNullOrWhiteSpace(sourcePlainText))
            {
                return;
            }

            PendingRetranslateHandle previousHandle = null;
            lock (PendingRetranslatesLock)
            {
                if (PendingRetranslates.TryGetValue(document, out previousHandle))
                {
                    PendingRetranslates.Remove(document);
                }
            }

            previousHandle?.CancelAndDetach();

            var uiContext = SynchronizationContext.Current;
            var appliedByStudio = 0;
            var handled = 0;
            var cancelled = 0;

            StudioTranslationCacheCleaner.ClearDocument(document);
            PluginRuntimeState.RequestCacheBypass(sourcePlainText);

            EventHandler onActiveSegmentContentIsReady = null;
            EventHandler onSegmentTranslated = null;
            EventHandler onActiveSegmentChanged = null;
            System.Action detachClosing = null;
            PendingRetranslateHandle handle = null;

            void ClearHandleIfCurrent()
            {
                lock (PendingRetranslatesLock)
                {
                    if (PendingRetranslates.TryGetValue(document, out var current) && ReferenceEquals(current, handle))
                    {
                        PendingRetranslates.Remove(document);
                    }
                }
            }

            void DetachReady()
            {
                var ready = Interlocked.Exchange(ref onActiveSegmentContentIsReady, null);
                if (ready != null)
                {
                    unsubscribeReady(ready);
                }
            }

            void DetachTranslated()
            {
                var translated = Interlocked.Exchange(ref onSegmentTranslated, null);
                if (translated != null)
                {
                    unsubscribeTranslated(translated);
                }
            }

            void DetachSegmentChanged()
            {
                var changed = Interlocked.Exchange(ref onActiveSegmentChanged, null);
                if (changed != null)
                {
                    unsubscribeSegmentChanged(changed);
                }
            }

            void DetachClosing()
            {
                var detach = Interlocked.Exchange(ref detachClosing, null);
                if (detach != null)
                {
                    detach();
                }
            }

            void DetachAllHandlers()
            {
                DetachReady();
                DetachTranslated();
                DetachSegmentChanged();
                DetachClosing();
            }

            void OnDocumentClosing()
            {
                Interlocked.Exchange(ref cancelled, 1);
                var clearBypass = Interlocked.Exchange(ref handled, 1) == 0;
                DetachAllHandlers();
                ClearHandleIfCurrent();
                if (clearBypass)
                {
                    PluginRuntimeState.ClearCacheBypass();
                }
            }

            void ApplyOnUiThread()
            {
                try
                {
                    DetachTranslated();
                    DetachClosing();
                    ClearHandleIfCurrent();

                    if (Volatile.Read(ref cancelled) == 1)
                    {
                        return;
                    }

                    if (Volatile.Read(ref appliedByStudio) == 1)
                    {
                        return;
                    }

                    if (!PluginRuntimeState.IsTranslationEnabled)
                    {
                        return;
                    }

                    var currentId = getCurrentSegmentId();
                    if (targetSegmentId != null && !string.Equals(targetSegmentId, currentId, StringComparison.Ordinal))
                    {
                        return;
                    }

                    StudioTranslationCacheCleaner.TryApplyLatestActiveSegmentResult(document);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction apply failed: " + RibbonTraceSanitizer.FormatException(ex));
                }
            }

            onSegmentTranslated = (sender, args) =>
            {
                Interlocked.Exchange(ref appliedByStudio, 1);
            };

            onActiveSegmentChanged = (sender, args) =>
            {
                if (Interlocked.Exchange(ref handled, 1) == 0)
                {
                    DetachAllHandlers();
                    ClearHandleIfCurrent();
                    PluginRuntimeState.ClearCacheBypass();
                }
            };

            onActiveSegmentContentIsReady = (sender, args) =>
            {
                if (Interlocked.Exchange(ref handled, 1) != 0)
                {
                    return;
                }

                DetachReady();
                DetachSegmentChanged();

                if (uiContext != null)
                {
                    uiContext.Post(_ => ApplyOnUiThread(), null);
                }
                else
                {
                    StudioTranslationCacheCleaner.InvokeOnEditorUiThread(document, ApplyOnUiThread);
                }
            };

            handle = new PendingRetranslateHandle(() =>
            {
                Interlocked.Exchange(ref cancelled, 1);
                Interlocked.Exchange(ref handled, 1);
                DetachAllHandlers();
            });

            subscribeTranslated(onSegmentTranslated);
            subscribeSegmentChanged(onActiveSegmentChanged);
            subscribeReady(onActiveSegmentContentIsReady);
            detachClosing = TryAttachDocumentClosingHandler(document, OnDocumentClosing);

            PendingRetranslateHandle concurrentHandle = null;
            lock (PendingRetranslatesLock)
            {
                if (PendingRetranslates.TryGetValue(document, out concurrentHandle))
                {
                    PendingRetranslates.Remove(document);
                }

                PendingRetranslates.Add(document, handle);
            }

            concurrentHandle?.CancelAndDetach();

            try
            {
                triggerLookup();
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref handled, 1) == 0)
                {
                    DetachAllHandlers();
                    ClearHandleIfCurrent();
                    PluginRuntimeState.ClearCacheBypass();
                }

                Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction TryTranslateActiveSegment failed: " + RibbonTraceSanitizer.FormatException(ex));
                throw;
            }
        }

        private sealed class ClosingEventAdapter
        {
            private readonly System.Action _onClosing;

            public ClosingEventAdapter(System.Action onClosing)
            {
                _onClosing = onClosing;
            }

            public void Handle<TSender, TEventArgs>(TSender sender, TEventArgs args)
            {
                _onClosing();
            }
        }

        private static System.Action TryAttachDocumentClosingHandler(object document, System.Action onClosing)
        {
            if (document == null || onClosing == null)
            {
                return null;
            }

            try
            {
                var closingEvent = document.GetType().GetEvent(
                    "Closing",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (closingEvent == null && document is IStudioDocument)
                {
                    closingEvent = typeof(IStudioDocument).GetEvent(
                        "Closing",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                }

                var handlerType = closingEvent?.EventHandlerType;
                if (handlerType == null)
                {
                    return null;
                }

                var invokeMethod = handlerType.GetMethod("Invoke");
                if (invokeMethod == null || invokeMethod.ReturnType != typeof(void))
                {
                    return null;
                }

                var parameters = invokeMethod.GetParameters();
                if (parameters.Length != 2 ||
                    parameters[0].ParameterType.IsByRef ||
                    parameters[1].ParameterType.IsByRef)
                {
                    return null;
                }

                var adapter = new ClosingEventAdapter(onClosing);
                var genericHandle = typeof(ClosingEventAdapter).GetMethod(
                    nameof(ClosingEventAdapter.Handle),
                    BindingFlags.Instance | BindingFlags.Public);
                var closedHandle = genericHandle.MakeGenericMethod(
                    parameters[0].ParameterType,
                    parameters[1].ParameterType);
                var handlerDelegate = Delegate.CreateDelegate(handlerType, adapter, closedHandle, false);
                if (handlerDelegate == null)
                {
                    return null;
                }

                var addMethod = closingEvent.GetAddMethod(true);
                var removeMethod = closingEvent.GetRemoveMethod(true);
                if (addMethod == null || removeMethod == null)
                {
                    return null;
                }

                addMethod.Invoke(document, new object[] { handlerDelegate });
                return () =>
                {
                    try
                    {
                        removeMethod.Invoke(document, new object[] { handlerDelegate });
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction Closing detach failed: " + RibbonTraceSanitizer.FormatException(ex));
                    }
                };
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction Closing attach failed: " + RibbonTraceSanitizer.FormatException(ex));
                return null;
            }
        }

        private void OnRuntimeStateChanged()
        {
            RibbonUiThreadMarshaler.Invoke(_uiContext, UpdatePresentation);
        }

        private void UpdatePresentation()
        {
            var uiLanguage = PluginRuntimeState.ActiveUiLanguage;
            Enabled = PluginRuntimeState.IsTranslationEnabled;
            Text = UiLocalization.Get(uiLanguage, "RibbonRetranslateText");
            ToolTipText = UiLocalization.Get(uiLanguage, "RibbonRetranslateTooltip");
        }
    }

    internal static class RibbonTraceSanitizer
    {
        public static string FormatException(Exception ex)
        {
            if (ex == null)
            {
                return string.Empty;
            }

            return ex.GetType().Name + ": " + ErrorSanitizer.Sanitize(ex.Message, 240);
        }
    }

    internal static class RibbonUiThreadMarshaler
    {
        public static void Invoke(SynchronizationContext uiContext, System.Action action)
        {
            if (action == null)
            {
                return;
            }

            if (uiContext != null)
            {
                if (ReferenceEquals(SynchronizationContext.Current, uiContext))
                {
                    action();
                }
                else
                {
                    uiContext.Post(_ => action(), null);
                }

                return;
            }

            try
            {
                if (Application.OpenForms.Count > 0)
                {
                    var mainForm = Application.OpenForms[0];
                    if (mainForm != null && !mainForm.IsDisposed && mainForm.IsHandleCreated && mainForm.InvokeRequired)
                    {
                        mainForm.BeginInvoke(action);
                        return;
                    }
                }
            }
            catch
            {
            }

            action();
        }
    }

    internal sealed class WeakRuntimeStateSubscription<TTarget> : IDisposable where TTarget : class
    {
        private readonly WeakReference<TTarget> _targetRef;
        private readonly Action<TTarget> _handler;
        private int _disposed;

        public WeakRuntimeStateSubscription(TTarget target, Action<TTarget> handler)
        {
            _targetRef = new WeakReference<TTarget>(target ?? throw new ArgumentNullException(nameof(target)));
            _handler = handler ?? throw new ArgumentNullException(nameof(handler));
            PluginRuntimeState.StateChanged += OnStateChanged;
            PluginRuntimeState.UiLanguageChanged += OnStateChanged;
        }

        private void OnStateChanged(object sender, EventArgs e)
        {
            if (Volatile.Read(ref _disposed) == 1)
            {
                return;
            }

            if (_targetRef.TryGetTarget(out var target))
            {
                _handler(target);
            }
            else
            {
                Dispose();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                PluginRuntimeState.StateChanged -= OnStateChanged;
                PluginRuntimeState.UiLanguageChanged -= OnStateChanged;
            }
        }
    }

    internal static class StudioTranslationCacheCleaner
    {
        public static string ExtractPlainSourceText(ISegment segment)
        {
            if (segment == null)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            var sawTextNode = false;
            foreach (var item in segment.AllSubItems)
            {
                if (item is IText textItem && textItem.Properties != null && !string.IsNullOrEmpty(textItem.Properties.Text))
                {
                    sawTextNode = true;
                    if (IsInsideDeletedRevision(item))
                    {
                        continue;
                    }

                    builder.Append(textItem.Properties.Text);
                }
            }

            if (builder.Length > 0 || sawTextNode)
            {
                return builder.ToString();
            }

            return segment.ToString() ?? string.Empty;
        }

        private static bool IsInsideDeletedRevision(IAbstractMarkupData item)
        {
            var visited = new HashSet<object>();
            var current = item?.Parent;
            while (current != null && visited.Add(current))
            {
                if (current is IRevisionMarker revisionMarker &&
                    revisionMarker.Properties != null &&
                    revisionMarker.Properties.RevisionType == RevisionType.Delete)
                {
                    return true;
                }

                current = (current as IAbstractMarkupData)?.Parent;
            }

            return false;
        }

        public static void ClearAllDocuments(EditorController controller)
        {
            if (controller == null)
            {
                return;
            }

            var cleared = new HashSet<object>();
            try
            {
                var documents = controller.GetDocuments();
                if (documents != null)
                {
                    foreach (var document in documents)
                    {
                        if (document != null && cleared.Add(document))
                        {
                            ClearDocument(document);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider ClearAllDocuments GetDocuments failed: " + RibbonTraceSanitizer.FormatException(ex));
            }

            try
            {
                var activeDocument = controller.ActiveDocument;
                if (activeDocument != null && cleared.Add(activeDocument))
                {
                    ClearDocument(activeDocument);
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider ClearAllDocuments ActiveDocument failed: " + RibbonTraceSanitizer.FormatException(ex));
            }
        }

        public static bool ClearDocument(object document)
        {
            if (document == null)
            {
                return false;
            }

            try
            {
                var internalDoc = GetInternalDocument(document);
                if (internalDoc == null)
                {
                    return false;
                }

                var internalType = internalDoc.GetType();
                var clearMethod = internalType.GetMethod(
                    "ClearTranslationCache",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
                if (clearMethod != null)
                {
                    clearMethod.Invoke(internalDoc, null);
                    return true;
                }

                var cacheProp = internalType.GetProperty(
                    "TranslationsCache",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var cache = cacheProp?.GetValue(internalDoc, null);
                var cacheClearMethod = cache?.GetType().GetMethod(
                    "Clear",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null);
                if (cacheClearMethod != null)
                {
                    cacheClearMethod.Invoke(cache, null);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider ClearDocument failed: " + RibbonTraceSanitizer.FormatException(ex));
            }

            return false;
        }

        public static void InvokeOnEditorUiThread(object document, System.Action action)
        {
            if (action == null)
            {
                return;
            }

            try
            {
                var view = GetSideBySideView(document);
                var controlField = view?.GetType().GetField(
                    "_control",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var control = controlField?.GetValue(view) as Control;
                if (control != null)
                {
                    try
                    {
                        if (control.IsDisposed || !control.IsHandleCreated)
                        {
                            return;
                        }

                        if (control.InvokeRequired)
                        {
                            control.BeginInvoke(action);
                            return;
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }
                    catch (InvalidOperationException)
                    {
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider InvokeOnEditorUiThread marshaling check failed: " + RibbonTraceSanitizer.FormatException(ex));
            }

            action();
        }

        public static bool TryApplyLatestActiveSegmentResult(object document)
        {
            if (document == null)
            {
                return false;
            }

            try
            {
                var view = GetSideBySideView(document);
                if (view == null)
                {
                    return false;
                }

                var viewType = view.GetType();
                var activeTargetProp = viewType.GetProperty(
                    "ActiveTargetSegment",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var activeTargetSegment = activeTargetProp?.GetValue(view, null);
                if (activeTargetSegment == null)
                {
                    return false;
                }

                var activeResultsProp = viewType.GetProperty(
                    "ActiveSegmentTranslationResults",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var activeResults = activeResultsProp?.GetValue(view, null);
                var lookupResultsProp = activeResults?.GetType().GetProperty(
                    "LookupResults",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var lookupResults = lookupResultsProp?.GetValue(activeResults, null) as SearchResults;
                var chosen = SelectBestSearchResult(lookupResults);
                if (chosen == null)
                {
                    return false;
                }

                var internalDoc = GetInternalDocument(document);
                if (internalDoc == null)
                {
                    return false;
                }

                MethodInfo threeParamApply = null;
                MethodInfo twoParamApply = null;
                var methods = internalDoc.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                for (var i = 0; i < methods.Length; i++)
                {
                    var method = methods[i];
                    if (!string.Equals(method.Name, "ApplySegmentTranslation", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var parameters = method.GetParameters();
                    if (parameters.Length == 3 &&
                        parameters[2].ParameterType == typeof(bool) &&
                        parameters[0].ParameterType.IsInstanceOfType(activeTargetSegment) &&
                        parameters[1].ParameterType.IsInstanceOfType(chosen))
                    {
                        threeParamApply = method;
                        break;
                    }

                    if (parameters.Length == 2 &&
                        twoParamApply == null &&
                        parameters[0].ParameterType.IsInstanceOfType(activeTargetSegment) &&
                        parameters[1].ParameterType.IsInstanceOfType(chosen))
                    {
                        twoParamApply = method;
                    }
                }

                if (threeParamApply != null)
                {
                    threeParamApply.Invoke(internalDoc, new object[] { activeTargetSegment, chosen, true });
                    return true;
                }

                if (twoParamApply != null)
                {
                    twoParamApply.Invoke(internalDoc, new object[] { activeTargetSegment, chosen });
                    return true;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider TryApplyLatestActiveSegmentResult failed: " + RibbonTraceSanitizer.FormatException(ex));
            }

            return false;
        }

        private static object GetSideBySideView(object document)
        {
            var docType = document?.GetType();
            var viewField = docType?.GetField(
                "_sideBySideView",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return viewField?.GetValue(document);
        }

        private static SearchResult SelectBestSearchResult(SearchResults lookupResults)
        {
            if (lookupResults == null || lookupResults.Count == 0)
            {
                return null;
            }

            for (var i = 0; i < lookupResults.Count; i++)
            {
                var candidate = lookupResults[i];
                var unit = candidate?.MemoryTranslationUnit;
                if (unit == null)
                {
                    continue;
                }

                if ((unit.Origin == TranslationUnitOrigin.Nmt || unit.Origin == TranslationUnitOrigin.MachineTranslation) &&
                    !string.IsNullOrWhiteSpace(unit.OriginSystem) &&
                    IsOurPluginOriginSystem(unit.OriginSystem))
                {
                    return candidate;
                }
            }

            for (var i = 0; i < lookupResults.Count; i++)
            {
                var candidate = lookupResults[i];
                var unit = candidate?.MemoryTranslationUnit;
                if (unit == null)
                {
                    continue;
                }

                if ((unit.Origin == TranslationUnitOrigin.Nmt || unit.Origin == TranslationUnitOrigin.MachineTranslation) &&
                    string.IsNullOrWhiteSpace(unit.OriginSystem))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static bool IsOurPluginOriginSystem(string originSystem)
        {
            if (string.IsNullOrWhiteSpace(originSystem))
            {
                return false;
            }

            var trimmed = originSystem.Trim();
            if (trimmed.StartsWith("Trados LLM Provider", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            foreach (LlmProviderKind kind in Enum.GetValues(typeof(LlmProviderKind)))
            {
                var trPrefix = LlmProviderDefaults.GetDisplayName(kind, ProviderSettings.DefaultUiLanguage) + " (";
                var enPrefix = LlmProviderDefaults.GetDisplayName(kind, ProviderSettings.EnglishUiLanguage) + " (";
                if (trimmed.StartsWith(trPrefix, StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith(enPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static object GetInternalDocument(object document)
        {
            var docType = document.GetType();
            var internalDocProp = docType.GetProperty(
                "InternalDocument",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return internalDocProp?.GetValue(document, null) ?? document;
        }
    }
}
