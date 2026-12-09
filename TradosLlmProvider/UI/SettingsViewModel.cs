using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;

namespace TradosLlmProvider.UI
{
    public sealed class SettingsViewModel : INotifyPropertyChanged, IDataErrorInfo
    {
        private readonly Dictionary<string, string> _errors = new Dictionary<string, string>();
        private readonly Dictionary<LlmProviderKind, string> _providerApiKeys = new Dictionary<LlmProviderKind, string>();
        private readonly Func<LlmProviderKind, string> _apiKeyLoader;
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
        private bool _enableCache;
        private bool _enableBatch;
        private string _batchSizeText;
        private string _contextSegmentCountText;
        private bool _isTesting;
        private string _testResultMessage;
        private bool _testSucceeded;

        public SettingsViewModel(ProviderSettings settings, string existingApiKey)
            : this(settings, existingApiKey, null)
        {
        }

        public SettingsViewModel(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string> apiKeyLoader)
        {
            var current = settings ?? new ProviderSettings();
            _providerKind = current.Provider;
            _apiKeyLoader = apiKeyLoader;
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

            SuggestedModels = new ObservableCollection<string>();
            RefreshProviderPresentation(false);
            TestConnectionCommand = new RelayCommand(async _ => await TestConnectionAsync(), _ => !IsTesting);
            SaveCommand = new RelayCommand(_ => Save(), _ => !IsTesting);
            CancelCommand = new RelayCommand(_ => CloseRequested?.Invoke(this, false));
            ToggleApiKeyVisibilityCommand = new RelayCommand(_ => IsApiKeyVisible = !IsApiKeyVisible);
            ResetPromptCommand = new RelayCommand(_ => PromptTemplate = ProviderSettings.DefaultPromptTemplate);
            Validate();
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public event EventHandler<bool> CloseRequested;

        public ObservableCollection<string> SuggestedModels { get; }

        public RelayCommand TestConnectionCommand { get; }

        public RelayCommand SaveCommand { get; }

        public RelayCommand CancelCommand { get; }

        public RelayCommand ToggleApiKeyVisibilityCommand { get; }

        public RelayCommand ResetPromptCommand { get; }

        public ProviderSettings ResultSettings { get; private set; }

        public string ResultApiKey { get; private set; }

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

        public string PrivacyNotice => "Gizlilik: Çevrilen segmentler " + ProviderDisplayName + " servisine gönderilir. Gizli veya kişisel veri içeren projelerde sağlayıcının gizlilik politikasını ve veri işleme koşullarını inceleyin.";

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
            set => SetField(ref _isApiKeyVisible, value);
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
                    Validate();
                }
            }
        }

        public string GlossaryText
        {
            get => _glossaryText;
            set => SetField(ref _glossaryText, value);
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
                    TestConnectionCommand.RaiseCanExecuteChanged();
                    SaveCommand.RaiseCanExecuteChanged();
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

        public string Error => null;

        public string this[string columnName]
        {
            get
            {
                _errors.TryGetValue(MapPropertyToErrorKey(columnName), out var message);
                return message;
            }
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
                ContextSegmentCount = contextCount
            };
        }

        private void Validate()
        {
            var previousKeys = new List<string>(_errors.Keys);
            _errors.Clear();

            foreach (var pair in SettingsValidator.Validate(BuildSettings(), ApiKey))
            {
                _errors[pair.Key] = pair.Value;
            }

            if (!int.TryParse(MaxTokensText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                _errors["MaxTokens"] = "Max Tokens bir tam sayı olmalıdır.";
            }

            if (!int.TryParse(TimeoutSecondsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                _errors["TimeoutSeconds"] = "Zaman aşımı bir tam sayı olmalıdır.";
            }

            if (!int.TryParse(BatchSizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var batchSize) ||
                batchSize < 2 || batchSize > 50)
            {
                _errors["BatchSize"] = "Batch boyutu 2 ile 50 arasında bir tam sayı olmalıdır.";
            }

            if (!int.TryParse(ContextSegmentCountText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var contextCount) ||
                contextCount < 0 || contextCount > 10)
            {
                _errors["ContextSegmentCount"] = "Bağlam segment sayısı 0 ile 10 arasında olmalıdır.";
            }

            var changed = new HashSet<string>(previousKeys);
            changed.UnionWith(_errors.Keys);
            foreach (var key in changed)
            {
                OnPropertyChanged(MapErrorKeyToProperty(key));
            }

            OnPropertyChanged("Item[]");
            OnPropertyChanged(nameof(IsValid));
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
                TestSucceeded = false;
                TestResultMessage = "Kaydetmeden önce işaretli alanları düzeltin.";
                OnPropertyChanged(nameof(HasTestResult));
                return;
            }

            ResultSettings = BuildSettings();
            ResultApiKey = (ApiKey ?? string.Empty).Trim();
            CloseRequested?.Invoke(this, true);
        }

        private async Task TestConnectionAsync()
        {
            Validate();
            if (_errors.ContainsKey("ApiKey") || _errors.ContainsKey("Endpoint") || _errors.ContainsKey("Model"))
            {
                TestSucceeded = false;
                TestResultMessage = "Test için API anahtarı, model ve base URL alanları geçerli olmalıdır.";
                OnPropertyChanged(nameof(HasTestResult));
                return;
            }

            IsTesting = true;
            TestSucceeded = false;
            TestResultMessage = "Bağlantı test ediliyor...";
            OnPropertyChanged(nameof(HasTestResult));

            try
            {
                var settings = BuildSettings();
                settings.TimeoutSeconds = Math.Max(5, Math.Min(settings.TimeoutSeconds, 60));
                settings.MaxTokens = Math.Min(Math.Max(settings.MaxTokens, 1), 256);

                using (var client = ChatTranslationClientFactory.Create(settings, (ApiKey ?? string.Empty).Trim()))
                {
                    var request = new ChatTranslationRequest
                    {
                        SourceText = "Hello",
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish",
                        SystemPrompt = settings.BuildSystemPrompt("English", "Turkish", null, null)
                    };

                    var response = await Task.Run(() => client.TranslateAsync(request, CancellationToken.None));
                    TestSucceeded = true;
                    TestResultMessage = string.Format(
                        CultureInfo.CurrentCulture,
                        "Bağlantı başarılı. \"Hello\" → \"{0}\" ({1})",
                        response.TranslatedText,
                        response.Model);
                }
            }
            catch (HttpRequestException ex)
            {
                TestSucceeded = false;
                TestResultMessage = ProviderErrorDescriber.Describe(ProviderKind, ex.Message);
            }
            catch (TimeoutException)
            {
                TestSucceeded = false;
                TestResultMessage = "İstek zaman aşımına uğradı. Ağ bağlantınızı ve base URL'yi kontrol edin.";
            }
            catch (Exception ex)
            {
                TestSucceeded = false;
                TestResultMessage = "Beklenmeyen hata: " + ex.Message;
            }
            finally
            {
                IsTesting = false;
                OnPropertyChanged(nameof(HasTestResult));
            }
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
