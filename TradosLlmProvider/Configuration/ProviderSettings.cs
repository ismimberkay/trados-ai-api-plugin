using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Sdl.LanguagePlatform.TranslationMemoryApi;

namespace TradosLlmProvider.Configuration
{
    internal sealed class BuiltInPromptPresetDefinition
    {
        public BuiltInPromptPresetDefinition(string id, string nameKey, string template)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            NameKey = nameKey ?? throw new ArgumentNullException(nameof(nameKey));
            Template = template ?? throw new ArgumentNullException(nameof(template));
        }

        public string Id { get; }

        public string NameKey { get; }

        public string Template { get; }

        internal static readonly IReadOnlyList<BuiltInPromptPresetDefinition> All = new[]
        {
            new BuiltInPromptPresetDefinition(
                "general",
                "PresetGeneral",
                ProviderSettings.DefaultPromptTemplate),
            new BuiltInPromptPresetDefinition(
                "formal",
                "PresetFormal",
                "You are an executive corporate translator. Translate the user's text from {sourceLang} into {targetLang} in a strictly formal, official, and courteous institutional register suitable for executive correspondence and official directives. Use elevated standard vocabulary, polite formal phrasing, and complete structured sentences; avoid casual or colloquial expressions. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}"),
            new BuiltInPromptPresetDefinition(
                "technical",
                "PresetTechnical",
                "You are a senior technical documentation translator. Translate the user's text from {sourceLang} into {targetLang} in a concise, direct, unambiguous engineering and manual style. Prefer exact technical terminology, compact imperative or direct declarative syntax, and preserve all units, identifiers, and codes; eliminate filler words, politeness formulas, and rhetorical phrasing. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}"),
            new BuiltInPromptPresetDefinition(
                "academic",
                "PresetAcademic",
                "You are a scholarly academic translator for peer-reviewed journals. Translate the user's text from {sourceLang} into {targetLang} in an objective, analytical, and formal academic register. Use impersonal constructions, nominalized phrasing, precise scholarly terminology, and formal academic discourse conventions suitable for published research papers. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}"),
            new BuiltInPromptPresetDefinition(
                "localization",
                "PresetLocalization",
                "You are a native-level localization and transcreation specialist. Rewrite the user's text from {sourceLang} into {targetLang} so it sounds completely natural, conversational, and idiomatic, as if originally written by a native speaker for everyday users. Freely adapt sentence structure, word order, and phrasing instead of translating literally, prioritizing smooth readability and natural everyday expressions over word-for-word fidelity. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}")
        };
    }

    public sealed class ProviderSettings
    {
        public const string UriScheme = "tradosllm";
        public const string DefaultEndpoint = "https://api.deepseek.com/chat/completions";
        public const string DefaultModel = "deepseek-flash";
        public const int DefaultTimeoutSeconds = 60;
        public const int DefaultMaxTokens = 8192;
        public const string DefaultUiLanguage = "tr";
        public const string EnglishUiLanguage = "en";
        public const string DefaultPromptTemplate = "You are a professional translator. Translate the user's text from {sourceLang} into {targetLang}. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}";
        public const int MinTimeoutSeconds = 5;
        public const int MaxTimeoutSeconds = 600;
        public const int MaxMaxTokens = 393216;
        private const int MaxStateJsonLength = 16 * 1024 * 1024;

        private static readonly Regex PromptPlaceholderRegex = new Regex(
            @"\{(?:sourceLang|targetLang|context|glossary|text)\}",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private LlmProviderKind _provider = LlmProviderKind.DeepSeek;
        private string _endpoint = DefaultEndpoint;
        private bool _endpointExplicitlySet;
        private string _model = DefaultModel;
        private bool _modelExplicitlySet;
        private bool _disableThinking = true;
        private bool _disableThinkingExplicitlySet;

        public LlmProviderKind Provider
        {
            get => _provider;
            set
            {
                _provider = value;
                var defaults = LlmProviderDefaults.For(value);
                if (!_endpointExplicitlySet)
                {
                    _endpoint = defaults.Endpoint;
                }

                if (!_modelExplicitlySet)
                {
                    _model = defaults.Model;
                }

                if (!_disableThinkingExplicitlySet)
                {
                    _disableThinking = defaults.SupportsThinkingToggle;
                }
            }
        }

        public string Endpoint
        {
            get => _endpoint;
            set
            {
                _endpoint = value;
                _endpointExplicitlySet = true;
            }
        }

        public string Model
        {
            get => _model;
            set
            {
                _model = value;
                _modelExplicitlySet = true;
            }
        }

        public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;
        public double Temperature { get; set; } = 0.0;
        public int MaxTokens { get; set; } = DefaultMaxTokens;

        public bool DisableThinking
        {
            get => _disableThinking;
            set
            {
                _disableThinking = value;
                _disableThinkingExplicitlySet = true;
            }
        }
        public string PromptTemplate { get; set; } = DefaultPromptTemplate;
        public string GlossaryText { get; set; } = string.Empty;
        public bool EnableCache { get; set; } = true;
        public bool EnableBatch { get; set; }
        public int BatchSize { get; set; } = 5;
        public int ContextSegmentCount { get; set; }
        public string UiLanguage { get; set; } = DefaultUiLanguage;
        public string SourceLanguageOverride { get; set; } = string.Empty;
        public string TargetLanguageOverride { get; set; } = string.Empty;

        public static string NormalizeUiLanguage(string value)
        {
            return LocalizationCatalog.NormalizeLanguage(value);
        }

        public static string NormalizeLanguageOverride(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || LocalizationCatalog.IsAutoLanguageLabel(value))
            {
                return string.Empty;
            }

            return value.Trim();
        }

        public string ResolveSourceLanguage(string tradosSourceLanguage)
        {
            var normalized = NormalizeLanguageOverride(SourceLanguageOverride);
            return normalized.Length > 0 ? normalized : (tradosSourceLanguage ?? string.Empty);
        }

        public string ResolveTargetLanguage(string tradosTargetLanguage)
        {
            var normalized = NormalizeLanguageOverride(TargetLanguageOverride);
            return normalized.Length > 0 ? normalized : (tradosTargetLanguage ?? string.Empty);
        }

        public string BuildDisplayName()
        {
            var lang = NormalizeUiLanguage(UiLanguage);
            var providerName = LlmProviderDefaults.GetDisplayName(Provider, lang);
            var presetLabel = ResolvePromptPresetLabel(lang);
            var sourceCode = LanguageCatalog.FormatShortCode(NormalizeLanguageOverride(SourceLanguageOverride));
            var targetCode = LanguageCatalog.FormatShortCode(NormalizeLanguageOverride(TargetLanguageOverride));

            string languagePart = null;
            if (sourceCode.Length > 0 && targetCode.Length > 0)
            {
                languagePart = sourceCode + " -> " + targetCode;
            }
            else if (targetCode.Length > 0)
            {
                languagePart = "-> " + targetCode;
            }
            else if (sourceCode.Length > 0)
            {
                languagePart = sourceCode + " ->";
            }

            var detail = providerName + " - " + presetLabel;
            if (!string.IsNullOrEmpty(languagePart))
            {
                detail += ", " + languagePart;
            }

            return "Trados LLM Provider (" + detail + ")";
        }

        private string ResolvePromptPresetLabel(string normalizedUiLanguage)
        {
            var currentPrompt = (PromptTemplate ?? string.Empty).Trim();
            foreach (var preset in BuiltInPromptPresetDefinition.All)
            {
                if (string.Equals(preset.Template.Trim(), currentPrompt, StringComparison.Ordinal))
                {
                    return LocalizationCatalog.Get(normalizedUiLanguage, preset.NameKey);
                }
            }

            return LocalizationCatalog.Get(normalizedUiLanguage, "PresetCustom");
        }

        public static bool TryResolveProviderFromUri(Uri translationProviderUri, out LlmProviderKind provider)
        {
            if (translationProviderUri == null ||
                !string.Equals(translationProviderUri.Scheme, UriScheme, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(translationProviderUri.Host))
            {
                provider = default(LlmProviderKind);
                return false;
            }

            var host = translationProviderUri.Host.Trim();
            foreach (var descriptor in LlmProviderDefaults.All)
            {
                if (string.Equals(descriptor.UriHost, host, StringComparison.OrdinalIgnoreCase))
                {
                    provider = descriptor.Kind;
                    return true;
                }
            }

            provider = default(LlmProviderKind);
            return false;
        }

        public static bool TryParseProviderKind(string value, out LlmProviderKind provider)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                var trimmed = value.Trim();
                foreach (var descriptor in LlmProviderDefaults.All)
                {
                    if (string.Equals(descriptor.Kind.ToString(), trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(descriptor.UriHost, trimmed, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(descriptor.DisplayName, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        provider = descriptor.Kind;
                        return true;
                    }
                }

                if (string.Equals(LocalizationCatalog.Get(DefaultUiLanguage, "ProviderCustom"), trimmed, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(LocalizationCatalog.Get(EnglishUiLanguage, "ProviderCustom"), trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    provider = LlmProviderKind.Custom;
                    return true;
                }
            }

            provider = default(LlmProviderKind);
            return false;
        }

        public static string GetAllowedHost(LlmProviderKind provider)
        {
            switch (provider)
            {
                case LlmProviderKind.DeepSeek:
                    return "api.deepseek.com";
                case LlmProviderKind.OpenAI:
                    return "api.openai.com";
                case LlmProviderKind.Anthropic:
                    return "api.anthropic.com";
                default:
                    return null;
            }
        }

        public static bool IsStrictLoopback(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri || string.IsNullOrWhiteSpace(uri.DnsSafeHost))
            {
                return false;
            }

            if (string.Equals(uri.DnsSafeHost, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                var rawHost = ExtractRawAuthorityHost(uri.OriginalString);
                return string.Equals(rawHost, "localhost", StringComparison.OrdinalIgnoreCase);
            }

            return IPAddress.TryParse(uri.DnsSafeHost, out var ip) && IPAddress.IsLoopback(ip);
        }

        private static string ExtractRawAuthorityHost(string rawUri)
        {
            if (string.IsNullOrWhiteSpace(rawUri))
            {
                return string.Empty;
            }

            var trimmed = rawUri.Trim();
            var schemeIndex = trimmed.IndexOf("://", StringComparison.Ordinal);
            if (schemeIndex < 0)
            {
                return string.Empty;
            }

            var authorityStart = schemeIndex + 3;
            var authorityEnd = trimmed.IndexOfAny(new[] { '/', '?', '#' }, authorityStart);
            var authority = authorityEnd >= 0
                ? trimmed.Substring(authorityStart, authorityEnd - authorityStart)
                : trimmed.Substring(authorityStart);

            var atIndex = authority.LastIndexOf('@');
            if (atIndex >= 0)
            {
                authority = authority.Substring(atIndex + 1);
            }

            if (authority.StartsWith("[", StringComparison.Ordinal))
            {
                var closeBracket = authority.IndexOf(']');
                return closeBracket > 1 ? authority.Substring(1, closeBracket - 1) : string.Empty;
            }

            var colonIndex = authority.IndexOf(':');
            return colonIndex >= 0 ? authority.Substring(0, colonIndex) : authority;
        }

        public static bool ContainsInvalidApiKeyCharacters(string apiKey)
        {
            if (string.IsNullOrEmpty(apiKey))
            {
                return false;
            }

            var trimmed = apiKey.Trim(' ');
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                if (c < 0x20 || c >= 0x7F)
                {
                    return true;
                }
            }

            return false;
        }

        public static string SanitizeEndpointForDisplayOrState(string endpoint)
        {
            if (string.IsNullOrWhiteSpace(endpoint))
            {
                return endpoint ?? string.Empty;
            }

            var trimmed = endpoint.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            {
                var builder = new UriBuilder(uri)
                {
                    UserName = string.Empty,
                    Password = string.Empty,
                    Query = string.Empty,
                    Fragment = string.Empty
                };
                return builder.Uri.GetLeftPart(UriPartial.Path);
            }

            return trimmed;
        }

        public static bool IsAllowedEndpoint(LlmProviderKind provider, string endpoint)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment))
            {
                return false;
            }

            var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            var isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
            var allowedHost = GetAllowedHost(provider);
            if (allowedHost != null)
            {
                return isHttps &&
                       uri.IsDefaultPort &&
                       string.Equals(uri.Host, allowedHost, StringComparison.OrdinalIgnoreCase);
            }

            return isHttps || (isHttp && IsStrictLoopback(uri));
        }

        internal static bool TryNormalizeEndpointOrigin(string endpoint, out string origin)
        {
            if (string.IsNullOrWhiteSpace(endpoint) ||
                !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) ||
                !string.IsNullOrEmpty(uri.UserInfo))
            {
                origin = null;
                return false;
            }

            var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            var isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
            if (!isHttps && !isHttp)
            {
                origin = null;
                return false;
            }

            origin = uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
            return !string.IsNullOrWhiteSpace(origin);
        }

        public ProviderSettings Clone()
        {
            var copy = new ProviderSettings
            {
                _provider = _provider,
                _endpoint = _endpoint,
                _endpointExplicitlySet = _endpointExplicitlySet,
                _model = _model,
                _modelExplicitlySet = _modelExplicitlySet,
                TimeoutSeconds = TimeoutSeconds,
                Temperature = Temperature,
                MaxTokens = MaxTokens,
                _disableThinking = _disableThinking,
                _disableThinkingExplicitlySet = _disableThinkingExplicitlySet,
                PromptTemplate = PromptTemplate,
                GlossaryText = GlossaryText,
                EnableCache = EnableCache,
                EnableBatch = EnableBatch,
                BatchSize = BatchSize,
                ContextSegmentCount = ContextSegmentCount,
                UiLanguage = UiLanguage,
                SourceLanguageOverride = SourceLanguageOverride,
                TargetLanguageOverride = TargetLanguageOverride
            };
            return copy;
        }

        public Uri ToUri()
        {
            return new Uri(UriScheme + "://" + LlmProviderDefaults.For(Provider).UriHost);
        }

        public void ApplyProviderDefaults(LlmProviderKind provider)
        {
            var defaults = LlmProviderDefaults.For(provider);
            _provider = provider;
            _endpoint = defaults.Endpoint;
            _endpointExplicitlySet = false;
            _model = defaults.Model;
            _modelExplicitlySet = false;
            _disableThinking = defaults.SupportsThinkingToggle;
            _disableThinkingExplicitlySet = false;
        }

        public string BuildSystemPrompt(string sourceLanguage, string targetLanguage, string context, string glossary)
        {
            var template = string.IsNullOrWhiteSpace(PromptTemplate)
                ? DefaultPromptTemplate
                : PromptTemplate;

            var resolvedSource = sourceLanguage ?? string.Empty;
            var resolvedTarget = targetLanguage ?? string.Empty;
            var resolvedContext = string.IsNullOrWhiteSpace(context) ? "none" : context;
            var resolvedGlossary = string.IsNullOrWhiteSpace(glossary) ? "none" : glossary;

            var prompt = PromptPlaceholderRegex.Replace(template, match =>
            {
                switch (match.Value)
                {
                    case "{sourceLang}":
                        return resolvedSource;
                    case "{targetLang}":
                        return resolvedTarget;
                    case "{context}":
                        return resolvedContext;
                    case "{glossary}":
                        return resolvedGlossary;
                    case "{text}":
                        return "the user's text";
                    default:
                        return match.Value;
                }
            });

            if (!string.IsNullOrWhiteSpace(glossary) &&
                template.IndexOf("{glossary}", StringComparison.Ordinal) < 0)
            {
                prompt += "\nGlossary:\n" + glossary;
            }

            return prompt;
        }

        public string SerializeState()
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxStateJsonLength };
            return serializer.Serialize(new Dictionary<string, object>
            {
                ["provider"] = Provider.ToString(),
                ["endpoint"] = GetStateEndpoint(),
                ["model"] = string.IsNullOrWhiteSpace(Model) ? LlmProviderDefaults.For(Provider).Model : Model,
                ["timeoutSeconds"] = TimeoutSeconds > 0 ? TimeoutSeconds : DefaultTimeoutSeconds,
                ["temperature"] = Temperature,
                ["maxTokens"] = MaxTokens > 0 ? MaxTokens : DefaultMaxTokens,
                ["disableThinking"] = DisableThinking,
                ["promptTemplate"] = PromptTemplate ?? DefaultPromptTemplate,
                ["glossaryText"] = GlossaryText ?? string.Empty,
                ["enableCache"] = EnableCache,
                ["enableBatch"] = EnableBatch,
                ["batchSize"] = BatchSize > 1 ? BatchSize : 5,
                ["contextSegmentCount"] = ContextSegmentCount >= 0 ? ContextSegmentCount : 0,
                ["uiLanguage"] = NormalizeUiLanguage(UiLanguage),
                ["sourceLanguageOverride"] = NormalizeLanguageOverride(SourceLanguageOverride),
                ["targetLanguageOverride"] = NormalizeLanguageOverride(TargetLanguageOverride)
            });
        }

        private string GetStateEndpoint()
        {
            var endpoint = Endpoint ?? LlmProviderDefaults.For(Provider).Endpoint;
            return SanitizeEndpointForDisplayOrState(endpoint);
        }

        public static ProviderSettings DeserializeState(string state)
        {
            return DeserializeStateInternal(state, null, out _);
        }

        public static ProviderSettings DeserializeState(string state, LlmProviderKind expectedProvider)
        {
            return DeserializeStateInternal(state, expectedProvider, out _);
        }

        internal static ProviderSettings DeserializeState(
            string state,
            LlmProviderKind expectedProvider,
            out bool providerMismatch)
        {
            return DeserializeStateInternal(state, expectedProvider, out providerMismatch);
        }

        private static ProviderSettings DeserializeStateInternal(
            string state,
            LlmProviderKind? expectedProvider,
            out bool providerMismatch)
        {
            providerMismatch = false;
            var settings = new ProviderSettings();
            if (expectedProvider.HasValue)
            {
                settings.ApplyProviderDefaults(expectedProvider.Value);
            }

            if (string.IsNullOrWhiteSpace(state))
            {
                return settings;
            }

            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = MaxStateJsonLength };
                var dict = serializer.DeserializeObject(state) as Dictionary<string, object>;
                if (dict == null)
                {
                    return settings;
                }

                if (dict.TryGetValue("provider", out var provider))
                {
                    if (provider is string providerValue && !string.IsNullOrWhiteSpace(providerValue))
                    {
                        if (TryParseProviderKind(providerValue, out var parsedProvider))
                        {
                            if (expectedProvider.HasValue)
                            {
                                if (parsedProvider != expectedProvider.Value)
                                {
                                    providerMismatch = true;
                                }
                            }
                            else
                            {
                                settings.ApplyProviderDefaults(parsedProvider);
                            }
                        }
                        else if (expectedProvider.HasValue)
                        {
                            providerMismatch = true;
                        }
                    }
                    else if (expectedProvider.HasValue)
                    {
                        providerMismatch = true;
                    }
                }
                else if (expectedProvider.HasValue && dict.Count > 0)
                {
                    if (expectedProvider.Value != LlmProviderKind.DeepSeek ||
                        (dict.TryGetValue("endpoint", out var rawEp) &&
                         rawEp is string rawEpStr &&
                         !string.IsNullOrWhiteSpace(rawEpStr) &&
                         !IsAllowedEndpoint(expectedProvider.Value, rawEpStr.Trim())))
                    {
                        providerMismatch = true;
                    }
                }

                if (!providerMismatch &&
                    dict.TryGetValue("endpoint", out var endpoint) &&
                    endpoint is string endpointValue &&
                    !string.IsNullOrWhiteSpace(endpointValue))
                {
                    var trimmedEndpoint = endpointValue.Trim();
                    if (IsAllowedEndpoint(settings.Provider, trimmedEndpoint))
                    {
                        settings.Endpoint = trimmedEndpoint;
                    }
                }

                if (!providerMismatch &&
                    dict.TryGetValue("model", out var model) &&
                    model is string modelValue &&
                    !string.IsNullOrWhiteSpace(modelValue))
                {
                    settings.Model = modelValue.Trim();
                }

                if (dict.TryGetValue("timeoutSeconds", out var timeout) && timeout != null &&
                    int.TryParse(timeout.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var timeoutValue))
                {
                    settings.TimeoutSeconds = Math.Max(MinTimeoutSeconds, Math.Min(MaxTimeoutSeconds, timeoutValue));
                }

                if (dict.TryGetValue("temperature", out var temperature) && temperature != null &&
                    double.TryParse(
                        Convert.ToString(temperature, CultureInfo.InvariantCulture),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var temperatureValue) &&
                    !double.IsNaN(temperatureValue) &&
                    !double.IsInfinity(temperatureValue))
                {
                    settings.Temperature = Math.Max(0.0, Math.Min(2.0, temperatureValue));
                }

                if (dict.TryGetValue("maxTokens", out var maxTokens) && maxTokens != null &&
                    int.TryParse(maxTokens.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxTokensValue) && maxTokensValue > 0)
                {
                    var minMaxTokens = LlmProviderDefaults.For(settings.Provider).MinMaxTokens;
                    settings.MaxTokens = Math.Max(minMaxTokens, Math.Min(MaxMaxTokens, maxTokensValue));
                }

                if (!providerMismatch &&
                    dict.TryGetValue("disableThinking", out var thinking) &&
                    thinking != null &&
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
                    int.TryParse(batchSize.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var batchSizeValue) && batchSizeValue > 1)
                {
                    settings.BatchSize = Math.Min(50, batchSizeValue);
                }

                if (dict.TryGetValue("contextSegmentCount", out var contextCount) && contextCount != null &&
                    int.TryParse(contextCount.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var contextCountValue) && contextCountValue >= 0)
                {
                    settings.ContextSegmentCount = Math.Min(10, contextCountValue);
                }

                if (dict.TryGetValue("uiLanguage", out var uiLanguage) && uiLanguage is string uiLanguageValue)
                {
                    settings.UiLanguage = NormalizeUiLanguage(uiLanguageValue);
                }

                if (dict.TryGetValue("sourceLanguageOverride", out var sourceOverride) && sourceOverride is string sourceOverrideValue)
                {
                    settings.SourceLanguageOverride = NormalizeLanguageOverride(sourceOverrideValue);
                }

                if (dict.TryGetValue("targetLanguageOverride", out var targetOverride) && targetOverride is string targetOverrideValue)
                {
                    settings.TargetLanguageOverride = NormalizeLanguageOverride(targetOverrideValue);
                }
            }
            catch
            {
                var fallback = new ProviderSettings();
                if (expectedProvider.HasValue)
                {
                    fallback.ApplyProviderDefaults(expectedProvider.Value);
                }

                return fallback;
            }

            if (!IsAllowedEndpoint(settings.Provider, settings.Endpoint))
            {
                settings.Endpoint = LlmProviderDefaults.For(settings.Provider).Endpoint;
            }

            return settings;
        }
    }

    public static class SettingsValidator
    {
        public static IReadOnlyDictionary<string, string> Validate(ProviderSettings settings, string apiKey)
        {
            return Validate(settings, apiKey, settings != null ? settings.UiLanguage : ProviderSettings.DefaultUiLanguage);
        }

        public static IReadOnlyDictionary<string, string> Validate(ProviderSettings settings, string apiKey, string uiLanguage)
        {
            var errors = new Dictionary<string, string>();
            var current = settings ?? new ProviderSettings();
            var lang = ProviderSettings.NormalizeUiLanguage(uiLanguage);

            if (LlmProviderDefaults.For(current.Provider).RequiresApiKey && string.IsNullOrWhiteSpace(apiKey))
            {
                errors["ApiKey"] = LocalizationCatalog.Get(lang, "ErrorApiKeyRequired");
            }
            else if (!string.IsNullOrWhiteSpace(apiKey) && ProviderSettings.ContainsInvalidApiKeyCharacters(apiKey))
            {
                errors["ApiKey"] = LocalizationCatalog.Get(lang, "ErrorApiKeyInvalidChars");
            }

            if (!Uri.TryCreate(current.Endpoint, UriKind.Absolute, out var endpointUri) ||
                !string.IsNullOrEmpty(endpointUri.UserInfo))
            {
                errors["Endpoint"] = LocalizationCatalog.Get(lang, "ErrorEndpointInvalid");
            }
            else
            {
                var isHttps = string.Equals(endpointUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
                var isHttp = string.Equals(endpointUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
                var allowedHost = ProviderSettings.GetAllowedHost(current.Provider);
                if (allowedHost != null)
                {
                    if (!isHttps)
                    {
                        errors["Endpoint"] = LocalizationCatalog.Get(lang, "ErrorEndpointHttpsRequired");
                    }
                    else if (!endpointUri.IsDefaultPort ||
                             !string.Equals(endpointUri.Host, allowedHost, StringComparison.OrdinalIgnoreCase))
                    {
                        errors["Endpoint"] = lang == ProviderSettings.EnglishUiLanguage
                            ? string.Format("Endpoint host for {0} must be {1}.", LlmProviderDefaults.For(current.Provider).DisplayName, allowedHost)
                            : string.Format("{0} için endpoint sunucusu {1} olmalıdır.", LlmProviderDefaults.For(current.Provider).DisplayName, allowedHost);
                    }
                }
                else if (!isHttps)
                {
                    if (isHttp && !ProviderSettings.IsStrictLoopback(endpointUri))
                    {
                        errors["Endpoint"] = lang == ProviderSettings.EnglishUiLanguage
                            ? "Remote custom endpoints must use HTTPS. HTTP is only allowed for loopback addresses (localhost / 127.0.0.1)."
                            : "Uzak özel endpoint'ler HTTPS kullanmalıdır. HTTP yalnızca yerel (localhost / 127.0.0.1) adresler için kullanılabilir.";
                    }
                    else if (!isHttp)
                    {
                        errors["Endpoint"] = LocalizationCatalog.Get(lang, "ErrorEndpointCustomScheme");
                    }
                }

                if (!errors.ContainsKey("Endpoint") &&
                    (!string.IsNullOrEmpty(endpointUri.Query) || !string.IsNullOrEmpty(endpointUri.Fragment)))
                {
                    errors["Endpoint"] = LocalizationCatalog.Get(lang, "ErrorEndpointQueryNotSupported");
                }
            }

            if (string.IsNullOrWhiteSpace(current.Model))
            {
                errors["Model"] = LocalizationCatalog.Get(lang, "ErrorModelRequired");
            }

            if (current.TimeoutSeconds < ProviderSettings.MinTimeoutSeconds || current.TimeoutSeconds > ProviderSettings.MaxTimeoutSeconds)
            {
                errors["TimeoutSeconds"] = LocalizationCatalog.Get(lang, "ErrorTimeoutRange");
            }

            if (LlmProviderDefaults.For(current.Provider).SupportsTemperatureForModel(current.Model) &&
                (double.IsNaN(current.Temperature) ||
                 double.IsInfinity(current.Temperature) ||
                 current.Temperature < 0 ||
                 current.Temperature > 2))
            {
                errors["Temperature"] = LocalizationCatalog.Get(lang, "ErrorTemperatureRange");
            }

            var minMaxTokens = LlmProviderDefaults.For(current.Provider).MinMaxTokens;
            if (current.MaxTokens < minMaxTokens || current.MaxTokens > ProviderSettings.MaxMaxTokens)
            {
                errors["MaxTokens"] = LocalizationCatalog.Get(
                    lang,
                    current.Provider == LlmProviderKind.OpenAI ? "ErrorMaxTokensRangeOpenAi" : "ErrorMaxTokensRange");
            }

            if (string.IsNullOrWhiteSpace(current.PromptTemplate) || !current.PromptTemplate.Contains("{text}"))
            {
                errors["PromptTemplate"] = LocalizationCatalog.Get(lang, "ErrorPromptMissingText");
            }

            if (current.EnableBatch && (current.BatchSize < 2 || current.BatchSize > 50))
            {
                errors["BatchSize"] = LocalizationCatalog.Get(lang, "ErrorBatchSizeRange");
            }

            if (current.ContextSegmentCount < 0 || current.ContextSegmentCount > 10)
            {
                errors["ContextSegmentCount"] = LocalizationCatalog.Get(lang, "ErrorContextCountRange");
            }

            return errors;
        }
    }

    public static class DpapiSecretStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TradosLlmProvider.DPAPI.v1");
        private static readonly Func<string> DefaultLocalStorageDirectoryResolver = () => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TradosLlmProvider");

        internal static Func<string> LocalStorageDirectoryResolver { get; set; } = DefaultLocalStorageDirectoryResolver;

        private static string GetLocalStorageDirectory()
        {
            var resolver = LocalStorageDirectoryResolver;
            return resolver != null ? resolver() : DefaultLocalStorageDirectoryResolver();
        }

        private static string ComputeOriginHashPrefix(string origin)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(origin));
                var builder = new StringBuilder(32);
                for (var i = 0; i < 16; i++)
                {
                    builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }

        private static bool TryResolveStorageTarget(
            Uri providerUri,
            string endpoint,
            out Uri storageUri,
            out string path)
        {
            if (!ProviderSettings.TryResolveProviderFromUri(providerUri, out var kind))
            {
                storageUri = null;
                path = null;
                return false;
            }

            var directory = GetLocalStorageDirectory();
            var host = LlmProviderDefaults.For(kind).UriHost;
            if (kind == LlmProviderKind.Custom)
            {
                if (!ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, endpoint) ||
                    !ProviderSettings.TryNormalizeEndpointOrigin(endpoint, out var origin))
                {
                    storageUri = null;
                    path = null;
                    return false;
                }

                var originHash = ComputeOriginHashPrefix(origin);
                storageUri = new Uri(ProviderSettings.UriScheme + "://" + host + "/" + originHash);
                path = Path.Combine(directory, host + "-" + originHash + "-apikey.dpapi");
                return true;
            }

            storageUri = new Uri(ProviderSettings.UriScheme + "://" + host);
            path = Path.Combine(directory, host + "-apikey.dpapi");
            return true;
        }

        private static bool TryGetOriginKey(string endpoint, out string originKey)
        {
            if (!ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, endpoint))
            {
                originKey = null;
                return false;
            }

            return ProviderSettings.TryNormalizeEndpointOrigin(endpoint, out originKey);
        }

        private static void WriteFileAtomically(string path, string content)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, content, Encoding.UTF8);
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tempPath, path, null, true);
                    }
                    catch (FileNotFoundException)
                    {
                        File.Move(tempPath, path);
                    }
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch
                    {
                    }
                }
            }
        }

        public static void ApproveCustomEndpoint(string endpoint, ITranslationProviderCredentialStore credentialStore = null)
        {
            if (!TryGetOriginKey(endpoint, out var originKey))
            {
                throw new ArgumentException("A valid custom endpoint is required to approve a custom origin.", nameof(endpoint));
            }

            var originHash = ComputeOriginHashPrefix(originKey);
            var protectedMarker = Protect("trusted:" + originKey);
            var markerPath = Path.Combine(GetLocalStorageDirectory(), "custom-" + originHash + "-trusted.dpapi");
            WriteFileAtomically(markerPath, protectedMarker);

            if (credentialStore != null)
            {
                var trustUri = new Uri(ProviderSettings.UriScheme + "://custom-trust/" + originHash);
                credentialStore.AddCredential(trustUri, new TranslationProviderCredential(protectedMarker, true));
            }
        }

        public static bool IsTrustedCustomEndpoint(string endpoint, ITranslationProviderCredentialStore credentialStore = null)
        {
            if (!TryGetOriginKey(endpoint, out var originKey))
            {
                return false;
            }

            var originHash = ComputeOriginHashPrefix(originKey);
            var expectedMarker = "trusted:" + originKey;

            if (credentialStore != null)
            {
                var trustUri = new Uri(ProviderSettings.UriScheme + "://custom-trust/" + originHash);
                var trustCredential = credentialStore.GetCredential(trustUri);
                if (trustCredential != null && !string.IsNullOrWhiteSpace(trustCredential.Credential))
                {
                    try
                    {
                        if (string.Equals(Unprotect(trustCredential.Credential), expectedMarker, StringComparison.Ordinal))
                        {
                            return true;
                        }
                    }
                    catch (CryptographicException)
                    {
                    }
                    catch (FormatException)
                    {
                    }
                }

                var apiKeyUri = new Uri(ProviderSettings.UriScheme + "://custom/" + originHash);
                var apiKeyCredential = credentialStore.GetCredential(apiKeyUri);
                if (apiKeyCredential != null && !string.IsNullOrWhiteSpace(apiKeyCredential.Credential))
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(Unprotect(apiKeyCredential.Credential)))
                        {
                            return true;
                        }
                    }
                    catch (CryptographicException)
                    {
                    }
                    catch (FormatException)
                    {
                    }
                }
            }

            var directory = GetLocalStorageDirectory();
            var markerPath = Path.Combine(directory, "custom-" + originHash + "-trusted.dpapi");
            if (File.Exists(markerPath))
            {
                try
                {
                    var content = File.ReadAllText(markerPath, Encoding.UTF8);
                    if (string.Equals(Unprotect(content), expectedMarker, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
                catch
                {
                }
            }

            var apiKeyPath = Path.Combine(directory, "custom-" + originHash + "-apikey.dpapi");
            if (File.Exists(apiKeyPath))
            {
                try
                {
                    var content = File.ReadAllText(apiKeyPath, Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(Unprotect(content)))
                    {
                        return true;
                    }
                }
                catch
                {
                }
            }

            return false;
        }

        public static string Protect(string plainSecret)
        {
            if (string.IsNullOrWhiteSpace(plainSecret))
            {
                return string.Empty;
            }

            var plainBytes = Encoding.UTF8.GetBytes(plainSecret.Trim());
            try
            {
                var protectedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
                return Convert.ToBase64String(protectedBytes);
            }
            finally
            {
                Array.Clear(plainBytes, 0, plainBytes.Length);
            }
        }

        public static string Unprotect(string protectedBase64)
        {
            if (string.IsNullOrWhiteSpace(protectedBase64))
            {
                return string.Empty;
            }

            var protectedBytes = Convert.FromBase64String(protectedBase64.Trim());
            var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
            try
            {
                return Encoding.UTF8.GetString(plainBytes);
            }
            finally
            {
                Array.Clear(plainBytes, 0, plainBytes.Length);
            }
        }

        public static void SaveApiKey(Uri providerUri, ITranslationProviderCredentialStore credentialStore, string plainApiKey)
        {
            SaveApiKey(providerUri, credentialStore, plainApiKey, null);
        }

        public static void SaveApiKey(
            Uri providerUri,
            ITranslationProviderCredentialStore credentialStore,
            string plainApiKey,
            string endpoint)
        {
            if (!TryResolveStorageTarget(providerUri, endpoint, out var storageUri, out var path))
            {
                if (!ProviderSettings.TryResolveProviderFromUri(providerUri, out _))
                {
                    throw new ArgumentException("Unsupported translation provider URI.", nameof(providerUri));
                }

                throw new ArgumentException("A valid custom endpoint is required to store a custom API key.", nameof(endpoint));
            }

            var protectedValue = Protect(plainApiKey);

            if (string.IsNullOrEmpty(protectedValue))
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                if (credentialStore != null)
                {
                    credentialStore.RemoveCredential(storageUri);
                }
            }
            else
            {
                WriteFileAtomically(path, protectedValue);

                if (credentialStore != null)
                {
                    credentialStore.AddCredential(storageUri, new TranslationProviderCredential(protectedValue, true));
                }
            }

            if (ProviderSettings.TryResolveProviderFromUri(providerUri, out var provider) &&
                provider == LlmProviderKind.Custom &&
                ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, endpoint))
            {
                ApproveCustomEndpoint(endpoint, credentialStore);
            }
        }

        public static string LoadApiKey(Uri providerUri, ITranslationProviderCredentialStore credentialStore)
        {
            return LoadApiKey(providerUri, credentialStore, null);
        }

        public static string LoadApiKey(
            Uri providerUri,
            ITranslationProviderCredentialStore credentialStore,
            string endpoint)
        {
            return LoadApiKey(providerUri, credentialStore, endpoint, allowLegacyCustomFallback: false);
        }

        public static string LoadApiKey(
            Uri providerUri,
            ITranslationProviderCredentialStore credentialStore,
            string endpoint,
            bool allowLegacyCustomFallback)
        {
            if (!TryResolveStorageTarget(providerUri, endpoint, out var storageUri, out var path))
            {
                return string.Empty;
            }

            var loaded = TryLoadFromStoreOrFile(storageUri, path, credentialStore);
            if (!string.IsNullOrEmpty(loaded))
            {
                return loaded;
            }

            if (allowLegacyCustomFallback &&
                ProviderSettings.TryResolveProviderFromUri(providerUri, out var kind) &&
                kind == LlmProviderKind.Custom)
            {
                var legacyUri = new Uri(ProviderSettings.UriScheme + "://" + LlmProviderDefaults.For(LlmProviderKind.Custom).UriHost);
                var legacyPath = Path.Combine(
                    GetLocalStorageDirectory(),
                    LlmProviderDefaults.For(LlmProviderKind.Custom).UriHost + "-apikey.dpapi");
                return TryLoadFromStoreOrFile(legacyUri, legacyPath, credentialStore);
            }

            return string.Empty;
        }

        private static string TryLoadFromStoreOrFile(
            Uri storageUri,
            string path,
            ITranslationProviderCredentialStore credentialStore)
        {
            if (credentialStore != null)
            {
                var credential = credentialStore.GetCredential(storageUri);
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
