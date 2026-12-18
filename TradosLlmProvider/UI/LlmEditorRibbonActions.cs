using System;
using System.Collections.Generic;
using System.Reflection;
using Sdl.Desktop.IntegrationApi;
using Sdl.Desktop.IntegrationApi.Extensions;
using Sdl.Desktop.IntegrationApi.Extensions.Internal;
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
            catch
            {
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

            var document = Controller?.ActiveDocument;
            if (document == null)
            {
                return;
            }

            StudioTranslationCacheCleaner.ClearDocument(document);
            PluginRuntimeState.RequestCacheBypass();
            try
            {
                document.TryTranslateActiveSegment();
            }
            catch
            {
                PluginRuntimeState.ConsumeCacheBypass();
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
            catch
            {
            }

            try
            {
                var activeDocument = controller.ActiveDocument;
                if (activeDocument != null && cleared.Add(activeDocument))
                {
                    ClearDocument(activeDocument);
                }
            }
            catch
            {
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
                var docType = document.GetType();
                var internalDocProp = docType.GetProperty(
                    "InternalDocument",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var internalDoc = internalDocProp?.GetValue(document, null) ?? document;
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
            catch
            {
            }

            return false;
        }
    }
}
