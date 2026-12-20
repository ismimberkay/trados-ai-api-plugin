using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class ChatTranslationClientFactoryTests
    {
        [Fact]
        public void CreatesDeepSeekClientForDeepSeekProvider()
        {
            var settings = new ProviderSettings { Provider = LlmProviderKind.DeepSeek };

            using (var client = ChatTranslationClientFactory.Create(settings, "key"))
            {
                Assert.IsType<DeepSeekChatTranslationClient>(client);
            }
        }

        [Fact]
        public void CreatesOpenAiClientForOpenAiProvider()
        {
            var settings = new ProviderSettings { Provider = LlmProviderKind.OpenAI };

            using (var client = ChatTranslationClientFactory.Create(settings, "key"))
            {
                Assert.IsType<OpenAiResponsesTranslationClient>(client);
            }
        }

        [Fact]
        public void CreatesAnthropicClientForAnthropicProvider()
        {
            var settings = new ProviderSettings { Provider = LlmProviderKind.Anthropic };

            using (var client = ChatTranslationClientFactory.Create(settings, "key"))
            {
                Assert.IsType<AnthropicMessagesTranslationClient>(client);
            }
        }

        [Fact]
        public async Task CustomProviderUsesChatCompletionsWithoutThinkingFlag()
        {
            string capturedBody = null;
            var handler = new RecordingHttpMessageHandler(async (request, token) =>
            {
                capturedBody = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"local\",\"choices\":[{\"message\":{\"content\":\"Merhaba\"}}]}", Encoding.UTF8, "application/json")
                };
            });

            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                DisableThinking = true
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = ChatTranslationClientFactory.Create(settings, "lm-studio", httpClient))
            {
                var response = await client.TranslateAsync(
                    new ChatTranslationRequest
                    {
                        SourceText = "Hello",
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish",
                        SystemPrompt = "Translate only."
                    },
                    CancellationToken.None);

                Assert.Equal("Merhaba", response.TranslatedText);
            }

            var payload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(capturedBody);
            Assert.False(payload.ContainsKey("thinking"));
        }

        [Fact]
        public void CustomProviderAcceptsEmptyApiKey()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "http://localhost:11434/v1/chat/completions"
            };

            var errors = SettingsValidator.Validate(settings, string.Empty);

            Assert.False(errors.ContainsKey("ApiKey"));
        }
    }
}
