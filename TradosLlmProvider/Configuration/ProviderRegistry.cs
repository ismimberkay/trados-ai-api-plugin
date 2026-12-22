using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace TradosLlmProvider.Configuration
{
    public static class ProviderRegistry
    {
        private const int MaxRegistryJsonBytes = 512 * 1024;
        private static readonly object Sync = new object();
        private static readonly Func<string> DefaultPathResolver = () => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TradosLlmProvider",
            "provider-registry.json");

        private static Func<string> _pathResolver = DefaultPathResolver;
        private static IReadOnlyDictionary<LlmProviderKind, LlmProviderDescriptor> _current;

        public static string DefaultRegistryFilePath => DefaultPathResolver();

        internal static Func<string> RegistryFilePathResolver
        {
            get => _pathResolver;
            set
            {
                lock (Sync)
                {
                    _pathResolver = value ?? DefaultPathResolver;
                    _current = null;
                }
            }
        }

        public static IReadOnlyDictionary<LlmProviderKind, LlmProviderDescriptor> Current
        {
            get
            {
                var snapshot = _current;
                if (snapshot != null)
                {
                    return snapshot;
                }

                lock (Sync)
                {
                    if (_current == null)
                    {
                        _current = LoadEffectiveDescriptors();
                    }

                    return _current;
                }
            }
        }

        public static void Reload()
        {
            lock (Sync)
            {
                _current = LoadEffectiveDescriptors();
            }
        }

        public static IReadOnlyDictionary<LlmProviderKind, LlmProviderDescriptor> LoadFromJson(string json)
        {
            var descriptors = CreateBuiltInDescriptors();
            if (string.IsNullOrWhiteSpace(json) || json.Length > MaxRegistryJsonBytes)
            {
                return descriptors;
            }

            try
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = MaxRegistryJsonBytes };
                var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null || !root.TryGetValue("providers", out var providersObj))
                {
                    return descriptors;
                }

                var providersDict = providersObj as Dictionary<string, object>;
                if (providersDict == null)
                {
                    return descriptors;
                }

                foreach (var entry in providersDict)
                {
                    if (!TryParseProviderKey(entry.Key, out var kind))
                    {
                        continue;
                    }

                    var overrideDict = entry.Value as Dictionary<string, object>;
                    if (overrideDict == null || !descriptors.TryGetValue(kind, out var baseDescriptor))
                    {
                        continue;
                    }

                    descriptors[kind] = ApplyOverride(baseDescriptor, overrideDict);
                }
            }
            catch
            {
                return CreateBuiltInDescriptors();
            }

            return descriptors;
        }

        public static IReadOnlyDictionary<LlmProviderKind, LlmProviderDescriptor> LoadFromFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return CreateBuiltInDescriptors();
            }

            try
            {
                var fileInfo = new FileInfo(path);
                if (fileInfo.Length <= 0 || fileInfo.Length > MaxRegistryJsonBytes)
                {
                    return CreateBuiltInDescriptors();
                }

                var json = File.ReadAllText(path, Encoding.UTF8);
                return LoadFromJson(json);
            }
            catch
            {
                return CreateBuiltInDescriptors();
            }
        }

        private static IReadOnlyDictionary<LlmProviderKind, LlmProviderDescriptor> LoadEffectiveDescriptors()
        {
            var resolver = _pathResolver ?? DefaultPathResolver;
            string path;
            try
            {
                path = resolver();
            }
            catch
            {
                return CreateBuiltInDescriptors();
            }

            return LoadFromFile(path);
        }

        private static bool TryParseProviderKey(string key, out LlmProviderKind kind)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                var trimmed = key.Trim();
                if (Enum.TryParse(trimmed, true, out kind))
                {
                    return true;
                }

                if (string.Equals(trimmed, "claude", StringComparison.OrdinalIgnoreCase))
                {
                    kind = LlmProviderKind.Anthropic;
                    return true;
                }
            }

            kind = default(LlmProviderKind);
            return false;
        }

        private static LlmProviderDescriptor ApplyOverride(
            LlmProviderDescriptor baseDescriptor,
            Dictionary<string, object> overrideDict)
        {
            var updated = baseDescriptor.Clone();

            if (TryGetNonEmptyString(overrideDict, "endpoint", out var endpoint) &&
                ProviderSettings.IsAllowedEndpoint(baseDescriptor.Kind, endpoint))
            {
                updated.Endpoint = endpoint;
            }

            if (TryGetNonEmptyString(overrideDict, "modelsEndpoint", out var modelsEndpoint) &&
                ProviderSettings.IsAllowedEndpoint(baseDescriptor.Kind, modelsEndpoint))
            {
                updated.ModelsEndpoint = modelsEndpoint;
            }

            if (TryGetNonEmptyString(overrideDict, "defaultModel", out var defaultModel))
            {
                updated.Model = defaultModel;
            }

            if (overrideDict.TryGetValue("suggestedModels", out var suggestedObj) && suggestedObj is object[] rawModels)
            {
                var cleaned = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in rawModels)
                {
                    if (item is string s && !string.IsNullOrWhiteSpace(s))
                    {
                        var trimmed = s.Trim();
                        if (seen.Add(trimmed))
                        {
                            cleaned.Add(trimmed);
                        }
                    }
                }

                if (cleaned.Count > 0)
                {
                    if (!string.IsNullOrWhiteSpace(updated.Model) && seen.Add(updated.Model))
                    {
                        cleaned.Insert(0, updated.Model);
                    }

                    updated.SuggestedModels = cleaned.ToArray();
                }
            }

            if (TryGetBool(overrideDict, "supportsTemperature", out var supportsTemperature))
            {
                updated.SupportsTemperature = supportsTemperature;
            }

            if (TryGetBool(overrideDict, "supportsThinkingToggle", out var supportsThinking))
            {
                updated.SupportsThinkingToggle = supportsThinking;
            }

            if (TryGetInt(overrideDict, "minMaxTokens", out var minMaxTokens) && minMaxTokens >= 1)
            {
                updated.MinMaxTokens = Math.Min(minMaxTokens, ProviderSettings.MaxMaxTokens);
            }

            if (TryGetNonEmptyString(overrideDict, "apiVersion", out var apiVersion))
            {
                updated.ApiVersion = apiVersion;
            }

            if (overrideDict.TryGetValue("modelTemperatureOverrides", out var overridesObj) &&
                overridesObj is Dictionary<string, object> rawOverrides)
            {
                var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in rawOverrides)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Key) && TryConvertBool(kv.Value, out var flag))
                    {
                        map[kv.Key.Trim()] = flag;
                    }
                }

                updated.ModelTemperatureOverrides = map;
            }

            return updated;
        }

        private static bool TryGetNonEmptyString(Dictionary<string, object> dict, string key, out string value)
        {
            if (dict.TryGetValue(key, out var raw) && raw is string s && !string.IsNullOrWhiteSpace(s))
            {
                value = s.Trim();
                return true;
            }

            value = null;
            return false;
        }

        private static bool TryGetBool(Dictionary<string, object> dict, string key, out bool value)
        {
            if (dict.TryGetValue(key, out var raw))
            {
                return TryConvertBool(raw, out value);
            }

            value = false;
            return false;
        }

        private static bool TryConvertBool(object raw, out bool value)
        {
            if (raw is bool b)
            {
                value = b;
                return true;
            }

            if (raw is string s && bool.TryParse(s, out var parsed))
            {
                value = parsed;
                return true;
            }

            value = false;
            return false;
        }

        private static bool TryGetInt(Dictionary<string, object> dict, string key, out int value)
        {
            if (dict.TryGetValue(key, out var raw) && raw != null &&
                int.TryParse(Convert.ToString(raw, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }

            value = 0;
            return false;
        }

        internal static Dictionary<LlmProviderKind, LlmProviderDescriptor> CreateBuiltInDescriptors()
        {
            return new Dictionary<LlmProviderKind, LlmProviderDescriptor>
            {
                [LlmProviderKind.DeepSeek] = new LlmProviderDescriptor
                {
                    Kind = LlmProviderKind.DeepSeek,
                    DisplayName = "DeepSeek",
                    UriHost = "deepseek",
                    Endpoint = "https://api.deepseek.com/chat/completions",
                    ModelsEndpoint = "https://api.deepseek.com/models",
                    Model = "deepseek-flash",
                    SuggestedModels = new[] { "deepseek-flash", "deepseek-v4-pro" },
                    RequiresApiKey = true,
                    SupportsThinkingToggle = true,
                    SupportsTemperature = true,
                    MinMaxTokens = 1
                },
                [LlmProviderKind.OpenAI] = new LlmProviderDescriptor
                {
                    Kind = LlmProviderKind.OpenAI,
                    DisplayName = "OpenAI",
                    UriHost = "openai",
                    Endpoint = "https://api.openai.com/v1/responses",
                    ModelsEndpoint = "https://api.openai.com/v1/models",
                    Model = "gpt-6.2-astra",
                    SuggestedModels = new[] { "gpt-6.2-astra", "gpt-6.3-astra", "gpt-6.2-sol", "gpt-6.1-terra", "gpt-6-luna" },
                    RequiresApiKey = true,
                    SupportsThinkingToggle = false,
                    SupportsTemperature = false,
                    MinMaxTokens = 16
                },
                [LlmProviderKind.Anthropic] = new LlmProviderDescriptor
                {
                    Kind = LlmProviderKind.Anthropic,
                    DisplayName = "Claude",
                    UriHost = "anthropic",
                    Endpoint = "https://api.anthropic.com/v1/messages",
                    ModelsEndpoint = "https://api.anthropic.com/v1/models",
                    Model = "claude-sonnet-5-5",
                    SuggestedModels = new[] { "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "claude-fable-5-2" },
                    RequiresApiKey = true,
                    SupportsThinkingToggle = false,
                    SupportsTemperature = false,
                    MinMaxTokens = 1,
                    ApiVersion = "2026-10-21"
                },
                [LlmProviderKind.Custom] = new LlmProviderDescriptor
                {
                    Kind = LlmProviderKind.Custom,
                    DisplayName = LocalizationCatalog.Get(ProviderSettings.DefaultUiLanguage, "ProviderCustom"),
                    UriHost = "custom",
                    Endpoint = "http://localhost:1234/v1/chat/completions",
                    ModelsEndpoint = null,
                    Model = "local-model",
                    SuggestedModels = new[] { "local-model" },
                    RequiresApiKey = false,
                    SupportsThinkingToggle = false,
                    SupportsTemperature = true,
                    MinMaxTokens = 1
                }
            };
        }
    }
}
