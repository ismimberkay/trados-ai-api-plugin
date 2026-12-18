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
        private readonly Dictionary<LlmProviderKind, string> _providerApiKeys = new Dictionary<LlmProviderKind, string>();
        private readonly Func<LlmProviderKind, string> _apiKeyLoader;
        private readonly Func<ProviderSettings, string, IDisposableChatTranslationClient> _clientFactory;
        private LlmProviderKind _providerKind;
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
        private string _testResultMessage;
        private bool _testSucceeded;
        private string _profileTestInput;
        private bool _isRunningProfileTest;
        private string _profileTestStatusMessage;
        private string _profileTestErrorMessage;
        private string _activeProfileTestHeader;
        private string _activeProfileTestResult;
        private string _profileComparisonHeader;

        public SettingsViewModel(ProviderSettings settings, string existingApiKey)
            : this(settings, existingApiKey, null, null)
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
        {
            var current = settings ?? new ProviderSettings();
            _providerKind = current.Provider;
            _apiKeyLoader = apiKeyLoader;
            _clientFactory = clientFactory ?? ((s, key) => ChatTranslationClientFactory.Create(s, key));
            _apiKey = existingApiKey ?? string.Empty;
            _providerApiKeys[_providerKind] = _apiKey;
            _model = current.Model;
            _endpoint = current.Endpoint;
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
            _profileTestInput = "The system must be calibrated before the operation begins.";

            SuggestedModels = new ObservableCollection<string>();
            LanguageOptions = new ObservableCollection<string>();
            PromptPresets = new ObservableCollection<PromptPresetOption>();
            StaticProfileExamples = new ObservableCollection<PromptStyleExample>();
            ProfileComparisonResults = new ObservableCollection<ProfileComparisonItem>();

            RefreshProviderPresentation(false);
            RefreshLanguageOptions();
            RefreshPromptPresets();
            RefreshStaticProfileExamples();

            TestConnectionCommand = new RelayCommand(async _ => await TestConnectionAsync(), _ => !IsBusy);
            TestActiveProfileCommand = new RelayCommand(async _ => await TestActiveProfileAsync(), _ => !IsBusy);
            CompareFourProfilesCommand = new RelayCommand(async _ => await CompareFourProfilesAsync(), _ => !IsBusy);
            SaveCommand = new RelayCommand(_ => Save(), _ => !IsBusy);
            CancelCommand = new RelayCommand(_ => CloseRequested?.Invoke(this, false));
            ToggleApiKeyVisibilityCommand = new RelayCommand(_ => IsApiKeyVisible = !IsApiKeyVisible);
            ResetPromptCommand = new RelayCommand(_ => ResetPromptToDefault());
            SwapLanguagesCommand = new RelayCommand(_ => SwapLanguages());
            SetUiLanguageCommand = new RelayCommand(param => UiLanguage = param as string);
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

        public RelayCommand TestActiveProfileCommand { get; }

        public RelayCommand CompareFourProfilesCommand { get; }

        public RelayCommand SaveCommand { get; }

        public RelayCommand CancelCommand { get; }

        public RelayCommand ToggleApiKeyVisibilityCommand { get; }

        public RelayCommand ResetPromptCommand { get; }

        public RelayCommand SwapLanguagesCommand { get; }

        public RelayCommand SetUiLanguageCommand { get; }

        public ProviderSettings ResultSettings { get; private set; }

        public string ResultApiKey { get; private set; }

        public bool IsBusy => IsTesting || IsRunningProfileTest;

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

                _uiLanguage = normalized;
                RefreshLanguageOptions();
                RefreshPromptPresets();
                RefreshStaticProfileExamples();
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

                _providerApiKeys[_providerKind] = _apiKey ?? string.Empty;
                _providerKind = value;
                OnPropertyChanged(nameof(ProviderKind));
                _apiKey = LoadProviderApiKey(value);
                OnPropertyChanged(nameof(ApiKey));
                RefreshProviderPresentation(true);
                OnPropertyChanged(nameof(RequiresApiKey));
                OnPropertyChanged(nameof(SupportsThinkingToggle));
                OnPropertyChanged(nameof(ProviderDisplayName));
                OnPropertyChanged(nameof(PrivacyNotice));
                Validate();
            }
        }

        public bool RequiresApiKey => LlmProviderDefaults.For(ProviderKind).RequiresApiKey;

        public bool SupportsThinkingToggle => LlmProviderDefaults.For(ProviderKind).SupportsThinkingToggle;

        public string ProviderDisplayName => LlmProviderDefaults.For(ProviderKind).DisplayName;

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
        public string CardConnectionHeader => L("CardConnection");
        public string LabelModel => L("LabelModel");
        public string LabelBaseUrl => L("LabelBaseUrl");
        public string CardParametersHeader => L("CardParameters");
        public string LabelTemperature => L("LabelTemperature");
        public string LabelMaxTokens => L("LabelMaxTokens");
        public string LabelTimeout => L("LabelTimeout");
        public string CheckDisableThinkingText => L("CheckDisableThinking");
        public string CardLanguagesHeader => L("CardLanguages");
        public string LabelSourceLanguage => L("LabelSourceLanguage");
        public string LabelTargetLanguage => L("LabelTargetLanguage");
        public string ButtonSwapLanguagesText => L("ButtonSwapLanguages");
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
                    Validate();
                }
            }
        }

        public string Endpoint
        {
            get => _endpoint;
            set
            {
                if (SetField(ref _endpoint, value))
                {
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
            set => SetField(ref _enableBatch, value);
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
                    RaiseBusyCommandsChanged();
                }
            }
        }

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
                return _errors.Count == 1
                    ? UiLocalization.Format(_uiLanguage, "ValidationSummarySingle", firstError)
                    : UiLocalization.Format(_uiLanguage, "ValidationSummaryMultiple", _errors.Count, firstError);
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
                GlossaryImportMessage = UiLocalization.Format(_uiLanguage, "GlossaryImportFailed", ex.Message);
            }
        }

        public void ImportGlossaryFromContent(string content)
        {
            var terms = GlossaryFileParser.ParseContent(content);
            ApplyImportedGlossaryTerms(terms);
        }

        public static TestConnectionPair ResolveTestConnectionPair(ProviderSettings settings)
        {
            var current = settings ?? new ProviderSettings();
            var sourceOverride = ProviderSettings.NormalizeLanguageOverride(current.SourceLanguageOverride);
            var targetOverride = ProviderSettings.NormalizeLanguageOverride(current.TargetLanguageOverride);

            var source = sourceOverride.Length > 0
                ? sourceOverride
                : (string.Equals(targetOverride, "English", StringComparison.OrdinalIgnoreCase) ? "Turkish" : "English");

            var target = targetOverride.Length > 0
                ? targetOverride
                : (string.Equals(source, "Turkish", StringComparison.OrdinalIgnoreCase) ? "English" : "Turkish");

            var sampleText = source.StartsWith("Turkish", StringComparison.OrdinalIgnoreCase) ? "Merhaba" : "Hello";
            return new TestConnectionPair(source, target, sampleText);
        }

        public ProviderSettings BuildSettings()
        {
            int.TryParse(MaxTokensText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxTokens);
            int.TryParse(TimeoutSecondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeout);
            int.TryParse(BatchSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var batchSize);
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

        public async Task TestConnectionAsync()
        {
            Validate();
            if (_errors.ContainsKey("ApiKey") || _errors.ContainsKey("Endpoint") || _errors.ContainsKey("Model"))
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

            try
            {
                var settings = BuildSettings();
                settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
                settings.MaxTokens = Math.Min(Math.Max(settings.MaxTokens, 1), 32);

                using (var client = _clientFactory(settings, (ApiKey ?? string.Empty).Trim()))
                {
                    var request = new ChatTranslationRequest
                    {
                        SourceText = "OK",
                        SourceLanguage = "English",
                        TargetLanguage = "English",
                        SystemPrompt = "Reply with OK only."
                    };

                    var response = await Task.Run(() => client.TranslateAsync(request, CancellationToken.None));
                    TestSucceeded = true;
                    var reportedModel = string.IsNullOrWhiteSpace(response?.Model) ? settings.Model : response.Model;
                    TestResultMessage = UiLocalization.Format(
                        _uiLanguage,
                        "TestSuccess",
                        ProviderDisplayName,
                        reportedModel);
                }
            }
            catch (HttpRequestException ex)
            {
                TestSucceeded = false;
                TestResultMessage = ProviderErrorDescriber.Describe(ProviderKind, ex.Message, _uiLanguage);
            }
            catch (TimeoutException)
            {
                TestSucceeded = false;
                TestResultMessage = L("TestTimeout");
            }
            catch (Exception ex)
            {
                TestSucceeded = false;
                TestResultMessage = UiLocalization.Format(_uiLanguage, "TestUnexpectedError", ex.Message);
            }
            finally
            {
                IsTesting = false;
                OnPropertyChanged(nameof(HasTestResult));
            }
        }

        public async Task TestActiveProfileAsync()
        {
            Validate();
            ProfileTestErrorMessage = string.Empty;
            ProfileTestStatusMessage = string.Empty;

            var input = (ProfileTestInput ?? string.Empty).Trim();
            if (input.Length == 0)
            {
                ProfileTestErrorMessage = L("ProfileTestEmptyInput");
                return;
            }

            if (_errors.ContainsKey("ApiKey") || _errors.ContainsKey("Endpoint") || _errors.ContainsKey("Model"))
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
            var pair = ResolveTestConnectionPair(settings);
            var glossary = GlossaryFormatter.FormatForText(GlossaryFormatter.Parse(settings.GlossaryText), input);

            IsRunningProfileTest = true;
            ActiveProfileTestHeader = string.Empty;
            ActiveProfileTestResult = string.Empty;
            ProfileTestStatusMessage = UiLocalization.Format(
                _uiLanguage,
                "ProfileTestRunningSingle",
                pair.SourceLanguage,
                pair.TargetLanguage);

            try
            {
                settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
                settings.MaxTokens = Math.Min(Math.Max(settings.MaxTokens, 1), 512);

                using (var client = _clientFactory(settings, (ApiKey ?? string.Empty).Trim()))
                {
                    var request = new ChatTranslationRequest
                    {
                        SourceText = input,
                        SourceLanguage = pair.SourceLanguage,
                        TargetLanguage = pair.TargetLanguage,
                        SystemPrompt = settings.BuildSystemPrompt(pair.SourceLanguage, pair.TargetLanguage, null, glossary)
                    };

                    var response = await Task.Run(() => client.TranslateAsync(request, CancellationToken.None));
                    ActiveProfileTestHeader = UiLocalization.Format(
                        _uiLanguage,
                        "ProfileTestActiveResultHeader",
                        pair.SourceLanguage,
                        pair.TargetLanguage);
                    ActiveProfileTestResult = TranslationOutputCleaner.Clean(response?.TranslatedText);
                }
            }
            catch (HttpRequestException ex)
            {
                ProfileTestErrorMessage = ProviderErrorDescriber.Describe(ProviderKind, ex.Message, _uiLanguage);
            }
            catch (TimeoutException)
            {
                ProfileTestErrorMessage = L("TestTimeout");
            }
            catch (Exception ex)
            {
                ProfileTestErrorMessage = UiLocalization.Format(_uiLanguage, "TestUnexpectedError", ex.Message);
            }
            finally
            {
                ProfileTestStatusMessage = string.Empty;
                IsRunningProfileTest = false;
            }
        }

        public async Task CompareFourProfilesAsync()
        {
            Validate();
            ProfileTestErrorMessage = string.Empty;
            ProfileTestStatusMessage = string.Empty;

            var input = (ProfileTestInput ?? string.Empty).Trim();
            if (input.Length == 0)
            {
                ProfileTestErrorMessage = L("ProfileTestEmptyInput");
                return;
            }

            if (_errors.ContainsKey("ApiKey") || _errors.ContainsKey("Endpoint") || _errors.ContainsKey("Model"))
            {
                ProfileTestErrorMessage = L("ProfileTestInvalidConnection");
                return;
            }

            var settings = BuildSettings();
            var pair = ResolveTestConnectionPair(settings);
            var glossary = GlossaryFormatter.FormatForText(GlossaryFormatter.Parse(settings.GlossaryText), input);
            var profiles = PromptPresetCatalog.ComparisonProfiles;

            IsRunningProfileTest = true;
            ProfileComparisonResults.Clear();
            ProfileComparisonHeader = string.Empty;

            try
            {
                settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
                settings.MaxTokens = Math.Min(Math.Max(settings.MaxTokens, 1), 512);

                using (var client = _clientFactory(settings, (ApiKey ?? string.Empty).Trim()))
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

                        var response = await Task.Run(() => client.TranslateAsync(request, CancellationToken.None));
                        var cleaned = TranslationOutputCleaner.Clean(response?.TranslatedText);
                        ProfileComparisonResults.Add(new ProfileComparisonItem(L(profile.NameKey), cleaned));
                    }

                    ProfileComparisonHeader = UiLocalization.Format(
                        _uiLanguage,
                        "ProfileTestCompareResultHeader",
                        pair.SourceLanguage,
                        pair.TargetLanguage);
                }
            }
            catch (HttpRequestException ex)
            {
                ProfileTestErrorMessage = ProviderErrorDescriber.Describe(ProviderKind, ex.Message, _uiLanguage);
            }
            catch (TimeoutException)
            {
                ProfileTestErrorMessage = L("TestTimeout");
            }
            catch (Exception ex)
            {
                ProfileTestErrorMessage = UiLocalization.Format(_uiLanguage, "TestUnexpectedError", ex.Message);
            }
            finally
            {
                ProfileTestStatusMessage = string.Empty;
                IsRunningProfileTest = false;
            }
        }

        private void RaiseBusyCommandsChanged()
        {
            TestConnectionCommand.RaiseCanExecuteChanged();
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
                _errors[pair.Key] = pair.Value;
            }

            if (!int.TryParse(MaxTokensText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                _errors["MaxTokens"] = L("ErrorMaxTokensInteger");
            }

            if (!int.TryParse(TimeoutSecondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                _errors["TimeoutSeconds"] = L("ErrorTimeoutInteger");
            }

            if (!int.TryParse(BatchSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var batchSize) ||
                batchSize < 2 || batchSize > 50)
            {
                _errors["BatchSize"] = L("ErrorBatchSizeInteger");
            }

            if (!int.TryParse(ContextSegmentCountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var contextCount) ||
                contextCount < 0 || contextCount > 10)
            {
                _errors["ContextSegmentCount"] = L("ErrorContextCountRange");
            }

            var changed = new HashSet<string>(previousKeys);
            changed.UnionWith(_errors.Keys);
            foreach (var key in changed)
            {
                OnPropertyChanged(MapErrorKeyToProperty(key));
            }

            OnPropertyChanged("Item[]");
            OnPropertyChanged(nameof(IsValid));
            OnPropertyChanged(nameof(ValidationSummary));
        }

        private int FindFirstInvalidTabIndex()
        {
            if (_errors.ContainsKey("ApiKey") ||
                _errors.ContainsKey("Endpoint") ||
                _errors.ContainsKey("Model") ||
                _errors.ContainsKey("Temperature") ||
                _errors.ContainsKey("MaxTokens") ||
                _errors.ContainsKey("TimeoutSeconds"))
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
                TestSucceeded = false;
                TestResultMessage = L("ValidationFixBeforeSave");
                OnPropertyChanged(nameof(HasTestResult));
                return;
            }

            ResultSettings = BuildSettings();
            ResultApiKey = (ApiKey ?? string.Empty).Trim();
            PluginRuntimeState.ActiveUiLanguage = ResultSettings.UiLanguage;
            CloseRequested?.Invoke(this, true);
        }

        private string LoadProviderApiKey(LlmProviderKind provider)
        {
            if (_providerApiKeys.TryGetValue(provider, out var existing))
            {
                return existing;
            }

            var loaded = _apiKeyLoader != null ? _apiKeyLoader(provider) : string.Empty;
            _providerApiKeys[provider] = loaded ?? string.Empty;
            return _providerApiKeys[provider];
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
