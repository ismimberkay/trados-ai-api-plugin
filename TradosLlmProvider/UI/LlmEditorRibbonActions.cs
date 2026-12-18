using System;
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
    public sealed class ToggleLlmTranslationAction : AbstractAction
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
}
