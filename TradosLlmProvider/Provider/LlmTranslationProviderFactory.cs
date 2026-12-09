using System;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.Provider
{
    [TranslationProviderFactory(
        Id = "TradosLlmProviderFactory",
        Name = "Plugin_Name",
        Description = "Plugin_Description")]
    public sealed class LlmTranslationProviderFactory : ITranslationProviderFactory
    {
        public bool SupportsTranslationProviderUri(Uri translationProviderUri)
        {
            return translationProviderUri != null &&
                   string.Equals(
                       translationProviderUri.Scheme,
                       ProviderSettings.UriScheme,
                       StringComparison.OrdinalIgnoreCase);
        }

        public ITranslationProvider CreateTranslationProvider(
            Uri translationProviderUri,
            string translationProviderState,
            ITranslationProviderCredentialStore credentialStore)
        {
            if (!SupportsTranslationProviderUri(translationProviderUri))
            {
                throw new ArgumentException("Unsupported translation provider URI.", nameof(translationProviderUri));
            }

            var settings = ProviderSettings.DeserializeState(translationProviderState);
            var apiKey = DpapiSecretStore.LoadApiKey(translationProviderUri, credentialStore);
            return new LlmTranslationProvider(settings, apiKey);
        }

        public TranslationProviderInfo GetTranslationProviderInfo(
            Uri translationProviderUri,
            string translationProviderState)
        {
            var settings = ProviderSettings.DeserializeState(translationProviderState);
            return new TranslationProviderInfo
            {
                Name = "Trados LLM Provider (" + LlmProviderDefaults.For(settings.Provider).DisplayName + ")",
                TranslationMethod = TranslationMethod.MachineTranslation
            };
        }
    }
}
