using System;
using System.Threading;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.Quality;

namespace TradosLlmProvider.Provider
{
    internal sealed class ProviderConfigurationSnapshot
    {
        public ProviderConfigurationSnapshot(
            ProviderSettings settings,
            string apiKey,
            ProviderStatusInfo statusInfo,
            TranslationMemoryCache cache,
            bool isCustomEndpointUntrusted = false)
        {
            Settings = settings;
            ApiKey = apiKey;
            StatusInfo = statusInfo;
            Cache = cache;
            IsCustomEndpointUntrusted = isCustomEndpointUntrusted;
        }

        public ProviderSettings Settings { get; }

        public string ApiKey { get; }

        public ProviderStatusInfo StatusInfo { get; }

        public TranslationMemoryCache Cache { get; }

        public bool IsCustomEndpointUntrusted { get; }
    }

    public sealed class LlmTranslationProvider : ITranslationProvider
    {
        private const int DefaultCacheCapacity = 2000;
        private readonly object _configSync = new object();
        private readonly ITranslationProviderCredentialStore _credentialStore;
        private bool _observedPersistedKey;
        private ProviderConfigurationSnapshot _snapshot;

        public LlmTranslationProvider(ProviderSettings settings, string apiKey)
            : this(settings, apiKey, false, null)
        {
        }

        internal LlmTranslationProvider(
            ProviderSettings settings,
            string apiKey,
            bool isCustomEndpointUntrusted,
            ITranslationProviderCredentialStore credentialStore = null)
        {
            var clonedSettings = (settings ?? new ProviderSettings()).Clone();
            var normalizedKey = apiKey ?? string.Empty;
            _credentialStore = credentialStore;
            if (!isCustomEndpointUntrusted &&
                !string.IsNullOrWhiteSpace(DpapiSecretStore.LoadApiKey(clonedSettings.ToUri(), _credentialStore, clonedSettings.Endpoint)))
            {
                _observedPersistedKey = true;
            }

            _snapshot = CreateSnapshot(
                clonedSettings,
                normalizedKey,
                new TranslationMemoryCache(DefaultCacheCapacity),
                isCustomEndpointUntrusted);
            PluginRuntimeState.ActiveUiLanguage = clonedSettings.UiLanguage;
        }

        public ProviderSettings Settings => GetSnapshot().Settings.Clone();

        internal string ApiKey => GetSnapshot().ApiKey;

        internal TranslationMemoryCache Cache => GetSnapshot().Cache;

        internal ProviderConfigurationSnapshot GetSnapshot() => Volatile.Read(ref _snapshot);

        public ProviderStatusInfo StatusInfo => GetSnapshot().StatusInfo;

        public Uri Uri => GetSnapshot().Settings.ToUri();

        public string Name => GetSnapshot().Settings.BuildDisplayName();

        public bool SupportsTaggedInput => true;

        public bool SupportsScoring => false;

        public bool SupportsSearchForTranslationUnits => true;

        public bool SupportsMultipleResults => false;

        public bool SupportsFilters => false;

        public bool SupportsPenalties => false;

        public bool SupportsStructureContext => false;

        public bool SupportsDocumentSearches => false;

        public bool SupportsUpdate => false;

        public bool SupportsPlaceables => false;

        public bool SupportsTranslation => true;

        public bool SupportsFuzzySearch => false;

        public bool SupportsConcordanceSearch => false;

        public bool SupportsSourceConcordanceSearch => false;

        public bool SupportsTargetConcordanceSearch => false;

        public bool SupportsWordCounts => false;

        public TranslationMethod TranslationMethod => TranslationMethod.MachineTranslation;

        public bool IsReadOnly => true;

        public void UpdateConfiguration(ProviderSettings settings, string apiKey)
        {
            var clonedSettings = (settings ?? new ProviderSettings()).Clone();
            var normalizedKey = apiKey ?? string.Empty;

            lock (_configSync)
            {
                _observedPersistedKey = !string.IsNullOrWhiteSpace(
                    DpapiSecretStore.LoadApiKey(clonedSettings.ToUri(), _credentialStore, clonedSettings.Endpoint));
                Volatile.Write(
                    ref _snapshot,
                    CreateSnapshot(clonedSettings, normalizedKey, new TranslationMemoryCache(DefaultCacheCapacity), false));
            }

            PluginRuntimeState.ActiveUiLanguage = GetSnapshot().Settings.UiLanguage;
        }

        public bool SupportsLanguageDirection(LanguagePair languageDirection)
        {
            return languageDirection != null &&
                   languageDirection.SourceCulture != null &&
                   languageDirection.TargetCulture != null;
        }

        public ITranslationProviderLanguageDirection GetLanguageDirection(LanguagePair languageDirection)
        {
            if (!SupportsLanguageDirection(languageDirection))
            {
                throw new ArgumentException("Invalid language direction.", nameof(languageDirection));
            }

            return new LlmTranslationProviderLanguageDirection(this, languageDirection);
        }

