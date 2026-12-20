using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class ClientProtocolRegressionTests
    {
        private static ChatTranslationRequest CreateRequest()
        {
            return new ChatTranslationRequest
            {
                SourceText = "Hello world",
                SourceLanguage = "English",
                TargetLanguage = "Turkish"
            };
        }

        [Fact]
        public async Task StreamMidBodyIOException_RetriesAndSucceedsOnSecondAttempt()
        {
            var attempts = 0;
            var handler = new RecordingHttpMessageHandler((req, ct) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new ThrowingAfterPartialReadContent("{\"choices\":[")
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"model\":\"local-model\",\"choices\":[{\"message\":{\"content\":\"Merhaba\"}}]}",
                        Encoding.UTF8,
                        "application/json")
                });
            });

            var options = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local-model",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 2,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(options, httpClient))
            {
                var response = await client.TranslateAsync(CreateRequest(), CancellationToken.None);
                Assert.Equal("Merhaba", response.TranslatedText);
            }

            Assert.Equal(2, attempts);
        }

        [Fact]
        public async Task StreamMidBodyIOException_ThrowsHttpRequestExceptionWhenRetriesExhausted()
        {
            var attempts = 0;
            var handler = new RecordingHttpMessageHandler((req, ct) =>
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ThrowingAfterPartialReadContent("{\"choices\":[")
                });
            });

            var options = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local-model",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 1,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(options, httpClient))
            {
                var ex = await Assert.ThrowsAsync<HttpRequestException>(
                    () => client.TranslateAsync(CreateRequest(), CancellationToken.None));
                Assert.IsType<IOException>(ex.InnerException);
            }

            Assert.Equal(2, attempts);
        }

        [Theory]
        [InlineData(LlmProviderKind.DeepSeek)]
        [InlineData(LlmProviderKind.OpenAI)]
        [InlineData(LlmProviderKind.Anthropic)]
        [InlineData(LlmProviderKind.Custom)]
        public async Task EmptyWhitespaceHttp200Body_ThrowsInvalidOperationExceptionAcrossAllFourClients(LlmProviderKind providerKind)
        {
            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("   ", Encoding.UTF8, "application/json")
                }));

            using (var httpClient = new HttpClient(handler))
            using (var client = CreateClientForKind(providerKind, httpClient))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateRequest(), CancellationToken.None));
                Assert.Contains("returned an empty response body", ex.Message, StringComparison.Ordinal);
            }
        }

        [Fact]
        public async Task ContentLengthHeaderOver4Mb_FastFailsBeforeReadingStream()
        {
            var streamOpened = false;
            var handler = new RecordingHttpMessageHandler((req, ct) =>
            {
                var content = new OversizedDeclaredLengthContent((4 * 1024 * 1024) + 1, () => streamOpened = true);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = content
                });
            });

            var options = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local-model",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(options, httpClient))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateRequest(), CancellationToken.None));
                Assert.Contains("exceeded maximum allowed size", ex.Message, StringComparison.Ordinal);
            }

            Assert.False(streamOpened);
        }

        [Fact]
        public void EnsureTlsIfExplicitlyPinned_LeavesSystemDefaultUnchanged()
        {
            var sharedHttpClientsType = typeof(JsonChatTranslationClientBase).Assembly
                .GetType("TradosLlmProvider.Clients.SharedHttpClients");
            Assert.NotNull(sharedHttpClientsType);

            var ensureTlsMethod = sharedHttpClientsType.GetMethod(
                "EnsureTlsIfExplicitlyPinned",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(ensureTlsMethod);

            var original = ServicePointManager.SecurityProtocol;
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.SystemDefault;
                ensureTlsMethod.Invoke(null, null);
                Assert.Equal(SecurityProtocolType.SystemDefault, ServicePointManager.SecurityProtocol);
            }
            finally
            {
                ServicePointManager.SecurityProtocol = original;
            }
        }

        [Fact]
        public async Task OpenAiResponsesClient_RefusalBlockWithTopLevelOutputText_StillThrowsOnRefusal()
        {
            const string json =
                "{\"model\":\"gpt-6.2-astra\",\"status\":\"completed\",\"output_text\":\"Fallback shortcut\"," +
                "\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"refusal\",\"refusal\":\"Cannot comply\"}]}]}";

            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                }));

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                AllowedHost = "api.openai.com"
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(options, httpClient))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateRequest(), CancellationToken.None));
                Assert.Contains("refused", ex.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Theory]
        [InlineData(429)]
        [InlineData(529)]
        public async Task AnthropicClient_RetriesOn429And529_AndIgnoresNonTextThinkingBlocks(int transientStatusCode)
        {
            var attempts = 0;
            var handler = new RecordingHttpMessageHandler((req, ct) =>
            {
                attempts++;
                if (attempts == 1)
                {
                    var transient = new HttpResponseMessage((HttpStatusCode)transientStatusCode)
                    {
                        Content = new StringContent("{\"error\":{\"message\":\"overloaded\"}}", Encoding.UTF8, "application/json")
                    };
                    transient.Headers.TryAddWithoutValidation("Retry-After", "0");
                    return Task.FromResult(transient);
                }

                const string successJson =
                    "{\"model\":\"claude-sonnet-5-5\",\"stop_reason\":\"end_turn\",\"content\":[" +
                    "{\"type\":\"thinking\",\"thinking\":\"internal chain of thought\"}," +
                    "{\"type\":\"text\",\"text\":\"Merhaba dünya\"}" +
                    "]}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(successJson, Encoding.UTF8, "application/json")
                });
            });

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = "sk-ant-test",
                Model = "claude-sonnet-5-5",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 1,
                AllowedHost = "api.anthropic.com"
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new AnthropicMessagesTranslationClient(options, httpClient))
            {
                var response = await client.TranslateAsync(CreateRequest(), CancellationToken.None);
                Assert.Equal("Merhaba dünya", response.TranslatedText);
                Assert.DoesNotContain("internal chain of thought", response.TranslatedText, StringComparison.Ordinal);
            }

            Assert.Equal(2, attempts);
        }

        private static IDisposableChatTranslationClient CreateClientForKind(LlmProviderKind kind, HttpClient httpClient)
        {
            switch (kind)
            {
                case LlmProviderKind.DeepSeek:
                    return new DeepSeekChatTranslationClient(
                        new DeepSeekClientOptions
                        {
                            Endpoint = "https://api.deepseek.com/chat/completions",
                            ApiKey = "sk-test",
                            Model = "deepseek-flash",
                            Timeout = TimeSpan.FromSeconds(5),
                            MaxRetries = 0
                        },
                        httpClient);
                case LlmProviderKind.OpenAI:
                    return new OpenAiResponsesTranslationClient(
                        new LlmClientOptions
                        {
                            Endpoint = "https://api.openai.com/v1/responses",
                            ApiKey = "sk-test",
                            Model = "gpt-6.2-astra",
                            Timeout = TimeSpan.FromSeconds(5),
                            MaxRetries = 0,
                            AllowedHost = "api.openai.com"
                        },
                        httpClient);
                case LlmProviderKind.Anthropic:
                    return new AnthropicMessagesTranslationClient(
                        new LlmClientOptions
                        {
                            Endpoint = "https://api.anthropic.com/v1/messages",
                            ApiKey = "sk-ant-test",
                            Model = "claude-sonnet-5-5",
                            Timeout = TimeSpan.FromSeconds(5),
                            MaxRetries = 0,
                            AllowedHost = "api.anthropic.com"
                        },
                        httpClient);
                default:
                    return new OpenAiCompatibleChatCompletionsClient(
                        new LlmClientOptions
                        {
                            Endpoint = "http://localhost:1234/v1/chat/completions",
                            Model = "local-model",
                            Timeout = TimeSpan.FromSeconds(5),
                            MaxRetries = 0,
                            AllowInsecureEndpoint = true,
                            RequireApiKey = false
                        },
                        httpClient);
            }
        }

        private sealed class ThrowingAfterPartialReadContent : HttpContent
        {
            private readonly byte[] _prefix;

            public ThrowingAfterPartialReadContent(string prefix)
            {
                _prefix = Encoding.UTF8.GetBytes(prefix);
            }

            protected override Task<Stream> CreateContentReadStreamAsync()
            {
                return Task.FromResult<Stream>(new PartialThenThrowingStream(_prefix));
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                throw new NotSupportedException();
            }

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return false;
            }
        }

        private sealed class PartialThenThrowingStream : Stream
        {
            private readonly byte[] _prefix;
            private bool _sentPrefix;

            public PartialThenThrowingStream(byte[] prefix)
            {
                _prefix = prefix;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                throw new NotSupportedException();
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                if (!_sentPrefix)
                {
                    _sentPrefix = true;
                    var toCopy = Math.Min(count, _prefix.Length);
                    Buffer.BlockCopy(_prefix, 0, buffer, offset, toCopy);
                    return Task.FromResult(toCopy);
                }

                throw new IOException("Simulated mid-body connection reset.");
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        private sealed class OversizedDeclaredLengthContent : HttpContent
        {
            private readonly long _declaredLength;
            private readonly Action _onStreamOpened;

            public OversizedDeclaredLengthContent(long declaredLength, Action onStreamOpened)
            {
                _declaredLength = declaredLength;
                _onStreamOpened = onStreamOpened;
                Headers.ContentLength = declaredLength;
            }

            protected override Task<Stream> CreateContentReadStreamAsync()
            {
                _onStreamOpened();
                return Task.FromResult<Stream>(new MemoryStream(Array.Empty<byte>()));
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                _onStreamOpened();
                return Task.CompletedTask;
            }

            protected override bool TryComputeLength(out long length)
            {
                length = _declaredLength;
                return true;
            }
        }
    }
}
