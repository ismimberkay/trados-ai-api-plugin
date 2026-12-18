using System;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.Quality;

namespace TradosLlmProvider.Provider
{
    public sealed class LlmTranslationProvider : ITranslationProvider
    {
        private readonly TranslationMemoryCache _cache = new TranslationMemoryCache(2000);
        private ProviderSettings _settings;
        private string _apiKey;

        public LlmTranslationProvider(ProviderSettings settings, string apiKey)
        {
            _settings = settings ?? new ProviderSettings();
            _apiKey = apiKey ?? string.Empty;
            PluginRuntimeState.ActiveUiLanguage = _settings.UiLanguage;
            RefreshStatusInfo();
        }

        public ProviderSettings Settings => _settings;

        internal string ApiKey => _apiKey;

        internal TranslationMemoryCache Cache => _cache;

        public ProviderStatusInfo StatusInfo { get; private set; }

        public Uri Uri => _settings.ToUri();

        public string Name => _settings.BuildDisplayName();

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
            _settings = settings ?? new ProviderSettings();
            _apiKey = apiKey ?? string.Empty;
            PluginRuntimeState.ActiveUiLanguage = _settings.UiLanguage;
            RefreshStatusInfo();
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
            var descriptor = LlmProviderDefaults.For(_settings.Provider);
            if (descriptor.RequiresApiKey && string.IsNullOrWhiteSpace(_apiKey))
            {
                StatusInfo = new ProviderStatusInfo(false, descriptor.DisplayName + " API key is not configured.");
            }
            else
            {
                StatusInfo = new ProviderStatusInfo(true, "Ready");
            }
        }

        public string SerializeState()
        {
            return _settings.SerializeState();
        }

        public void LoadState(string translationProviderState)
        {
            _settings = ProviderSettings.DeserializeState(translationProviderState);
            PluginRuntimeState.ActiveUiLanguage = _settings.UiLanguage;
            RefreshStatusInfo();
        }
    }
}
