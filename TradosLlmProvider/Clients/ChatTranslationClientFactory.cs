using System;
using System.Net.Http;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;

namespace TradosLlmProvider.Clients
{
    public static class ChatTranslationClientFactory
    {
        public static IDisposableChatTranslationClient Create(
            ProviderSettings settings,
            string apiKey,
            HttpClient httpClient = null)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            switch (settings.Provider)
            {
                case LlmProviderKind.OpenAI:
                    return new OpenAiResponsesTranslationClient(
                        BuildOptions(settings, apiKey),
                        httpClient);

                case LlmProviderKind.Anthropic:
                    return new AnthropicMessagesTranslationClient(
                        BuildOptions(settings, apiKey),
                        httpClient);

                case LlmProviderKind.Custom:
                    return new OpenAiCompatibleChatCompletionsClient(
                        BuildOptions(settings, apiKey, allowInsecure: true, requireApiKey: false),
                        httpClient);

                default:
                    return new DeepSeekChatTranslationClient(
                        new DeepSeekClientOptions
                        {
                            Endpoint = settings.Endpoint ?? LlmProviderDefaults.For(LlmProviderKind.DeepSeek).Endpoint,
                            ApiKey = apiKey ?? string.Empty,
                            Model = settings.Model ?? LlmProviderDefaults.For(LlmProviderKind.DeepSeek).Model,
                            Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 60),
                            MaxRetries = 2,
                            Temperature = settings.Temperature,
                            MaxTokens = settings.MaxTokens > 0 ? (int?)settings.MaxTokens : null,
                            DisableThinking = settings.DisableThinking
                        },
                        httpClient);
            }
        }

        private static LlmClientOptions BuildOptions(
            ProviderSettings settings,
            string apiKey,
            bool allowInsecure = false,
            bool requireApiKey = true)
        {
            return new LlmClientOptions
            {
                Endpoint = settings.Endpoint ?? LlmProviderDefaults.For(settings.Provider).Endpoint,
                ApiKey = apiKey ?? string.Empty,
                Model = settings.Model ?? LlmProviderDefaults.For(settings.Provider).Model,
                Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : 60),
                MaxRetries = 2,
                Temperature = settings.Temperature,
                MaxTokens = settings.MaxTokens > 0 ? (int?)settings.MaxTokens : null,
                AllowInsecureEndpoint = allowInsecure,
                RequireApiKey = requireApiKey
            };
        }
    }
}
