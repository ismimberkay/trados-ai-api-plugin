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
            return ProviderSettings.TryResolveProviderFromUri(translationProviderUri, out _);
        }

        public ITranslationProvider CreateTranslationProvider(
            Uri translationProviderUri,
            string translationProviderState,
            ITranslationProviderCredentialStore credentialStore)
        {
            if (!ProviderSettings.TryResolveProviderFromUri(translationProviderUri, out var expectedProvider))
            {
                throw new ArgumentException("Unsupported translation provider URI.", nameof(translationProviderUri));
            }

            var settings = ProviderSettings.DeserializeState(
                translationProviderState,
                expectedProvider,
                out var providerMismatch);
            var apiKey = providerMismatch
                ? string.Empty
                : DpapiSecretStore.LoadApiKey(translationProviderUri, credentialStore, settings.Endpoint);
            var customUntrusted = expectedProvider == LlmProviderKind.Custom &&
                (providerMismatch || !DpapiSecretStore.IsTrustedCustomEndpoint(settings.Endpoint, credentialStore));
            return new LlmTranslationProvider(settings, apiKey, customUntrusted, credentialStore);
        }

        public TranslationProviderInfo GetTranslationProviderInfo(
            Uri translationProviderUri,
            string translationProviderState)
        {
            if (!ProviderSettings.TryResolveProviderFromUri(translationProviderUri, out var expectedProvider))
            {
                throw new ArgumentException("Unsupported translation provider URI.", nameof(translationProviderUri));
            }

            var settings = ProviderSettings.DeserializeState(translationProviderState, expectedProvider);
            return new TranslationProviderInfo
            {
                Name = settings.BuildDisplayName(),
                TranslationMethod = TranslationMethod.MachineTranslation
            };
        }
    }
}