        public void RefreshStatusInfo()
        {
            lock (_configSync)
            {
                var current = Volatile.Read(ref _snapshot);
                var nextCustomUntrusted = current.IsCustomEndpointUntrusted;
                if (current.Settings.Provider == LlmProviderKind.Custom && current.IsCustomEndpointUntrusted)
                {
                    nextCustomUntrusted = !DpapiSecretStore.IsTrustedCustomEndpoint(current.Settings.Endpoint, _credentialStore);
                }

                var storedKey = !nextCustomUntrusted
                    ? (DpapiSecretStore.LoadApiKey(
                           current.Settings.ToUri(),
                           _credentialStore,
                           current.Settings.Endpoint) ?? string.Empty)
                    : string.Empty;

                string nextApiKey;
                if (nextCustomUntrusted)
                {
                    nextApiKey = string.Empty;
                }
                else if (!string.IsNullOrWhiteSpace(storedKey))
                {
                    _observedPersistedKey = true;
                    nextApiKey = storedKey;
                }
                else if (_observedPersistedKey)
                {
                    _observedPersistedKey = false;
                    nextApiKey = string.Empty;
                }
                else
                {
                    nextApiKey = current.ApiKey;
                }

                Volatile.Write(
                    ref _snapshot,
                    CreateSnapshot(current.Settings, nextApiKey, current.Cache, nextCustomUntrusted));
            }
        }

        public string SerializeState()
        {
            return GetSnapshot().Settings.SerializeState();
        }

        public void LoadState(string translationProviderState)
        {
            lock (_configSync)
            {
                var current = Volatile.Read(ref _snapshot);
                var nextSettings = ProviderSettings.DeserializeState(
                    translationProviderState,
                    current.Settings.Provider,
                    out var providerMismatch);
                var sameCustomOrigin = current.Settings.Provider == LlmProviderKind.Custom &&
                    nextSettings.Provider == LlmProviderKind.Custom &&
                    ProviderSettings.TryNormalizeEndpointOrigin(current.Settings.Endpoint, out var currentOrigin) &&
                    ProviderSettings.TryNormalizeEndpointOrigin(nextSettings.Endpoint, out var nextOrigin) &&
                    string.Equals(currentOrigin, nextOrigin, StringComparison.Ordinal);
                var customOriginChanged = nextSettings.Provider == LlmProviderKind.Custom && !sameCustomOrigin;
                var nextApiKey = providerMismatch ||
                                 nextSettings.Provider != current.Settings.Provider ||
                                 customOriginChanged
                    ? string.Empty
                    : current.ApiKey;
                var nextCustomUntrusted = false;
                if (nextSettings.Provider == LlmProviderKind.Custom)
                {
                    if (providerMismatch)
                    {
                        nextCustomUntrusted = true;
                    }
                    else if (sameCustomOrigin && !current.IsCustomEndpointUntrusted)
                    {
                        nextCustomUntrusted = false;
                    }
                    else
                    {
                        nextCustomUntrusted = !DpapiSecretStore.IsTrustedCustomEndpoint(nextSettings.Endpoint, _credentialStore);
                    }
                }

                if (!providerMismatch &&
                    !nextCustomUntrusted &&
                    (customOriginChanged || current.IsCustomEndpointUntrusted || string.IsNullOrWhiteSpace(nextApiKey)))
                {
                    var loadedKey = DpapiSecretStore.LoadApiKey(nextSettings.ToUri(), _credentialStore, nextSettings.Endpoint) ?? string.Empty;
                    nextApiKey = loadedKey;
                    if (!string.IsNullOrWhiteSpace(loadedKey))
                    {
                        _observedPersistedKey = true;
                    }
                }

                Volatile.Write(
                    ref _snapshot,
                    CreateSnapshot(
                        nextSettings,
                        nextApiKey,
                        new TranslationMemoryCache(DefaultCacheCapacity),
                        nextCustomUntrusted));
            }

            PluginRuntimeState.ActiveUiLanguage = GetSnapshot().Settings.UiLanguage;
        }

        private static ProviderConfigurationSnapshot CreateSnapshot(
            ProviderSettings settings,
            string apiKey,
            TranslationMemoryCache cache,
            bool isCustomEndpointUntrusted)
        {
            var untrustedCustom = settings.Provider == LlmProviderKind.Custom && isCustomEndpointUntrusted;
            var descriptor = LlmProviderDefaults.For(settings.Provider);
            ProviderStatusInfo statusInfo;
            if (untrustedCustom)
            {
                statusInfo = new ProviderStatusInfo(
                    false,
                    LocalizationCatalog.Get(settings.UiLanguage, "StatusCustomEndpointUntrusted"));
            }
            else if (descriptor.RequiresApiKey && string.IsNullOrWhiteSpace(apiKey))
            {
                statusInfo = new ProviderStatusInfo(
                    false,
                    LocalizationCatalog.Format(
                        settings.UiLanguage,
                        "StatusApiKeyMissing",
                        LlmProviderDefaults.GetDisplayName(settings.Provider, settings.UiLanguage)));
            }
            else
            {
                statusInfo = new ProviderStatusInfo(
                    true,
                    LocalizationCatalog.Get(settings.UiLanguage, "StatusReady"));
            }

            return new ProviderConfigurationSnapshot(settings, apiKey, statusInfo, cache, untrustedCustom);
        }
    }
}
