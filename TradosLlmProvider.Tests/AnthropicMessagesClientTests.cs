using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TradosLlmProvider.Clients;
using TradosLlmProvider.DeepSeek;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class AnthropicMessagesClientTests
    {
        private const string SuccessJson =
            "{\"id\":\"msg_1\",\"type\":\"message\",\"role\":\"assistant\",\"model\":\"claude-sonnet-5-5\",\"content\":[{\"type\":\"text\",\"text\":\"Merhaba dünya\"}],\"stop_reason\":\"end_turn\"}";

        [Fact]
        public async Task TranslateAsync_PostsMessagesPayloadWithRequiredHeaders()
        {
            HttpRequestMessage captured = null;
            string capturedBody = null;

            var handler = new RecordingHttpMessageHandler(async (request, token) =>
            {
                captured = request;
                capturedBody = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(SuccessJson, Encoding.UTF8, "application/json")
                };
            });

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = "sk-ant-test",
                Model = "claude-sonnet-5-5",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                Temperature = 0.2,
                MaxTokens = 1024
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new AnthropicMessagesTranslationClient(options, httpClient))
            {
                var response = await client.TranslateAsync(
                    new ChatTranslationRequest
                    {
                        SourceText = "Hello world",
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish",
                        SystemPrompt = "Translate only."
                    },
                    CancellationToken.None).ConfigureAwait(false);

                Assert.Equal("Merhaba dünya", response.TranslatedText);
                Assert.Equal("claude-sonnet-5-5", response.Model);
            }

            Assert.Equal(HttpMethod.Post, captured.Method);
            Assert.Equal("https://api.anthropic.com/v1/messages", captured.RequestUri.ToString());
            Assert.Null(captured.Headers.Authorization);
            Assert.Equal("sk-ant-test", captured.Headers.GetValues("x-api-key").Single());
            Assert.Equal(AnthropicMessagesTranslationClient.ApiVersion, captured.Headers.GetValues("anthropic-version").Single());

            var payload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(capturedBody);
            Assert.Equal("claude-sonnet-5-5", payload["model"]);
            Assert.Equal("Translate only.", payload["system"]);
            Assert.Equal(1024, Convert.ToInt32(payload["max_tokens"]));
            Assert.False(payload.ContainsKey("temperature"));

            var messages = (object[])payload["messages"];
            var first = (Dictionary<string, object>)messages.Single();
            Assert.Equal("user", first["role"]);
            Assert.Equal("Hello world", first["content"]);
        }

        [Fact]
        public async Task TranslateAsync_AlwaysSendsMaxTokensEvenWhenUnset()
        {
            string capturedBody = null;
            var handler = new RecordingHttpMessageHandler(async (request, token) =>
            {
                capturedBody = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(SuccessJson, Encoding.UTF8, "application/json")
                };
            });

            var options = CreateOptions();
            options.MaxTokens = null;

            using (var httpClient = new HttpClient(handler))
            using (var client = new AnthropicMessagesTranslationClient(options, httpClient))
            {
                await client.TranslateAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(false);
            }

            var payload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(capturedBody);
            Assert.True(Convert.ToInt32(payload["max_tokens"]) > 0);
        }

        [Fact]
        public async Task TranslateAsync_ConcatenatesMultipleTextBlocks()
        {
            var json = "{\"model\":\"claude-sonnet-5-5\",\"content\":[{\"type\":\"text\",\"text\":\"Merhaba \"},{\"type\":\"text\",\"text\":\"dünya\"}]}";
            var handler = new RecordingHttpMessageHandler((request, token) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                }));

            using (var httpClient = new HttpClient(handler))
            using (var client = new AnthropicMessagesTranslationClient(CreateOptions(), httpClient))
            {
                var response = await client.TranslateAsync(CreateRequest(), CancellationToken.None).ConfigureAwait(false);
                Assert.Equal("Merhaba dünya", response.TranslatedText);
            }
        }

        [Fact]
        public async Task TranslateAsync_DoesNotRetryOnAuthenticationError()
        {
            var callCount = 0;
            var handler = new RecordingHttpMessageHandler((request, token) =>
            {
                callCount++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"invalid x-api-key\"}}", Encoding.UTF8, "application/json")
                });
            });

            var options = CreateOptions();
            options.MaxRetries = 2;

            using (var httpClient = new HttpClient(handler))
            using (var client = new AnthropicMessagesTranslationClient(options, httpClient))
            {
                await Assert.ThrowsAnyAsync<HttpRequestException>(
                    () => client.TranslateAsync(CreateRequest(), CancellationToken.None)).ConfigureAwait(false);
            }

            Assert.Equal(1, callCount);
        }

        private static LlmClientOptions CreateOptions()
        {
            return new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = "sk-ant-test",
                Model = "claude-sonnet-5-5",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0
            };
        }

        private static ChatTranslationRequest CreateRequest()
        {
            return new ChatTranslationRequest
            {
                SourceText = "Hello world",
                SourceLanguage = "English",
                TargetLanguage = "Turkish",
                SystemPrompt = "Translate only."
            };
        }
    }
}
