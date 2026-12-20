using System;
using System.Collections.Generic;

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
        public string Model { get; set; }
        public IReadOnlyList<string> SuggestedModels { get; set; }
        public bool RequiresApiKey { get; set; }
        public bool SupportsThinkingToggle { get; set; }
        public bool SupportsTemperature { get; set; } = true;
        public int MinMaxTokens { get; set; } = 1;
    }

    public static class LlmProviderDefaults
    {
        private static readonly LlmProviderDescriptor DeepSeekDescriptor = new LlmProviderDescriptor
        {
            Kind = LlmProviderKind.DeepSeek,
            DisplayName = "DeepSeek",
            UriHost = "deepseek",
            Endpoint = "https://api.deepseek.com/chat/completions",
            Model = "deepseek-flash",
            SuggestedModels = new[] { "deepseek-flash", "deepseek-v4-pro" },
            RequiresApiKey = true,
            SupportsThinkingToggle = true,
            SupportsTemperature = true,
            MinMaxTokens = 1
        };

        private static readonly LlmProviderDescriptor OpenAiDescriptor = new LlmProviderDescriptor
        {
            Kind = LlmProviderKind.OpenAI,
            DisplayName = "OpenAI",
            UriHost = "openai",
            Endpoint = "https://api.openai.com/v1/responses",
            Model = "gpt-6.2-astra",
            SuggestedModels = new[] { "gpt-6.2-astra", "gpt-6.3-astra", "gpt-6.2-sol", "gpt-6.1-terra", "gpt-6-luna" },
            RequiresApiKey = true,
            SupportsThinkingToggle = false,
            SupportsTemperature = false,
            MinMaxTokens = 16
        };

        private static readonly LlmProviderDescriptor AnthropicDescriptor = new LlmProviderDescriptor
        {
            Kind = LlmProviderKind.Anthropic,
            DisplayName = "Claude",
            UriHost = "anthropic",
            Endpoint = "https://api.anthropic.com/v1/messages",
            Model = "claude-sonnet-5-5",
            SuggestedModels = new[] { "claude-opus-5-5", "claude-sonnet-5-5", "claude-haiku-5-5", "claude-fable-5-2" },
            RequiresApiKey = true,
            SupportsThinkingToggle = false,
            SupportsTemperature = false,
            MinMaxTokens = 1
        };

        private static readonly LlmProviderDescriptor CustomDescriptor = new LlmProviderDescriptor
        {
            Kind = LlmProviderKind.Custom,
            DisplayName = LocalizationCatalog.Get(ProviderSettings.DefaultUiLanguage, "ProviderCustom"),
            UriHost = "custom",
            Endpoint = "http://localhost:1234/v1/chat/completions",
            Model = "local-model",
            SuggestedModels = new[] { "local-model" },
            RequiresApiKey = false,
            SupportsThinkingToggle = false,
            SupportsTemperature = true,
            MinMaxTokens = 1
        };

        public static IReadOnlyList<LlmProviderDescriptor> All { get; } = new[]
        {
            DeepSeekDescriptor,
            OpenAiDescriptor,
            AnthropicDescriptor,
            CustomDescriptor
        };

        public static LlmProviderDescriptor For(LlmProviderKind kind)
        {
            switch (kind)
            {
                case LlmProviderKind.OpenAI:
                    return OpenAiDescriptor;
                case LlmProviderKind.Anthropic:
                    return AnthropicDescriptor;
                case LlmProviderKind.Custom:
                    return CustomDescriptor;
                default:
                    return DeepSeekDescriptor;
            }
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
