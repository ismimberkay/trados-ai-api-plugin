using System;
using System.Collections.Generic;
using System.Linq;

namespace TradosLlmProvider.Configuration
{
    public enum LlmProviderKind
    {
        DeepSeek = 0,
        OpenAI = 1,
        Anthropic = 2,
        Custom = 3
    }

    public sealed class LlmProviderDescriptor
    {
        public LlmProviderKind Kind { get; set; }
        public string DisplayName { get; set; }
        public string UriHost { get; set; }
        public string Endpoint { get; set; }
        public string ModelsEndpoint { get; set; }
        public string Model { get; set; }
        public IReadOnlyList<string> SuggestedModels { get; set; }
        public bool RequiresApiKey { get; set; }
        public bool SupportsThinkingToggle { get; set; }
        public bool SupportsTemperature { get; set; } = true;
        public int MinMaxTokens { get; set; } = 1;
        public string ApiVersion { get; set; }
        public IReadOnlyDictionary<string, bool> ModelTemperatureOverrides { get; set; } =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public bool SupportsTemperatureForModel(string model)
        {
            if (!string.IsNullOrWhiteSpace(model) &&
                ModelTemperatureOverrides != null &&
                ModelTemperatureOverrides.TryGetValue(model.Trim(), out var overrideValue))
            {
                return overrideValue;
            }

            return SupportsTemperature;
        }

        public LlmProviderDescriptor Clone()
        {
            return new LlmProviderDescriptor
            {
                Kind = Kind,
                DisplayName = DisplayName,
                UriHost = UriHost,
                Endpoint = Endpoint,
                ModelsEndpoint = ModelsEndpoint,
                Model = Model,
                SuggestedModels = SuggestedModels != null ? SuggestedModels.ToArray() : Array.Empty<string>(),
                RequiresApiKey = RequiresApiKey,
                SupportsThinkingToggle = SupportsThinkingToggle,
                SupportsTemperature = SupportsTemperature,
                MinMaxTokens = MinMaxTokens,
                ApiVersion = ApiVersion,
                ModelTemperatureOverrides = ModelTemperatureOverrides != null
                    ? ModelTemperatureOverrides.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
            };
        }
    }

    public static class LlmProviderDefaults
    {
        public static IReadOnlyList<LlmProviderDescriptor> All
        {
            get
            {
                var current = ProviderRegistry.Current;
                return new[]
                {
                    current[LlmProviderKind.DeepSeek],
                    current[LlmProviderKind.OpenAI],
                    current[LlmProviderKind.Anthropic],
                    current[LlmProviderKind.Custom]
                };
            }
        }

        public static LlmProviderDescriptor For(LlmProviderKind kind)
        {
            var current = ProviderRegistry.Current;
            return current.TryGetValue(kind, out var descriptor)
                ? descriptor
                : current[LlmProviderKind.DeepSeek];
        }

        public static string GetDisplayName(LlmProviderKind kind, string uiLanguage)
        {
            if (kind == LlmProviderKind.Custom)
            {
                return LocalizationCatalog.Get(uiLanguage, "ProviderCustom");
            }

            return For(kind).DisplayName;
        }
    }
}
