using System;
using System.Collections.Generic;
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
    public sealed class OpenAiResponsesClientTests
    {
        private const string SuccessJson =
            "{\"id\":\"resp_1\",\"model\":\"gpt-6.2-astra\",\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"output_text\",\"text\":\"Merhaba dünya\"}]}]}";

        [Fact]
        public async Task TranslateAsync_PostsResponsesPayloadAndReadsOutputText()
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
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                MaxTokens = 512
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(options, httpClient))
            {
                var response = await client.TranslateAsync(
                    new ChatTranslationRequest
                    {
                        SourceText = "Hello world",
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish",
                        SystemPrompt = "Translate only."
                    },
                    CancellationToken.None);

                Assert.Equal("Merhaba dünya", response.TranslatedText);
                Assert.Equal("gpt-6.2-astra", response.Model);
            }

            Assert.Equal(HttpMethod.Post, captured.Method);
            Assert.Equal("https://api.openai.com/v1/responses", captured.RequestUri.ToString());
            Assert.Equal("Bearer", captured.Headers.Authorization.Scheme);
            Assert.Equal("sk-test", captured.Headers.Authorization.Parameter);

            var payload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(capturedBody);
            Assert.Equal("gpt-6.2-astra", payload["model"]);
            Assert.Equal("Translate only.", payload["instructions"]);
            Assert.Equal("Hello world", payload["input"]);
            Assert.Equal(512, Convert.ToInt32(payload["max_output_tokens"]));
            Assert.True(payload.ContainsKey("store"));
            Assert.False((bool)payload["store"]);
            Assert.False(payload.ContainsKey("messages"));
        }

        [Fact]
        public async Task TranslateAsync_PrefersOutputTextShortcutWhenPresent()
        {
            var json = "{\"model\":\"gpt-6.2-astra\",\"output_text\":\"Kısa yol\",\"output\":[]}";
            var handler = new RecordingHttpMessageHandler((request, token) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                }));

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(CreateOptions(), httpClient))
            {
                var response = await client.TranslateAsync(CreateRequest(), CancellationToken.None);
                Assert.Equal("Kısa yol", response.TranslatedText);
            }
        }

        [Fact]
        public async Task TranslateAsync_ThrowsReadableErrorWhenKeyRejected()
        {
            var callCount = 0;
            var handler = new RecordingHttpMessageHandler((request, token) =>
            {
                callCount++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("{\"error\":{\"message\":\"Invalid API key\"}}", Encoding.UTF8, "application/json")
                });
            });

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(CreateOptions(), httpClient))
            {
                var exception = await Assert.ThrowsAnyAsync<HttpRequestException>(
                    () => client.TranslateAsync(CreateRequest(), CancellationToken.None));

                Assert.Contains("401", exception.Message, StringComparison.Ordinal);
            }

            Assert.Equal(1, callCount);
        }

        [Fact]
        public async Task TranslateAsync_RetriesOnRateLimit()
        {
            var callCount = 0;
            var handler = new RecordingHttpMessageHandler((request, token) =>
            {
                callCount++;
                if (callCount == 1)
                {
                    var tooMany = new HttpResponseMessage((HttpStatusCode)429)
                    {
                        Content = new StringContent("{}", Encoding.UTF8, "application/json")
                    };
                    tooMany.Headers.TryAddWithoutValidation("Retry-After", "0");
                    return Task.FromResult(tooMany);
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(SuccessJson, Encoding.UTF8, "application/json")
                });
            });

            var options = CreateOptions();
            options.MaxRetries = 2;

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(options, httpClient))
            {
                var response = await client.TranslateAsync(CreateRequest(), CancellationToken.None);
                Assert.Equal("Merhaba dünya", response.TranslatedText);
            }

            Assert.Equal(2, callCount);
        }

        private static LlmClientOptions CreateOptions()
        {
            return new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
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
