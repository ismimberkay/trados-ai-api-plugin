using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Sdl.LanguagePlatform.TranslationMemoryApi;

namespace TradosLlmProvider.Configuration
{
    public sealed class ProviderSettings
    {
        public const string UriScheme = "tradosllm";
        public const string DefaultUriString = "tradosllm://deepseek";
        public const string DefaultEndpoint = "https://api.deepseek.com/chat/completions";
        public const string DefaultModel = "deepseek-flash";
        public const int DefaultTimeoutSeconds = 60;
        public const int DefaultMaxTokens = 8192;
        public const string DefaultPromptTemplate = "You are a professional translator. Translate the user's text from {sourceLang} into {targetLang}. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}";

        public LlmProviderKind Provider { get; set; } = LlmProviderKind.DeepSeek;
        public string Endpoint { get; set; } = DefaultEndpoint;
        public string Model { get; set; } = DefaultModel;
        public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;
        public double Temperature { get; set; } = 0.0;
        public int MaxTokens { get; set; } = DefaultMaxTokens;
        public bool DisableThinking { get; set; } = true;
        public string PromptTemplate { get; set; } = DefaultPromptTemplate;
        public string GlossaryText { get; set; } = string.Empty;
        public bool EnableCache { get; set; } = true;
        public bool EnableBatch { get; set; }
        public int BatchSize { get; set; } = 5;
        public int ContextSegmentCount { get; set; }

        public Uri ToUri()
        {
            return new Uri(UriScheme + "://" + LlmProviderDefaults.For(Provider).UriHost);
        }

        public void ApplyProviderDefaults(LlmProviderKind provider)
        {
            var defaults = LlmProviderDefaults.For(provider);
            Provider = provider;
            Endpoint = defaults.Endpoint;
            Model = defaults.Model;
            DisableThinking = defaults.SupportsThinkingToggle;
        }

        public string BuildSystemPrompt(string sourceLanguage, string targetLanguage, string context, string glossary)
        {
            var template = string.IsNullOrWhiteSpace(PromptTemplate)
                ? DefaultPromptTemplate
                : PromptTemplate;

            return template
                .Replace("{sourceLang}", sourceLanguage ?? string.Empty)
                .Replace("{targetLang}", targetLanguage ?? string.Empty)
                .Replace("{context}", string.IsNullOrWhiteSpace(context) ? "none" : context)
                .Replace("{glossary}", string.IsNullOrWhiteSpace(glossary) ? "none" : glossary)
                .Replace("{text}", "the user's text");
        }

        public string SerializeState()
        {
            var serializer = new JavaScriptSerializer();
            return serializer.Serialize(new Dictionary<string, object>
            {
                ["provider"] = Provider.ToString(),
                ["endpoint"] = Endpoint ?? LlmProviderDefaults.For(Provider).Endpoint,
                ["model"] = Model ?? DefaultModel,
                ["timeoutSeconds"] = TimeoutSeconds > 0 ? TimeoutSeconds : DefaultTimeoutSeconds,
                ["temperature"] = Temperature,
                ["maxTokens"] = MaxTokens > 0 ? MaxTokens : DefaultMaxTokens,
                ["disableThinking"] = DisableThinking,
                ["promptTemplate"] = PromptTemplate ?? DefaultPromptTemplate,
                ["glossaryText"] = GlossaryText ?? string.Empty,
                ["enableCache"] = EnableCache,
                ["enableBatch"] = EnableBatch,
                ["batchSize"] = BatchSize > 1 ? BatchSize : 5,
                ["contextSegmentCount"] = ContextSegmentCount >= 0 ? ContextSegmentCount : 0
            });
        }

