using System;
using System.Windows.Forms;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.Provider;

namespace TradosLlmProvider.UI
{
    [TranslationProviderWinFormsUi(
        Id = "TradosLlmProviderWinFormsUI",
        Name = "Plugin_Name",
        Description = "Plugin_Description")]
    public sealed class LlmTranslationProviderWinFormsUI : ITranslationProviderWinFormsUI
    {
        internal sealed class SettingsDialogResult
        {
            public bool Accepted { get; set; }
            public ProviderSettings Settings { get; set; }
            public string ApiKey { get; set; }
        }

        internal Func<IWin32Window, ProviderSettings, string, Func<LlmProviderKind, string, string>, bool, SettingsDialogResult> DialogRunner { get; set; }

        public LlmTranslationProviderWinFormsUI()
        {
        }

        public string TypeName => "Trados LLM Provider";

        public string TypeDescription => UiLocalization.Get(PluginRuntimeState.ActiveUiLanguage, "ProviderTypeDescription");

        public bool SupportsEditing => true;

        public bool SupportsTranslationProviderUri(Uri translationProviderUri)
        {
            return ProviderSettings.TryResolveProviderFromUri(translationProviderUri, out _);
        }

        public ITranslationProvider[] Browse(
            IWin32Window owner,
            LanguagePair[] languagePairs,
            ITranslationProviderCredentialStore credentialStore)
        {
            var defaultSettings = new ProviderSettings();
            var uri = defaultSettings.ToUri();
            var existingKey = DpapiSecretStore.LoadApiKey(uri, credentialStore, defaultSettings.Endpoint, allowLegacyCustomFallback: true);

            var result = RunSettingsDialog(owner, defaultSettings, existingKey, credentialStore, isCredentialPrompt: false);
            if (result == null || !result.Accepted || result.Settings == null)
            {
                return null;
            }

            DpapiSecretStore.SaveApiKey(result.Settings.ToUri(), credentialStore, result.ApiKey, result.Settings.Endpoint);
            var provider = new LlmTranslationProvider(result.Settings, result.ApiKey, false, credentialStore);
            return new ITranslationProvider[] { provider };
        }

        public bool Edit(
            IWin32Window owner,
            ITranslationProvider translationProvider,
            LanguagePair[] languagePairs,
            ITranslationProviderCredentialStore credentialStore)
        {
            var llmProvider = translationProvider as LlmTranslationProvider;
            if (llmProvider == null)
            {
                return false;
            }

            var snapshot = llmProvider.GetSnapshot();
            var existingKey = !string.IsNullOrWhiteSpace(snapshot.ApiKey)
                ? snapshot.ApiKey
                : DpapiSecretStore.LoadApiKey(snapshot.Settings.ToUri(), credentialStore, snapshot.Settings.Endpoint, allowLegacyCustomFallback: true);

            var result = RunSettingsDialog(owner, snapshot.Settings, existingKey, credentialStore, isCredentialPrompt: false);
            if (result == null || !result.Accepted || result.Settings == null)
            {
                return false;
            }

            DpapiSecretStore.SaveApiKey(result.Settings.ToUri(), credentialStore, result.ApiKey, result.Settings.Endpoint);
            llmProvider.UpdateConfiguration(result.Settings, result.ApiKey);
            return true;
        }

        public TranslationProviderDisplayInfo GetDisplayInfo(
            Uri translationProviderUri,
            string translationProviderState)
        {
            var settings = ProviderSettings.TryResolveProviderFromUri(translationProviderUri, out var expectedProvider)
                ? ProviderSettings.DeserializeState(translationProviderState, expectedProvider)
                : ProviderSettings.DeserializeState(translationProviderState);
            var providerName = LlmProviderDefaults.GetDisplayName(settings.Provider, settings.UiLanguage);
            var displayEndpoint = ProviderSettings.SanitizeEndpointForDisplayOrState(settings.Endpoint);
            return new TranslationProviderDisplayInfo
            {
                Name = settings.BuildDisplayName(),
                TooltipText = string.Format("{0} ({1}) - {2}", providerName, settings.Model, displayEndpoint)
            };
        }

        public bool GetCredentialsFromUser(
            IWin32Window owner,
            Uri translationProviderUri,
            string translationProviderState,
            ITranslationProviderCredentialStore credentialStore)
        {
            if (!ProviderSettings.TryResolveProviderFromUri(translationProviderUri, out var expectedProvider))
            {
                return false;
            }

            var settings = ProviderSettings.DeserializeState(translationProviderState, expectedProvider);
            var existingKey = DpapiSecretStore.LoadApiKey(translationProviderUri, credentialStore, settings.Endpoint, allowLegacyCustomFallback: true);

            var result = RunSettingsDialog(owner, settings, existingKey, credentialStore, isCredentialPrompt: true);
            if (result == null || !result.Accepted || result.Settings == null)
            {
                return false;
            }

            if (result.Settings.Provider != expectedProvider)
            {
                return false;
            }

            if (expectedProvider == LlmProviderKind.Custom &&
                (!ProviderSettings.TryNormalizeEndpointOrigin(settings.Endpoint, out var expectedOrigin) ||
                 !ProviderSettings.TryNormalizeEndpointOrigin(result.Settings.Endpoint, out var editedOrigin) ||
                 !string.Equals(expectedOrigin, editedOrigin, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            DpapiSecretStore.SaveApiKey(translationProviderUri, credentialStore, result.ApiKey, settings.Endpoint);
            return true;
        }

        private SettingsDialogResult RunSettingsDialog(
            IWin32Window owner,
            ProviderSettings settings,
            string existingKey,
            ITranslationProviderCredentialStore credentialStore,
            bool isCredentialPrompt)
        {
            var apiKeyLoader = CreateApiKeyLoader(credentialStore);
            var runner = DialogRunner;
            if (runner != null)
            {
                return runner(owner, settings, existingKey, apiKeyLoader, isCredentialPrompt);
            }

            using (var form = new SettingsWindow(settings, existingKey, apiKeyLoader, true, isCredentialPrompt))
            {
                return new SettingsDialogResult
                {
                    Accepted = form.ShowDialog(owner) == DialogResult.OK,
                    Settings = form.Settings,
                    ApiKey = form.ApiKey
                };
            }
        }

        private static Func<LlmProviderKind, string, string> CreateApiKeyLoader(ITranslationProviderCredentialStore credentialStore)
        {
            return (kind, endpoint) =>
            {
                var defaults = LlmProviderDefaults.For(kind);
                var uri = new Uri(ProviderSettings.UriScheme + "://" + defaults.UriHost);
                var effectiveEndpoint = kind == LlmProviderKind.Custom ? endpoint : defaults.Endpoint;
                return DpapiSecretStore.LoadApiKey(uri, credentialStore, effectiveEndpoint, allowLegacyCustomFallback: true);
            };
        }
    }
}
