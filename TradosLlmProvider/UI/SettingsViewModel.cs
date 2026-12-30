using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Quality;

namespace TradosLlmProvider.UI
{
    public sealed class PromptPresetOption
    {
        public PromptPresetOption(string id, string displayName, string template)
        {
            Id = id;
            DisplayName = displayName;
            Template = template;
        }

        public string Id { get; }

        public string DisplayName { get; }

        public string Template { get; }

        public override string ToString() => DisplayName;
    }

    public sealed class ProfileComparisonItem
    {
        public ProfileComparisonItem(string profileName, string outputText)
        {
            ProfileName = profileName ?? string.Empty;
            OutputText = outputText ?? string.Empty;
        }

        public string ProfileName { get; }

        public string OutputText { get; }
    }

    public sealed class TestConnectionPair
    {
        public TestConnectionPair(string sourceLanguage, string targetLanguage, string sampleText)
        {
            SourceLanguage = sourceLanguage;
            TargetLanguage = targetLanguage;
            SampleText = sampleText;
        }

        public string SourceLanguage { get; }

        public string TargetLanguage { get; }

        public string SampleText { get; }
    }

    public sealed class SettingsViewModel : INotifyPropertyChanged, IDataErrorInfo
    {
        public const int ConnectionTabIndex = 0;
        public const int LanguagePromptTabIndex = 1;
        public const int QualityTabIndex = 2;

        private readonly Dictionary<string, string> _errors = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _providerApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _testCancellationSync = new object();
        private readonly Func<LlmProviderKind, string, string> _apiKeyLoader;
        private readonly Func<ProviderSettings, string, IDisposableChatTranslationClient> _clientFactory;
        private readonly IModelDiscoveryClient _modelDiscoveryClient;
        private readonly PluginInstallHealthReport _installHealthReport;
        private LlmProviderKind _providerKind;
        private bool _isSwitchingProvider;
        private string _apiKey;
        private bool _isApiKeyVisible;
        private string _model;
        private string _endpoint;
        private double _temperature;
        private string _maxTokensText;
        private string _timeoutSecondsText;
        private bool _disableThinking;
        private string _promptTemplate;
        private string _glossaryText;
        private string _glossaryImportMessage;
        private bool _enableCache;
        private bool _enableBatch;
        private string _batchSizeText;
        private string _contextSegmentCountText;
        private string _uiLanguage;
        private string _sourceLanguageOverride;
        private string _targetLanguageOverride;
        private int _selectedTabIndex;
        private PromptPresetOption _selectedPromptPreset;
        private bool _isUpdatingPresets;
        private bool _isTesting;
        private bool _isRefreshingModels;
        private bool _isImportingGlossary;
        private string _testResultMessage;
        private string _modelRefreshStatusMessage;
        private bool _testSucceeded;
        private bool _hasAttemptedSave;
        private string _profileTestInput;
        private bool _isRunningProfileTest;
        private string _profileTestStatusMessage;
        private string _profileTestErrorMessage;
        private string _activeProfileTestHeader;
        private string _activeProfileTestResult;
        private string _profileComparisonHeader;
        private TestConnectionPair _lastActiveProfileTestPair;
        private TestConnectionPair _lastProfileComparisonPair;
        private readonly List<string> _lastProfileComparisonNameKeys = new List<string>();
        private CancellationTokenSource _testCancellation;

        public SettingsViewModel(ProviderSettings settings, string existingApiKey)
            : this(settings, existingApiKey, (Func<LlmProviderKind, string, string>)null, null, true, false)
        {
        }

        public SettingsViewModel(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string> apiKeyLoader)
            : this(settings, existingApiKey, apiKeyLoader, null)
        {
        }

        public SettingsViewModel(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string> apiKeyLoader,
            Func<ProviderSettings, string, IDisposableChatTranslationClient> clientFactory)
            : this(
                settings,
                existingApiKey,
                apiKeyLoader != null ? new Func<LlmProviderKind, string, string>((kind, _) => apiKeyLoader(kind)) : null,
                clientFactory,
                true,
                false)
        {
        }