        public static ProviderSettings DeserializeState(string state)
        {
            var settings = new ProviderSettings();
            if (string.IsNullOrWhiteSpace(state))
            {
                return settings;
            }

            try
            {
                var serializer = new JavaScriptSerializer();
                var dict = serializer.DeserializeObject(state) as Dictionary<string, object>;
                if (dict == null)
                {
                    return settings;
                }

                if (dict.TryGetValue("provider", out var provider) && provider is string providerValue)
                {
                    settings.Provider = LlmProviderDefaults.ParseKind(providerValue);
                }

                if (dict.TryGetValue("endpoint", out var endpoint) && endpoint is string endpointValue && !string.IsNullOrWhiteSpace(endpointValue))
                {
                    settings.Endpoint = endpointValue.Trim();
                }

                if (dict.TryGetValue("model", out var model) && model is string modelValue && !string.IsNullOrWhiteSpace(modelValue))
                {
                    settings.Model = modelValue.Trim();
                }

                if (dict.TryGetValue("timeoutSeconds", out var timeout) && timeout != null &&
                    int.TryParse(timeout.ToString(), out var timeoutValue) && timeoutValue > 0)
                {
                    settings.TimeoutSeconds = timeoutValue;
                }

                if (dict.TryGetValue("temperature", out var temperature) && temperature is IConvertible temperatureValue)
                {
                    settings.Temperature = temperatureValue.ToDouble(CultureInfo.InvariantCulture);
                }

                if (dict.TryGetValue("maxTokens", out var maxTokens) && maxTokens != null &&
                    int.TryParse(maxTokens.ToString(), out var maxTokensValue) && maxTokensValue > 0)
                {
                    settings.MaxTokens = maxTokensValue;
                }

                if (dict.TryGetValue("disableThinking", out var thinking) && thinking != null &&
                    bool.TryParse(thinking.ToString(), out var disableThinking))
                {
                    settings.DisableThinking = disableThinking;
                }

                if (dict.TryGetValue("promptTemplate", out var prompt) && prompt is string promptValue && !string.IsNullOrWhiteSpace(promptValue))
                {
                    settings.PromptTemplate = promptValue;
                }

                if (dict.TryGetValue("glossaryText", out var glossary) && glossary is string glossaryValue)
                {
                    settings.GlossaryText = glossaryValue;
                }

                if (dict.TryGetValue("enableCache", out var cache) && cache != null &&
                    bool.TryParse(cache.ToString(), out var enableCache))
                {
                    settings.EnableCache = enableCache;
                }

                if (dict.TryGetValue("enableBatch", out var batch) && batch != null &&
                    bool.TryParse(batch.ToString(), out var enableBatch))
                {
                    settings.EnableBatch = enableBatch;
                }

                if (dict.TryGetValue("batchSize", out var batchSize) && batchSize != null &&
                    int.TryParse(batchSize.ToString(), out var batchSizeValue) && batchSizeValue > 1)
                {
                    settings.BatchSize = batchSizeValue;
                }

                if (dict.TryGetValue("contextSegmentCount", out var contextCount) && contextCount != null &&
                    int.TryParse(contextCount.ToString(), out var contextCountValue) && contextCountValue >= 0)
                {
                    settings.ContextSegmentCount = contextCountValue;
                }
            }
            catch
            {
                return new ProviderSettings();
            }

            return settings;
        }
    }

