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
        public LlmTranslationProviderWinFormsUI()
        {
        }

        public string TypeName => "Trados LLM Provider";

        public string TypeDescription => "Translates segments using DeepSeek, OpenAI, Claude or a custom OpenAI-compatible API.";

        public bool SupportsEditing => true;

        public bool SupportsTranslationProviderUri(Uri translationProviderUri)
        {
            return translationProviderUri != null &&
                   string.Equals(
                       translationProviderUri.Scheme,
                       ProviderSettings.UriScheme,
                       StringComparison.OrdinalIgnoreCase);
        }

        public ITranslationProvider[] Browse(
            IWin32Window owner,
            LanguagePair[] languagePairs,
            ITranslationProviderCredentialStore credentialStore)
        {
            var defaultSettings = new ProviderSettings();
            var uri = defaultSettings.ToUri();
            var existingKey = DpapiSecretStore.LoadApiKey(uri, credentialStore);

            using (var form = new SettingsWindow(defaultSettings, existingKey, CreateApiKeyLoader(credentialStore)))
            {
                if (form.ShowDialog(owner) != DialogResult.OK)
                {
                    return null;
                }

                DpapiSecretStore.SaveApiKey(form.Settings.ToUri(), credentialStore, form.ApiKey);
                var provider = new LlmTranslationProvider(form.Settings, form.ApiKey);
                return new ITranslationProvider[] { provider };
            }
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

            var existingKey = !string.IsNullOrWhiteSpace(llmProvider.ApiKey)
                ? llmProvider.ApiKey
                : DpapiSecretStore.LoadApiKey(llmProvider.Uri, credentialStore);

            using (var form = new SettingsWindow(llmProvider.Settings, existingKey, CreateApiKeyLoader(credentialStore)))
            {
                if (form.ShowDialog(owner) != DialogResult.OK)
                {
                    return false;
                }

                DpapiSecretStore.SaveApiKey(form.Settings.ToUri(), credentialStore, form.ApiKey);
                llmProvider.UpdateConfiguration(form.Settings, form.ApiKey);
                return true;
            }
        }

        public TranslationProviderDisplayInfo GetDisplayInfo(
            Uri translationProviderUri,
            string translationProviderState)
        {
            var settings = ProviderSettings.DeserializeState(translationProviderState);
            var providerName = LlmProviderDefaults.For(settings.Provider).DisplayName;
            return new TranslationProviderDisplayInfo
            {
                Name = "Trados LLM Provider (" + providerName + ")",
                TooltipText = string.Format("{0} ({1}) - {2}", providerName, settings.Model, settings.Endpoint)
            };
        }

        public bool GetCredentialsFromUser(
            IWin32Window owner,
            Uri translationProviderUri,
            string translationProviderState,
            ITranslationProviderCredentialStore credentialStore)
        {
            var settings = ProviderSettings.DeserializeState(translationProviderState);
            var existingKey = DpapiSecretStore.LoadApiKey(translationProviderUri, credentialStore);

            using (var form = new SettingsWindow(settings, existingKey, CreateApiKeyLoader(credentialStore)))
            {
                if (form.ShowDialog(owner) != DialogResult.OK)
                {
                    return false;
                }

                DpapiSecretStore.SaveApiKey(form.Settings.ToUri(), credentialStore, form.ApiKey);
                return true;
            }
        }

        private static Func<LlmProviderKind, string> CreateApiKeyLoader(ITranslationProviderCredentialStore credentialStore)
        {
            return kind =>
            {
                var uri = new Uri(ProviderSettings.UriScheme + "://" + LlmProviderDefaults.For(kind).UriHost);
                return DpapiSecretStore.LoadApiKey(uri, credentialStore);
            };
        }
    }
}
