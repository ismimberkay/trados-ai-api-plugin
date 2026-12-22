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
                    var deepSeekOptions = BuildOptions(settings, apiKey);
                    return new DeepSeekChatTranslationClient(
                        new DeepSeekClientOptions
                        {
                            Endpoint = deepSeekOptions.Endpoint,
                            ApiKey = deepSeekOptions.ApiKey,
                            Model = deepSeekOptions.Model,
                            Timeout = deepSeekOptions.Timeout,
                            MaxRetries = deepSeekOptions.MaxRetries,
                            Temperature = deepSeekOptions.Temperature,
                            MaxTokens = deepSeekOptions.MaxTokens,
                            DisableThinking = settings.DisableThinking,
                            SendTemperature = deepSeekOptions.SendTemperature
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
            var descriptor = LlmProviderDefaults.For(settings.Provider);
            var model = settings.Model ?? descriptor.Model;
            return new LlmClientOptions
            {
                Endpoint = settings.Endpoint ?? descriptor.Endpoint,
                ApiKey = apiKey != null ? apiKey.Trim(' ') : string.Empty,
                Model = model,
                Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds > 0 ? settings.TimeoutSeconds : ProviderSettings.DefaultTimeoutSeconds),
                MaxRetries = 2,
                Temperature = settings.Temperature,
                MaxTokens = settings.MaxTokens > 0 ? (int?)settings.MaxTokens : null,
                AllowInsecureEndpoint = allowInsecure,
                RequireApiKey = requireApiKey,
                AllowedHost = ProviderSettings.GetAllowedHost(settings.Provider),
                SendTemperature = descriptor.SupportsTemperatureForModel(model),
                ApiVersion = descriptor.ApiVersion
            };
        }
    }
}
