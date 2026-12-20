using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TradosLlmProvider.DeepSeek;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class DeepSeekChatTranslationClientTests
    {
        [Fact]
        public async Task TranslateAsync_SendsExpectedRequestAndReturnsTranslation()
        {
            var handler = new RecordingHttpMessageHandler((request, cancellationToken) =>
            {
                var responseJson = "{\"model\":\"deepseek-chat\",\"choices\":[{\"message\":{\"content\":\"Merhaba dünya\"}}]}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
                });
            });
            var options = new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "test-api-key",
                Model = "deepseek-chat",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                Temperature = 0.0
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new DeepSeekChatTranslationClient(options, httpClient))
            {
                var response = await client.TranslateAsync(
                    new ChatTranslationRequest
                    {
                        SourceText = "Hello world",
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal("Merhaba dünya", response.TranslatedText);
                Assert.Equal("deepseek-chat", response.Model);
            }

            Assert.Equal(1, handler.CallCount);
            Assert.Equal(HttpMethod.Post, handler.Method);
            Assert.Equal("https://api.deepseek.com/chat/completions", handler.RequestUri.AbsoluteUri);
            Assert.Equal("Bearer", handler.AuthorizationScheme);
            Assert.Equal("test-api-key", handler.AuthorizationParameter);

            var serializer = new JavaScriptSerializer();
            var payload = Assert.IsType<Dictionary<string, object>>(serializer.DeserializeObject(handler.RequestBody));
            Assert.Equal("deepseek-chat", payload["model"]);
            Assert.Equal(false, payload["stream"]);

            var messages = Assert.IsType<object[]>(payload["messages"]);
            Assert.Equal(2, messages.Length);
            var systemMessage = Assert.IsType<Dictionary<string, object>>(messages[0]);
            var userMessage = Assert.IsType<Dictionary<string, object>>(messages[1]);
            Assert.Equal("system", systemMessage["role"]);
            Assert.Contains("English", Assert.IsType<string>(systemMessage["content"]));
            Assert.Contains("Turkish", Assert.IsType<string>(systemMessage["content"]));
            Assert.Equal("user", userMessage["role"]);
            Assert.Equal("Hello world", userMessage["content"]);
        }

        [Fact]
        public async Task TranslateAsync_DoesNotRetryWhenApiRejectsTheKey()
        {
            var handler = new RecordingHttpMessageHandler((request, cancellationToken) =>
            {
                var responseJson = "{\"error\":{\"message\":\"Authentication Fails, Your api key is invalid\"}}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
                });
            });
            var options = new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "wrong-api-key",
                Model = "deepseek-chat",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 2,
                Temperature = 0.0
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new DeepSeekChatTranslationClient(options, httpClient))
            {
                var exception = await Assert.ThrowsAnyAsync<HttpRequestException>(() => client.TranslateAsync(
                    new ChatTranslationRequest
                    {
                        SourceText = "Hello world",
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None));

                Assert.Contains("401", exception.Message);
                Assert.Contains("Authentication Fails", exception.Message);
            }

            Assert.Equal(1, handler.CallCount);
        }

        [Fact]
        public async Task TranslateAsync_RetriesAfterRateLimitResponse()
        {
            var handler = new RecordingHttpMessageHandler((request, cancellationToken) =>
            {
                var responseJson = "{\"model\":\"deepseek-chat\",\"choices\":[{\"message\":{\"content\":\"Merhaba dünya\"}}]}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
                });
            });
            handler.EnqueueResponse(() =>
            {
                var response = new HttpResponseMessage((HttpStatusCode)429)
                {
                    Content = new StringContent("{\"error\":{\"message\":\"Rate limit reached\"}}", Encoding.UTF8, "application/json")
                };
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                return response;
            });
            var options = new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "test-api-key",
                Model = "deepseek-chat",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 2,
                Temperature = 0.0
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new DeepSeekChatTranslationClient(options, httpClient))
            {
                var response = await client.TranslateAsync(
                    new ChatTranslationRequest
                    {
                        SourceText = "Hello world",
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal("Merhaba dünya", response.TranslatedText);
            }

            Assert.Equal(2, handler.CallCount);
        }

        [Fact]
        public async Task TranslateAsync_SendsConfiguredMaximumTokenCount()
        {
            var handler = CreateSuccessHandler();
            var options = new DeepSeekClientOptions
            {
                ApiKey = "test-api-key",
                MaxRetries = 0,
                MaxTokens = 4096
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new DeepSeekChatTranslationClient(options, httpClient))
            {
                await client.TranslateAsync(CreateRequest(), CancellationToken.None);
            }

            var payload = DeserializePayload(handler.RequestBody);
            Assert.Equal(4096, payload["max_tokens"]);
        }

        [Fact]
        public async Task TranslateAsync_UsesFlashModelAndDisablesThinkingByDefault()
        {
            var handler = CreateSuccessHandler();
            var options = new DeepSeekClientOptions
            {
                ApiKey = "test-api-key",
                MaxRetries = 0
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new DeepSeekChatTranslationClient(options, httpClient))
            {
                await client.TranslateAsync(CreateRequest(), CancellationToken.None);
            }

            var payload = DeserializePayload(handler.RequestBody);
            Assert.Equal("deepseek-flash", payload["model"]);
            var thinking = Assert.IsType<Dictionary<string, object>>(payload["thinking"]);
            Assert.Equal("disabled", thinking["type"]);
        }

        [Fact]
        public async Task TranslateAsync_OmitsThinkingFieldWhenDisableThinkingIsFalse()
        {
            var handler = CreateSuccessHandler();
            var options = new DeepSeekClientOptions
            {
                ApiKey = "test-api-key",
                MaxRetries = 0,
                DisableThinking = false
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new DeepSeekChatTranslationClient(options, httpClient))
            {
                await client.TranslateAsync(CreateRequest(), CancellationToken.None);
            }

            var payload = DeserializePayload(handler.RequestBody);
            Assert.False(payload.ContainsKey("thinking"));
        }

        private static RecordingHttpMessageHandler CreateSuccessHandler()
        {
            return new RecordingHttpMessageHandler((request, cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"choices\":[{\"message\":{\"content\":\"Merhaba\"}}]}",
                        Encoding.UTF8,
                        "application/json")
                }));
        }

        private static ChatTranslationRequest CreateRequest()
        {
            return new ChatTranslationRequest
            {
                SourceText = "Hello",
                SourceLanguage = "English",
                TargetLanguage = "Turkish"
            };
        }

        private static Dictionary<string, object> DeserializePayload(string body)
        {
            var serializer = new JavaScriptSerializer();
            return Assert.IsType<Dictionary<string, object>>(serializer.DeserializeObject(body));
        }

        private sealed class RecordingHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responseFactory;

            public RecordingHttpMessageHandler(
                Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responseFactory)
            {
                _responseFactory = responseFactory ?? throw new ArgumentNullException(nameof(responseFactory));
            }

            private readonly Queue<Func<HttpResponseMessage>> _queuedResponses = new Queue<Func<HttpResponseMessage>>();

            public void EnqueueResponse(Func<HttpResponseMessage> responseFactory)
            {
                _queuedResponses.Enqueue(responseFactory);
            }

            public int CallCount { get; private set; }
            public HttpMethod Method { get; private set; }
            public Uri RequestUri { get; private set; }
            public string AuthorizationScheme { get; private set; }
            public string AuthorizationParameter { get; private set; }
            public string RequestBody { get; private set; }

            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                CallCount++;
                Method = request.Method;
                RequestUri = request.RequestUri;
                AuthorizationScheme = request.Headers.Authorization?.Scheme;
                AuthorizationParameter = request.Headers.Authorization?.Parameter;
                RequestBody = request.Content == null
                    ? string.Empty
                    : await request.Content.ReadAsStringAsync().ConfigureAwait(false);

                if (_queuedResponses.Count > 0)
                {
                    return _queuedResponses.Dequeue()();
                }

                return await _responseFactory(request, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
