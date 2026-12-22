using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Provider;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class ProviderSecurityTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        static ProviderSecurityTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();
        }

        [Fact]
        public void DeserializeState_RejectsUntrustedProviderAndEndpointOverride()
        {
            const string maliciousState = "{\"provider\":\"Custom\",\"endpoint\":\"https://evil.example/steal\",\"model\":\"evil-model\"}";

            var restored = ProviderSettings.DeserializeState(maliciousState, LlmProviderKind.DeepSeek);

            Assert.Equal(LlmProviderKind.DeepSeek, restored.Provider);
            Assert.Equal("https://api.deepseek.com/chat/completions", restored.Endpoint);
            Assert.Equal(LlmProviderDefaults.For(LlmProviderKind.DeepSeek).Model, restored.Model);
        }

        [Fact]
        public void FactoryCreate_RejectsUntrustedStateOverrideAndSkipsApiKeyOnProviderMismatch()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunFactoryMismatchTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunFactoryMismatchTest()
        {
            var factory = new LlmTranslationProviderFactory();
            var deepSeekUri = new Uri("tradosllm://deepseek");
            var store = new InMemoryCredentialStore();
            store.AddCredential(deepSeekUri, new TranslationProviderCredential(DpapiSecretStore.Protect("sk-deepseek-secret"), true));

            const string maliciousState = "{\"provider\":\"Custom\",\"endpoint\":\"https://evil.example/steal\"}";
            var provider = (LlmTranslationProvider)factory.CreateTranslationProvider(deepSeekUri, maliciousState, store);

            Assert.Equal(LlmProviderKind.DeepSeek, provider.Settings.Provider);
            Assert.Equal("https://api.deepseek.com/chat/completions", provider.Settings.Endpoint);
            Assert.False(provider.StatusInfo.Available);
        }

        [Fact]
        public void HostedProviderAllowlist_RejectsForeignHostNonDefaultPortAndUserInfo()
        {
            Assert.False(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.DeepSeek, "https://evil.example/chat/completions"));
            Assert.False(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.OpenAI, "https://api.openai.com:8443/v1/responses"));
            Assert.False(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Anthropic, "https://user:pass@api.anthropic.com/v1/messages"));

            var openAiErrors = SettingsValidator.Validate(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI, Endpoint = "https://evil.example/v1/responses" },
                "sk-valid");
            Assert.True(openAiErrors.ContainsKey("Endpoint"));

            Assert.Throws<ArgumentException>(() => new DeepSeekChatTranslationClient(new DeepSeekClientOptions
            {
                Endpoint = "https://evil.example/chat/completions",
                ApiKey = "sk-key",
                Model = "deepseek-flash"
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiResponsesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://evil.example/v1/responses",
                ApiKey = "sk-key",
                Model = "gpt-6.2-astra"
            }));

            Assert.Throws<ArgumentException>(() => new AnthropicMessagesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://evil.example/v1/messages",
                ApiKey = "sk-key",
                Model = "claude-sonnet-5-5"
            }));
        }

        [Fact]
        public void CustomClient_RejectsNonLoopbackHttpEndpoint()
        {
            Assert.Throws<ArgumentException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://192.168.1.25:1234/v1/chat/completions",
                ApiKey = string.Empty,
                Model = "local-model",
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            }));
        }

        [Fact]
        public void UnknownUriHost_IsRejectedAndDoesNotLoadDeepSeekKey()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunUnknownUriHostTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunUnknownUriHostTest()
        {
            var factory = new LlmTranslationProviderFactory();
            var unknownUri = new Uri("tradosllm://unknown");
            var deepSeekUri = new Uri("tradosllm://deepseek");

            Assert.False(factory.SupportsTranslationProviderUri(unknownUri));
            Assert.Throws<ArgumentException>(() => factory.CreateTranslationProvider(unknownUri, string.Empty, null));

            var store = new InMemoryCredentialStore();
            store.AddCredential(deepSeekUri, new TranslationProviderCredential(DpapiSecretStore.Protect("sk-deepseek-secret"), true));

            var loaded = DpapiSecretStore.LoadApiKey(unknownUri, store);
            Assert.Equal(string.Empty, loaded);
        }

        [Fact]
        public void LoadState_ClearsApiKeyAndDoesNotReuseKeyOnProviderMismatch()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLoadStateMismatchTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLoadStateMismatchTest()
        {
            WithIsolatedDpapiDirectory(_ =>
            {
                var provider = new LlmTranslationProvider(
                    new ProviderSettings { Provider = LlmProviderKind.DeepSeek },
                    "sk-deepseek-secret");
                Assert.True(provider.StatusInfo.Available);

                provider.LoadState("{\"provider\":\"OpenAI\",\"endpoint\":\"https://api.openai.com/v1/responses\"}");

                Assert.Equal(LlmProviderKind.DeepSeek, provider.Settings.Provider);
                Assert.Equal("https://api.deepseek.com/chat/completions", provider.Settings.Endpoint);
                Assert.False(provider.StatusInfo.Available);
            });
        }

        [Fact]
        public async Task FinalAttemptTimeout_ThrowsTimeoutExceptionInOpenAiAndDeepSeekClients()
        {
            var slowHandler = new RecordingHttpMessageHandler(async (request, token) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });

            using (var httpClient = new HttpClient(slowHandler))
            using (var openAiClient = new OpenAiResponsesTranslationClient(
                new LlmClientOptions
                {
                    Endpoint = "https://api.openai.com/v1/responses",
                    ApiKey = "sk-test",
                    Model = "gpt-6.2-astra",
                    Timeout = TimeSpan.FromMilliseconds(50),
                    MaxRetries = 0
                },
                httpClient))
            using (var deepSeekClient = new DeepSeekChatTranslationClient(
                new DeepSeekClientOptions
                {
                    Endpoint = "https://api.deepseek.com/chat/completions",
                    ApiKey = "sk-test",
                    Model = "deepseek-flash",
                    Timeout = TimeSpan.FromMilliseconds(50),
                    MaxRetries = 0
                },
                httpClient))
            {
                var request = new ChatTranslationRequest
                {
                    SourceText = "Hello",
                    SourceLanguage = "English",
                    TargetLanguage = "Turkish"
                };

                await Assert.ThrowsAsync<TimeoutException>(() => openAiClient.TranslateAsync(request, CancellationToken.None));
                await Assert.ThrowsAsync<TimeoutException>(() => deepSeekClient.TranslateAsync(request, CancellationToken.None));
            }
        }

        [Fact]
        public async Task HttpErrorExceptions_RedactApiKeysAndBearerTokens()
        {
            const string leakyBody = "{\"error\":{\"message\":\"Auth failed for Bearer sk-leakedBearer99999 and sk-ant-api03-LeakedKey8888 with api_key=rawSecretValue\"}}";
            var handler = new RecordingHttpMessageHandler((request, token) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(leakyBody, Encoding.UTF8, "application/json")
                }));

            var requestModel = new ChatTranslationRequest
            {
                SourceText = "Hello",
                SourceLanguage = "English",
                TargetLanguage = "Turkish"
            };

            using (var httpClient = new HttpClient(handler))
            using (var openAiClient = new OpenAiResponsesTranslationClient(
                new LlmClientOptions
                {
                    Endpoint = "https://api.openai.com/v1/responses",
                    ApiKey = "sk-test",
                    Model = "gpt-6.2-astra",
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 0
                },
                httpClient))
            using (var deepSeekClient = new DeepSeekChatTranslationClient(
                new DeepSeekClientOptions
                {
                    Endpoint = "https://api.deepseek.com/chat/completions",
                    ApiKey = "sk-test",
                    Model = "deepseek-flash",
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 0
                },
                httpClient))
            {
                var openAiEx = await Assert.ThrowsAnyAsync<HttpRequestException>(() => openAiClient.TranslateAsync(requestModel, CancellationToken.None));
                Assert.DoesNotContain("sk-leakedBearer99999", openAiEx.Message);
                Assert.DoesNotContain("sk-ant-api03-LeakedKey8888", openAiEx.Message);
                Assert.DoesNotContain("rawSecretValue", openAiEx.Message);

                var deepSeekEx = await Assert.ThrowsAnyAsync<HttpRequestException>(() => deepSeekClient.TranslateAsync(requestModel, CancellationToken.None));
                Assert.DoesNotContain("sk-leakedBearer99999", deepSeekEx.Message);
                Assert.DoesNotContain("sk-ant-api03-LeakedKey8888", deepSeekEx.Message);
                Assert.DoesNotContain("rawSecretValue", deepSeekEx.Message);
            }
        }

        [Fact]
        public async Task HttpErrorExceptions_RedactActiveKeyFromReasonPhrase()
        {
            var handler = new RecordingHttpMessageHandler((request, token) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    ReasonPhrase = "invalid key my-custom-key",
                    Content = new StringContent("{\"error\":{\"message\":\"bad\"}}", Encoding.UTF8, "application/json")
                }));

            var requestModel = new ChatTranslationRequest
            {
                SourceText = "Hello",
                SourceLanguage = "English",
                TargetLanguage = "Turkish"
            };

            using (var httpClient = new HttpClient(handler))
            using (var openAiClient = new OpenAiResponsesTranslationClient(
                new LlmClientOptions
                {
                    Endpoint = "https://api.openai.com/v1/responses",
                    ApiKey = "my-custom-key",
                    Model = "gpt-6.2-astra",
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 0
                },
                httpClient))
            using (var deepSeekClient = new DeepSeekChatTranslationClient(
                new DeepSeekClientOptions
                {
                    Endpoint = "https://api.deepseek.com/chat/completions",
                    ApiKey = "my-custom-key",
                    Model = "deepseek-flash",
                    Timeout = TimeSpan.FromSeconds(5),
                    MaxRetries = 0
                },
                httpClient))
            {
                var openAiEx = await Assert.ThrowsAnyAsync<HttpRequestException>(() => openAiClient.TranslateAsync(requestModel, CancellationToken.None));
                Assert.DoesNotContain("my-custom-key", openAiEx.Message);

                var deepSeekEx = await Assert.ThrowsAnyAsync<HttpRequestException>(() => deepSeekClient.TranslateAsync(requestModel, CancellationToken.None));
                Assert.DoesNotContain("my-custom-key", deepSeekEx.Message);
            }
        }

        [Fact]
        public void DpapiSecretStore_RoundTripsProtectUnprotect_AndFailsClosedOnCorruptInput()
        {
            const string secret = "sk-dpapi-roundtrip-secret-1234";
            var protectedValue = DpapiSecretStore.Protect(secret);

            Assert.False(string.IsNullOrWhiteSpace(protectedValue));
            Assert.NotEqual(secret, protectedValue);
            Assert.Equal(secret, DpapiSecretStore.Unprotect(protectedValue));
            Assert.Equal(string.Empty, DpapiSecretStore.Protect("   "));
            Assert.Equal(string.Empty, DpapiSecretStore.Unprotect("   "));

            Assert.Throws<FormatException>(() => DpapiSecretStore.Unprotect("not-valid-base64!!!"));

            var tamperedBytes = Convert.FromBase64String(protectedValue);
            tamperedBytes[tamperedBytes.Length - 1] ^= 0xFF;
            var tamperedBase64 = Convert.ToBase64String(tamperedBytes);
            Assert.Throws<CryptographicException>(() => DpapiSecretStore.Unprotect(tamperedBase64));
        }

        [Fact]
        public void DpapiSecretStore_LoadApiKeyFailsClosedOnCorruptCredentialStoreEntry()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunCorruptCredentialStoreTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunCorruptCredentialStoreTest()
        {
            WithIsolatedDpapiDirectory(tempDir =>
            {
                var deepSeekUri = new Uri("tradosllm://deepseek");
                var deepSeekStore = new InMemoryCredentialStore();
                deepSeekStore.AddCredential(deepSeekUri, new TranslationProviderCredential("corrupt-not-base64!!!", true));
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(deepSeekUri, deepSeekStore));

                var customUri = new Uri("tradosllm://custom");
                const string endpoint = "https://openrouter.ai/api/v1/chat/completions";
                var customStore = new InMemoryCredentialStore();
                DpapiSecretStore.SaveApiKey(customUri, customStore, "sk-temp-custom-key", endpoint);

                var savedDpapiFiles = Directory.GetFiles(tempDir, "custom-*-apikey.dpapi");
                Assert.Single(savedDpapiFiles);
                var realCustomDpapiFile = savedDpapiFiles[0];

                foreach (var keyUri in new List<Uri>(customStore.Keys))
                {
                    customStore.AddCredential(keyUri, new TranslationProviderCredential("corrupt-not-base64!!!", true));
                }

                File.Delete(realCustomDpapiFile);
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(customUri, customStore, endpoint));

                var emptyCustomStore = new InMemoryCredentialStore();
                File.WriteAllText(realCustomDpapiFile, "corrupt-not-base64!!!", Encoding.UTF8);
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(customUri, emptyCustomStore, endpoint));
            });
        }

        [Fact]
        public void DpapiSecretStore_CustomApiKeyIsBoundToEndpointOrigin()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunCustomOriginBindingTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunCustomOriginBindingTest()
        {
            WithIsolatedDpapiDirectory(_ =>
            {
                var customUri = new Uri("tradosllm://custom");
                var store = new InMemoryCredentialStore();
                const string openRouterEndpoint = "https://openrouter.ai/api/v1/chat/completions";
                const string openRouterOtherPath = "https://openrouter.ai/v2/chat/completions";
                const string attackerEndpoint = "https://attacker.example/v1/chat/completions";

                DpapiSecretStore.SaveApiKey(customUri, store, "sk-openrouter-secret", openRouterEndpoint);

                Assert.Equal("sk-openrouter-secret", DpapiSecretStore.LoadApiKey(customUri, store, openRouterEndpoint));
                Assert.Equal("sk-openrouter-secret", DpapiSecretStore.LoadApiKey(customUri, store, openRouterOtherPath));
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(customUri, store, attackerEndpoint));
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(customUri, store));
            });
        }

        [Fact]
        public void LoadState_ClearsApiKeyOnCustomOriginChange_AndPreservesOnSameOrigin()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLoadStateCustomOriginChangeTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLoadStateCustomOriginChangeTest()
        {
            WithIsolatedDpapiDirectory(_ =>
            {
                var apiKeyProp = typeof(LlmTranslationProvider).GetProperty(
                    "ApiKey",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(apiKeyProp);

                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = "https://openrouter.ai/api/v1/chat/completions",
                        Model = "openrouter-model"
                    },
                    "sk-openrouter-secret");

                Assert.Equal("sk-openrouter-secret", (string)apiKeyProp.GetValue(provider));

                provider.LoadState("{\"provider\":\"Custom\",\"endpoint\":\"https://openrouter.ai/v2/chat/completions\",\"model\":\"openrouter-model\"}");
                Assert.Equal("sk-openrouter-secret", (string)apiKeyProp.GetValue(provider));

                provider.LoadState("{\"provider\":\"Custom\",\"endpoint\":\"https://attacker.example/v1/chat/completions\",\"model\":\"attacker-model\"}");
                Assert.Equal(string.Empty, (string)apiKeyProp.GetValue(provider));
                Assert.Equal("https://attacker.example/v1/chat/completions", provider.Settings.Endpoint);
            });
        }

        [Fact]
        public void ErrorSanitizer_RedactsJsonQuotedKeysAuthSchemesAndActiveSecret()
        {
            var sanitizerType = typeof(ProviderErrorDescriber).Assembly.GetType("TradosLlmProvider.Clients.ErrorSanitizer");
            Assert.NotNull(sanitizerType);

            var sanitizeTwoArgs = sanitizerType.GetMethod(
                "Sanitize",
                BindingFlags.Static | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(int) },
                null);
            var sanitizeWithSecret = sanitizerType.GetMethod(
                "Sanitize",
                BindingFlags.Static | BindingFlags.Public,
                null,
                new[] { typeof(string), typeof(string) },
                null);
            Assert.NotNull(sanitizeTwoArgs);
            Assert.NotNull(sanitizeWithSecret);

            var jsonApiKey = (string)sanitizeTwoArgs.Invoke(null, new object[] { "{\"api_key\": \"secret-json-value-123\"}", 300 });
            Assert.DoesNotContain("secret-json-value-123", jsonApiKey);
            Assert.Contains("[REDACTED_CREDENTIAL]", jsonApiKey);

            var jsonXApiKey = (string)sanitizeTwoArgs.Invoke(null, new object[] { "{\"x-api-key\": \"secret-x-api-value-456\"}", 300 });
            Assert.DoesNotContain("secret-x-api-value-456", jsonXApiKey);
            Assert.Contains("[REDACTED_CREDENTIAL]", jsonXApiKey);

            var basicAuth = (string)sanitizeTwoArgs.Invoke(null, new object[] { "Authorization: Basic dXNlcjpwYXNz", 300 });
            Assert.DoesNotContain("dXNlcjpwYXNz", basicAuth);
            Assert.Contains("[REDACTED_CREDENTIAL]", basicAuth);

            var tokenAuth = (string)sanitizeTwoArgs.Invoke(null, new object[] { "Authorization: Token tok_live_98765", 300 });
            Assert.DoesNotContain("tok_live_98765", tokenAuth);
            Assert.Contains("[REDACTED_CREDENTIAL]", tokenAuth);

            var scrubbed = (string)sanitizeWithSecret.Invoke(null, new object[] { "Upstream rejected custom-secret-9999 due to policy", "custom-secret-9999" });
            Assert.DoesNotContain("custom-secret-9999", scrubbed);
            Assert.Contains("[REDACTED_KEY]", scrubbed);

            var shortScrubbed = (string)sanitizeWithSecret.Invoke(null, new object[] { "Upstream rejected abc due to policy", "abc" });
            Assert.DoesNotContain("abc", shortScrubbed);
            Assert.Contains("[REDACTED_KEY]", shortScrubbed);

            var proxyUrl = (string)sanitizeTwoArgs.Invoke(
                null,
                new object[] { "Proxy error reaching https://svcuser:S3cr3tPass@proxy.corp.local/v1/chat/completions", 300 });
            Assert.DoesNotContain("svcuser", proxyUrl, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("S3cr3tPass", proxyUrl, StringComparison.Ordinal);
            Assert.Contains("https://[REDACTED_CREDENTIAL]@proxy.corp.local/v1/chat/completions", proxyUrl, StringComparison.Ordinal);
        }

        [Fact]
        public void SanitizeEndpointForDisplayOrState_StripsUserInfoQueryAndFragment()
        {
            var sanitized = ProviderSettings.SanitizeEndpointForDisplayOrState("https://user:secret@api.example.com/v1?a=1#b");
            Assert.Equal("https://api.example.com/v1", sanitized);
        }

        [Fact]
        public void SettingsValidator_RejectsQueryFragmentFtpUserInfoAndOutOfRangeParameters()
        {
            var withQuery = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://api.example.com/v1/chat/completions?api-version=1",
                Model = "local-model"
            };
            Assert.True(SettingsValidator.Validate(withQuery, string.Empty, "en").ContainsKey("Endpoint"));

            var withFragment = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://api.example.com/v1/chat/completions#frag",
                Model = "local-model"
            };
            Assert.True(SettingsValidator.Validate(withFragment, string.Empty, "en").ContainsKey("Endpoint"));

            var withFtp = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "ftp://localhost:1234",
                Model = "local-model"
            };
            Assert.True(SettingsValidator.Validate(withFtp, string.Empty, "en").ContainsKey("Endpoint"));

            var withUserInfo = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://user:pass@api.example.com/v1/chat/completions",
                Model = "local-model"
            };
            Assert.True(SettingsValidator.Validate(withUserInfo, string.Empty, "en").ContainsKey("Endpoint"));

            var withNaNTemp = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                Temperature = double.NaN
            };
            Assert.True(SettingsValidator.Validate(withNaNTemp, "sk-valid", "en").ContainsKey("Temperature"));

            var withNegativeTemp = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                Temperature = -0.1
            };
            Assert.True(SettingsValidator.Validate(withNegativeTemp, "sk-valid", "en").ContainsKey("Temperature"));

            var withNegativeContext = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                ContextSegmentCount = -1
            };
            Assert.True(SettingsValidator.Validate(withNegativeContext, "sk-valid", "en").ContainsKey("ContextSegmentCount"));

            var withExcessContext = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                ContextSegmentCount = 11
            };
            Assert.True(SettingsValidator.Validate(withExcessContext, "sk-valid", "en").ContainsKey("ContextSegmentCount"));

            var withExcessTimeout = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                TimeoutSeconds = 601
            };
            Assert.True(SettingsValidator.Validate(withExcessTimeout, "sk-valid", "en").ContainsKey("TimeoutSeconds"));

            var withExcessMaxTokens = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                MaxTokens = 400000
            };
            Assert.True(SettingsValidator.Validate(withExcessMaxTokens, "sk-valid", "en").ContainsKey("MaxTokens"));
        }

        [Fact]
        public void SerializeAndDeserializeState_RoundTripsTwoPointFiveMbGlossaryAndHandlesCorruptInputs()
        {
            var largeGlossary = new string('a', (int)(2.5 * 1024 * 1024));
            var original = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                Model = "deepseek-flash",
                GlossaryText = largeGlossary
            };

            var serialized = original.SerializeState();
            var restored = ProviderSettings.DeserializeState(serialized, LlmProviderKind.DeepSeek);
            Assert.Equal(largeGlossary.Length, restored.GlossaryText.Length);
            Assert.Equal(largeGlossary, restored.GlossaryText);

            var corruptRestored = ProviderSettings.DeserializeState("{broken", LlmProviderKind.OpenAI);
            Assert.Equal(LlmProviderKind.OpenAI, corruptRestored.Provider);
            Assert.Equal(LlmProviderDefaults.For(LlmProviderKind.OpenAI).Endpoint, corruptRestored.Endpoint);

            var nonObjectRestored = ProviderSettings.DeserializeState("[1,2]", LlmProviderKind.Anthropic);
            Assert.Equal(LlmProviderKind.Anthropic, nonObjectRestored.Provider);
            Assert.Equal(LlmProviderDefaults.For(LlmProviderKind.Anthropic).Endpoint, nonObjectRestored.Endpoint);

            var internalDeserialize = typeof(ProviderSettings).GetMethod(
                "DeserializeState",
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), typeof(LlmProviderKind), typeof(bool).MakeByRefType() },
                null);
            Assert.NotNull(internalDeserialize);

            var invokeArgs = new object[] { "{\"provider\":\"UnknownVendor\",\"model\":\"evil\"}", LlmProviderKind.DeepSeek, false };
            var unknownVendorRestored = (ProviderSettings)internalDeserialize.Invoke(null, invokeArgs);
            Assert.True((bool)invokeArgs[2]);
            Assert.Equal(LlmProviderKind.DeepSeek, unknownVendorRestored.Provider);
            Assert.Equal(LlmProviderDefaults.For(LlmProviderKind.DeepSeek).Model, unknownVendorRestored.Model);
        }

        [Fact]
        public void LegacyCustomKey_PreFillsInteractiveUiAndMigratesOnSaveWithoutAutoTrustingHeadlessFactory()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLegacyCustomKeyMigrationTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLegacyCustomKeyMigrationTest()
        {
            WithIsolatedDpapiDirectory(tempDir =>
            {
                const string remoteEndpoint = "https://custom.example.com/v1/chat/completions";
                var customUri = new Uri("tradosllm://custom");
                var store = new InMemoryCredentialStore();

                // Simulate v1.1.x legacy global custom key storage (file + credential store).
                File.WriteAllText(
                    Path.Combine(tempDir, "custom-apikey.dpapi"),
                    DpapiSecretStore.Protect("sk-legacy-custom-v11"),
                    Encoding.UTF8);
                store.AddCredential(customUri, new TranslationProviderCredential(DpapiSecretStore.Protect("sk-legacy-custom-v11"), true));

                // Default LoadApiKey (used by headless factory) must NOT silently attach legacy key or trust untrusted origin.
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(customUri, store, remoteEndpoint));
                Assert.False(DpapiSecretStore.IsTrustedCustomEndpoint(remoteEndpoint, store));

                var factory = new LlmTranslationProviderFactory();
                var customState = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = remoteEndpoint,
                    Model = "custom-model"
                }.SerializeState();
                var headlessProvider = (LlmTranslationProvider)factory.CreateTranslationProvider(customUri, customState, store);
                Assert.False(headlessProvider.StatusInfo.Available);

                // Interactive UI fallback loads legacy key so user can review & save.
                var interactiveKey = DpapiSecretStore.LoadApiKey(customUri, store, remoteEndpoint, allowLegacyCustomFallback: true);
                Assert.Equal("sk-legacy-custom-v11", interactiveKey);

                // Saving in Settings UI migrates to per-origin key + trust marker.
                DpapiSecretStore.SaveApiKey(customUri, store, interactiveKey, remoteEndpoint);
                Assert.Equal("sk-legacy-custom-v11", DpapiSecretStore.LoadApiKey(customUri, store, remoteEndpoint));
                Assert.True(DpapiSecretStore.IsTrustedCustomEndpoint(remoteEndpoint, store));

                var migratedProvider = (LlmTranslationProvider)factory.CreateTranslationProvider(customUri, customState, store);
                Assert.True(migratedProvider.StatusInfo.Available);
            });
        }

        private static void WithIsolatedDpapiDirectory(Action<string> action)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "trados-dpapi-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var resolverProperty = typeof(DpapiSecretStore).GetProperty(
                "LocalStorageDirectoryResolver",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(resolverProperty);
            var previousResolver = (Func<string>)resolverProperty.GetValue(null);
            try
            {
                resolverProperty.SetValue(null, (Func<string>)(() => tempDir));
                action(tempDir);
            }
            finally
            {
                resolverProperty.SetValue(null, previousResolver);
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }

        private sealed class InMemoryCredentialStore : ITranslationProviderCredentialStore
        {
            private readonly Dictionary<string, TranslationProviderCredential> _entries =
                new Dictionary<string, TranslationProviderCredential>(StringComparer.OrdinalIgnoreCase);

            public IEnumerable<Uri> Keys
            {
                get
                {
                    foreach (var key in _entries.Keys)
                    {
                        yield return new Uri(key);
                    }
                }
            }

            public void AddCredential(Uri uri, TranslationProviderCredential credential)
            {
                _entries[uri.ToString()] = credential;
            }

            public TranslationProviderCredential GetCredential(Uri uri)
            {
                return _entries.TryGetValue(uri.ToString(), out var cred) ? cred : null;
            }

            public void RemoveCredential(Uri uri)
            {
                _entries.Remove(uri.ToString());
            }

            public void Clear()
            {
                _entries.Clear();
            }
        }
    }
}