    public static class SettingsValidator
    {
        public static IReadOnlyDictionary<string, string> Validate(ProviderSettings settings, string apiKey)
        {
            var errors = new Dictionary<string, string>();
            var current = settings ?? new ProviderSettings();

            if (current.Provider != LlmProviderKind.Custom && string.IsNullOrWhiteSpace(apiKey))
            {
                errors["ApiKey"] = "API anahtarı boş bırakılamaz.";
            }

            if (!Uri.TryCreate(current.Endpoint, UriKind.Absolute, out var endpointUri))
            {
                errors["Endpoint"] = "Geçerli bir URL girin.";
            }
            else
            {
                var isHttps = string.Equals(endpointUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
                var isHttp = string.Equals(endpointUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
                if (!isHttps && !(current.Provider == LlmProviderKind.Custom && isHttp))
                {
                    errors["Endpoint"] = current.Provider == LlmProviderKind.Custom
                        ? "Özel endpoint HTTP veya HTTPS kullanmalıdır."
                        : "Barındırılan sağlayıcı URL'si HTTPS kullanmalıdır.";
                }
            }

            if (string.IsNullOrWhiteSpace(current.Model))
            {
                errors["Model"] = "Model adı boş bırakılamaz.";
            }

            if (current.TimeoutSeconds < 5 || current.TimeoutSeconds > 600)
            {
                errors["TimeoutSeconds"] = "Zaman aşımı 5 ile 600 saniye arasında olmalıdır.";
            }

            if (current.Temperature < 0 || current.Temperature > 2)
            {
                errors["Temperature"] = "Temperature 0 ile 2 arasında olmalıdır.";
            }

            if (current.MaxTokens < 1 || current.MaxTokens > 393216)
            {
                errors["MaxTokens"] = "Max Tokens 1 ile 393216 arasında olmalıdır.";
            }

            if (string.IsNullOrWhiteSpace(current.PromptTemplate) || !current.PromptTemplate.Contains("{text}"))
            {
                errors["PromptTemplate"] = "Prompt şablonu {text} değişkenini içermelidir.";
            }

            if (current.BatchSize < 2 || current.BatchSize > 50)
            {
                errors["BatchSize"] = "Batch boyutu 2 ile 50 arasında olmalıdır.";
            }

            if (current.ContextSegmentCount < 0 || current.ContextSegmentCount > 10)
            {
                errors["ContextSegmentCount"] = "Bağlam segment sayısı 0 ile 10 arasında olmalıdır.";
            }

            return errors;
        }
    }

    public static class DpapiSecretStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TradosLlmProvider.DPAPI.v1");

        private static string GetLocalKeyFilePath(Uri providerUri)
        {
            var kind = LlmProviderDefaults.ParseKind(providerUri != null ? providerUri.Host : null);
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TradosLlmProvider",
                LlmProviderDefaults.For(kind).UriHost + "-apikey.dpapi");
        }

        public static string Protect(string plainSecret)
        {
            if (string.IsNullOrWhiteSpace(plainSecret))
            {
                return string.Empty;
            }

            var plainBytes = Encoding.UTF8.GetBytes(plainSecret.Trim());
            var protectedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(protectedBytes);
        }

        public static string Unprotect(string protectedBase64)
        {
            if (string.IsNullOrWhiteSpace(protectedBase64))
            {
                return string.Empty;
            }

            var protectedBytes = Convert.FromBase64String(protectedBase64.Trim());
            var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }

        public static void SaveApiKey(Uri providerUri, ITranslationProviderCredentialStore credentialStore, string plainApiKey)
        {
            var protectedValue = Protect(plainApiKey);

            if (credentialStore != null && providerUri != null)
            {
                if (string.IsNullOrEmpty(protectedValue))
                {
                    credentialStore.RemoveCredential(providerUri);
                }
                else
                {
                    credentialStore.AddCredential(providerUri, new TranslationProviderCredential(protectedValue, true));
                }
            }

            var path = GetLocalKeyFilePath(providerUri);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (string.IsNullOrEmpty(protectedValue))
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            else
            {
                File.WriteAllText(path, protectedValue, Encoding.UTF8);
            }
        }

        public static string LoadApiKey(Uri providerUri, ITranslationProviderCredentialStore credentialStore)
        {
            if (credentialStore != null && providerUri != null)
            {
                var credential = credentialStore.GetCredential(providerUri);
                if (credential != null && !string.IsNullOrWhiteSpace(credential.Credential))
                {
                    try
                    {
                        return Unprotect(credential.Credential);
                    }
                    catch (CryptographicException)
                    {
                    }
                    catch (FormatException)
                    {
                    }
                }
            }

            var path = GetLocalKeyFilePath(providerUri);
            if (File.Exists(path))
            {
                try
                {
                    var content = File.ReadAllText(path, Encoding.UTF8);
                    return Unprotect(content);
                }
                catch
                {
                    return string.Empty;
                }
            }

            return string.Empty;
        }
    }
}
