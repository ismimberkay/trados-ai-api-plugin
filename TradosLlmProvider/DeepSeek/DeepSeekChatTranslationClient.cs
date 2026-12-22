using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.DeepSeek
{
    public sealed class ChatTranslationRequest
    {
        public string SourceText { get; set; }
        public string SourceLanguage { get; set; }
        public string TargetLanguage { get; set; }
        public string SystemPrompt { get; set; }
    }

    public sealed class ChatTranslationResponse
    {
        public string TranslatedText { get; set; }
        public string Model { get; set; }
    }

    public interface IChatTranslationClient
    {
        Task<ChatTranslationResponse> TranslateAsync(
            ChatTranslationRequest request,
            CancellationToken cancellationToken);
    }

    public interface IDisposableChatTranslationClient : IChatTranslationClient, IDisposable
    {
    }

    public sealed class DeepSeekClientOptions
    {
        public string Endpoint { get; set; } = "https://api.deepseek.com/chat/completions";
        public string ApiKey { get; set; }
        public string Model { get; set; } = "deepseek-flash";
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
        public int MaxRetries { get; set; } = 2;
        public double Temperature { get; set; } = 0.0;
        public int? MaxTokens { get; set; }
        public bool DisableThinking { get; set; } = true;
        public bool? SendTemperature { get; set; }
    }

    public sealed class DeepSeekChatTranslationClient : JsonChatTranslationClientBase
    {
        private readonly bool _disableThinking;

        public DeepSeekChatTranslationClient(DeepSeekClientOptions options, HttpClient httpClient = null)
            : base(ToLlmClientOptions(options), httpClient)
        {
            _disableThinking = options.DisableThinking;
        }

        protected override string ProviderName => "DeepSeek";

        protected override string AllowedHost => ProviderSettings.GetAllowedHost(LlmProviderKind.DeepSeek);

        private static LlmClientOptions ToLlmClientOptions(DeepSeekClientOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            return new LlmClientOptions
            {
                Endpoint = options.Endpoint,
                ApiKey = options.ApiKey != null ? options.ApiKey.Trim(' ') : null,
                Model = options.Model,
                Timeout = options.Timeout,
                MaxRetries = options.MaxRetries,
                Temperature = options.Temperature,
                MaxTokens = options.MaxTokens,
                AllowInsecureEndpoint = false,
                RequireApiKey = true,
                AllowedHost = ProviderSettings.GetAllowedHost(LlmProviderKind.DeepSeek),
                SendTemperature = options.SendTemperature
            };
        }

        protected override Dictionary<string, object> CreatePayload(ChatTranslationRequest request)
        {
            var payload = BuildChatCompletionsPayload(request);
            if (_disableThinking)
            {
                payload["thinking"] = new Dictionary<string, object> { ["type"] = "disabled" };
            }

            return payload;
        }

        protected override void ConfigureHeaders(HttpRequestMessage request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiKey);
        }

        protected override ChatTranslationResponse ParseSuccess(JavaScriptSerializer serializer, string responseBody)
        {
            return ParseChatCompletionsResponse(serializer, responseBody);
        }
    }
}