        internal SettingsViewModel(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string, string> apiKeyLoader,
            Func<ProviderSettings, string, IDisposableChatTranslationClient> clientFactory,
            bool useEndpointLoader,
            bool isCredentialPrompt = false)
        {
            var current = settings ?? new ProviderSettings();
            IsCredentialPrompt = isCredentialPrompt;
            _providerKind = current.Provider;
            _apiKeyLoader = apiKeyLoader;
            _clientFactory = clientFactory ?? ((s, key) => ChatTranslationClientFactory.Create(s, key));
            _modelDiscoveryClient = new ModelDiscoveryClient();
            _installHealthReport = PluginInstallHealthChecker.Inspect();
            _apiKey = existingApiKey ?? string.Empty;
            _model = current.Model;
            _endpoint = current.Endpoint;
            _providerApiKeys[GetApiKeySlotKey(_providerKind, _endpoint)] = _apiKey;
            _temperature = current.Temperature;
            _maxTokensText = current.MaxTokens.ToString(CultureInfo.InvariantCulture);
            _timeoutSecondsText = current.TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
            _disableThinking = current.DisableThinking;
            _promptTemplate = current.PromptTemplate;
            _glossaryText = current.GlossaryText ?? string.Empty;
            _enableCache = current.EnableCache;
            _enableBatch = current.EnableBatch;
            _batchSizeText = current.BatchSize.ToString(CultureInfo.InvariantCulture);
            _contextSegmentCountText = current.ContextSegmentCount.ToString(CultureInfo.InvariantCulture);
            _uiLanguage = ProviderSettings.NormalizeUiLanguage(current.UiLanguage);
            _sourceLanguageOverride = ProviderSettings.NormalizeLanguageOverride(current.SourceLanguageOverride);
            _targetLanguageOverride = ProviderSettings.NormalizeLanguageOverride(current.TargetLanguageOverride);
            _profileTestInput = PromptPresetCatalog.GetStaticExampleSource(_uiLanguage);

            SuggestedModels = new ObservableCollection<string>();
            LanguageOptions = new ObservableCollection<string>();
            PromptPresets = new ObservableCollection<PromptPresetOption>();
            StaticProfileExamples = new ObservableCollection<PromptStyleExample>();
            ProfileComparisonResults = new ObservableCollection<ProfileComparisonItem>();

            RefreshProviderPresentation(false);
            RefreshLanguageOptions();
            RefreshPromptPresets();
            RefreshStaticProfileExamples();

            TestConnectionCommand = new RelayCommand(_ => ExecuteSafeAsync(TestConnectionAsync), _ => !IsBusy);
            RefreshModelsCommand = new RelayCommand(_ => ExecuteSafeAsync(() => RefreshModelsAsync(forceRefresh: true)), _ => !IsBusy && !IsCredentialPrompt);
            TestActiveProfileCommand = new RelayCommand(_ => ExecuteSafeAsync(TestActiveProfileAsync), _ => !IsBusy);
            CompareFourProfilesCommand = new RelayCommand(_ => ExecuteSafeAsync(CompareFourProfilesAsync), _ => !IsBusy);
            SaveCommand = new RelayCommand(_ => Save(), _ => !IsBusy);
            CancelCommand = new RelayCommand(_ =>
            {
                CancelPendingTest();
                CloseRequested?.Invoke(this, false);
            });
            ToggleApiKeyVisibilityCommand = new RelayCommand(_ => IsApiKeyVisible = !IsApiKeyVisible);
            ResetPromptCommand = new RelayCommand(_ => ResetPromptToDefault());
            SwapLanguagesCommand = new RelayCommand(_ => SwapLanguages());
            Validate();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public event EventHandler<bool> CloseRequested;

        public ObservableCollection<string> SuggestedModels { get; }

        public ObservableCollection<string> LanguageOptions { get; }

        public ObservableCollection<PromptPresetOption> PromptPresets { get; }

        public ObservableCollection<PromptStyleExample> StaticProfileExamples { get; }

        public ObservableCollection<ProfileComparisonItem> ProfileComparisonResults { get; }

        public RelayCommand TestConnectionCommand { get; }

        public RelayCommand RefreshModelsCommand { get; }

        public RelayCommand TestActiveProfileCommand { get; }

        public RelayCommand CompareFourProfilesCommand { get; }

        public RelayCommand SaveCommand { get; }

        public RelayCommand CancelCommand { get; }

        public RelayCommand ToggleApiKeyVisibilityCommand { get; }

        public RelayCommand ResetPromptCommand { get; }

        public RelayCommand SwapLanguagesCommand { get; }

        public ProviderSettings ResultSettings { get; private set; }

        public string ResultApiKey { get; private set; }

        public bool IsCredentialPrompt { get; }

        public bool IsBusy => IsTesting || IsRunningProfileTest || IsImportingGlossary || IsRefreshingModels;

        public bool IsNotBusy => !IsBusy;

        public bool IsProviderSelectionEnabled => !IsBusy && !IsCredentialPrompt;

        public bool IsEndpointEditable => !IsCredentialPrompt;

        public bool IsFullSettingsMode => !IsCredentialPrompt;

        public bool CanEditNonCredentialFields => !IsBusy && !IsCredentialPrompt;

        public bool IsImportingGlossary
        {
            get => _isImportingGlossary;
            private set
            {
                if (SetField(ref _isImportingGlossary, value))
                {
                    OnPropertyChanged(nameof(IsBusy));
                    OnPropertyChanged(nameof(IsNotBusy));
                    OnPropertyChanged(nameof(IsProviderSelectionEnabled));
                    RaiseBusyCommandsChanged();
                }
            }
        }

        public string UiLanguage
        {
            get => _uiLanguage;
            set
            {
                var normalized = ProviderSettings.NormalizeUiLanguage(value);
                if (string.Equals(_uiLanguage, normalized, StringComparison.Ordinal))
                {
                    return;
                }

                var previousDefaultTestInput = PromptPresetCatalog.GetStaticExampleSource(_uiLanguage);
                _uiLanguage = normalized;
                if (string.Equals(_profileTestInput, previousDefaultTestInput, StringComparison.Ordinal))
                {
                    _profileTestInput = PromptPresetCatalog.GetStaticExampleSource(_uiLanguage);
                }

                RefreshLanguageOptions();
                RefreshPromptPresets();
                RefreshStaticProfileExamples();
                TestResultMessage = string.Empty;
                OnPropertyChanged(nameof(HasTestResult));
                ModelRefreshStatusMessage = string.Empty;
                ProfileTestErrorMessage = string.Empty;
                GlossaryImportMessage = string.Empty;
                if (!string.IsNullOrEmpty(_activeProfileTestHeader) && _lastActiveProfileTestPair != null)
                {
                    ActiveProfileTestHeader = UiLocalization.Format(
                        _uiLanguage,
                        "ProfileTestActiveResultHeader",
                        _lastActiveProfileTestPair.SourceLanguage,
                        _lastActiveProfileTestPair.TargetLanguage);
                }

                if (!string.IsNullOrEmpty(_profileComparisonHeader) && _lastProfileComparisonPair != null)
                {
                    ProfileComparisonHeader = UiLocalization.Format(
                        _uiLanguage,
                        "ProfileTestCompareResultHeader",
                        _lastProfileComparisonPair.SourceLanguage,
                        _lastProfileComparisonPair.TargetLanguage);
                    for (var i = 0; i < ProfileComparisonResults.Count && i < _lastProfileComparisonNameKeys.Count; i++)
                    {
                        ProfileComparisonResults[i] = new ProfileComparisonItem(
                            L(_lastProfileComparisonNameKeys[i]),
                            ProfileComparisonResults[i].OutputText);
                    }
                }

                Validate();
                OnPropertyChanged(string.Empty);
            }
        }

        public bool IsTurkishUi
        {
            get => string.Equals(_uiLanguage, ProviderSettings.DefaultUiLanguage, StringComparison.Ordinal);
            set
            {
                if (value)
                {
                    UiLanguage = ProviderSettings.DefaultUiLanguage;
                }
            }
        }

        public bool IsEnglishUi
        {
            get => string.Equals(_uiLanguage, ProviderSettings.EnglishUiLanguage, StringComparison.Ordinal);
            set
            {
                if (value)
                {
                    UiLanguage = ProviderSettings.EnglishUiLanguage;
                }
            }
        }

        public int SelectedTabIndex
        {
            get => _selectedTabIndex;
            set => SetField(ref _selectedTabIndex, value);
        }

        public string SourceLanguageOverride => _sourceLanguageOverride;

        public string TargetLanguageOverride => _targetLanguageOverride;

        public string SourceLanguageText
        {
            get => string.IsNullOrEmpty(_sourceLanguageOverride)
                ? AutoLanguageDisplayText
                : _sourceLanguageOverride;
            set
            {
                var normalized = ProviderSettings.NormalizeLanguageOverride(value);
                if (string.Equals(_sourceLanguageOverride, normalized, StringComparison.Ordinal))
                {
                    return;
                }

                _sourceLanguageOverride = normalized;
                OnPropertyChanged(nameof(SourceLanguageOverride));
                OnPropertyChanged(nameof(SourceLanguageText));
            }
        }

        public string TargetLanguageText
        {
            get => string.IsNullOrEmpty(_targetLanguageOverride)
                ? AutoLanguageDisplayText
                : _targetLanguageOverride;
            set
            {
                var normalized = ProviderSettings.NormalizeLanguageOverride(value);
                if (string.Equals(_targetLanguageOverride, normalized, StringComparison.Ordinal))
                {
                    return;
                }

                _targetLanguageOverride = normalized;
                OnPropertyChanged(nameof(TargetLanguageOverride));
                OnPropertyChanged(nameof(TargetLanguageText));
            }
        }

        public PromptPresetOption SelectedPromptPreset
        {
            get => _selectedPromptPreset;
            set
            {
                if (Equals(_selectedPromptPreset, value))
                {
                    return;
                }

                _selectedPromptPreset = value;
                OnPropertyChanged(nameof(SelectedPromptPreset));
                if (!_isUpdatingPresets && value != null)
                {
                    PromptTemplate = value.Template;
                }
            }
        }

        public LlmProviderKind ProviderKind
        {
            get => _providerKind;
            set
            {
                if (_providerKind == value)
                {
                    return;
                }

                _providerApiKeys[GetApiKeySlotKey(_providerKind, _endpoint)] = _apiKey ?? string.Empty;
                _providerKind = value;
                OnPropertyChanged(nameof(ProviderKind));
                _isSwitchingProvider = true;
                try
                {
                    RefreshProviderPresentation(true);
                }
                finally
                {
                    _isSwitchingProvider = false;
                }

                _apiKey = LoadProviderApiKey(value, _endpoint);
                OnPropertyChanged(nameof(ApiKey));
                OnPropertyChanged(nameof(RequiresApiKey));
                OnPropertyChanged(nameof(SupportsThinkingToggle));
                OnPropertyChanged(nameof(SupportsTemperature));
                OnPropertyChanged(nameof(ProviderDisplayName));
                OnPropertyChanged(nameof(PrivacyNotice));
                Validate();
            }
        }

        public bool RequiresApiKey => LlmProviderDefaults.For(ProviderKind).RequiresApiKey;

        public bool ApiKeyHasError => !string.IsNullOrWhiteSpace(this["ApiKey"]);

        public bool SupportsThinkingToggle => LlmProviderDefaults.For(ProviderKind).SupportsThinkingToggle;

        public bool SupportsTemperature => LlmProviderDefaults.For(ProviderKind).SupportsTemperatureForModel(Model);

        public string ProviderDisplayName => LlmProviderDefaults.GetDisplayName(ProviderKind, _uiLanguage);

        public string AutoLanguageDisplayText => L("AutoLanguageOption");

        public string WindowTitle => L("WindowTitle");
        public string UiLanguageLabel => L("UiLanguageLabel");
        public string TabConnectionHeader => L("TabConnection");
        public string TabLanguagePromptHeader => L("TabLanguagePrompt");
        public string TabQualityHeader => L("TabQuality");
        public string CardProviderHeader => L("CardProvider");
        public string ProviderCustomLabel => L("ProviderCustom");
        public string ProviderHint => L("ProviderHint");
        public string CardApiKeyHeader => L("CardApiKey");
        public string ApiKeyOptionalHint => L("ApiKeyOptionalHint");
        public string LabelApiKey => L("LabelApiKey");
        public string ToggleApiKeyButtonText => IsApiKeyVisible ? L("ButtonHide") : L("ButtonShow");
        public string ToggleApiKeyAccessibleName => L(IsApiKeyVisible ? "ToggleApiKeyAccessibleNameHide" : "ToggleApiKeyAccessibleNameShow");
        public string CardConnectionHeader => L("CardConnection");
        public string LabelModel => L("LabelModel");
        public string LabelBaseUrl => L("LabelBaseUrl");
        public string CardParametersHeader => L("CardParameters");
        public string LabelTemperature => L("LabelTemperature");
        public string TemperatureUnsupportedHint => L("TemperatureUnsupportedHint");
        public string LabelMaxTokens => L("LabelMaxTokens");
        public string LabelTimeout => L("LabelTimeout");
        public string CheckDisableThinkingText => L("CheckDisableThinking");
        public string CardLanguagesHeader => L("CardLanguages");
        public string LabelSourceLanguage => L("LabelSourceLanguage");
        public string LabelTargetLanguage => L("LabelTargetLanguage");
        public string ButtonSwapLanguagesText => L("ButtonSwapLanguages");
        public string SwapLanguagesAccessibleName => L("SwapLanguagesAccessibleName");
        public string LanguagesHint => L("LanguagesHint");
        public string CardPromptHeader => L("CardPrompt");
        public string LabelPromptPreset => L("LabelPromptPreset");
        public string ButtonResetPromptText => L("ButtonResetPrompt");
        public string PromptVariablesHint => L("PromptVariablesHint");
        public string CardProfileExamplesHeader => L("CardProfileExamples");
        public string LabelStaticExampleSource => L("LabelStaticExampleSource");
        public string StaticExampleSource => PromptPresetCatalog.GetStaticExampleSource(_uiLanguage);
        public string LabelLiveTestInput => L("LabelLiveTestInput");
        public string ButtonTestActiveProfileText => L("ButtonTestActiveProfile");
        public string ButtonCompareFourProfilesText => L("ButtonCompareFourProfiles");
        public string CardQualityHeader => L("CardQuality");
        public string LabelGlossary => L("LabelGlossary");
        public string ButtonImportGlossaryText => L("ButtonImportGlossary");
        public string GlossaryFileFilter => L("GlossaryFileFilter");
        public string LabelContextSegments => L("LabelContextSegments");
        public string ContextSegmentsHint => L("ContextSegmentsHint");
        public string CheckEnableCacheText => L("CheckEnableCache");
        public string CheckEnableBatchText => L("CheckEnableBatch");
        public string LabelBatchSize => L("LabelBatchSize");
        public string BatchHint => L("BatchHint");
        public string PrivacyNotice => UiLocalization.Format(_uiLanguage, "PrivacyNotice", ProviderDisplayName);
        public string ButtonTestConnectionText => L("ButtonTestConnection");
        public string ButtonRefreshModelsText => L("ButtonRefreshModels");
        public string ModelsRefreshAccessibleName => L("ModelsRefreshAccessibleName");
        public string ButtonCancelText => L("ButtonCancel");
        public string ButtonSaveText => L("ButtonSave");

        public string ApiKey
        {
            get => _apiKey;
            set
            {
                if (SetField(ref _apiKey, value))
                {
                    Validate();
                }
            }
        }

        public bool IsApiKeyVisible
        {
            get => _isApiKeyVisible;
            set
            {
                if (SetField(ref _isApiKeyVisible, value))
                {
                    OnPropertyChanged(nameof(ToggleApiKeyButtonText));
                    OnPropertyChanged(nameof(ToggleApiKeyAccessibleName));
                }
            }
        }

        public string Model
        {
            get => _model;
            set
            {
                if (SetField(ref _model, value))
                {
                    OnPropertyChanged(nameof(SupportsTemperature));
                    Validate();
                }
            }
        }

        public string Endpoint
        {
            get => _endpoint;
            set
            {
                var previousSlotKey = !_isSwitchingProvider && _providerKind == LlmProviderKind.Custom
                    ? GetApiKeySlotKey(_providerKind, _endpoint)
                    : null;
                if (SetField(ref _endpoint, value))
                {
                    if (!_isSwitchingProvider && _providerKind == LlmProviderKind.Custom)
                    {
                        var nextSlotKey = GetApiKeySlotKey(_providerKind, _endpoint);
                        if (!string.Equals(previousSlotKey, nextSlotKey, StringComparison.OrdinalIgnoreCase))
                        {
                            _providerApiKeys[previousSlotKey] = _apiKey ?? string.Empty;
                            _apiKey = LoadProviderApiKey(_providerKind, _endpoint);
                            OnPropertyChanged(nameof(ApiKey));
                        }
                    }

                    Validate();
                }
            }
        }

        public double Temperature
        {
            get => _temperature;
            set
            {
                if (SetField(ref _temperature, Math.Round(value, 2)))
                {
                    Validate();
                }
            }
        }

        public string MaxTokensText
        {
            get => _maxTokensText;
            set
            {
                if (SetField(ref _maxTokensText, value))
                {
                    Validate();
                }
            }
        }

        public string TimeoutSecondsText
        {
            get => _timeoutSecondsText;
            set
            {
                if (SetField(ref _timeoutSecondsText, value))
                {
                    Validate();
                }
            }
        }

        public bool DisableThinking
        {
            get => _disableThinking;
            set => SetField(ref _disableThinking, value);
        }

        public string PromptTemplate
        {
            get => _promptTemplate;
            set
            {
                if (SetField(ref _promptTemplate, value))
                {
                    SyncSelectedPromptPreset();
                    Validate();
                }
            }
        }

        public string ProfileTestInput
        {
            get => _profileTestInput;
            set => SetField(ref _profileTestInput, value);
        }

        public bool IsRunningProfileTest
        {
            get => _isRunningProfileTest;
            private set
            {
                if (SetField(ref _isRunningProfileTest, value))
                {
                    OnPropertyChanged(nameof(IsBusy));
                    OnPropertyChanged(nameof(IsNotBusy));
                    OnPropertyChanged(nameof(IsProviderSelectionEnabled));
                    RaiseBusyCommandsChanged();
                }
            }
        }

        public string ProfileTestStatusMessage
        {
            get => _profileTestStatusMessage;
            private set => SetField(ref _profileTestStatusMessage, value);
        }

        public string ProfileTestErrorMessage
        {
            get => _profileTestErrorMessage;
            private set => SetField(ref _profileTestErrorMessage, value);
        }

        public string ActiveProfileTestHeader
        {
            get => _activeProfileTestHeader;
            private set => SetField(ref _activeProfileTestHeader, value);
        }

        public string ActiveProfileTestResult
        {
            get => _activeProfileTestResult;
            private set => SetField(ref _activeProfileTestResult, value);
        }

        public string ProfileComparisonHeader
        {
            get => _profileComparisonHeader;
            private set => SetField(ref _profileComparisonHeader, value);
        }

        public string GlossaryText
        {
            get => _glossaryText;
            set => SetField(ref _glossaryText, value);
        }

        public string GlossaryImportMessage
        {
            get => _glossaryImportMessage;
            private set => SetField(ref _glossaryImportMessage, value);
        }

        public bool EnableCache
        {
            get => _enableCache;
            set => SetField(ref _enableCache, value);
        }

        public bool EnableBatch
        {
            get => _enableBatch;
            set
            {
                if (SetField(ref _enableBatch, value))
                {
                    Validate();
                }
            }
        }

        public string BatchSizeText
        {
            get => _batchSizeText;
            set
            {
                if (SetField(ref _batchSizeText, value))
                {
                    Validate();
                }
            }
        }

        public string ContextSegmentCountText
        {
            get => _contextSegmentCountText;
            set
            {
                if (SetField(ref _contextSegmentCountText, value))
                {
                    Validate();
                }
            }
        }

        public bool IsTesting
        {
            get => _isTesting;
            private set
            {
                if (SetField(ref _isTesting, value))
                {
                    OnPropertyChanged(nameof(IsBusy));
                    OnPropertyChanged(nameof(IsNotBusy));
                    OnPropertyChanged(nameof(IsProviderSelectionEnabled));
                    RaiseBusyCommandsChanged();
                }
            }
        }

        public bool IsRefreshingModels
        {
            get => _isRefreshingModels;
            private set
            {
                if (SetField(ref _isRefreshingModels, value))
                {
                    OnPropertyChanged(nameof(IsBusy));
                    OnPropertyChanged(nameof(IsNotBusy));
                    OnPropertyChanged(nameof(IsProviderSelectionEnabled));
                    RaiseBusyCommandsChanged();
                }
            }
        }

        public string ModelRefreshStatusMessage
        {
            get => _modelRefreshStatusMessage;
            private set
            {
                if (SetField(ref _modelRefreshStatusMessage, value))
                {
                    OnPropertyChanged(nameof(HasModelRefreshStatus));
                }
            }
        }

        public bool HasModelRefreshStatus => !string.IsNullOrEmpty(ModelRefreshStatusMessage);

        public string TestResultMessage
        {
            get => _testResultMessage;
            private set => SetField(ref _testResultMessage, value);
        }

        public bool TestSucceeded
        {
            get => _testSucceeded;
            private set => SetField(ref _testSucceeded, value);
        }

        public bool HasTestResult => !string.IsNullOrEmpty(TestResultMessage);

        public string InstallHealthWarning => PluginInstallHealthChecker.FormatWarning(_installHealthReport, _uiLanguage);

        public bool HasInstallHealthWarning => !string.IsNullOrEmpty(InstallHealthWarning);

        public bool IsValid => _errors.Count == 0;

        public string ValidationSummary
        {
            get
            {
                if (_errors.Count == 0)
                {
                    return string.Empty;
                }

                var firstError = _errors.Values.First();
                var summary = _errors.Count == 1
                    ? UiLocalization.Format(_uiLanguage, "ValidationSummarySingle", firstError)
                    : UiLocalization.Format(_uiLanguage, "ValidationSummaryMultiple", _errors.Count, firstError);
                return _hasAttemptedSave
                    ? L("ValidationFixBeforeSave") + " " + summary
                    : summary;
            }
        }

        public string Error => null;

        public string this[string columnName]
        {
            get
            {
                _errors.TryGetValue(MapPropertyToErrorKey(columnName), out var message);
                return message;
            }
        }

        public void SwapLanguages()
        {
            var previousSource = _sourceLanguageOverride;
            _sourceLanguageOverride = _targetLanguageOverride;
            _targetLanguageOverride = previousSource;
            OnPropertyChanged(nameof(SourceLanguageOverride));
            OnPropertyChanged(nameof(TargetLanguageOverride));
            OnPropertyChanged(nameof(SourceLanguageText));
            OnPropertyChanged(nameof(TargetLanguageText));
        }

        public void ImportGlossaryFromFile(string filePath)
        {
            try
            {
                var terms = GlossaryFileParser.ParseFile(filePath);
                ApplyImportedGlossaryTerms(terms);
            }
            catch (Exception ex)
            {
                GlossaryImportMessage = UiLocalization.Format(_uiLanguage, "GlossaryImportFailed", ErrorSanitizer.Sanitize(ex.Message, ApiKey));
            }
        }

        public async Task ImportGlossaryFromFileAsync(string filePath)
        {
            if (IsBusy)
            {
                return;
            }

            IsImportingGlossary = true;
            try
            {
                var terms = await Task.Run(() => GlossaryFileParser.ParseFile(filePath));
                ApplyImportedGlossaryTerms(terms);
            }
            catch (Exception ex)
            {
                GlossaryImportMessage = UiLocalization.Format(_uiLanguage, "GlossaryImportFailed", ErrorSanitizer.Sanitize(ex.Message, ApiKey));
            }
            finally
            {
                IsImportingGlossary = false;
            }
        }

        public static TestConnectionPair ResolveTestConnectionPair(ProviderSettings settings)
        {
            var current = settings ?? new ProviderSettings();
            var isEnglishUi = ProviderSettings.NormalizeUiLanguage(current.UiLanguage) == ProviderSettings.EnglishUiLanguage;
            var sourceOverride = ProviderSettings.NormalizeLanguageOverride(current.SourceLanguageOverride);
            var targetOverride = ProviderSettings.NormalizeLanguageOverride(current.TargetLanguageOverride);

            string source;
            string target;
            if (sourceOverride.Length > 0 && targetOverride.Length > 0)
            {
                source = sourceOverride;
                target = targetOverride;
            }
            else if (sourceOverride.Length == 0 && targetOverride.Length == 0)
            {
                if (isEnglishUi)
                {
                    source = "Turkish";
                    target = "English";
                }
                else
                {
                    source = "English";
                    target = "Turkish";
                }
            }
            else if (sourceOverride.Length == 0)
            {
                source = TranslationPipeline.AreSameLanguage(targetOverride, "English")
                    ? "Turkish"
                    : "English";
                target = targetOverride;
            }
            else
            {
                source = sourceOverride;
                if (isEnglishUi)
                {
                    target = TranslationPipeline.AreSameLanguage(sourceOverride, "English")
                        ? "Turkish"
                        : "English";
                }
                else
                {
                    target = TranslationPipeline.AreSameLanguage(sourceOverride, "Turkish")
                        ? "English"
                        : "Turkish";
                }
            }

            var sampleText = TranslationPipeline.AreSameLanguage(source, "Turkish") ? "Merhaba" : "Hello";
            return new TestConnectionPair(source, target, sampleText);
        }

        public ProviderSettings BuildSettings()
        {
            int.TryParse(MaxTokensText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxTokens);
            int.TryParse(TimeoutSecondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeout);
            var parsedBatchSize = int.TryParse(BatchSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var batchSize);
            if (!EnableBatch && (!parsedBatchSize || batchSize < 2 || batchSize > 50))
            {
                batchSize = 5;
            }
            int.TryParse(ContextSegmentCountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var contextCount);

            return new ProviderSettings
            {
                Provider = ProviderKind,
                Endpoint = (Endpoint ?? string.Empty).Trim(),
                Model = (Model ?? string.Empty).Trim(),
                Temperature = Temperature,
                MaxTokens = maxTokens,
                TimeoutSeconds = timeout,
                DisableThinking = DisableThinking,
                PromptTemplate = PromptTemplate ?? string.Empty,
                GlossaryText = GlossaryText ?? string.Empty,
                EnableCache = EnableCache,
                EnableBatch = EnableBatch,
                BatchSize = batchSize,
                ContextSegmentCount = contextCount,
                UiLanguage = ProviderSettings.NormalizeUiLanguage(_uiLanguage),
                SourceLanguageOverride = ProviderSettings.NormalizeLanguageOverride(_sourceLanguageOverride),
                TargetLanguageOverride = ProviderSettings.NormalizeLanguageOverride(_targetLanguageOverride)
            };
        }

        public async Task RefreshModelsAsync(bool forceRefresh = true, IModelDiscoveryClient discoveryClientOverride = null)
        {
            if (IsBusy || IsCredentialPrompt)
            {
                return;
            }

            IsRefreshingModels = true;
            ModelRefreshStatusMessage = L("ModelsRefreshing");

            var provider = ProviderKind;
            var endpoint = (Endpoint ?? string.Empty).Trim();
            var apiKey = (ApiKey ?? string.Empty).Trim();
            CancellationTokenSource cancellation = null;
            try
            {
                cancellation = BeginTestCancellation();
                var client = discoveryClientOverride ?? _modelDiscoveryClient;
                var discovered = await client.FetchModelsAsync(
                    provider,
                    endpoint,
                    apiKey,
                    TimeSpan.FromSeconds(15),
                    cancellation.Token,
                    forceRefresh);

                if (ProviderKind != provider)
                {
                    return;
                }

                if (discovered != null && discovered.Count > 0)
                {
                    var currentModel = _model;
                    SuggestedModels.Clear();
                    foreach (var modelId in discovered)
                    {
                        SuggestedModels.Add(modelId);
                    }

                    if (!string.IsNullOrWhiteSpace(currentModel) &&
                        !SuggestedModels.Contains(currentModel, StringComparer.OrdinalIgnoreCase))
                    {
                        SuggestedModels.Insert(0, currentModel);
                    }

                    Model = currentModel;
                    ModelRefreshStatusMessage = UiLocalization.Format(_uiLanguage, "ModelsRefreshedCount", discovered.Count);
                }
                else
                {
                    ModelRefreshStatusMessage = UiLocalization.Format(_uiLanguage, "ModelsRefreshedCount", 0);
                }
            }
            catch (OperationCanceledException)
            {
                ModelRefreshStatusMessage = string.Empty;
            }
            catch (Exception ex)
            {
                var detail = ErrorSanitizer.Sanitize(ex.Message, apiKey, 160);
                ModelRefreshStatusMessage = UiLocalization.Format(_uiLanguage, "ModelsRefreshFailed", detail);
            }
            finally
            {
                EndTestCancellation(cancellation);
                IsRefreshingModels = false;
            }
        }

        public async Task TestConnectionAsync()
        {
            if (IsBusy)
            {
                return;
            }

            Validate();
            if (HasInvalidConnectionFields())
            {
                SelectedTabIndex = ConnectionTabIndex;
                TestSucceeded = false;
                TestResultMessage = L("TestInvalidFields");
                OnPropertyChanged(nameof(HasTestResult));
                return;
            }

            IsTesting = true;
            TestSucceeded = false;
            TestResultMessage = L("TestInProgress");
            OnPropertyChanged(nameof(HasTestResult));

            var testedProvider = ProviderKind;
            var endpointForError = (Endpoint ?? string.Empty).Trim();
            var testedApiKey = (ApiKey ?? string.Empty).Trim();
            CancellationTokenSource cancellation = null;
            try
            {
                cancellation = BeginTestCancellation();
                var cancellationToken = cancellation.Token;
                var settings = BuildSettings();
                testedProvider = settings.Provider;
                endpointForError = settings.Endpoint;
                settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
                settings.MaxTokens = Math.Min(Math.Max(settings.MaxTokens, 16), 512);

                using (var client = _clientFactory(settings, testedApiKey))
                {
                    var request = new ChatTranslationRequest
                    {
                        SourceText = "OK",
                        SourceLanguage = "English",
                        TargetLanguage = "English",
                        SystemPrompt = "Reply with OK only."
                    };

                    var response = await Task.Run(() => client.TranslateAsync(request, cancellationToken));
                    TestSucceeded = true;
                    var reportedModel = string.IsNullOrWhiteSpace(response?.Model) ? settings.Model : response.Model;
                    var testedDisplayName = LlmProviderDefaults.GetDisplayName(testedProvider, _uiLanguage);
                    TestResultMessage = UiLocalization.Format(
                        _uiLanguage,
                        "TestSuccess",
                        testedDisplayName,
                        reportedModel);
                }
            }
            catch (Exception ex)
            {
                TestSucceeded = false;
                TestResultMessage = FormatTestException(ex, testedProvider, endpointForError, testedApiKey);
            }
            finally
            {
                EndTestCancellation(cancellation);
                IsTesting = false;
                OnPropertyChanged(nameof(HasTestResult));
            }
        }

        public async Task TestActiveProfileAsync()
        {
            if (IsBusy)
            {
                return;
            }

            Validate();
            ProfileTestErrorMessage = string.Empty;
            ProfileTestStatusMessage = string.Empty;

            var input = (ProfileTestInput ?? string.Empty).Trim();
            if (input.Length == 0)
            {
                ProfileTestErrorMessage = L("ProfileTestEmptyInput");
                return;
            }

            if (HasInvalidConnectionFields())
            {
                ProfileTestErrorMessage = L("ProfileTestInvalidConnection");
                return;
            }

            if (_errors.ContainsKey("PromptTemplate"))
            {
                ProfileTestErrorMessage = L("ProfileTestInvalidPrompt");
                return;
            }

            var settings = BuildSettings();
            var testedProvider = settings.Provider;
            var testedApiKey = (ApiKey ?? string.Empty).Trim();
            var pair = ResolveTestConnectionPair(settings);
            var glossary = GlossaryFormatter.FormatForText(GlossaryFormatter.Parse(settings.GlossaryText), input, pair.SourceLanguage);

            IsRunningProfileTest = true;
            _lastActiveProfileTestPair = null;
            ActiveProfileTestHeader = string.Empty;
            ActiveProfileTestResult = string.Empty;
            ProfileTestStatusMessage = UiLocalization.Format(
                _uiLanguage,
                "ProfileTestRunningSingle",
                pair.SourceLanguage,
                pair.TargetLanguage);

            CancellationTokenSource cancellation = null;
            try
            {
                cancellation = BeginTestCancellation();
                var cancellationToken = cancellation.Token;
                settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
                settings.MaxTokens = Math.Min(Math.Max(settings.MaxTokens, settings.Provider == LlmProviderKind.OpenAI ? 16 : 1), 512);

                using (var client = _clientFactory(settings, testedApiKey))
                {
                    var request = new ChatTranslationRequest
                    {
                        SourceText = input,
                        SourceLanguage = pair.SourceLanguage,
                        TargetLanguage = pair.TargetLanguage,
                        SystemPrompt = settings.BuildSystemPrompt(pair.SourceLanguage, pair.TargetLanguage, null, glossary)
                    };

                    var response = await Task.Run(() => client.TranslateAsync(request, cancellationToken));
                    _lastActiveProfileTestPair = pair;
                    ActiveProfileTestHeader = UiLocalization.Format(
                        _uiLanguage,
                        "ProfileTestActiveResultHeader",
                        pair.SourceLanguage,
                        pair.TargetLanguage);
                    ActiveProfileTestResult = TranslationOutputCleaner.Clean(response?.TranslatedText, input);
                }
            }
            catch (Exception ex)
            {
                ProfileTestErrorMessage = FormatTestException(ex, testedProvider, settings.Endpoint, testedApiKey);
            }
            finally
            {
                EndTestCancellation(cancellation);
                ProfileTestStatusMessage = string.Empty;
                IsRunningProfileTest = false;
            }
        }

        public async Task CompareFourProfilesAsync()
        {
            if (IsBusy)
            {
                return;
            }

            Validate();
            ProfileTestErrorMessage = string.Empty;
            ProfileTestStatusMessage = string.Empty;

            var input = (ProfileTestInput ?? string.Empty).Trim();
            if (input.Length == 0)
            {
                ProfileTestErrorMessage = L("ProfileTestEmptyInput");
                return;
            }

            if (HasInvalidConnectionFields())
            {
                ProfileTestErrorMessage = L("ProfileTestInvalidConnection");
                return;
            }

            var settings = BuildSettings();
            var testedProvider = settings.Provider;
            var testedApiKey = (ApiKey ?? string.Empty).Trim();
            var pair = ResolveTestConnectionPair(settings);
            var glossary = GlossaryFormatter.FormatForText(GlossaryFormatter.Parse(settings.GlossaryText), input, pair.SourceLanguage);
            var profiles = PromptPresetCatalog.ComparisonProfiles;

            IsRunningProfileTest = true;
            _lastProfileComparisonPair = null;
            _lastProfileComparisonNameKeys.Clear();
            ProfileComparisonResults.Clear();
            ProfileComparisonHeader = string.Empty;

            CancellationTokenSource cancellation = null;
            try
            {
                cancellation = BeginTestCancellation();
                var cancellationToken = cancellation.Token;
                settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
                settings.MaxTokens = Math.Min(Math.Max(settings.MaxTokens, settings.Provider == LlmProviderKind.OpenAI ? 16 : 1), 512);

                using (var client = _clientFactory(settings, testedApiKey))
                {
                    for (var i = 0; i < profiles.Count; i++)
                    {
                        var profile = profiles[i];
                        ProfileTestStatusMessage = UiLocalization.Format(
                            _uiLanguage,
                            "ProfileTestRunningCompare",
                            i + 1,
                            profiles.Count);

                        settings.PromptTemplate = profile.Template;
                        var request = new ChatTranslationRequest
                        {
                            SourceText = input,
                            SourceLanguage = pair.SourceLanguage,
                            TargetLanguage = pair.TargetLanguage,
                            SystemPrompt = settings.BuildSystemPrompt(pair.SourceLanguage, pair.TargetLanguage, null, glossary)
                        };

                        var response = await Task.Run(() => client.TranslateAsync(request, cancellationToken));
                        var cleaned = TranslationOutputCleaner.Clean(response?.TranslatedText, input);
                        if (_lastProfileComparisonPair == null)
                        {
                            _lastProfileComparisonPair = pair;
                            ProfileComparisonHeader = UiLocalization.Format(
                                _uiLanguage,
                                "ProfileTestCompareResultHeader",
                                pair.SourceLanguage,
                                pair.TargetLanguage);
                        }

                        _lastProfileComparisonNameKeys.Add(profile.NameKey);
                        ProfileComparisonResults.Add(new ProfileComparisonItem(L(profile.NameKey), cleaned));
                    }
                }
            }
            catch (Exception ex)
            {
                ProfileTestErrorMessage = FormatTestException(ex, testedProvider, settings.Endpoint, testedApiKey);
            }
            finally
            {
                EndTestCancellation(cancellation);
                ProfileTestStatusMessage = string.Empty;
                IsRunningProfileTest = false;
            }
        }

        public void CancelPendingTest()
        {
            CancellationTokenSource active;
            lock (_testCancellationSync)
            {
                active = _testCancellation;
            }

            if (active != null)
            {
                try
                {
                    active.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private bool HasInvalidConnectionFields()
        {
            return _errors.ContainsKey("ApiKey") ||
                _errors.ContainsKey("Endpoint") ||
                _errors.ContainsKey("Model") ||
                _errors.ContainsKey("MaxTokens") ||
                _errors.ContainsKey("TimeoutSeconds") ||
                _errors.ContainsKey("Temperature");
        }

        private string FormatTestException(Exception ex, LlmProviderKind provider, string endpoint, string apiKey)
        {
            if (ex is HttpRequestException)
            {
                return ProviderErrorDescriber.Describe(provider, ex.Message, _uiLanguage, endpoint, apiKey);
            }

            if (ex is TimeoutException)
            {
                return L("TestTimeout");
            }

            if (ex is OperationCanceledException)
            {
                return string.Empty;
            }

            if (ex is InvalidOperationException &&
                ProviderErrorDescriber.TryDescribeNonHttpError(provider, ex.Message, _uiLanguage, apiKey, out var protocolError))
            {
                return protocolError;
            }

            var sanitized = ErrorSanitizer.Sanitize(ex.Message, apiKey);
            return UiLocalization.Format(_uiLanguage, "TestUnexpectedError", sanitized);
        }

        private async void ExecuteSafeAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine(
                    "TradosLlmProvider SettingsViewModel command failed: " +
                    ex.GetType().Name + ": " + ErrorSanitizer.Sanitize(ex.Message, ApiKey));
            }
        }

        private CancellationTokenSource BeginTestCancellation()
        {
            var next = new CancellationTokenSource();
            CancellationTokenSource previous;
            lock (_testCancellationSync)
            {
                previous = _testCancellation;
                _testCancellation = next;
            }

            if (previous != null)
            {
                try
                {
                    previous.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            return next;
        }

        private void EndTestCancellation(CancellationTokenSource cts)
        {
            if (cts == null)
            {
                return;
            }

            lock (_testCancellationSync)
            {
                if (ReferenceEquals(_testCancellation, cts))
                {
                    _testCancellation = null;
                }
            }

            try
            {
                cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void RaiseBusyCommandsChanged()
        {
            OnPropertyChanged(nameof(CanEditNonCredentialFields));
            TestConnectionCommand.RaiseCanExecuteChanged();
            RefreshModelsCommand.RaiseCanExecuteChanged();
            TestActiveProfileCommand.RaiseCanExecuteChanged();
            CompareFourProfilesCommand.RaiseCanExecuteChanged();
            SaveCommand.RaiseCanExecuteChanged();
        }

        private void ApplyImportedGlossaryTerms(IReadOnlyList<GlossaryTerm> terms)
        {
            if (terms == null || terms.Count == 0)
            {
                GlossaryImportMessage = L("GlossaryImportEmpty");
                return;
            }

            var result = GlossaryFileParser.Merge(GlossaryText, terms);
            GlossaryText = result.MergedText;
            GlossaryImportMessage = UiLocalization.Format(
                _uiLanguage,
                "GlossaryImportSummary",
                result.ImportedCount,
                result.SkippedDuplicateCount);
        }

        private void ResetPromptToDefault()
        {
            PromptTemplate = ProviderSettings.DefaultPromptTemplate;
        }

        private void RefreshLanguageOptions()
        {
            LanguageOptions.Clear();
            LanguageOptions.Add(AutoLanguageDisplayText);
            foreach (var language in LanguageCatalog.DefaultLanguages)
            {
                LanguageOptions.Add(language);
            }
        }

        private void RefreshPromptPresets()
        {
            _isUpdatingPresets = true;
            try
            {
                PromptPresets.Clear();
                foreach (var preset in PromptPresetCatalog.All)
                {
                    PromptPresets.Add(new PromptPresetOption(preset.Id, L(preset.NameKey), preset.Template));
                }

                SyncSelectedPromptPreset();
            }
            finally
            {
                _isUpdatingPresets = false;
            }
        }

        private void RefreshStaticProfileExamples()
        {
            StaticProfileExamples.Clear();
            foreach (var example in PromptPresetCatalog.GetStaticExamples(_uiLanguage))
            {
                StaticProfileExamples.Add(example);
            }
        }

        private void SyncSelectedPromptPreset()
        {
            var match = PromptPresets.FirstOrDefault(
                option => string.Equals(option.Template, _promptTemplate, StringComparison.Ordinal));
            if (!Equals(_selectedPromptPreset, match))
            {
                _isUpdatingPresets = true;
                try
                {
                    _selectedPromptPreset = match;
                    OnPropertyChanged(nameof(SelectedPromptPreset));
                }
                finally
                {
                    _isUpdatingPresets = false;
                }
            }
        }

        private void Validate()
        {
            var previousKeys = new List<string>(_errors.Keys);
            _errors.Clear();

            foreach (var pair in SettingsValidator.Validate(BuildSettings(), ApiKey, _uiLanguage))
            {
                if (IsCredentialPrompt &&
                    !string.Equals(pair.Key, "ApiKey", StringComparison.Ordinal) &&
                    !string.Equals(pair.Key, "Endpoint", StringComparison.Ordinal))
                {
                    continue;
                }

                _errors[pair.Key] = pair.Value;
            }

            if (!IsCredentialPrompt)
            {
                if (!int.TryParse(MaxTokensText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    _errors["MaxTokens"] = L("ErrorMaxTokensInteger");
                }

                if (!int.TryParse(TimeoutSecondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    _errors["TimeoutSeconds"] = L("ErrorTimeoutInteger");
                }

                if (EnableBatch && !int.TryParse(BatchSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    _errors["BatchSize"] = L("ErrorBatchSizeInteger");
                }

                if (!int.TryParse(ContextSegmentCountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var contextCount) ||
                    contextCount < 0 || contextCount > 10)
                {
                    _errors["ContextSegmentCount"] = L("ErrorContextCountRange");
                }
            }

            if (_errors.Count == 0)
            {
                _hasAttemptedSave = false;
            }

            var changed = new HashSet<string>(previousKeys);
            changed.UnionWith(_errors.Keys);
            foreach (var key in changed)
            {
                OnPropertyChanged(MapErrorKeyToProperty(key));
            }

            OnPropertyChanged(nameof(ApiKeyHasError));
            OnPropertyChanged("Item[]");
            OnPropertyChanged(nameof(IsValid));
            OnPropertyChanged(nameof(ValidationSummary));
        }

        private int FindFirstInvalidTabIndex()
        {
            if (HasInvalidConnectionFields())
            {
                return ConnectionTabIndex;
            }

            if (_errors.ContainsKey("PromptTemplate"))
            {
                return LanguagePromptTabIndex;
            }

            if (_errors.ContainsKey("ContextSegmentCount") ||
                _errors.ContainsKey("BatchSize"))
            {
                return QualityTabIndex;
            }

            return ConnectionTabIndex;
        }

        private static string MapErrorKeyToProperty(string key)
        {
            switch (key)
            {
                case "MaxTokens":
                    return nameof(MaxTokensText);
                case "TimeoutSeconds":
                    return nameof(TimeoutSecondsText);
                case "BatchSize":
                    return nameof(BatchSizeText);
                case "ContextSegmentCount":
                    return nameof(ContextSegmentCountText);
                default:
                    return key;
            }
        }

        private static string MapPropertyToErrorKey(string propertyName)
        {
            switch (propertyName)
            {
                case nameof(MaxTokensText):
                    return "MaxTokens";
                case nameof(TimeoutSecondsText):
                    return "TimeoutSeconds";
                case nameof(BatchSizeText):
                    return "BatchSize";
                case nameof(ContextSegmentCountText):
                    return "ContextSegmentCount";
                default:
                    return propertyName;
            }
        }

        private void Save()
        {
            Validate();
            if (!IsValid)
            {
                SelectedTabIndex = FindFirstInvalidTabIndex();
                _hasAttemptedSave = true;
                OnPropertyChanged(nameof(ValidationSummary));
                return;
            }

            ResultSettings = BuildSettings();
            ResultApiKey = (ApiKey ?? string.Empty).Trim();
            if (!IsCredentialPrompt)
            {
                PluginRuntimeState.ActiveUiLanguage = ResultSettings.UiLanguage;
            }

            CloseRequested?.Invoke(this, true);
        }

        private string LoadProviderApiKey(LlmProviderKind provider, string endpoint)
        {
            var slotKey = GetApiKeySlotKey(provider, endpoint);
            if (_providerApiKeys.TryGetValue(slotKey, out var existing))
            {
                return existing;
            }

            if (provider == LlmProviderKind.Custom &&
                !ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, endpoint))
            {
                return string.Empty;
            }

            var loaded = _apiKeyLoader != null ? _apiKeyLoader(provider, endpoint) : string.Empty;
            _providerApiKeys[slotKey] = loaded ?? string.Empty;
            return _providerApiKeys[slotKey];
        }

        private static string GetApiKeySlotKey(LlmProviderKind provider, string endpoint)
        {
            if (provider != LlmProviderKind.Custom)
            {
                return provider.ToString();
            }

            return ProviderSettings.TryNormalizeEndpointOrigin(endpoint, out var origin)
                ? "Custom|" + origin
                : "Custom|invalid";
        }

        private void RefreshProviderPresentation(bool applyDefaults)
        {
            var descriptor = LlmProviderDefaults.For(ProviderKind);
            SuggestedModels.Clear();
            foreach (var model in descriptor.SuggestedModels)
            {
                SuggestedModels.Add(model);
            }

            if (applyDefaults)
            {
                Endpoint = descriptor.Endpoint;
                Model = descriptor.Model;
                DisableThinking = descriptor.SupportsThinkingToggle;
                TestResultMessage = string.Empty;
                OnPropertyChanged(nameof(HasTestResult));
                ModelRefreshStatusMessage = string.Empty;
            }
        }

        private string L(string key) => UiLocalization.Get(_uiLanguage, key);

        private bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return false;
            }

            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
