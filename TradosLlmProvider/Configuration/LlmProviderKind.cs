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
        public bool RequiresHttps { get; set; }
        public bool SupportsThinkingToggle { get; set; }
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
            RequiresHttps = true,
            SupportsThinkingToggle = true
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
            RequiresHttps = true,
            SupportsThinkingToggle = false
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
            RequiresHttps = true,
            SupportsThinkingToggle = false
        };

        private static readonly LlmProviderDescriptor CustomDescriptor = new LlmProviderDescriptor
        {
            Kind = LlmProviderKind.Custom,
            DisplayName = "Özel (OpenAI uyumlu)",
            UriHost = "custom",
            Endpoint = "http://localhost:1234/v1/chat/completions",
            Model = "local-model",
            SuggestedModels = new[] { "local-model" },
            RequiresApiKey = false,
            RequiresHttps = false,
            SupportsThinkingToggle = false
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

        public static LlmProviderKind ParseKind(string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                foreach (var descriptor in All)
                {
                    if (string.Equals(descriptor.Kind.ToString(), value.Trim(), StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(descriptor.UriHost, value.Trim(), StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(descriptor.DisplayName, value.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        return descriptor.Kind;
                    }
                }
            }

            return LlmProviderKind.DeepSeek;
        }
    }
}
