using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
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
        public override void Initialize()
        {
            Style = ActionStyle.ToggleButton;
            Enabled = true;
            PluginRuntimeState.StateChanged += OnRuntimeStateChanged;
            UpdatePresentation();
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
                Trace.WriteLine("TradosLlmProvider ToggleLlmTranslationAction cache clear failed: " + ex);
            }
        }

        private void OnRuntimeStateChanged(object sender, EventArgs e)
        {
            UpdatePresentation();
        }

        private void UpdatePresentation()
        {
            var enabled = PluginRuntimeState.IsTranslationEnabled;
            Checked = enabled;
            Text = enabled ? "LLM: ON" : "LLM: OFF";
            ToolTipText = enabled
                ? "Trados LLM Provider translation is enabled. Click to pause."
                : "Trados LLM Provider translation is paused (no API calls). Click to resume.";
            Icon = enabled ? RibbonIconFactory.EnabledIcon : RibbonIconFactory.DisabledIcon;
        }
    }

    [Action("TradosLlmProviderRetranslateAction", typeof(EditorController), Name = "Retranslate_Name", Description = "Retranslate_Description")]
    [ActionLayout(typeof(LlmEditorRibbonGroup), 20, DisplayType.Large, "", false)]
    public sealed class RetranslateActiveSegmentAction : AbstractViewControllerAction<EditorController>
    {
        public override void Initialize()
        {
            Text = "Re-translate";
            ToolTipText = "Bypass cache and request a fresh LLM translation for the active segment.";
            Icon = RibbonIconFactory.RetranslateIcon;
            PluginRuntimeState.StateChanged += OnRuntimeStateChanged;
            UpdateEnabledState();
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
                Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction could not resolve ActiveDocument: " + ex);
                return;
            }

            if (document == null)
            {
                return;
            }

            ExecuteForDocument(document);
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
            if (!PluginRuntimeState.IsTranslationEnabled || document == null)
            {
                return;
            }

            var uiContext = SynchronizationContext.Current;
            var appliedByStudio = 0;
            var handled = 0;

            StudioTranslationCacheCleaner.ClearDocument(document);
            PluginRuntimeState.RequestCacheBypass(sourcePlainText);

            EventHandler onActiveSegmentContentIsReady = null;
            EventHandler onSegmentTranslated = null;
            EventHandler onActiveSegmentChanged = null;

            void DetachAllHandlers()
            {
                if (onActiveSegmentContentIsReady != null)
                {
                    unsubscribeReady(onActiveSegmentContentIsReady);
                }

                if (onSegmentTranslated != null)
                {
                    unsubscribeTranslated(onSegmentTranslated);
                }

                if (onActiveSegmentChanged != null)
                {
                    unsubscribeSegmentChanged(onActiveSegmentChanged);
                }
            }

            void ApplyOnUiThread()
            {
                try
                {
                    if (onSegmentTranslated != null)
                    {
                        unsubscribeTranslated(onSegmentTranslated);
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
                    Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction apply failed: " + ex);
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
                    PluginRuntimeState.ClearCacheBypass();
                }
            };

            onActiveSegmentContentIsReady = (sender, args) =>
            {
                if (Interlocked.Exchange(ref handled, 1) != 0)
                {
                    return;
                }

                unsubscribeReady(onActiveSegmentContentIsReady);
                unsubscribeSegmentChanged(onActiveSegmentChanged);

                if (uiContext != null)
                {
                    uiContext.Post(_ => ApplyOnUiThread(), null);
                }
                else
                {
                    StudioTranslationCacheCleaner.InvokeOnEditorUiThread(document, ApplyOnUiThread);
                }
            };

            subscribeTranslated(onSegmentTranslated);
            subscribeSegmentChanged(onActiveSegmentChanged);
            subscribeReady(onActiveSegmentContentIsReady);

            try
            {
                triggerLookup();
            }
            catch (Exception ex)
            {
                if (Interlocked.Exchange(ref handled, 1) == 0)
                {
                    DetachAllHandlers();
                    PluginRuntimeState.ClearCacheBypass();
                }

                Trace.WriteLine("TradosLlmProvider RetranslateActiveSegmentAction TryTranslateActiveSegment failed: " + ex);
                throw;
            }
        }

        private void OnRuntimeStateChanged(object sender, EventArgs e)
        {
            UpdateEnabledState();
        }

        private void UpdateEnabledState()
        {
            Enabled = PluginRuntimeState.IsTranslationEnabled;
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
            foreach (var item in segment.AllSubItems)
            {
                if (item is IText textItem && textItem.Properties != null && !string.IsNullOrEmpty(textItem.Properties.Text))
                {
                    builder.Append(textItem.Properties.Text);
                }
            }

            if (builder.Length > 0)
            {
                return builder.ToString();
            }

            return segment.ToString() ?? string.Empty;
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
                Trace.WriteLine("TradosLlmProvider ClearAllDocuments GetDocuments failed: " + ex);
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
                Trace.WriteLine("TradosLlmProvider ClearAllDocuments ActiveDocument failed: " + ex);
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
                Trace.WriteLine("TradosLlmProvider ClearDocument failed: " + ex);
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
                if (controlField?.GetValue(view) is Control control && control.InvokeRequired)
                {
                    control.BeginInvoke(action);
                    return;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider InvokeOnEditorUiThread marshaling check failed: " + ex);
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

                var applyMethod = internalDoc.GetType().GetMethod(
                    "ApplySegmentTranslation",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (applyMethod == null)
                {
                    return false;
                }

                var parameters = applyMethod.GetParameters();
                if (parameters.Length == 3)
                {
                    applyMethod.Invoke(internalDoc, new object[] { activeTargetSegment, chosen, true });
                    return true;
                }

                if (parameters.Length == 2)
                {
                    applyMethod.Invoke(internalDoc, new object[] { activeTargetSegment, chosen });
                    return true;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine("TradosLlmProvider TryApplyLatestActiveSegmentResult failed: " + ex);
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
                var origin = candidate?.MemoryTranslationUnit?.Origin;
                if (origin == TranslationUnitOrigin.Nmt || origin == TranslationUnitOrigin.MachineTranslation)
                {
                    return candidate;
                }
            }

            return lookupResults[0];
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
