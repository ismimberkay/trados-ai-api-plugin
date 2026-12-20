using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemory;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Provider;
using TradosLlmProvider.Quality;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class ProviderExtendedTests : IDisposable
    {
        private static readonly PropertyInfo LocalStorageDirectoryResolverProperty =
            typeof(DpapiSecretStore).GetProperty("LocalStorageDirectoryResolver", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;
        private readonly Func<string> _originalStorageResolver = GetLocalStorageDirectoryResolver();

        static ProviderExtendedTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        public void Dispose()
        {
            SetLocalStorageDirectoryResolver(_originalStorageResolver);
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();
        }

        private static Func<string> GetLocalStorageDirectoryResolver()
        {
            return (Func<string>)LocalStorageDirectoryResolverProperty.GetValue(null);
        }

        private static void SetLocalStorageDirectoryResolver(Func<string> resolver)
        {
            LocalStorageDirectoryResolverProperty.SetValue(null, resolver);
        }

        // =========================================================================
        // 1. Security & DpapiSecretStore
        // =========================================================================

        [Fact]
        public void UntrustedCustomSdlproj_BlocksSearchUntilApprovedOrUpdated_AndLoadStateToUnapprovedBlocksAgain()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunUntrustedCustomEndpointTrustLifecycleTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunUntrustedCustomEndpointTrustLifecycleTest()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);

                using (var server1 = new FlexibleOpenAiLoopbackServer(body => "{\"choices\":[{\"message\":{\"content\":\"Merhaba 1\"}}]}"))
                using (var server2 = new FlexibleOpenAiLoopbackServer(body => "{\"choices\":[{\"message\":{\"content\":\"Merhaba 2\"}}]}"))
                {
                    var factory = new LlmTranslationProviderFactory();
                    var customUri = new Uri("tradosllm://custom");
                    var store = new InMemoryCredentialStore();

                    var state1 = new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = server1.BaseUrl,
                        Model = "local-1",
                        EnableCache = false
                    }.SerializeState();

                    // Unapproved custom origin from .sdlproj -> Available == false, SearchSegment blocked with 0 HTTP calls
                    var untrustedProvider = (LlmTranslationProvider)factory.CreateTranslationProvider(customUri, state1, store);
                    Assert.False(untrustedProvider.StatusInfo.Available);

                    var pair = new LanguagePair("en-US", "tr-TR");
                    var untrustedDir = (LlmTranslationProviderLanguageDirection)untrustedProvider.GetLanguageDirection(pair);
                    var seg = new Segment(pair.SourceCulture);
                    seg.Add("Hello");

                    Assert.Throws<InvalidOperationException>(() => untrustedDir.SearchSegment(new SearchSettings(), seg));
                    Assert.Equal(0, server1.RequestCount);

                    // Approve origin -> factory creates trusted provider
                    DpapiSecretStore.ApproveCustomEndpoint(server1.BaseUrl, store);
                    var approvedProvider = (LlmTranslationProvider)factory.CreateTranslationProvider(customUri, state1, store);
                    Assert.True(approvedProvider.StatusInfo.Available);

                    var approvedDir = (LlmTranslationProviderLanguageDirection)approvedProvider.GetLanguageDirection(pair);
                    var res1 = approvedDir.SearchSegment(new SearchSettings(), seg);
                    Assert.Equal(1, res1.Count);
                    Assert.Equal("Merhaba 1", res1[0].MemoryTranslationUnit.TargetSegment.ToPlain());
                    Assert.Equal(1, server1.RequestCount);

                    // LoadState switching to a different unapproved custom origin -> Available == false and blocks search
                    var state2 = new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = server2.BaseUrl,
                        Model = "local-2",
                        EnableCache = false
                    }.SerializeState();

                    approvedProvider.LoadState(state2);
                    Assert.False(approvedProvider.StatusInfo.Available);
                    Assert.Throws<InvalidOperationException>(() => approvedDir.SearchSegment(new SearchSettings(), seg));
                    Assert.Equal(0, server2.RequestCount);

                    // Explicit UpdateConfiguration approves the in-memory provider configuration
                    approvedProvider.UpdateConfiguration(
                        new ProviderSettings
                        {
                            Provider = LlmProviderKind.Custom,
                            Endpoint = server2.BaseUrl,
                            Model = "local-2",
                            EnableCache = false
                        },
                        string.Empty);
                    Assert.True(approvedProvider.StatusInfo.Available);

                    var res2 = approvedDir.SearchSegment(new SearchSettings(), seg);
                    Assert.Equal(1, res2.Count);
                    Assert.Equal("Merhaba 2", res2[0].MemoryTranslationUnit.TargetSegment.ToPlain());
                    Assert.Equal(1, server2.RequestCount);
                }
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void IsStrictLoopbackAndIsAllowedEndpoint_RejectLoopbackHostnameAndAllowRealLoopbacks()
        {
            Assert.False(ProviderSettings.IsStrictLoopback(new Uri("http://loopback:1234/v1/chat/completions")));
            Assert.False(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, "http://loopback:1234/v1/chat/completions"));

            Assert.True(ProviderSettings.IsStrictLoopback(new Uri("http://localhost:1234/v1/chat/completions")));
            Assert.True(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, "http://localhost:1234/v1/chat/completions"));

            Assert.True(ProviderSettings.IsStrictLoopback(new Uri("http://127.0.0.1:1234/v1/chat/completions")));
            Assert.True(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, "http://127.0.0.1:1234/v1/chat/completions"));

            Assert.True(ProviderSettings.IsStrictLoopback(new Uri("http://[::1]:1234/v1/chat/completions")));
            Assert.True(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, "http://[::1]:1234/v1/chat/completions"));
        }

        [Theory]
        [InlineData(LlmProviderKind.OpenAI, "https://api.openai.com/v1/responses?key=secret#frag", "https://api.openai.com/v1/responses")]
        [InlineData(LlmProviderKind.DeepSeek, "https://api.deepseek.com/chat/completions?key=secret#frag", "https://api.deepseek.com/chat/completions")]
        [InlineData(LlmProviderKind.Anthropic, "https://api.anthropic.com/v1/messages?key=secret#frag", "https://api.anthropic.com/v1/messages")]
        [InlineData(LlmProviderKind.Custom, "https://custom.example.com/v1/chat/completions?key=secret#frag", "https://custom.example.com/v1/chat/completions")]
        public void SerializeStateAndWinFormsDisplayInfo_StripQueryAndFragmentOnAllProviders(
            LlmProviderKind provider,
            string dirtyEndpoint,
            string expectedCleanEndpoint)
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunStripQueryAndFragmentTest(provider, dirtyEndpoint, expectedCleanEndpoint);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunStripQueryAndFragmentTest(
            LlmProviderKind provider,
            string dirtyEndpoint,
            string expectedCleanEndpoint)
        {
            var settings = new ProviderSettings
            {
                Provider = provider,
                Endpoint = dirtyEndpoint
            };

            var serialized = settings.SerializeState();
            Assert.DoesNotContain("key=secret", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("#frag", serialized, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(expectedCleanEndpoint, serialized, StringComparison.OrdinalIgnoreCase);

            var rawDirtyState = "{\"provider\":\"" + provider + "\",\"endpoint\":\"" + dirtyEndpoint + "\",\"model\":\"" + settings.Model + "\"}";
            var ui = new LlmTranslationProviderWinFormsUI();
            var displayInfo = ui.GetDisplayInfo(settings.ToUri(), rawDirtyState);

            Assert.DoesNotContain("key=secret", displayInfo.TooltipText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("#frag", displayInfo.TooltipText, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(expectedCleanEndpoint, displayInfo.TooltipText, StringComparison.OrdinalIgnoreCase);
        }

        [Theory]
        [InlineData("sk-valid\r\nInjected: yes")]
        [InlineData("sk-valid\nnewline")]
        [InlineData("sk-valid\rreturn")]
        [InlineData("sk-valid\x07bell")]
        [InlineData("sk-validğnonascii")]
        public void SettingsValidatorAndClientConstructors_RejectApiKeysWithControlOrNonAsciiChars(string badKey)
        {
            var openAiSettings = new ProviderSettings { Provider = LlmProviderKind.OpenAI };
            var errors = SettingsValidator.Validate(openAiSettings, badKey);
            Assert.True(errors.ContainsKey("ApiKey"));

            Assert.Throws<ArgumentException>(() => new DeepSeekChatTranslationClient(new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = badKey,
                Model = "deepseek-flash"
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiResponsesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = badKey,
                Model = "gpt-6.2-astra",
                AllowedHost = "api.openai.com"
            }));

            Assert.Throws<ArgumentException>(() => new AnthropicMessagesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = badKey,
                Model = "claude-sonnet-5-5",
                AllowedHost = "api.anthropic.com"
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                ApiKey = badKey,
                Model = "local",
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            }));
        }

        [Fact]
        public void DpapiSecretStore_EmptyKeyDeletesCredentialAndFile_AndValidFileFallbackWorksWhenStoreIsEmpty()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunDpapiSecretStoreFallbackAndDeletionTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunDpapiSecretStoreFallbackAndDeletionTest()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);

                var uri = new Uri("tradosllm://openai");
                var store = new InMemoryCredentialStore();

                DpapiSecretStore.SaveApiKey(uri, store, "sk-persisted-secret-12345");
                Assert.NotEmpty(Directory.GetFiles(tempDir, "*.dpapi"));

                // Empty credential store falls back to .dpapi file
                var emptyStore = new InMemoryCredentialStore();
                Assert.Equal("sk-persisted-secret-12345", DpapiSecretStore.LoadApiKey(uri, emptyStore));

                // Saving empty key removes both credential store entry and .dpapi file
                DpapiSecretStore.SaveApiKey(uri, store, string.Empty);
                Assert.Null(store.GetCredential(uri));
                Assert.Empty(Directory.GetFiles(tempDir, "*.dpapi"));
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(uri, store));
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(uri, emptyStore));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void ErrorSanitizer_RedactsSensitivePairsWithoutCorruptingTokenLimitMessage()
        {
            var raw = "Request failed at https://api.example.com/v1?token=tok123&access_token=acc456&key=key789 " +
                      "body={\"secret\":\"sec000\",\"client_secret\":\"csec999\"} - token limit exceeded";

            var sanitizerType = typeof(ProviderSettings).Assembly.GetType("TradosLlmProvider.Clients.ErrorSanitizer");
            Assert.NotNull(sanitizerType);
            var sanitizeMethod = sanitizerType.GetMethod("Sanitize", new[] { typeof(string), typeof(int) });
            Assert.NotNull(sanitizeMethod);
            var sanitized = (string)sanitizeMethod.Invoke(null, new object[] { raw, 300 });

            Assert.DoesNotContain("tok123", sanitized, StringComparison.Ordinal);
            Assert.DoesNotContain("acc456", sanitized, StringComparison.Ordinal);
            Assert.DoesNotContain("key789", sanitized, StringComparison.Ordinal);
            Assert.DoesNotContain("sec000", sanitized, StringComparison.Ordinal);
            Assert.DoesNotContain("csec999", sanitized, StringComparison.Ordinal);
            Assert.Contains("token limit exceeded", sanitized, StringComparison.Ordinal);
        }

        // =========================================================================
        // 2. All 4 LLM Clients & SharedHttpClients
        // =========================================================================

        [Theory]
        [InlineData(500)]
        [InlineData(503)]
        public async Task LlmClient_RetriesOnTransientServerErrorsAndSucceeds(int statusCode)
        {
            var attempts = 0;
            var handler = new RecordingHttpMessageHandler((request, token) =>
            {
                attempts++;
                if (attempts < 3)
                {
                    var fail = new HttpResponseMessage((HttpStatusCode)statusCode)
                    {
                        Content = new StringContent("{\"error\":{\"message\":\"temporary\"}}", Encoding.UTF8, "application/json")
                    };
                    fail.Headers.TryAddWithoutValidation("Retry-After", "0");
                    return Task.FromResult(fail);
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"deepseek-flash\",\"choices\":[{\"message\":{\"content\":\"Başarılı\"}}]}", Encoding.UTF8, "application/json")
                });
            });

            var options = new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "sk-test",
                Model = "deepseek-flash",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 2
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new DeepSeekChatTranslationClient(options, httpClient))
            {
                var response = await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
                Assert.Equal("Başarılı", response.TranslatedText);
            }

            Assert.Equal(3, attempts);
        }

        [Fact]
        public async Task LlmClient_RetriesOnHttpRequestExceptionAndTimeout()
        {
            // Network exception retry
            var netAttempts = 0;
            var netHandler = new RecordingHttpMessageHandler((request, token) =>
            {
                netAttempts++;
                if (netAttempts == 1)
                {
                    throw new HttpRequestException("Simulated socket reset");
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"local\",\"choices\":[{\"message\":{\"content\":\"Kurtarıldı\"}}]}", Encoding.UTF8, "application/json")
                });
            });

            var customOptions = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 1,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var httpClient = new HttpClient(netHandler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(customOptions, httpClient))
            {
                var response = await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
                Assert.Equal("Kurtarıldı", response.TranslatedText);
            }

            Assert.Equal(2, netAttempts);

            // Timeout retry
            var timeoutAttempts = 0;
            var timeoutHandler = new RecordingHttpMessageHandler(async (request, token) =>
            {
                timeoutAttempts++;
                if (timeoutAttempts == 1)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"local\",\"choices\":[{\"message\":{\"content\":\"Zaman aşımı sonrası\"}}]}", Encoding.UTF8, "application/json")
                };
            });

            var shortTimeoutOptions = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                Timeout = TimeSpan.FromMilliseconds(250),
                MaxRetries = 1,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var httpClient = new HttpClient(timeoutHandler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(shortTimeoutOptions, httpClient))
            {
                var response = await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
                Assert.Equal("Zaman aşımı sonrası", response.TranslatedText);
            }

            Assert.Equal(2, timeoutAttempts);
        }

        [Fact]
        public void LlmHttpClientBase_RetryAfterHttpDateParsingAndCapAt60Seconds()
        {
            var baseType = typeof(OpenAiResponsesTranslationClient).BaseType;
            Assert.NotNull(baseType);
            var getRetryDelay = baseType.GetMethod("GetRetryDelay", BindingFlags.Static | BindingFlags.NonPublic);
            var capRetryDelay = baseType.GetMethod("CapRetryDelay", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(getRetryDelay);
            Assert.NotNull(capRetryDelay);

            // Cap > 60s to 60s
            var capped = (TimeSpan)capRetryDelay.Invoke(null, new object[] { TimeSpan.FromSeconds(300) });
            Assert.Equal(TimeSpan.FromSeconds(60), capped);

            // Negative clamped to zero
            var clampedZero = (TimeSpan)capRetryDelay.Invoke(null, new object[] { TimeSpan.FromSeconds(-5) });
            Assert.Equal(TimeSpan.Zero, clampedZero);

            // HTTP-date Retry-After 10 minutes in the future is parsed and capped at 60s
            using (var response = new HttpResponseMessage((HttpStatusCode)429))
            {
                var futureDate = DateTimeOffset.UtcNow.AddMinutes(10);
                response.Headers.TryAddWithoutValidation("Retry-After", futureDate.ToString("R", CultureInfo.InvariantCulture));
                var delay = (TimeSpan)getRetryDelay.Invoke(null, new object[] { response, 0 });
                Assert.Equal(TimeSpan.FromSeconds(60), delay);
            }

            // HTTP-date Retry-After in the past falls back to exponential backoff instead of 0
            using (var response = new HttpResponseMessage((HttpStatusCode)429))
            {
                var pastDate = DateTimeOffset.UtcNow.AddMinutes(-2);
                response.Headers.TryAddWithoutValidation("Retry-After", pastDate.ToString("R", CultureInfo.InvariantCulture));
                var delay = (TimeSpan)getRetryDelay.Invoke(null, new object[] { response, 0 });
                Assert.True(delay >= TimeSpan.FromMilliseconds(350));
            }
        }

        [Theory]
        [InlineData(400)]
        [InlineData(401)]
        public async Task LlmClient_DoesNotRetryOnClientErrorsEvenWhenMaxRetriesIsTwo(int statusCode)
        {
            var attempts = 0;
            var handler = new RecordingHttpMessageHandler((request, token) =>
            {
                attempts++;
                return Task.FromResult(new HttpResponseMessage((HttpStatusCode)statusCode)
                {
                    Content = new StringContent("{\"error\":{\"message\":\"bad request\"}}", Encoding.UTF8, "application/json")
                });
            });

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 2,
                AllowedHost = "api.openai.com"
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(options, httpClient))
            {
                await Assert.ThrowsAnyAsync<HttpRequestException>(
                    () => client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }

            Assert.Equal(1, attempts);
        }

        [Theory]
        [InlineData("length")]
        [InlineData("content_filter")]
        public async Task DeepSeekAndCustomClients_RejectTruncatedOrFilteredFinishReasons(string finishReason)
        {
            var json = "{\"model\":\"m\",\"choices\":[{\"finish_reason\":\"" + finishReason + "\",\"message\":{\"content\":\"Partial\"}}]}";
            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                }));

            using (var httpClient = new HttpClient(handler))
            using (var deepSeek = new DeepSeekChatTranslationClient(
                new DeepSeekClientOptions
                {
                    Endpoint = "https://api.deepseek.com/chat/completions",
                    ApiKey = "sk-test",
                    Model = "deepseek-flash",
                    MaxRetries = 0
                },
                httpClient))
            using (var custom = new OpenAiCompatibleChatCompletionsClient(
                new LlmClientOptions
                {
                    Endpoint = "http://localhost:1234/v1/chat/completions",
                    Model = "local",
                    MaxRetries = 0,
                    AllowInsecureEndpoint = true,
                    RequireApiKey = false
                },
                httpClient))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => deepSeek.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => custom.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }
        }

        [Theory]
        [InlineData("max_tokens")]
        [InlineData("refusal")]
        public async Task AnthropicClient_RejectsTruncatedOrRefusalStopReasons(string stopReason)
        {
            var json = "{\"model\":\"claude-sonnet-5-5\",\"stop_reason\":\"" + stopReason + "\",\"content\":[{\"type\":\"text\",\"text\":\"Partial\"}]}";
            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                }));

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = "sk-ant-test",
                Model = "claude-sonnet-5-5",
                MaxRetries = 0,
                AllowedHost = "api.anthropic.com"
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new AnthropicMessagesTranslationClient(options, httpClient))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }
        }

        [Fact]
        public async Task OpenAiResponsesClient_RejectsIncompleteStatusAndRefusalContent()
        {
            var incompleteJson = "{\"model\":\"gpt-6.2-astra\",\"status\":\"incomplete\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"Partial\"}]}]}";
            var refusalJson = "{\"model\":\"gpt-6.2-astra\",\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"refusal\",\"refusal\":\"Cannot comply\"}]}]}";

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
                MaxRetries = 0,
                AllowedHost = "api.openai.com"
            };

            using (var http1 = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(incompleteJson, Encoding.UTF8, "application/json") }))))
            using (var client1 = new OpenAiResponsesTranslationClient(options, http1))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client1.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }

            using (var http2 = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(refusalJson, Encoding.UTF8, "application/json") }))))
            using (var client2 = new OpenAiResponsesTranslationClient(options, http2))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client2.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }
        }

        [Fact]
        public async Task Clients_HandleWhitespaceAnthropicMultiChunkOpenAiMalformedJsonAndOversizedBody()
        {
            // Anthropic whitespace-only text block throws
            var anthropicWhitespace = "{\"model\":\"claude-sonnet-5-5\",\"stop_reason\":\"end_turn\",\"content\":[{\"type\":\"text\",\"text\":\"   \\n \"}]}";
            using (var http = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(anthropicWhitespace, Encoding.UTF8, "application/json") }))))
            using (var client = new AnthropicMessagesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = "sk-ant-test",
                Model = "claude-sonnet-5-5",
                MaxRetries = 0,
                AllowedHost = "api.anthropic.com"
            }, http))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }

            // OpenAI multi-chunk ["Hello", " ", "world"] preserves "Hello world"
            var multiChunk = "{\"model\":\"gpt-6.2-astra\",\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[" +
                             "{\"type\":\"output_text\",\"text\":\"Hello\"}," +
                             "{\"type\":\"output_text\",\"text\":\" \"}," +
                             "{\"type\":\"output_text\",\"text\":\"world\"}" +
                             "]}]}";
            using (var http = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(multiChunk, Encoding.UTF8, "application/json") }))))
            using (var client = new OpenAiResponsesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
                MaxRetries = 0,
                AllowedHost = "api.openai.com"
            }, http))
            {
                var response = await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
                Assert.Equal("Hello world", response.TranslatedText);
            }

            // Malformed JSON throws InvalidOperationException
            using (var http = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{not valid json", Encoding.UTF8, "application/json") }))))
            using (var client = new DeepSeekChatTranslationClient(new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "sk-test",
                Model = "deepseek-flash",
                MaxRetries = 0
            }, http))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }

            // Oversized (>4 MB) response body with unknown Content-Length exercises ReadBoundedResponseStringAsync streaming chunk loop
            var oversizedBytes = Encoding.UTF8.GetBytes(new string('a', (4 * 1024 * 1024) + 128));
            using (var http = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
            {
                var content = new UnknownLengthChunkedContent(oversizedBytes);
                Assert.Null(content.Headers.ContentLength);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            })))
            using (var client = new DeepSeekChatTranslationClient(new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "sk-test",
                Model = "deepseek-flash",
                MaxRetries = 0
            }, http))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }
        }

        [Fact]
        public async Task LlmClient_StalledMidBodyStreamRead_ThrowsTimeoutException()
        {
            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StallingStreamContent(TimeSpan.FromSeconds(10))
                }));

            var options = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                Timeout = TimeSpan.FromMilliseconds(200),
                MaxRetries = 0,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(options, httpClient))
            {
                await Assert.ThrowsAsync<TimeoutException>(
                    () => client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));
            }
        }

        [Fact]
        public async Task LlmClient_CallerCancellation_ThrowsOperationCanceledWithoutRetryingOrWrappingInTimeout()
        {
            var attemptCount = 0;
            using (var cts = new CancellationTokenSource())
            {
                var handler = new RecordingHttpMessageHandler(async (req, ct) =>
                {
                    attemptCount++;
                    cts.Cancel();
                    await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                    return new HttpResponseMessage(HttpStatusCode.OK);
                });

                var options = new LlmClientOptions
                {
                    Endpoint = "http://localhost:1234/v1/chat/completions",
                    Model = "local",
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 2,
                    AllowInsecureEndpoint = true,
                    RequireApiKey = false
                };

                using (var httpClient = new HttpClient(handler))
                using (var client = new OpenAiCompatibleChatCompletionsClient(options, httpClient))
                {
                    var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                        () => client.TranslateAsync(CreateSimpleRequest(), cts.Token));
                    Assert.IsNotType<TimeoutException>(ex);
                }
            }

            Assert.Equal(1, attemptCount);
        }

        [Fact]
        public async Task OpenAiCompatibleClient_EmptyApiKey_OmitsAuthorizationHeaderCompletely()
        {
            HttpRequestMessage captured = null;
            var handler = new RecordingHttpMessageHandler((req, ct) =>
            {
                captured = req;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"local\",\"choices\":[{\"message\":{\"content\":\"Merhaba\"}}]}", Encoding.UTF8, "application/json")
                });
            });

            var options = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                ApiKey = string.Empty,
                Model = "local",
                MaxRetries = 0,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(options, httpClient))
            {
                var response = await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
                Assert.Equal("Merhaba", response.TranslatedText);
            }

            Assert.NotNull(captured);
            Assert.Null(captured.Headers.Authorization);
            Assert.False(captured.Headers.Contains("Authorization"));
        }

        [Fact]
        public async Task OpenAiResponsesClient_Http200FailedStatus_ThrowsWithSanitizedErrorDetail()
        {
            const string secretKey = "sk-proj-topsecret998877";
            var failedJson = "{\"model\":\"gpt-6.2-astra\",\"status\":\"failed\",\"error\":{\"message\":\"Upstream failure for key " + secretKey + " due to quota\"}}";

            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(failedJson, Encoding.UTF8, "application/json")
                }));

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = secretKey,
                Model = "gpt-6.2-astra",
                MaxRetries = 0,
                AllowedHost = "api.openai.com"
            };

            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(options, httpClient))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None));

                Assert.Contains("failed", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("quota", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(secretKey, ex.Message, StringComparison.Ordinal);
            }
        }

        [Fact]
        public async Task ApiKeyValidationAndTrimming_RejectsControlAndNonAsciiCharsAndTrimsSpacesInHeaders()
        {
            Assert.True(ProviderSettings.ContainsInvalidApiKeyCharacters("sk-key\r\n"));
            Assert.True(ProviderSettings.ContainsInvalidApiKeyCharacters("\r\nsk-key"));
            Assert.True(ProviderSettings.ContainsInvalidApiKeyCharacters("sk-key\t"));
            Assert.True(ProviderSettings.ContainsInvalidApiKeyCharacters("sk-key\u00A0"));
            Assert.False(ProviderSettings.ContainsInvalidApiKeyCharacters("  sk-key  "));

            Assert.Throws<ArgumentException>(() => new DeepSeekChatTranslationClient(new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "sk-key\r\n",
                Model = "deepseek-flash"
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiResponsesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-key\r\n",
                Model = "gpt-6.2-astra",
                AllowedHost = "api.openai.com"
            }));

            Assert.Throws<ArgumentException>(() => new AnthropicMessagesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = "sk-key\r\n",
                Model = "claude-sonnet-5-5",
                AllowedHost = "api.anthropic.com"
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                ApiKey = "sk-key\r\n",
                Model = "local",
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            }));

            // Verify "  sk-key  " is trimmed to "sk-key" in Authorization and x-api-key headers
            HttpRequestMessage openAiCaptured = null;
            using (var http = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
            {
                openAiCaptured = req;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"gpt-6.2-astra\",\"status\":\"completed\",\"output_text\":\"Merhaba\"}", Encoding.UTF8, "application/json")
                });
            })))
            using (var client = new OpenAiResponsesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "  sk-key  ",
                Model = "gpt-6.2-astra",
                MaxRetries = 0,
                AllowedHost = "api.openai.com"
            }, http))
            {
                await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
            }

            Assert.NotNull(openAiCaptured.Headers.Authorization);
            Assert.Equal("Bearer", openAiCaptured.Headers.Authorization.Scheme);
            Assert.Equal("sk-key", openAiCaptured.Headers.Authorization.Parameter);

            HttpRequestMessage deepSeekCaptured = null;
            using (var http = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
            {
                deepSeekCaptured = req;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"deepseek-flash\",\"choices\":[{\"message\":{\"content\":\"Merhaba\"}}]}", Encoding.UTF8, "application/json")
                });
            })))
            using (var client = new DeepSeekChatTranslationClient(new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "  sk-key  ",
                Model = "deepseek-flash",
                MaxRetries = 0
            }, http))
            {
                await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
            }

            Assert.NotNull(deepSeekCaptured.Headers.Authorization);
            Assert.Equal("Bearer", deepSeekCaptured.Headers.Authorization.Scheme);
            Assert.Equal("sk-key", deepSeekCaptured.Headers.Authorization.Parameter);

            HttpRequestMessage anthropicCaptured = null;
            using (var http = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
            {
                anthropicCaptured = req;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"claude-sonnet-5-5\",\"stop_reason\":\"end_turn\",\"content\":[{\"type\":\"text\",\"text\":\"Merhaba\"}]}", Encoding.UTF8, "application/json")
                });
            })))
            using (var client = new AnthropicMessagesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages",
                ApiKey = "  sk-key  ",
                Model = "claude-sonnet-5-5",
                MaxRetries = 0,
                AllowedHost = "api.anthropic.com"
            }, http))
            {
                await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
            }

            Assert.Equal("sk-key", anthropicCaptured.Headers.GetValues("x-api-key").Single());
        }

        [Fact]
        public void DeserializeState_ProviderMismatch_PreservesExpectedProviderDisableThinkingDefault()
        {
            var restored = ProviderSettings.DeserializeState(
                "{\"provider\":\"OpenAI\",\"disableThinking\":false}",
                LlmProviderKind.DeepSeek);

            Assert.Equal(LlmProviderKind.DeepSeek, restored.Provider);
            Assert.True(restored.DisableThinking);
        }

        [Fact]
        public async Task SharedHttpClients_UsesInfiniteTimeoutDoesNotFollowRedirectsAndHardensPinnedTls()
        {
            var sharedHttpClientsType = typeof(ProviderSettings).Assembly.GetType("TradosLlmProvider.Clients.SharedHttpClients");
            Assert.NotNull(sharedHttpClientsType);
            var instanceProperty = sharedHttpClientsType.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(instanceProperty);
            var sharedClient = (HttpClient)instanceProperty.GetValue(null);

            Assert.Equal(Timeout.InfiniteTimeSpan, sharedClient.Timeout);

            // Verify 302 redirect is NOT automatically followed
            using (var redirectServer = new RedirectLoopbackServer())
            {
                using (var response = await sharedClient.GetAsync(redirectServer.BaseUrl))
                {
                    Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                    Assert.Equal(1, redirectServer.RequestCount);
                }
            }

            // Verify EnsureTlsIfExplicitlyPinned clears Ssl3/Tls while enabling Tls12
            var ensureTls = sharedHttpClientsType.GetMethod(
                "EnsureTlsIfExplicitlyPinned",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(ensureTls);

            var originalProtocol = ServicePointManager.SecurityProtocol;
            try
            {
#pragma warning disable CS0618
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Ssl3 | SecurityProtocolType.Tls;
#pragma warning restore CS0618
                ensureTls.Invoke(null, null);

                var hardened = ServicePointManager.SecurityProtocol;
#pragma warning disable CS0618
                Assert.False((hardened & SecurityProtocolType.Ssl3) != 0);
#pragma warning restore CS0618
                Assert.False((hardened & SecurityProtocolType.Tls) != 0);
                Assert.True((hardened & SecurityProtocolType.Tls12) != 0);
            }
            finally
            {
                ServicePointManager.SecurityProtocol = originalProtocol;
            }
        }

        [Fact]
        public async Task ChatTranslationClientFactory_ForwardsSettingsIntoOutgoingHttpRequestsForHostedProviders()
        {
            // DeepSeek: Model, MaxTokens, Temperature, DisableThinking, TimeoutSeconds
            string deepSeekBody = null;
            var dsHandler = new RecordingHttpMessageHandler(async (req, ct) =>
            {
                deepSeekBody = await req.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"deepseek-chat\",\"choices\":[{\"message\":{\"content\":\"Merhaba\"}}]}", Encoding.UTF8, "application/json")
                };
            });
            var dsSettings = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                Model = "deepseek-chat",
                MaxTokens = 777,
                Temperature = 0.4,
                DisableThinking = true,
                TimeoutSeconds = 42
            };
            using (var http = new HttpClient(dsHandler))
            using (var client = ChatTranslationClientFactory.Create(dsSettings, "sk-ds", http))
            {
                await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
            }

            var dsPayload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(deepSeekBody);
            Assert.Equal("deepseek-chat", dsPayload["model"]);
            Assert.Equal(777, Convert.ToInt32(dsPayload["max_tokens"]));
            Assert.Equal(0.4, Convert.ToDouble(dsPayload["temperature"]), 2);
            Assert.True(dsPayload.ContainsKey("thinking"));

            // OpenAI: Model, MaxTokens -> max_output_tokens
            string openAiBody = null;
            var oaHandler = new RecordingHttpMessageHandler(async (req, ct) =>
            {
                openAiBody = await req.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"gpt-6.2-astra\",\"status\":\"completed\",\"output_text\":\"Merhaba\"}", Encoding.UTF8, "application/json")
                };
            });
            var oaSettings = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                Model = "gpt-6.2-astra",
                MaxTokens = 999,
                TimeoutSeconds = 33
            };
            using (var http = new HttpClient(oaHandler))
            using (var client = ChatTranslationClientFactory.Create(oaSettings, "sk-oa", http))
            {
                await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
            }

            var oaPayload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(openAiBody);
            Assert.Equal("gpt-6.2-astra", oaPayload["model"]);
            Assert.Equal(999, Convert.ToInt32(oaPayload["max_output_tokens"]));

            // Anthropic: Model, MaxTokens -> max_tokens
            string anthropicBody = null;
            var anHandler = new RecordingHttpMessageHandler(async (req, ct) =>
            {
                anthropicBody = await req.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"model\":\"claude-sonnet-5-5\",\"stop_reason\":\"end_turn\",\"content\":[{\"type\":\"text\",\"text\":\"Merhaba\"}]}", Encoding.UTF8, "application/json")
                };
            });
            var anSettings = new ProviderSettings
            {
                Provider = LlmProviderKind.Anthropic,
                Model = "claude-sonnet-5-5",
                MaxTokens = 654,
                TimeoutSeconds = 25
            };
            using (var http = new HttpClient(anHandler))
            using (var client = ChatTranslationClientFactory.Create(anSettings, "sk-ant", http))
            {
                await client.TranslateAsync(CreateSimpleRequest(), CancellationToken.None);
            }

            var anPayload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(anthropicBody);
            Assert.Equal("claude-sonnet-5-5", anPayload["model"]);
            Assert.Equal(654, Convert.ToInt32(anPayload["max_tokens"]));
        }

        // =========================================================================
        // 3. Live LlmTranslationProviderLanguageDirection, Batch, Pipeline & Tags
        // =========================================================================

        [Fact]
        public void LanguageDirection_MaskedBatchingSingleMaskedBypassCacheNeighborContextTaggedRoundTripAndErrorScrubbing()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLiveLanguageDirectionSuite();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLiveLanguageDirectionSuite()
        {
            var capturedBodies = new List<string>();
            var callIndex = 0;

            using (var server = new FlexibleOpenAiLoopbackServer(body =>
            {
                lock (capturedBodies)
                {
                    capturedBodies.Add(body);
                    callIndex++;
                }

                if (body.Contains("\\\"translations\\\"") || body.Contains("\"1\""))
                {
                    // Batch request
                    return "{\"choices\":[{\"message\":{\"content\":\"{\\\"translations\\\":[\\\"Bir\\\",\\\"İki\\\"]}\"}}]}";
                }

                if (body.Contains("⟦TAG_0001⟧"))
                {
                    return "{\"choices\":[{\"message\":{\"content\":\"Tıkla ⟦TAG_0001⟧buraya⟦TAG_0002⟧\"}}]}";
                }

                return "{\"choices\":[{\"message\":{\"content\":\"Çeviri #" + callIndex + "\"}}]}";
            }))
            {
                var pair = new LanguagePair("en-US", "tr-TR");
                var batchSettings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = server.BaseUrl,
                    Model = "local-model",
                    EnableCache = true,
                    EnableBatch = true,
                    BatchSize = 5,
                    ContextSegmentCount = 0
                };

                var provider = new LlmTranslationProvider(batchSettings, "super-secret-api-key-999");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var searchSettings = new SearchSettings();

                // 1) Masked tagged segment does NOT prevent batching unmasked plain segments
                var taggedSeg = new Segment(pair.SourceCulture);
                taggedSeg.Add("Click ");
                taggedSeg.Add(new Tag(TagType.Start, "b", 1));
                taggedSeg.Add("here");
                taggedSeg.Add(new Tag(TagType.End, "b", 1));

                var plain1 = new Segment(pair.SourceCulture);
                plain1.Add("One");
                var plain2 = new Segment(pair.SourceCulture);
                plain2.Add("Two");

                var maskedBatch = direction.SearchSegmentsMasked(
                    searchSettings,
                    new[] { taggedSeg, plain1, plain2 },
                    new[] { false, true, true });

                Assert.Null(maskedBatch[0]);
                Assert.Equal("Bir", maskedBatch[1][0].MemoryTranslationUnit.TargetSegment.ToPlain());
                Assert.Equal("İki", maskedBatch[2][0].MemoryTranslationUnit.TargetSegment.ToPlain());
                Assert.Equal(1, server.RequestCount);

                // 2) Batch populated TranslationMemoryCache -> subsequent SearchSegments reuses cache (0 extra calls)
                var cachedBatch = direction.SearchSegments(searchSettings, new[] { plain1, plain2 });
                Assert.Equal("Bir", cachedBatch[0][0].MemoryTranslationUnit.TargetSegment.ToPlain());
                Assert.Equal("İki", cachedBatch[1][0].MemoryTranslationUnit.TargetSegment.ToPlain());
                Assert.Equal(1, server.RequestCount);

                // 3) 1-segment masked array routes through single-segment path and respects cache bypass
                PluginRuntimeState.RequestCacheBypass("One");
                var singleMasked = direction.SearchSegmentsMasked(
                    searchSettings,
                    new[] { plain1, plain2 },
                    new[] { true, false });
                Assert.Equal(1, singleMasked[0].Count);
                Assert.Null(singleMasked[1]);
                Assert.Equal(2, server.RequestCount);

                // 4) Tagged Segment round-trip preserves Start and End tags
                var taggedResult = direction.SearchSegment(searchSettings, taggedSeg);
                Assert.Equal(1, taggedResult.Count);
                var targetElements = taggedResult[0].MemoryTranslationUnit.TargetSegment.Elements;
                Assert.Contains(targetElements, e => e is Tag t && t.Type == TagType.Start && t.TagID == "b");
                Assert.Contains(targetElements, e => e is Tag t && t.Type == TagType.End && t.TagID == "b");
                Assert.Equal("Tıkla buraya", taggedResult[0].MemoryTranslationUnit.TargetSegment.ToPlain());

                // 5) Neighbor context (ContextSegmentCount > 0) includes previous/next segments in prompt
                var ctxSettings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = server.BaseUrl,
                    Model = "local-model",
                    EnableCache = false,
                    EnableBatch = false,
                    ContextSegmentCount = 1
                };
                provider.UpdateConfiguration(ctxSettings, "super-secret-api-key-999");

                var prevSeg = new Segment(pair.SourceCulture);
                prevSeg.Add("PrevContextAlpha");
                var midSeg = new Segment(pair.SourceCulture);
                midSeg.Add("MiddleTargetBeta");
                var nextSeg = new Segment(pair.SourceCulture);
                nextSeg.Add("NextContextGamma");

                var countBeforeCtx = capturedBodies.Count;
                direction.SearchSegments(searchSettings, new[] { prevSeg, midSeg, nextSeg });
                var middleRequestBody = capturedBodies[countBeforeCtx + 1];
                Assert.Contains("PrevContextAlpha", middleRequestBody, StringComparison.Ordinal);
                Assert.Contains("NextContextGamma", middleRequestBody, StringComparison.Ordinal);
            }

            // 6) Non-HTTP exception secret scrubbing & ProviderErrorDescriber.DescribeForLiveTranslation
            using (var badServer = new FlexibleOpenAiLoopbackServer(body => "{not-json-leaking-super-secret-api-key-999"))
            {
                var pair = new LanguagePair("en-US", "tr-TR");
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = badServer.BaseUrl,
                    Model = "local",
                    EnableCache = false
                };
                var provider = new LlmTranslationProvider(settings, "super-secret-api-key-999");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var seg = new Segment(pair.SourceCulture);
                seg.Add("Hello");

                var ex = Assert.Throws<InvalidOperationException>(() => direction.SearchSegment(new SearchSettings(), seg));
                Assert.DoesNotContain("super-secret-api-key-999", ex.Message, StringComparison.Ordinal);
            }

            var describeLive = typeof(ProviderErrorDescriber).GetMethod(
                "DescribeForLiveTranslation",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(describeLive);
            var liveError = (string)describeLive.Invoke(
                null,
                new object[]
                {
                    LlmProviderKind.OpenAI,
                    "OpenAI API returned HTTP 401 (Unauthorized): sk-secret-1234567890",
                    "en",
                    "https://api.openai.com/v1/responses",
                    "sk-secret-1234567890"
                });
            Assert.Contains("401", liveError, StringComparison.Ordinal);
            Assert.DoesNotContain("sk-secret-1234567890", liveError, StringComparison.Ordinal);
        }

        [Fact]
        public void LanguageDirection_SearchSegmentsMaskedWithShorterMask_BatchesSelectedAndPreservesTrailingTaggedSegment()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunShorterMaskTaggedSegmentTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunShorterMaskTaggedSegmentTest()
        {
            string capturedRequestBody = null;
            using (var server = new FlexibleOpenAiLoopbackServer(body =>
            {
                capturedRequestBody = body;
                return "{\"choices\":[{\"message\":{\"content\":\"{\\\"translations\\\":[\\\"Bir\\\",\\\"İki\\\"]}\"}}]}";
            }))
            {
                var pair = new LanguagePair("en-US", "tr-TR");
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = server.BaseUrl,
                    Model = "local-model",
                    EnableCache = false,
                    EnableBatch = true,
                    BatchSize = 5,
                    ContextSegmentCount = 0
                };

                var provider = new LlmTranslationProvider(settings, string.Empty);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                var plain1 = new Segment(pair.SourceCulture);
                plain1.Add("One");
                var plain2 = new Segment(pair.SourceCulture);
                plain2.Add("Two");
                var tagged3 = new Segment(pair.SourceCulture);
                tagged3.Add("Click ");
                tagged3.Add(new Tag(TagType.Start, "b", 1));
                tagged3.Add("here");
                tagged3.Add(new Tag(TagType.End, "b", 1));

                var maskedBatch = direction.SearchSegmentsMasked(
                    new SearchSettings(),
                    new[] { plain1, plain2, tagged3 },
                    new[] { true, true });

                Assert.Equal(3, maskedBatch.Length);
                Assert.NotNull(maskedBatch[0]);
                Assert.NotNull(maskedBatch[1]);
                Assert.Equal("Bir", maskedBatch[0][0].MemoryTranslationUnit.TargetSegment.ToPlain());
                Assert.Equal("İki", maskedBatch[1][0].MemoryTranslationUnit.TargetSegment.ToPlain());
                Assert.Null(maskedBatch[2]);
                Assert.Equal(1, server.RequestCount);
                Assert.NotNull(capturedRequestBody);
                Assert.Contains("One", capturedRequestBody, StringComparison.Ordinal);
                Assert.Contains("Two", capturedRequestBody, StringComparison.Ordinal);
                Assert.DoesNotContain("Click", capturedRequestBody, StringComparison.Ordinal);
                Assert.DoesNotContain("here", capturedRequestBody, StringComparison.Ordinal);
                Assert.Equal("Click here", tagged3.ToPlain());
                Assert.True(tagged3.HasTags);
            }
        }

        [Fact]
        public async Task TranslationPipeline_TranslateBatchAsync_BypassSharingDeduplicationAndPartialCacheHit()
        {
            var settings = new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                EnableBatch = true,
                BatchSize = 5,
                ContextSegmentCount = 0
            };

            // 1) Armed cache bypass on ["Hello", "Hello"] bypasses stale cache for BOTH positions
            var bypassCalls = 0;
            var bypassClient = new RecordingChatTranslationClient((req, call) =>
            {
                bypassCalls++;
                return call == 1 ? "Stale Merhaba" : "Fresh Selam";
            });
            var bypassCache = new TranslationMemoryCache(16);
            var bypassPipeline = new TranslationPipeline(settings, bypassClient, bypassCache);

            var initial = await bypassPipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = new[] { TaggedTextElement.FromText("Hello") },
                    SourceLanguage = "English",
                    TargetLanguage = "Turkish"
                },
                CancellationToken.None);
            Assert.Equal("Stale Merhaba", initial[0].Text);
            Assert.Equal(1, bypassCalls);

            PluginRuntimeState.RequestCacheBypass("Hello");
            var bypassedBatch = await bypassPipeline.TranslateBatchAsync(
                new[] { "Hello", "Hello" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(2, bypassedBatch.Length);
            Assert.Equal("Fresh Selam", bypassedBatch[0]);
            Assert.Equal("Fresh Selam", bypassedBatch[1]);
            Assert.Equal(2, bypassCalls);

            // 2) Deduplicates identical uncached items: ["Save", "Cancel", "Save"] sends 2 unique items, populates all 3 results
            var dedupRequests = new List<ChatTranslationRequest>();
            var dedupClient = new RecordingChatTranslationClient((req, call) =>
            {
                dedupRequests.Add(req);
                return "{\"translations\":[\"Kaydet\",\"İptal\"]}";
            });
            var dedupCache = new TranslationMemoryCache(16);
            var dedupPipeline = new TranslationPipeline(settings, dedupClient, dedupCache);

            var dedupResult = await dedupPipeline.TranslateBatchAsync(
                new[] { "Save", "Cancel", "Save" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Single(dedupRequests);
            Assert.Contains("[\"Save\",\"Cancel\"]", dedupRequests[0].SourceText, StringComparison.Ordinal);
            Assert.Equal(new[] { "Kaydet", "İptal", "Kaydet" }, dedupResult);

            // 3) Partial cache hit: ["Cached", "Uncached"] downgrades the single miss to a 1-segment non-batch call
            var partialRequests = new List<ChatTranslationRequest>();
            var partialClient = new RecordingChatTranslationClient((req, call) =>
            {
                partialRequests.Add(req);
                return call == 1 ? "Önbellekteki" : "YeniÇeviri";
            });
            var partialCache = new TranslationMemoryCache(16);
            var partialPipeline = new TranslationPipeline(settings, partialClient, partialCache);

            await partialPipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = new[] { TaggedTextElement.FromText("Cached") },
                    SourceLanguage = "English",
                    TargetLanguage = "Turkish"
                },
                CancellationToken.None);

            var partialResult = await partialPipeline.TranslateBatchAsync(
                new[] { "Cached", "Uncached" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(2, partialRequests.Count);
            Assert.Equal("Uncached", partialRequests[1].SourceText);
            Assert.DoesNotContain("\"translations\"", partialRequests[1].SystemPrompt, StringComparison.Ordinal);
            Assert.Equal(new[] { "Önbellekteki", "YeniÇeviri" }, partialResult);
        }

        [Fact]
        public void LanguageDirection_MultiChunkBatching_SplitsFiveSegmentsWithBatchSizeTwo()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunMultiChunkBatchingTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunMultiChunkBatchingTest()
        {
            var chunkCall = 0;
            using (var server = new FlexibleOpenAiLoopbackServer(body =>
            {
                var call = Interlocked.Increment(ref chunkCall);
                if (call == 1)
                {
                    return "{\"choices\":[{\"message\":{\"content\":\"{\\\"translations\\\":[\\\"T1\\\",\\\"T2\\\"]}\"}}]}";
                }

                if (call == 2)
                {
                    return "{\"choices\":[{\"message\":{\"content\":\"{\\\"translations\\\":[\\\"T3\\\",\\\"T4\\\"]}\"}}]}";
                }

                return "{\"choices\":[{\"message\":{\"content\":\"T5\"}}]}";
            }))
            {
                var pair = new LanguagePair("en-US", "tr-TR");
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = server.BaseUrl,
                    Model = "local-model",
                    EnableCache = false,
                    EnableBatch = true,
                    BatchSize = 2,
                    ContextSegmentCount = 0
                };

                var provider = new LlmTranslationProvider(settings, string.Empty);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var segments = Enumerable.Range(1, 5).Select(i =>
                {
                    var seg = new Segment(pair.SourceCulture);
                    seg.Add("Seg" + i);
                    return seg;
                }).ToArray();

                var results = direction.SearchSegments(new SearchSettings(), segments);

                Assert.Equal(5, results.Length);
                Assert.Equal(3, server.RequestCount);
                for (var i = 0; i < 5; i++)
                {
                    Assert.Equal("T" + (i + 1), results[i][0].MemoryTranslationUnit.TargetSegment.ToPlain());
                }
            }
        }

        [Fact]
        public void LanguageDirection_MidFlightDisable_CancelsViaTranslationCancellationScope()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunMidFlightDisableCancellationTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunMidFlightDisableCancellationTest()
        {
            using (var requestEntered = new ManualResetEventSlim(false))
            using (var releaseServer = new ManualResetEventSlim(false))
            using (var server = new FlexibleOpenAiLoopbackServer(body =>
            {
                requestEntered.Set();
                releaseServer.Wait(TimeSpan.FromSeconds(5));
                return "{\"choices\":[{\"message\":{\"content\":\"Late\"}}]}";
            }))
            {
                try
                {
                    var pair = new LanguagePair("en-US", "tr-TR");
                    var settings = new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = server.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        TimeoutSeconds = 10
                    };

                    var provider = new LlmTranslationProvider(settings, string.Empty);
                    var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                    var seg = new Segment(pair.SourceCulture);
                    seg.Add("Cancel me");

                    PluginRuntimeState.IsTranslationEnabled = true;
                    var searchTask = Task.Run(() => direction.SearchSegment(new SearchSettings(), seg));

                    Assert.True(requestEntered.Wait(TimeSpan.FromSeconds(5)), "Loopback server did not receive request in time.");
                    PluginRuntimeState.IsTranslationEnabled = false;

                    var completed = searchTask.Wait(TimeSpan.FromSeconds(5));
                    Assert.True(completed, "SearchSegment did not cancel promptly when IsTranslationEnabled flipped to false.");
                    Assert.NotNull(searchTask.Result);
                    Assert.Equal(0, searchTask.Result.Count);
                }
                finally
                {
                    releaseServer.Set();
                }
            }
        }

        [Fact]
        public void LanguageDirection_LiveHttpErrorAndTimeout_ThrowsDescribedAndSanitizedExceptions()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLiveHttpAndTimeoutErrorTests();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLiveHttpAndTimeoutErrorTests()
        {
            const string secretKey = "sk-live-secret-987654321";
            var pair = new LanguagePair("en-US", "tr-TR");
            var seg = new Segment(pair.SourceCulture);
            seg.Add("Hello");

            // 1) Live HTTP 401 -> HttpRequestException with described message and scrubbed secret
            using (var errorServer = new RawHttpResponseLoopbackServer(
                "HTTP/1.1 401 Unauthorized\r\nContent-Type: application/json\r\n",
                "{\"error\":{\"message\":\"Invalid key " + secretKey + "\"}}",
                TimeSpan.Zero))
            {
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = errorServer.BaseUrl,
                    Model = "local-model",
                    EnableCache = false,
                    UiLanguage = "en"
                };

                var provider = new LlmTranslationProvider(settings, secretKey);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                var ex = Assert.Throws<HttpRequestException>(() => direction.SearchSegment(new SearchSettings(), seg));
                Assert.Contains("401", ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(secretKey, ex.Message, StringComparison.Ordinal);
            }

            // 2) Live timeout -> TimeoutException with scrubbed secret
            using (var slowServer = new RawHttpResponseLoopbackServer(
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n",
                "{\"choices\":[{\"message\":{\"content\":\"Too late\"}}]}",
                TimeSpan.FromSeconds(5)))
            {
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = slowServer.BaseUrl,
                    Model = "local-model",
                    EnableCache = false,
                    TimeoutSeconds = 1,
                    UiLanguage = "en"
                };

                var provider = new LlmTranslationProvider(settings, secretKey);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                var ex = Assert.Throws<TimeoutException>(() => direction.SearchSegment(new SearchSettings(), seg));
                Assert.DoesNotContain(secretKey, ex.Message, StringComparison.Ordinal);
            }
        }

        [Fact]
        public async Task TranslationPipeline_TaggedToctouRace_DoesNotPoisonCacheWhenDisabledMidRetry()
        {
            var calls = 0;
            var client = new RecordingChatTranslationClient((request, call) =>
            {
                calls++;
                if (call == 1)
                {
                    // Corrupted tag on attempt 0; flip translation OFF before attempt 1 runs
                    PluginRuntimeState.IsTranslationEnabled = false;
                    return "Corrupted without tag";
                }

                return "Tıkla ⟦TAG_0001⟧buraya";
            });

            var cache = new TranslationMemoryCache(16);
            var settings = new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                ContextSegmentCount = 0
            };
            var pipeline = new TranslationPipeline(settings, client, cache);
            var elements = new[]
            {
                TaggedTextElement.FromText("Click "),
                TaggedTextElement.FromTag("TAG_1"),
                TaggedTextElement.FromText("here")
            };

            PluginRuntimeState.IsTranslationEnabled = true;
            var disabledResult = await pipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = elements,
                    SourceLanguage = "English",
                    TargetLanguage = "Turkish"
                },
                CancellationToken.None);

            Assert.Empty(disabledResult);
            Assert.Equal(1, calls);

            // Re-enable immediately: cache must NOT be poisoned, so client is called and succeeds
            PluginRuntimeState.IsTranslationEnabled = true;
            var recoveredResult = await pipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = elements,
                    SourceLanguage = "English",
                    TargetLanguage = "Turkish"
                },
                CancellationToken.None);

            Assert.Equal(2, calls);
            Assert.Equal(3, recoveredResult.Count);
            Assert.Equal("Tıkla ", recoveredResult[0].Text);
            Assert.True(recoveredResult[1].IsTag);
            Assert.Equal("buraya", recoveredResult[2].Text);
        }

        [Theory]
        [InlineData("zh-Hans-CN", "zh-Hant-TW", true)]
        [InlineData("sr-Latn-RS", "sr-Cyrl-RS", true)]
        [InlineData("pt-PT", "pt-BR", true)]
        [InlineData("en-US", "en-GB", true)]
        [InlineData("en", "English", false)]
        [InlineData("tr-TR", "Turkish", false)]
        public async Task TranslationPipeline_AreSameLanguage_DistinguishesRegionalAndScriptVariants(
            string sourceLang,
            string targetLang,
            bool shouldTranslate)
        {
            var client = new RecordingChatTranslationClient((req, call) => "Translated");
            var pipeline = new TranslationPipeline(
                new ProviderSettings { Model = "test", EnableCache = false },
                client,
                new TranslationMemoryCache(8));

            var result = await pipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = new[] { TaggedTextElement.FromText("Sample") },
                    SourceLanguage = sourceLang,
                    TargetLanguage = targetLang
                },
                CancellationToken.None);

            Assert.Equal(shouldTranslate ? 1 : 0, client.CallCount);
            Assert.Equal(shouldTranslate ? "Translated" : "Sample", result[0].Text);
        }

        [Fact]
        public void TagPlaceholderCodec_RejectsAdversarialPlaceholderErrorsAndReversedPairedTags()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunTagPlaceholderCodecAdversarialTests();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunTagPlaceholderCodecAdversarialTests()
        {
            var startTag = new Tag(TagType.Start, "b", 1);
            var endTag = new Tag(TagType.End, "b", 1);
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromText("Hello "),
                TaggedTextElement.FromTag(startTag),
                TaggedTextElement.FromText("world"),
                TaggedTextElement.FromTag(endTag)
            });

            // Unclosed placeholder
            Assert.Throws<TagIntegrityException>(() => encoded.Restore("Merhaba ⟦TAG_0001 dünya ⟦TAG_0002⟧"));
            // Out-of-range placeholder
            Assert.Throws<TagIntegrityException>(() => encoded.Restore("Merhaba ⟦TAG_0001⟧ dünya ⟦TAG_0099⟧"));
            // Zero placeholder
            Assert.Throws<TagIntegrityException>(() => encoded.Restore("Merhaba ⟦TAG_0000⟧ dünya ⟦TAG_0002⟧"));
            // Non-numeric placeholder
            Assert.Throws<TagIntegrityException>(() => encoded.Restore("Merhaba ⟦TAG_ABCD⟧ dünya ⟦TAG_0002⟧"));
            // Duplicate placeholder
            Assert.Throws<TagIntegrityException>(() => encoded.Restore("⟦TAG_0001⟧x⟦TAG_0001⟧⟦TAG_0002⟧"));
            // Reversed End before Start
            Assert.Throws<TagIntegrityException>(() => encoded.Restore("Merhaba ⟦TAG_0002⟧dünya⟦TAG_0001⟧"));
        }

        [Fact]
        public void GlossaryFileParser_DecodesEncodingsRespectsDelimiterPriorityAndEnforcesFileGuards()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                // UTF-16 LE
                var utf16LePath = Path.Combine(tempDir, "utf16le.txt");
                File.WriteAllText(utf16LePath, "window=pencere\n", Encoding.Unicode);
                var utf16Le = GlossaryFileParser.ParseFile(utf16LePath);
                Assert.Single(utf16Le);
                Assert.Equal("pencere", utf16Le[0].Target);

                // UTF-16 BE
                var utf16BePath = Path.Combine(tempDir, "utf16be.txt");
                File.WriteAllText(utf16BePath, "door=kapı\n", Encoding.BigEndianUnicode);
                var utf16Be = GlossaryFileParser.ParseFile(utf16BePath);
                Assert.Single(utf16Be);
                Assert.Equal("kapı", utf16Be[0].Target);

                // UTF-32
                var utf32Path = Path.Combine(tempDir, "utf32.txt");
                File.WriteAllText(utf32Path, "city=şehir\n", Encoding.UTF32);
                var utf32 = GlossaryFileParser.ParseFile(utf32Path);
                Assert.Single(utf32);
                Assert.Equal("şehir", utf32[0].Target);

                // Windows-1254 Turkish bytes
                var win1254Path = Path.Combine(tempDir, "win1254.txt");
                var win1254 = Encoding.GetEncoding(1254);
                File.WriteAllBytes(win1254Path, win1254.GetBytes("invoice=fatura ğşıİöüç\r\n"));
                var turkishTerms = GlossaryFileParser.ParseFile(win1254Path);
                Assert.Single(turkishTerms);
                Assert.Equal("fatura ğşıİöüç", turkishTerms[0].Target);

                // .tsv delimiter priority over comma/equals
                var tsvPath = Path.Combine(tempDir, "terms.tsv");
                File.WriteAllText(tsvPath, "a=b,c\tdeğer\n", Encoding.UTF8);
                var tsvTerms = GlossaryFileParser.ParseFile(tsvPath);
                Assert.Single(tsvTerms);
                Assert.Equal("a=b,c", tsvTerms[0].Source);
                Assert.Equal("değer", tsvTerms[0].Target);

                // .csv delimiter priority over equals
                var csvPath = Path.Combine(tempDir, "terms.csv");
                File.WriteAllText(csvPath, "a=b,sonuç\n", Encoding.UTF8);
                var csvTerms = GlossaryFileParser.ParseFile(csvPath);
                Assert.Single(csvTerms);
                Assert.Equal("a=b", csvTerms[0].Source);
                Assert.Equal("sonuç", csvTerms[0].Target);

                // Missing file throws FileNotFoundException
                Assert.Throws<FileNotFoundException>(() => GlossaryFileParser.ParseFile(Path.Combine(tempDir, "missing.csv")));

                // Oversized >10 MB file throws InvalidOperationException
                var oversizedPath = Path.Combine(tempDir, "oversized.txt");
                using (var fs = new FileStream(oversizedPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.SetLength((10L * 1024 * 1024) + 1);
                }

                Assert.Throws<InvalidOperationException>(() => GlossaryFileParser.ParseFile(oversizedPath));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void BatchTranslationCodec_ExtractJsonObject_Handles20000UnbalancedBracesQuickly()
        {
            // 1) Valid JSON object at tail after 20,000 unbalanced '{' braces (enters ExtractJsonObject because '}' exists)
            var validAtTail = new string('{', 20000) + "\"translations\":[]}";
            var stopwatch1 = Stopwatch.StartNew();
            var parsed = BatchTranslationCodec.ParseResponse(validAtTail, 0);
            stopwatch1.Stop();

            Assert.Empty(parsed);
            Assert.True(stopwatch1.ElapsedMilliseconds < 3000, "Valid tail extraction took " + stopwatch1.ElapsedMilliseconds + "ms");

            // 2) Adversarial nested braces with invalid payload throwing FormatException
            var adversarialNested = new string('{', 5000) + "\"translations\":invalid" + new string('}', 5000);
            var stopwatch2 = Stopwatch.StartNew();
            Assert.Throws<FormatException>(() => BatchTranslationCodec.ParseResponse(adversarialNested, 1));
            stopwatch2.Stop();

            Assert.True(stopwatch2.ElapsedMilliseconds < 3000, "Adversarial nested braces took " + stopwatch2.ElapsedMilliseconds + "ms");
        }

        // =========================================================================
        // 4. Ribbon, SettingsViewModel, ProviderSettings, & ValueConverters
        // =========================================================================

        [Fact]
        public void SelectBestSearchResult_AndApplySegmentTranslation_FilterOriginAndResolveOverloadedDoc()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunSelectBestAndOverloadedApplyTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunSelectBestAndOverloadedApplyTest()
        {
            var cleanerType = typeof(PluginRuntimeState).Assembly.GetType("TradosLlmProvider.UI.StudioTranslationCacheCleaner");
            Assert.NotNull(cleanerType);
            var applyMethod = cleanerType.GetMethod("TryApplyLatestActiveSegmentResult", BindingFlags.Static | BindingFlags.Public);
            Assert.NotNull(applyMethod);

            var pair = new LanguagePair("en-US", "tr-TR");
            Segment MakeSeg(string text)
            {
                var s = new Segment(pair.SourceCulture);
                s.Add(text);
                return s;
            }

            // 1) Rejects TM match when LLM fails
            var tmOnlyResults = new SearchResults();
            tmOnlyResults.Add(new SearchResult(new TranslationUnit(MakeSeg("Hello"), MakeSeg("TM Merhaba"))
            {
                Origin = TranslationUnitOrigin.TM,
                OriginSystem = "ProjectTM"
            }));
            var docTm = new OverloadedInternalDocument();
            var wrapperTm = new OverloadedDocWrapper(docTm, new OverloadedSideBySideView(new object(), new OverloadedLookupResults(tmOnlyResults)));
            Assert.False((bool)applyMethod.Invoke(null, new object[] { wrapperTm }));
            Assert.Equal(0, docTm.ThreeParamCalls);
            Assert.Equal(0, docTm.TwoParamCalls);

            // 2) Rejects "DeepL" OriginSystem even if Origin == Nmt
            var deepLResults = new SearchResults();
            deepLResults.Add(new SearchResult(new TranslationUnit(MakeSeg("Hello"), MakeSeg("DeepL Merhaba"))
            {
                Origin = TranslationUnitOrigin.Nmt,
                OriginSystem = "DeepL"
            }));
            var docDeepL = new OverloadedInternalDocument();
            var wrapperDeepL = new OverloadedDocWrapper(docDeepL, new OverloadedSideBySideView(new object(), new OverloadedLookupResults(deepLResults)));
            Assert.False((bool)applyMethod.Invoke(null, new object[] { wrapperDeepL }));
            Assert.Equal(0, docDeepL.ThreeParamCalls);

            // 3) Selects "OpenAI (gpt-6.2-astra)" AND resolves 3-param ApplySegmentTranslation even when 2-param overload also exists
            var mixedResults = new SearchResults();
            mixedResults.Add(new SearchResult(new TranslationUnit(MakeSeg("Hello"), MakeSeg("DeepL Merhaba"))
            {
                Origin = TranslationUnitOrigin.Nmt,
                OriginSystem = "DeepL"
            }));
            mixedResults.Add(new SearchResult(new TranslationUnit(MakeSeg("Hello"), MakeSeg("OpenAI Merhaba"))
            {
                Origin = TranslationUnitOrigin.Nmt,
                OriginSystem = "OpenAI (gpt-6.2-astra)"
            }));
            var targetNode = new object();
            var docOverloaded = new OverloadedInternalDocument();
            var wrapperOverloaded = new OverloadedDocWrapper(docOverloaded, new OverloadedSideBySideView(targetNode, new OverloadedLookupResults(mixedResults)));

            Assert.True((bool)applyMethod.Invoke(null, new object[] { wrapperOverloaded }));
            Assert.Equal(1, docOverloaded.ThreeParamCalls);
            Assert.Equal(0, docOverloaded.TwoParamCalls);
            Assert.Same(targetNode, docOverloaded.LastSegment);
            Assert.Equal("OpenAI Merhaba", docOverloaded.LastResult.MemoryTranslationUnit.TargetSegment.ToPlain());
            Assert.True(docOverloaded.LastClearFlag);
        }

        [Fact]
        public void RetranslateActiveSegmentAction_UpdatesOnUiLanguageChange_AndSwallowsUnhandledExecuteExceptions()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunRetranslateActionUiLanguageAndExceptionSafetyTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunRetranslateActionUiLanguageAndExceptionSafetyTest()
        {
            var action = new RetranslateActiveSegmentAction();
            var originalLang = PluginRuntimeState.ActiveUiLanguage;
            try
            {
                PluginRuntimeState.ActiveUiLanguage = "tr";
                action.Initialize();
                var trText = action.Text;
                var trTooltip = action.ToolTipText;

                PluginRuntimeState.ActiveUiLanguage = "en";
                var enText = action.Text;
                var enTooltip = action.ToolTipText;

                Assert.NotEqual(trText, enText);
                Assert.NotEqual(trTooltip, enTooltip);

                PluginRuntimeState.ActiveUiLanguage = "tr";
                Assert.Equal(trText, action.Text);
                Assert.Equal(trTooltip, action.ToolTipText);

                // Execute() with null Controller must not throw unhandled
                ((Sdl.Desktop.IntegrationApi.Extensions.Internal.IAction)action).Execute();
            }
            finally
            {
                var detach = typeof(RetranslateActiveSegmentAction).GetMethod(
                    "DetachRuntimeState",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                detach?.Invoke(action, null);
                PluginRuntimeState.ActiveUiLanguage = originalLang;
            }
        }

        [Fact]
        public void SettingsViewModel_SwitchingDeepSeekToCustom_DoesNotCopyDeepSeekKeyToCustomSlot()
        {
            var vm = new SettingsViewModel(
                new ProviderSettings { Provider = LlmProviderKind.DeepSeek },
                "sk-deepseek-private-key");

            vm.ProviderKind = LlmProviderKind.Custom;

            Assert.Equal(string.Empty, vm.ApiKey);

            var field = typeof(SettingsViewModel).GetField("_providerApiKeys", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(field);
            var keys = (Dictionary<string, string>)field.GetValue(vm);
            Assert.False(keys.ContainsKey("Custom|https://api.deepseek.com"));
        }

        [Fact]
        public async Task SettingsViewModel_TestConnectionInvalidMaxTokens_FailsValidationWithoutCallingClient()
        {
            var clientCalls = 0;
            var vm = new SettingsViewModel(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                "sk-valid-key",
                null,
                (s, k) => new DisposableFakeChatClient((req, call) =>
                {
                    clientCalls++;
                    return "ok";
                }));

            vm.MaxTokensText = "abc";
            await vm.TestConnectionAsync();

            Assert.Equal(0, clientCalls);
            Assert.False(vm.TestSucceeded);
            Assert.True(vm.HasTestResult);
        }

        [Fact]
        public async Task SettingsViewModel_TestMethodsScrubRawSecretsAndHandleHttpAndTimeoutExceptions()
        {
            const string rawSecret = "sk-super-secret-leak-987654";

            // 1) Generic Exception containing raw secret is scrubbed in TestConnectionAsync, TestActiveProfileAsync, CompareFourProfilesAsync
            var vmGeneric = new SettingsViewModel(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                rawSecret,
                null,
                (s, k) => new DisposableFakeChatClient((req, call) =>
                    throw new InvalidOperationException("Upstream crashed with key " + rawSecret)));
            vmGeneric.ProfileTestInput = "Sample segment text.";

            await vmGeneric.TestConnectionAsync();
            Assert.False(vmGeneric.TestSucceeded);
            Assert.DoesNotContain(rawSecret, vmGeneric.TestResultMessage, StringComparison.Ordinal);

            await vmGeneric.TestActiveProfileAsync();
            Assert.False(string.IsNullOrWhiteSpace(vmGeneric.ProfileTestErrorMessage));
            Assert.DoesNotContain(rawSecret, vmGeneric.ProfileTestErrorMessage, StringComparison.Ordinal);

            await vmGeneric.CompareFourProfilesAsync();
            Assert.False(string.IsNullOrWhiteSpace(vmGeneric.ProfileTestErrorMessage));
            Assert.DoesNotContain(rawSecret, vmGeneric.ProfileTestErrorMessage, StringComparison.Ordinal);

            // 2) HttpRequestException handled cleanly
            var vmHttp = new SettingsViewModel(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                rawSecret,
                null,
                (s, k) => new DisposableFakeChatClient((req, call) =>
                    throw new HttpRequestException("OpenAI API returned HTTP 401: " + rawSecret)));
            vmHttp.ProfileTestInput = "Sample segment text.";

            await vmHttp.TestConnectionAsync();
            Assert.False(vmHttp.TestSucceeded);
            Assert.DoesNotContain(rawSecret, vmHttp.TestResultMessage, StringComparison.Ordinal);

            await vmHttp.TestActiveProfileAsync();
            Assert.False(string.IsNullOrWhiteSpace(vmHttp.ProfileTestErrorMessage));
            Assert.DoesNotContain(rawSecret, vmHttp.ProfileTestErrorMessage, StringComparison.Ordinal);

            await vmHttp.CompareFourProfilesAsync();
            Assert.False(string.IsNullOrWhiteSpace(vmHttp.ProfileTestErrorMessage));
            Assert.DoesNotContain(rawSecret, vmHttp.ProfileTestErrorMessage, StringComparison.Ordinal);

            // 3) TimeoutException handled cleanly
            var vmTimeout = new SettingsViewModel(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                rawSecret,
                null,
                (s, k) => new DisposableFakeChatClient((req, call) =>
                    throw new TimeoutException("Request timed out with " + rawSecret)));
            vmTimeout.ProfileTestInput = "Sample segment text.";

            await vmTimeout.TestConnectionAsync();
            Assert.False(vmTimeout.TestSucceeded);
            Assert.DoesNotContain(rawSecret, vmTimeout.TestResultMessage, StringComparison.Ordinal);

            await vmTimeout.TestActiveProfileAsync();
            Assert.False(string.IsNullOrWhiteSpace(vmTimeout.ProfileTestErrorMessage));
            Assert.DoesNotContain(rawSecret, vmTimeout.ProfileTestErrorMessage, StringComparison.Ordinal);

            await vmTimeout.CompareFourProfilesAsync();
            Assert.False(string.IsNullOrWhiteSpace(vmTimeout.ProfileTestErrorMessage));
            Assert.DoesNotContain(rawSecret, vmTimeout.ProfileTestErrorMessage, StringComparison.Ordinal);
        }

        [Fact]
        public async Task SettingsViewModel_ImportGlossaryFromFileAsync_ImportsTermsAsynchronously()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                var path = Path.Combine(tempDir, "glossary.tsv");
                File.WriteAllText(path, "engine\tmotor\nwheel\ttekerlek\n", Encoding.UTF8);

                var vm = new SettingsViewModel(
                    new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                    "sk-valid");

                await vm.ImportGlossaryFromFileAsync(path);

                Assert.Contains("engine=motor", vm.GlossaryText, StringComparison.Ordinal);
                Assert.Contains("wheel=tekerlek", vm.GlossaryText, StringComparison.Ordinal);
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void ProviderSettings_ObjectInitializerProviderOpenAi_UpdatesModelAndDisableThinking()
        {
            var settings = new ProviderSettings { Provider = LlmProviderKind.OpenAI };

            Assert.Equal("gpt-6.2-astra", settings.Model);
            Assert.False(settings.DisableThinking);
        }

        [Fact]
        public void ValueConverters_ConvertAndConvertBackBehaveAsSpecified()
        {
            var invBool = new InverseBooleanConverter();
            Assert.Equal(false, invBool.Convert(true, typeof(bool), null, CultureInfo.InvariantCulture));
            Assert.Equal(true, invBool.Convert(false, typeof(bool), null, CultureInfo.InvariantCulture));
            Assert.Equal(false, invBool.Convert("not-bool", typeof(bool), null, CultureInfo.InvariantCulture));
            Assert.Equal(true, invBool.ConvertBack(false, typeof(bool), null, CultureInfo.InvariantCulture));

            var invVis = new InverseBooleanToVisibilityConverter();
            Assert.Equal(Visibility.Collapsed, invVis.Convert(true, typeof(Visibility), null, CultureInfo.InvariantCulture));
            Assert.Equal(Visibility.Visible, invVis.Convert(false, typeof(Visibility), null, CultureInfo.InvariantCulture));
            Assert.Equal(true, invVis.ConvertBack(Visibility.Collapsed, typeof(bool), null, CultureInfo.InvariantCulture));
            Assert.Equal(false, invVis.ConvertBack(Visibility.Visible, typeof(bool), null, CultureInfo.InvariantCulture));

            var strVis = new StringToVisibilityConverter();
            Assert.Equal(Visibility.Visible, strVis.Convert("hello", typeof(Visibility), null, CultureInfo.InvariantCulture));
            Assert.Equal(Visibility.Collapsed, strVis.Convert("   ", typeof(Visibility), null, CultureInfo.InvariantCulture));
            Assert.Equal(Visibility.Collapsed, strVis.Convert(null, typeof(Visibility), null, CultureInfo.InvariantCulture));
            Assert.Throws<NotSupportedException>(() => strVis.ConvertBack(Visibility.Visible, typeof(string), null, CultureInfo.InvariantCulture));

            var strBool = new StringToBooleanConverter();
            Assert.Equal(true, strBool.Convert("text", typeof(bool), null, CultureInfo.InvariantCulture));
            Assert.Equal(false, strBool.Convert("", typeof(bool), null, CultureInfo.InvariantCulture));
            Assert.Throws<NotSupportedException>(() => strBool.ConvertBack(true, typeof(string), null, CultureInfo.InvariantCulture));
        }

        [Fact]
        public void LlmTranslationProvider_ImmutabilityUiLanguageEventsRefreshStatusAndOriginSwitching()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunProviderImmutabilityAndLifecycleTests();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunProviderImmutabilityAndLifecycleTests()
        {
            var tempDir = CreateTempDirectory();
            var uiLanguageEvents = 0;
            EventHandler onUiLanguageChanged = (s, e) => Interlocked.Increment(ref uiLanguageEvents);

            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);
                PluginRuntimeState.UiLanguageChanged += onUiLanguageChanged;

                // 1) Mutating provider.Settings.Model does NOT mutate subsequent provider.Settings.Model
                PluginRuntimeState.ActiveUiLanguage = "tr";
                uiLanguageEvents = 0;

                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.OpenAI,
                        Model = "gpt-6.2-astra",
                        UiLanguage = "en"
                    },
                    "sk-initial");

                Assert.Equal(1, uiLanguageEvents);
                Assert.Equal("en", PluginRuntimeState.ActiveUiLanguage);

                var leaked = provider.Settings;
                leaked.Model = "mutated";
                Assert.Equal("gpt-6.2-astra", provider.Settings.Model);

                // 2) LoadState raises PluginRuntimeState.UiLanguageChanged when language changes
                var turkishState = new ProviderSettings
                {
                    Provider = LlmProviderKind.OpenAI,
                    Model = "gpt-6.2-astra",
                    UiLanguage = "tr"
                }.SerializeState();
                provider.LoadState(turkishState);

                Assert.Equal(2, uiLanguageEvents);
                Assert.Equal("tr", PluginRuntimeState.ActiveUiLanguage);

                // 3) RefreshStatusInfo() picks up newly approved custom endpoint trust & saved DPAPI key
                var factory = new LlmTranslationProviderFactory();
                var customUri = new Uri("tradosllm://custom");
                var originA = "https://origin-a.example.com/v1/chat/completions";
                var originB = "https://origin-b.example.com/v1/chat/completions";

                var stateA = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = originA,
                    Model = "model-a"
                }.SerializeState();

                var customProvider = (LlmTranslationProvider)factory.CreateTranslationProvider(
                    customUri,
                    stateA,
                    new InMemoryCredentialStore());
                Assert.False(customProvider.StatusInfo.Available);

                DpapiSecretStore.ApproveCustomEndpoint(originA, null);
                DpapiSecretStore.SaveApiKey(customUri, null, "sk-origin-a-key", originA);

                customProvider.RefreshStatusInfo();
                Assert.True(customProvider.StatusInfo.Available);

                var apiKeyProp = typeof(LlmTranslationProvider).GetProperty("ApiKey", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(apiKeyProp);
                Assert.Equal("sk-origin-a-key", (string)apiKeyProp.GetValue(customProvider));

                // 4) LoadState switching between two approved custom origins loads the second origin's DPAPI key
                DpapiSecretStore.ApproveCustomEndpoint(originB, null);
                DpapiSecretStore.SaveApiKey(customUri, null, "sk-origin-b-key", originB);

                var stateB = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = originB,
                    Model = "model-b"
                }.SerializeState();

                customProvider.LoadState(stateB);
                Assert.True(customProvider.StatusInfo.Available);
                Assert.Equal("sk-origin-b-key", (string)apiKeyProp.GetValue(customProvider));
            }
            finally
            {
                PluginRuntimeState.UiLanguageChanged -= onUiLanguageChanged;
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public async Task SettingsViewModel_SwitchingUiLanguageClearsStaleMessages_AndInFlightApiKeyMutationStillScrubsTestedKey()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                // 1) Switching UiLanguage clears stale TestResultMessage, ProfileTestErrorMessage, and GlossaryImportMessage
                var vm = new SettingsViewModel(
                    new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                    "sk-valid-key",
                    null,
                    (s, k) => new DisposableFakeChatClient((req, call) =>
                        throw new InvalidOperationException("Simulated failure")));

                await vm.TestConnectionAsync();
                vm.ProfileTestInput = "Sample text";
                await vm.TestActiveProfileAsync();
                vm.ImportGlossaryFromFile(Path.Combine(tempDir, "does-not-exist.csv"));

                Assert.False(string.IsNullOrEmpty(vm.TestResultMessage));
                Assert.False(string.IsNullOrEmpty(vm.ProfileTestErrorMessage));
                Assert.False(string.IsNullOrEmpty(vm.GlossaryImportMessage));

                vm.UiLanguage = "tr";

                Assert.Equal(string.Empty, vm.TestResultMessage);
                Assert.False(vm.HasTestResult);
                Assert.Equal(string.Empty, vm.ProfileTestErrorMessage);
                Assert.Equal(string.Empty, vm.GlossaryImportMessage);

                // 2) Mutating ApiKey while TestConnectionAsync is in-flight still scrubs the originally sent testedApiKey
                const string originalSecret = "custom-opaque-secret-xyz987";
                var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

                var vmInFlight = new SettingsViewModel(
                    new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                    originalSecret,
                    null,
                    (s, k) => new AsyncFakeChatClient(async (req, ct) =>
                    {
                        started.TrySetResult(true);
                        await release.Task.ConfigureAwait(false);
                        throw new InvalidOperationException("Failure echoing " + originalSecret);
                    }));

                var testTask = vmInFlight.TestConnectionAsync();
                await started.Task;
                vmInFlight.ApiKey = "completely-different-key";
                release.TrySetResult(true);
                await testTask;

                Assert.False(vmInFlight.TestSucceeded);
                Assert.DoesNotContain(originalSecret, vmInFlight.TestResultMessage, StringComparison.Ordinal);
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void SettingsView_ShouldDeferEscapeAndEnterToFocusedControl_HandlesWpfControlsAccurately()
        {
            var deferEscape = typeof(SettingsView).GetMethod(
                "ShouldDeferEscapeToFocusedControl",
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(DependencyObject) },
                null);
            var deferEnter = typeof(SettingsView).GetMethod(
                "ShouldDeferEnterToFocusedControl",
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(DependencyObject) },
                null);

            Assert.NotNull(deferEscape);
            Assert.NotNull(deferEnter);

            RunOnStaThread(() =>
            {
                var singleLineTextBox = new TextBox { AcceptsReturn = false };
                var multiLineTextBox = new TextBox { AcceptsReturn = true };
                var button = new Button();
                var closedCombo = new ComboBox { IsDropDownOpen = false };
                var comboItem = new ComboBoxItem();
                var comboItemChild = new TextBlock { Text = "Item" };
                comboItem.Content = comboItemChild;

                // Escape
                Assert.False((bool)deferEscape.Invoke(null, new object[] { null }));
                Assert.False((bool)deferEscape.Invoke(null, new object[] { singleLineTextBox }));
                Assert.False((bool)deferEscape.Invoke(null, new object[] { closedCombo }));
                Assert.True((bool)deferEscape.Invoke(null, new object[] { comboItem }));
                Assert.True((bool)deferEscape.Invoke(null, new object[] { comboItemChild }));

                // Enter
                Assert.False((bool)deferEnter.Invoke(null, new object[] { null }));
                Assert.False((bool)deferEnter.Invoke(null, new object[] { singleLineTextBox }));
                Assert.False((bool)deferEnter.Invoke(null, new object[] { closedCombo }));
                Assert.True((bool)deferEnter.Invoke(null, new object[] { multiLineTextBox }));
                Assert.True((bool)deferEnter.Invoke(null, new object[] { button }));
                Assert.True((bool)deferEnter.Invoke(null, new object[] { comboItem }));
                Assert.True((bool)deferEnter.Invoke(null, new object[] { comboItemChild }));
            });
        }

        [Fact]
        public void QualityEdgeCases_CjkGlossarySoftHyphenPrefixPreservationAndOversizedGlossaryFile()
        {
            // 1) GlossaryFormatter CJK substring matching & soft-hyphen \u00AD normalization
            var terms = new[]
            {
                new GlossaryTerm("翻訳", "translation"),
                new GlossaryTerm("software", "yazılım")
            };

            var cjkMatched = GlossaryFormatter.FormatForText(terms, "自動翻訳システム", "Japanese");
            Assert.Contains("翻訳 => translation", cjkMatched, StringComparison.Ordinal);

            var softHyphenMatched = GlossaryFormatter.FormatForText(terms, "Modern soft\u00ADware engineering", "English");
            Assert.Contains("software => yazılım", softHyphenMatched, StringComparison.Ordinal);

            // 2) TranslationOutputCleaner preserves "Translation: " when source also starts with "Translation: "
            var preserved = TranslationOutputCleaner.Clean("Translation: Merhaba dünya", "Translation: Hello world");
            Assert.Equal("Translation: Merhaba dünya", preserved);

            var stripped = TranslationOutputCleaner.Clean("Translation: Merhaba dünya", "Hello world");
            Assert.Equal("Merhaba dünya", stripped);

            // 3) GlossaryFileParser.ParseFile stream-bounded >10 MB rejection
            var tempDir = CreateTempDirectory();
            try
            {
                var overLimitPath = Path.Combine(tempDir, "over-10mb.csv");
                using (var fs = new FileStream(overLimitPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    fs.SetLength((10L * 1024 * 1024) + 16);
                }

                Assert.Throws<InvalidOperationException>(() => GlossaryFileParser.ParseFile(overLimitPath));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void LlmTranslationProviderFactory_GetTranslationProviderInfo_ReturnsMachineTranslationAndRejectsInvalidUri()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunGetTranslationProviderInfoTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunGetTranslationProviderInfoTest()
        {
            var factory = new LlmTranslationProviderFactory();
            var info = factory.GetTranslationProviderInfo(new Uri("tradosllm://openai"), string.Empty);

            Assert.Equal(TranslationMethod.MachineTranslation, info.TranslationMethod);
            Assert.Contains("OpenAI", info.Name, StringComparison.OrdinalIgnoreCase);

            Assert.Throws<ArgumentException>(() =>
                factory.GetTranslationProviderInfo(new Uri("https://example.com/not-tradosllm"), string.Empty));
        }

        // =========================================================================
        // Test Helpers
        // =========================================================================

        private static ChatTranslationRequest CreateSimpleRequest()
        {
            return new ChatTranslationRequest
            {
                SourceText = "Hello",
                SourceLanguage = "English",
                TargetLanguage = "Turkish",
                SystemPrompt = "Translate only."
            };
        }

        private static string CreateTempDirectory()
        {
            var dir = Path.Combine(Path.GetTempPath(), "trados-llm-audit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void DeleteDirectoryQuietly(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch
            {
            }
        }

        private sealed class UnknownLengthChunkedContent : HttpContent
        {
            private readonly byte[] _data;

            public UnknownLengthChunkedContent(byte[] data)
            {
                _data = data;
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                return stream.WriteAsync(_data, 0, _data.Length);
            }

            protected override bool TryComputeLength(out long length)
            {
                length = -1;
                return false;
            }

            protected override Task<Stream> CreateContentReadStreamAsync()
            {
                return Task.FromResult<Stream>(new MemoryStream(_data, writable: false));
            }
        }

        private sealed class StallingStreamContent : HttpContent
        {
            private readonly TimeSpan _stallDuration;

            public StallingStreamContent(TimeSpan stallDuration)
            {
                _stallDuration = stallDuration;
            }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext context)
            {
                return Task.CompletedTask;
            }

            protected override bool TryComputeLength(out long length)
            {
                length = -1;
                return false;
            }

            protected override Task<Stream> CreateContentReadStreamAsync()
            {
                return Task.FromResult<Stream>(new StallingReadStream(_stallDuration));
            }
        }

        private sealed class StallingReadStream : Stream
        {
            private readonly TimeSpan _stallDuration;

            public StallingReadStream(TimeSpan stallDuration)
            {
                _stallDuration = stallDuration;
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

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                await Task.Delay(_stallDuration, cancellationToken).ConfigureAwait(false);
                return 0;
            }
        }

        private sealed class RawHttpResponseLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly string _statusAndHeaders;
            private readonly string _body;
            private readonly TimeSpan _delay;
            private readonly Task _acceptLoop;

            public RawHttpResponseLoopbackServer(string statusAndHeaders, string body, TimeSpan delay)
            {
                _statusAndHeaders = statusAndHeaders;
                _body = body;
                _delay = delay;
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/v1";
                _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            }

            public string BaseUrl { get; }

            private async Task AcceptLoopAsync(CancellationToken ct)
            {
                while (!ct.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }

                    using (client)
                    using (var stream = client.GetStream())
                    {
                        var buf = new byte[4096];
                        try
                        {
                            using (var rawBytes = new MemoryStream())
                            {
                                var headerEndIndex = -1;
                                while (headerEndIndex < 0)
                                {
                                    var read = await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
                                    if (read <= 0)
                                    {
                                        break;
                                    }

                                    rawBytes.Write(buf, 0, read);
                                    headerEndIndex = FindHttpHeaderTerminator(rawBytes.GetBuffer(), (int)rawBytes.Length);
                                }

                                if (headerEndIndex >= 0)
                                {
                                    var headerText = Encoding.ASCII.GetString(rawBytes.GetBuffer(), 0, headerEndIndex);
                                    var contentLength = ParseHttpContentLength(headerText);
                                    var bodyStartIndex = headerEndIndex + 4;
                                    var bodyBytesRead = (int)rawBytes.Length - bodyStartIndex;
                                    while (bodyBytesRead < contentLength)
                                    {
                                        var remaining = contentLength - bodyBytesRead;
                                        var read = await stream.ReadAsync(buf, 0, Math.Min(buf.Length, remaining), ct).ConfigureAwait(false);
                                        if (read <= 0)
                                        {
                                            break;
                                        }

                                        bodyBytesRead += read;
                                    }
                                }
                            }

                            if (_delay > TimeSpan.Zero)
                            {
                                await Task.Delay(_delay, ct).ConfigureAwait(false);
                            }

                            var bodyBytes = Encoding.UTF8.GetBytes(_body);
                            var headers = _statusAndHeaders +
                                          "Content-Length: " + bodyBytes.Length + "\r\n" +
                                          "Connection: close\r\n\r\n";
                            var headerBytes = Encoding.ASCII.GetBytes(headers);
                            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct).ConfigureAwait(false);
                            await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length, ct).ConfigureAwait(false);
                            await stream.FlushAsync(ct).ConfigureAwait(false);
                        }
                        catch
                        {
                        }
                    }
                }
            }

            private static int FindHttpHeaderTerminator(byte[] data, int length)
            {
                for (var i = 0; i <= length - 4; i++)
                {
                    if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                    {
                        return i;
                    }
                }

                return -1;
            }

            private static int ParseHttpContentLength(string headers)
            {
                var lines = headers.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 1; i < lines.Length; i++)
                {
                    var colon = lines[i].IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    var name = lines[i].Substring(0, colon).Trim();
                    if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(lines[i].Substring(colon + 1).Trim(), out var length) &&
                        length > 0)
                    {
                        return length;
                    }
                }

                return 0;
            }

            public void Dispose()
            {
                _cts.Cancel();
                try { _listener.Stop(); } catch { }
                try { _acceptLoop.Wait(TimeSpan.FromSeconds(2)); } catch { }
                _cts.Dispose();
            }
        }

        private static void RunOnStaThread(System.Action action)
        {
            Exception caught = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
                finally
                {
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(15)))
            {
                throw new TimeoutException("STA UI test thread timed out.");
            }

            if (caught != null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(caught).Throw();
            }
        }

        private sealed class AsyncFakeChatClient : IDisposableChatTranslationClient
        {
            private readonly Func<ChatTranslationRequest, CancellationToken, Task<ChatTranslationResponse>> _handler;

            public AsyncFakeChatClient(Func<ChatTranslationRequest, CancellationToken, Task<ChatTranslationResponse>> handler)
            {
                _handler = handler;
            }

            public Task<ChatTranslationResponse> TranslateAsync(ChatTranslationRequest request, CancellationToken cancellationToken)
            {
                return _handler(request, cancellationToken);
            }

            public void Dispose()
            {
            }
        }

        private sealed class DisposableFakeChatClient : IDisposableChatTranslationClient
        {
            private readonly Func<ChatTranslationRequest, int, string> _handler;
            private int _calls;

            public DisposableFakeChatClient(Func<ChatTranslationRequest, int, string> handler)
            {
                _handler = handler;
            }

            public Task<ChatTranslationResponse> TranslateAsync(ChatTranslationRequest request, CancellationToken cancellationToken)
            {
                var call = Interlocked.Increment(ref _calls);
                var text = _handler(request, call);
                return Task.FromResult(new ChatTranslationResponse
                {
                    TranslatedText = text,
                    Model = "fake-model"
                });
            }

            public void Dispose()
            {
            }
        }

        private sealed class OverloadedDocWrapper
        {
            private readonly OverloadedSideBySideView _sideBySideView;

            public OverloadedDocWrapper(OverloadedInternalDocument internalDocument, OverloadedSideBySideView sideBySideView)
            {
                InternalDocument = internalDocument;
                _sideBySideView = sideBySideView;
            }

            private OverloadedInternalDocument InternalDocument { get; }
        }

        private sealed class OverloadedSideBySideView
        {
            public OverloadedSideBySideView(object activeTargetSegment, OverloadedLookupResults activeSegmentTranslationResults)
            {
                ActiveTargetSegment = activeTargetSegment;
                ActiveSegmentTranslationResults = activeSegmentTranslationResults;
            }

            public object ActiveTargetSegment { get; }

            public OverloadedLookupResults ActiveSegmentTranslationResults { get; }
        }

        private sealed class OverloadedLookupResults
        {
            public OverloadedLookupResults(SearchResults lookupResults)
            {
                LookupResults = lookupResults;
            }

            public SearchResults LookupResults { get; }
        }

        private sealed class OverloadedInternalDocument
        {
            public int TwoParamCalls { get; private set; }
            public int ThreeParamCalls { get; private set; }
            public object LastSegment { get; private set; }
            public SearchResult LastResult { get; private set; }
            public bool LastClearFlag { get; private set; }

            public void ApplySegmentTranslation(object segment, SearchResult searchResult)
            {
                TwoParamCalls++;
                LastSegment = segment;
                LastResult = searchResult;
            }

            public void ApplySegmentTranslation(object segment, SearchResult searchResult, bool clearSegment)
            {
                ThreeParamCalls++;
                LastSegment = segment;
                LastResult = searchResult;
                LastClearFlag = clearSegment;
            }
        }

        private sealed class InMemoryCredentialStore : ITranslationProviderCredentialStore
        {
            private readonly Dictionary<string, TranslationProviderCredential> _store =
                new Dictionary<string, TranslationProviderCredential>(StringComparer.OrdinalIgnoreCase);

            public void AddCredential(Uri uri, TranslationProviderCredential credential)
            {
                _store[uri.AbsoluteUri] = credential;
            }

            public void Clear()
            {
                _store.Clear();
            }

            public TranslationProviderCredential GetCredential(Uri uri)
            {
                return _store.TryGetValue(uri.AbsoluteUri, out var credential) ? credential : null;
            }

            public void RemoveCredential(Uri uri)
            {
                _store.Remove(uri.AbsoluteUri);
            }
        }

        private sealed class RedirectLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly Task _acceptLoop;
            private int _requestCount;

            public RedirectLoopbackServer()
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/start";
                _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            }

            public string BaseUrl { get; }

            public int RequestCount => Volatile.Read(ref _requestCount);

            private async Task AcceptLoopAsync(CancellationToken ct)
            {
                while (!ct.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }

                    try
                    {
                        using (client)
                        using (var stream = client.GetStream())
                        {
                            Interlocked.Increment(ref _requestCount);
                            var buf = new byte[1024];
                            await stream.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false);
                            var resp =
                                "HTTP/1.1 302 Found\r\n" +
                                "Location: http://127.0.0.1:1/redirected\r\n" +
                                "Content-Length: 0\r\n" +
                                "Connection: close\r\n\r\n";
                            var bytes = Encoding.ASCII.GetBytes(resp);
                            await stream.WriteAsync(bytes, 0, bytes.Length, ct).ConfigureAwait(false);
                            await stream.FlushAsync(ct).ConfigureAwait(false);
                        }
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                    }
                }
            }

            public void Dispose()
            {
                _cts.Cancel();
                try { _listener.Stop(); } catch { }
                try { _acceptLoop.Wait(TimeSpan.FromSeconds(2)); } catch { }
                _cts.Dispose();
            }
        }

        private sealed class FlexibleOpenAiLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly Func<string, string> _responseFactory;
            private readonly Task _acceptLoop;
            private int _requestCount;

            public FlexibleOpenAiLoopbackServer(Func<string, string> responseFactory)
            {
                _responseFactory = responseFactory;
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/v1";
                _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            }

            public string BaseUrl { get; }

            public int RequestCount => Volatile.Read(ref _requestCount);

            private async Task AcceptLoopAsync(CancellationToken ct)
            {
                while (!ct.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }

                    try
                    {
                        using (client)
                        using (var stream = client.GetStream())
                        using (var rawBytes = new MemoryStream())
                        {
                            Interlocked.Increment(ref _requestCount);

                            var buffer = new byte[4096];
                            var headerEndIndex = -1;
                            while (headerEndIndex < 0)
                            {
                                var read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                                if (read <= 0)
                                {
                                    break;
                                }

                                rawBytes.Write(buffer, 0, read);
                                headerEndIndex = FindHeaderTerminator(rawBytes.GetBuffer(), (int)rawBytes.Length);
                            }

                            var requestBody = string.Empty;
                            if (headerEndIndex >= 0)
                            {
                                var headerText = Encoding.ASCII.GetString(rawBytes.GetBuffer(), 0, headerEndIndex);
                                var contentLength = ParseContentLength(headerText);
                                var bodyStartIndex = headerEndIndex + 4;
                                var bodyBytesRead = (int)rawBytes.Length - bodyStartIndex;
                                while (bodyBytesRead < contentLength)
                                {
                                    var remaining = contentLength - bodyBytesRead;
                                    var read = await stream.ReadAsync(buffer, 0, Math.Min(buffer.Length, remaining), ct).ConfigureAwait(false);
                                    if (read <= 0)
                                    {
                                        break;
                                    }

                                    rawBytes.Write(buffer, 0, read);
                                    bodyBytesRead += read;
                                }

                                if (contentLength > 0 && rawBytes.Length >= bodyStartIndex + contentLength)
                                {
                                    requestBody = Encoding.UTF8.GetString(rawBytes.GetBuffer(), bodyStartIndex, contentLength);
                                }
                            }

                            var responseBody = _responseFactory(requestBody);
                            var bodyBytes = Encoding.UTF8.GetBytes(responseBody);
                            var responseHeaders =
                                "HTTP/1.1 200 OK\r\n" +
                                "Content-Type: application/json; charset=utf-8\r\n" +
                                "Content-Length: " + bodyBytes.Length + "\r\n" +
                                "Connection: close\r\n\r\n";
                            var headerBytes = Encoding.ASCII.GetBytes(responseHeaders);
                            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct).ConfigureAwait(false);
                            await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length, ct).ConfigureAwait(false);
                            await stream.FlushAsync(ct).ConfigureAwait(false);
                        }
                    }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    {
                    }
                }
            }

            private static int FindHeaderTerminator(byte[] data, int length)
            {
                for (var i = 0; i <= length - 4; i++)
                {
                    if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                    {
                        return i;
                    }
                }

                return -1;
            }

            private static int ParseContentLength(string headers)
            {
                var lines = headers.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 1; i < lines.Length; i++)
                {
                    var colon = lines[i].IndexOf(':');
                    if (colon <= 0)
                    {
                        continue;
                    }

                    var name = lines[i].Substring(0, colon).Trim();
                    if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(lines[i].Substring(colon + 1).Trim(), out var length) &&
                        length > 0)
                    {
                        return length;
                    }
                }

                return 0;
            }

            public void Dispose()
            {
                _cts.Cancel();
                try { _listener.Stop(); } catch { }
                try { _acceptLoop.Wait(TimeSpan.FromSeconds(2)); } catch { }
                _cts.Dispose();
            }
        }
    }
}
