using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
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
    public sealed class Round6RegressionTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        static Round6RegressionTests()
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
        public void OpenAiMaxTokensFloor_EnforcedAcrossDefaultsValidationDeserializationAndPayload()
        {
            Assert.Equal(16, LlmProviderDefaults.For(LlmProviderKind.OpenAI).MinMaxTokens);
            Assert.Equal(1, LlmProviderDefaults.For(LlmProviderKind.DeepSeek).MinMaxTokens);
            Assert.Equal(1, LlmProviderDefaults.For(LlmProviderKind.Anthropic).MinMaxTokens);
            Assert.Equal(1, LlmProviderDefaults.For(LlmProviderKind.Custom).MinMaxTokens);

            var openAiLow = new ProviderSettings { Provider = LlmProviderKind.OpenAI, MaxTokens = 15, UiLanguage = "en" };
            var errorsEn = SettingsValidator.Validate(openAiLow, "sk-test");
            Assert.True(errorsEn.ContainsKey("MaxTokens"));
            Assert.Equal(UiLocalization.Get("en", "ErrorMaxTokensRangeOpenAi"), errorsEn["MaxTokens"]);

            var openAiLowTr = new ProviderSettings { Provider = LlmProviderKind.OpenAI, MaxTokens = 15, UiLanguage = "tr" };
            var errorsTr = SettingsValidator.Validate(openAiLowTr, "sk-test");
            Assert.Equal(UiLocalization.Get("tr", "ErrorMaxTokensRangeOpenAi"), errorsTr["MaxTokens"]);

            var openAiExact = new ProviderSettings { Provider = LlmProviderKind.OpenAI, MaxTokens = 16, UiLanguage = "en" };
            Assert.False(SettingsValidator.Validate(openAiExact, "sk-test").ContainsKey("MaxTokens"));

            var deepSeekOne = new ProviderSettings { Provider = LlmProviderKind.DeepSeek, MaxTokens = 1, UiLanguage = "en" };
            Assert.False(SettingsValidator.Validate(deepSeekOne, "sk-test").ContainsKey("MaxTokens"));

            var deserialized = ProviderSettings.DeserializeState("{\"provider\":\"OpenAI\",\"maxTokens\":5}", LlmProviderKind.OpenAI);
            Assert.Equal(16, deserialized.MaxTokens);
        }

        [Fact]
        public async Task OpenAiResponsesClient_ClampsMaxOutputTokensTo16AndRejectsNonCompletedStatuses()
        {
            string capturedBody = null;
            var handler = new RecordingHttpMessageHandler(async (request, ct) =>
            {
                capturedBody = await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"model\":\"gpt-6.2-astra\",\"status\":\"completed\",\"output_text\":\"Merhaba\"}",
                        Encoding.UTF8,
                        "application/json")
                };
            });

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                MaxTokens = 4
            };

            using (var http = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(options, http))
            {
                var result = await client.TranslateAsync(
                    new ChatTranslationRequest { SourceText = "Hello", SourceLanguage = "English", TargetLanguage = "Turkish" },
                    CancellationToken.None);
                Assert.Equal("Merhaba", result.TranslatedText);
            }

            var payload = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(capturedBody);
            Assert.Equal(16, Convert.ToInt32(payload["max_output_tokens"]));

            foreach (var badStatus in new[] { "cancelled", "in_progress", "queued" })
            {
                var badHandler = new RecordingHttpMessageHandler((req, ct) =>
                    Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(
                            "{\"model\":\"gpt-6.2-astra\",\"status\":\"" + badStatus + "\",\"output_text\":\"Partial\"}",
                            Encoding.UTF8,
                            "application/json")
                    }));

                using (var http = new HttpClient(badHandler))
                using (var client = new OpenAiResponsesTranslationClient(options, http))
                {
                    var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => client.TranslateAsync(
                        new ChatTranslationRequest { SourceText = "Hello", SourceLanguage = "English", TargetLanguage = "Turkish" },
                        CancellationToken.None));
                    Assert.Contains(badStatus, ex.Message, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        [Fact]
        public async Task ChatCompletionsClient_ParsesArrayOfTextContentParts()
        {
            var json = "{\"model\":\"local-model\",\"choices\":[{\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"Merhaba \"},{\"type\":\"image_url\",\"text\":\"ignored\"},{\"type\":\"text\",\"text\":\"dunya\"}]}}]}";
            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                }));

            var options = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local-model",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var http = new HttpClient(handler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(options, http))
            {
                var response = await client.TranslateAsync(
                    new ChatTranslationRequest { SourceText = "Hello world", SourceLanguage = "English", TargetLanguage = "Turkish" },
                    CancellationToken.None);

                Assert.Equal("Merhaba dunya", response.TranslatedText);
            }
        }

        [Theory]
        [InlineData("en", false, "temperature")]
        [InlineData("tr", false, "sıcaklık")]
        [InlineData("en", true, "temperature")]
        [InlineData("tr", true, "sıcaklık")]
        public void ProviderErrorDescriber_Http400TemperatureHintMatchesSupportsTemperature(
            string uiLanguage,
            bool supportsTemperature,
            string tempToken)
        {
            var provider = supportsTemperature ? LlmProviderKind.DeepSeek : LlmProviderKind.OpenAI;
            var message = ProviderErrorDescriber.Describe(
                provider,
                "API request failed with HTTP 400 (Bad Request): bad param",
                uiLanguage);

            if (supportsTemperature)
            {
                Assert.Contains(tempToken, message, StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                Assert.DoesNotContain(tempToken, message, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void ExtractJsonObject_EnforcesSharedAttemptBudgetOnAdversarialPayload()
        {
            var sb = new StringBuilder();
            for (var i = 0; i < 20; i++)
            {
                sb.Append("{ \"translations\": broken_").Append(i).Append(" } ");
            }

            sb.Append("{\"translations\":[\"TooLate\"]}");

            var sw = Stopwatch.StartNew();
            Assert.Throws<FormatException>(() => BatchTranslationCodec.ParseResponse(sb.ToString(), 1));
            sw.Stop();

            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));

            var validWithDecoy = "Noise {\"other\":1} then {\"translations\":[\"Merhaba\"]}";
            var validList = BatchTranslationCodec.ParseResponse(validWithDecoy, 1);
            Assert.NotNull(validList);
            Assert.Single(validList);
            Assert.Equal("Merhaba", validList[0]);
        }

        [Theory]
        [InlineData("{\"provider\":123,\"model\":\"hijack-model\",\"endpoint\":\"https://api.openai.com/v1/responses\"}", LlmProviderKind.OpenAI)]
        [InlineData("{\"provider\":\"\",\"model\":\"hijack-model\"}", LlmProviderKind.OpenAI)]
        [InlineData("{\"provider\":\"UnknownProvider\",\"model\":\"hijack-model\"}", LlmProviderKind.Anthropic)]
        [InlineData("{\"model\":\"hijack-model\",\"endpoint\":\"https://api.openai.com/v1/responses\"}", LlmProviderKind.OpenAI)]
        [InlineData("{\"model\":\"hijack-model\",\"endpoint\":\"https://evil.example.com/v1\"}", LlmProviderKind.DeepSeek)]
        public void DeserializeState_HardenedProviderMismatchDiscardsModelAndEndpoint(string json, LlmProviderKind expectedProvider)
        {
            var defaults = LlmProviderDefaults.For(expectedProvider);
            var settings = ProviderSettings.DeserializeState(json, expectedProvider);

            Assert.Equal(expectedProvider, settings.Provider);
            Assert.Equal(defaults.Model, settings.Model);
            Assert.Equal(defaults.Endpoint, settings.Endpoint);
        }

        [Fact]
        public void DpapiSecretStore_CanonicalizesHostedStorageUri()
        {
            WithIsolatedDpapiDirectory(() =>
            {
                var store = new InMemoryCredentialStore();
                var rawUri = new Uri("tradosllm://openai/extra/path?query=1");
                var canonicalUri = new Uri("tradosllm://openai");

                DpapiSecretStore.SaveApiKey(rawUri, store, "sk-canonical-test");

                Assert.NotNull(store.GetCredential(canonicalUri));
                Assert.Null(store.GetCredential(rawUri));
                Assert.Equal("sk-canonical-test", DpapiSecretStore.LoadApiKey(canonicalUri, store));
                Assert.Equal("sk-canonical-test", DpapiSecretStore.LoadApiKey(rawUri, store));
            });
        }

        [Fact]
        public void LoadState_ReloadsPersistedKeyForNonCustomProvidersAndFactoryUsesBuildDisplayName()
        {
            StudioAssemblyResolver.EnsureRegistered();
            WithIsolatedDpapiDirectory(RunLoadStateAndFactoryDisplayNameTest);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLoadStateAndFactoryDisplayNameTest()
        {
            var store = new InMemoryCredentialStore();
            var settings = new ProviderSettings { Provider = LlmProviderKind.OpenAI, Model = "gpt-6.2-astra" };
            var uri = settings.ToUri();
            DpapiSecretStore.SaveApiKey(uri, store, "sk-openai-persisted");

            var internalCtor = typeof(LlmTranslationProvider).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(ProviderSettings), typeof(string), typeof(bool), typeof(ITranslationProviderCredentialStore) },
                null);
            Assert.NotNull(internalCtor);

            var provider = (LlmTranslationProvider)internalCtor.Invoke(new object[] { settings, string.Empty, false, store });
            Assert.False(provider.StatusInfo.Available);

            provider.LoadState(settings.SerializeState());
            Assert.True(provider.StatusInfo.Available);

            var factory = new LlmTranslationProviderFactory();
            var info = factory.GetTranslationProviderInfo(uri, settings.SerializeState());
            Assert.Equal(settings.BuildDisplayName(), info.Name);
        }

        [Fact]
        public void LanguageDirection_LocalizesApiKeyMissingUntrustedCustomAndTimeoutErrors()
        {
            StudioAssemblyResolver.EnsureRegistered();
            WithIsolatedDpapiDirectory(RunLocalizedLiveErrorsTest);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLocalizedLiveErrorsTest()
        {
            var pair = new LanguagePair("en-US", "tr-TR");
            var searchSettings = new SearchSettings();

            var trNoKeyProvider = new LlmTranslationProvider(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "tr" },
                string.Empty);
            var trNoKeyDirection = (LlmTranslationProviderLanguageDirection)trNoKeyProvider.GetLanguageDirection(pair);
            var missingTrEx = Assert.Throws<InvalidOperationException>(() =>
            {
                trNoKeyDirection.SearchText(searchSettings, "Hello");
            });
            Assert.Equal(
                UiLocalization.Format("tr", "StatusApiKeyMissing", LlmProviderDefaults.GetDisplayName(LlmProviderKind.OpenAI, "tr")),
                missingTrEx.Message);

            var enUntrustedSettings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://untrusted.example.com/v1/chat/completions",
                UiLanguage = "en"
            };
            var enUntrustedProvider = new LlmTranslationProvider(enUntrustedSettings, string.Empty);
            enUntrustedProvider.LoadState(new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://changed-origin.example.com/v1/chat/completions",
                UiLanguage = "en"
            }.SerializeState());
            var enUntrustedDirection = (LlmTranslationProviderLanguageDirection)enUntrustedProvider.GetLanguageDirection(pair);
            var untrustedEx = Assert.Throws<InvalidOperationException>(() =>
            {
                enUntrustedDirection.SearchText(searchSettings, "Hello");
            });
            Assert.Equal(
                UiLocalization.Get("en", "StatusCustomEndpointUntrusted"),
                untrustedEx.Message);

            var translateExceptionMethod = typeof(LlmTranslationProviderLanguageDirection).GetMethod(
                "TranslateProviderException",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(translateExceptionMethod);
            var timeoutTranslated = (Exception)translateExceptionMethod.Invoke(
                null,
                new object[] { new TimeoutException("raw"), new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "tr" }, "sk-secret" });
            Assert.IsType<TimeoutException>(timeoutTranslated);
            Assert.Equal(UiLocalization.Get("tr", "TestTimeout"), timeoutTranslated.Message);
        }

        [Fact]
        public void SettingsViewXaml_HasLostFocusEndpointBindingAndAccessibleNames()
        {
            var xamlPath = ResolveRepoFile("TradosLlmProvider", "UI", "SettingsView.xaml");
            var doc = XDocument.Load(xamlPath);
            XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";

            var endpointBox = doc.Descendants().FirstOrDefault(e => (string)e.Attribute(x + "Name") == "EndpointTextBox");
            Assert.NotNull(endpointBox);
            var endpointBinding = (string)endpointBox.Attribute("Text");
            Assert.Contains("UpdateSourceTrigger=LostFocus", endpointBinding, StringComparison.Ordinal);

            var toggleBtn = doc.Descendants().FirstOrDefault(e => (string)e.Attribute(x + "Name") == "ToggleApiKeyButton");
            Assert.NotNull(toggleBtn);
            var toggleAutoName = toggleBtn.Attributes().FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.Name")?.Value;
            Assert.Equal("{Binding ToggleApiKeyAccessibleName}", toggleAutoName);

            var swapBtn = doc.Descendants().FirstOrDefault(e => (string)e.Attribute(x + "Name") == "SwapLanguagesButton");
            Assert.NotNull(swapBtn);
            var swapAutoName = swapBtn.Attributes().FirstOrDefault(a => a.Name.LocalName == "AutomationProperties.Name")?.Value;
            Assert.Equal("{Binding SwapLanguagesAccessibleName}", swapAutoName);
        }

        [Fact]
        public void SettingsView_ShouldDeferEnterForTabItemDirectlyButNotSingleLineTextBoxInsideTabItem()
        {
            var deferMethod = typeof(SettingsView).GetMethod(
                "ShouldDeferEnterToFocusedControl",
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(DependencyObject) },
                null);
            Assert.NotNull(deferMethod);

            RunOnStaThread(() =>
            {
                var tabControl = new System.Windows.Controls.TabControl();
                var textBox = new System.Windows.Controls.TextBox { AcceptsReturn = false };
                var tabItem = new TabItem { Header = "General", Content = textBox };
                tabControl.Items.Add(tabItem);

                Assert.True((bool)deferMethod.Invoke(null, new object[] { tabItem }));
                Assert.False((bool)deferMethod.Invoke(null, new object[] { textBox }));
            });
        }

        [Fact]
        public void SettingsViewModel_UpdatesAccessibleNamesResolvesRegionalPairsAndCancelsSafely()
        {
            var vm = new SettingsViewModel(new ProviderSettings { UiLanguage = "en" }, "sk-test");
            Assert.Equal(UiLocalization.Get("en", "ToggleApiKeyAccessibleNameShow"), vm.ToggleApiKeyAccessibleName);
            Assert.Equal(UiLocalization.Get("en", "SwapLanguagesAccessibleName"), vm.SwapLanguagesAccessibleName);

            var raised = new List<string>();
            vm.PropertyChanged += (s, e) => raised.Add(e.PropertyName);

            vm.ToggleApiKeyVisibilityCommand.Execute(null);
            Assert.True(vm.IsApiKeyVisible);
            Assert.Contains(nameof(SettingsViewModel.ToggleApiKeyAccessibleName), raised);
            Assert.Equal(UiLocalization.Get("en", "ToggleApiKeyAccessibleNameHide"), vm.ToggleApiKeyAccessibleName);

            vm.UiLanguage = "tr";
            Assert.Equal(UiLocalization.Get("tr", "ToggleApiKeyAccessibleNameHide"), vm.ToggleApiKeyAccessibleName);
            Assert.Equal(UiLocalization.Get("tr", "SwapLanguagesAccessibleName"), vm.SwapLanguagesAccessibleName);

            var pairSameSingleSourceTr = SettingsViewModel.ResolveTestConnectionPair(new ProviderSettings
            {
                UiLanguage = "tr",
                SourceLanguageOverride = "tr-TR",
                TargetLanguageOverride = string.Empty
            });
            Assert.Equal("tr-TR", pairSameSingleSourceTr.SourceLanguage);
            Assert.Equal("English", pairSameSingleSourceTr.TargetLanguage);
            Assert.Equal("Merhaba", pairSameSingleSourceTr.SampleText);

            var pairSameSingleSourceEn = SettingsViewModel.ResolveTestConnectionPair(new ProviderSettings
            {
                UiLanguage = "en",
                SourceLanguageOverride = "en-US",
                TargetLanguageOverride = string.Empty
            });
            Assert.Equal("en-US", pairSameSingleSourceEn.SourceLanguage);
            Assert.Equal("Turkish", pairSameSingleSourceEn.TargetLanguage);
            Assert.Equal("Hello", pairSameSingleSourceEn.SampleText);

            var pairSameSingleTarget = SettingsViewModel.ResolveTestConnectionPair(new ProviderSettings
            {
                UiLanguage = "tr",
                SourceLanguageOverride = string.Empty,
                TargetLanguageOverride = "en-GB"
            });
            Assert.Equal("Turkish", pairSameSingleTarget.SourceLanguage);
            Assert.Equal("en-GB", pairSameSingleTarget.TargetLanguage);
            Assert.Equal("Merhaba", pairSameSingleTarget.SampleText);

            var beginMethod = typeof(SettingsViewModel).GetMethod("BeginTestCancellation", BindingFlags.Instance | BindingFlags.NonPublic);
            var endMethod = typeof(SettingsViewModel).GetMethod("EndTestCancellation", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(beginMethod);
            Assert.NotNull(endMethod);

            for (var i = 0; i < 20; i++)
            {
                var cts1 = (CancellationTokenSource)beginMethod.Invoke(vm, null);
                var cts2 = (CancellationTokenSource)beginMethod.Invoke(vm, null);
                vm.CancelPendingTest();
                endMethod.Invoke(vm, new object[] { cts1 });
                endMethod.Invoke(vm, new object[] { cts2 });
                endMethod.Invoke(vm, new object[] { cts1 });
            }
        }

        [Fact]
        public void RibbonRetranslate_CleansUpOnDocumentClosingAndCacheCleanerGuardsDisposedControl()
        {
            var executeRetranslate = typeof(RetranslateActiveSegmentAction).GetMethod(
                "ExecuteRetranslate",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(executeRetranslate);

            var doc = new FakeClosableDocument();
            var subscribeReadyCount = 0;
            var unsubscribeReadyCount = 0;
            var subscribeTranslatedCount = 0;
            var unsubscribeTranslatedCount = 0;
            var subscribeChangedCount = 0;
            var unsubscribeChangedCount = 0;
            var lookupCount = 0;

            executeRetranslate.Invoke(
                null,
                new object[]
                {
                    doc,
                    "seg-1",
                    "Close me",
                    (Action<EventHandler>)(h => subscribeReadyCount++),
                    (Action<EventHandler>)(h => unsubscribeReadyCount++),
                    (Action<EventHandler>)(h => subscribeTranslatedCount++),
                    (Action<EventHandler>)(h => unsubscribeTranslatedCount++),
                    (Action<EventHandler>)(h => subscribeChangedCount++),
                    (Action<EventHandler>)(h => unsubscribeChangedCount++),
                    (Func<string>)(() => "seg-1"),
                    (System.Action)(() => lookupCount++)
                });

            Assert.Equal(1, subscribeReadyCount);
            Assert.Equal(1, subscribeTranslatedCount);
            Assert.Equal(1, subscribeChangedCount);
            Assert.Equal(1, lookupCount);
            Assert.True(doc.HasClosingSubscriber);

            doc.RaiseClosing();

            Assert.Equal(1, unsubscribeReadyCount);
            Assert.Equal(1, unsubscribeTranslatedCount);
            Assert.Equal(1, unsubscribeChangedCount);
            Assert.False(doc.HasClosingSubscriber);
            Assert.False(PluginRuntimeState.ConsumeCacheBypass("Close me"));

            var cacheCleanerType = typeof(RetranslateActiveSegmentAction).Assembly.GetType(
                "TradosLlmProvider.UI.StudioTranslationCacheCleaner",
                throwOnError: true);
            var invokeOnUi = cacheCleanerType.GetMethod(
                "InvokeOnEditorUiThread",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.NotNull(invokeOnUi);

            RunOnStaThread(() =>
            {
                using (var uncreatedControl = new System.Windows.Forms.Control())
                {
                    var uncreatedDoc = new FakeViewDocument(uncreatedControl);
                    var ran = false;
                    invokeOnUi.Invoke(null, new object[] { uncreatedDoc, (System.Action)(() => ran = true) });
                    Assert.False(ran);
                }

                var disposedControl = new System.Windows.Forms.Control();
                var _ = disposedControl.Handle;
                disposedControl.Dispose();
                var disposedDoc = new FakeViewDocument(disposedControl);
                var ranDisposed = false;
                invokeOnUi.Invoke(null, new object[] { disposedDoc, (System.Action)(() => ranDisposed = true) });
                Assert.False(ranDisposed);
            });
        }

        private static void WithIsolatedDpapiDirectory(System.Action action)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "trados-dpapi-r6-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var resolverProperty = typeof(DpapiSecretStore).GetProperty(
                "LocalStorageDirectoryResolver",
                BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            var previousResolver = (Func<string>)resolverProperty.GetValue(null);
            try
            {
                resolverProperty.SetValue(null, (Func<string>)(() => tempDir));
                action();
            }
            finally
            {
                resolverProperty.SetValue(null, previousResolver);
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }
                }
                catch
                {
                }
            }
        }

        private static string ResolveRepoFile(params string[] parts)
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "TradosLlmProvider.sln")))
                {
                    return Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
                }

                dir = dir.Parent;
            }

            throw new InvalidOperationException("Repository root not found.");
        }

        private static void RunOnStaThread(System.Action action)
        {
            Exception captured = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (captured != null)
            {
                throw new TargetInvocationException(captured);
            }
        }

        private sealed class FakeClosableDocument
        {
            public event EventHandler Closing;

            public bool HasClosingSubscriber => Closing != null;

            public void RaiseClosing()
            {
                Closing?.Invoke(this, EventArgs.Empty);
            }
        }

        private sealed class FakeViewDocument
        {
            private readonly FakeSideBySideView _sideBySideView;

            public FakeViewDocument(System.Windows.Forms.Control control)
            {
                _sideBySideView = new FakeSideBySideView(control);
            }

            public FakeSideBySideView SideBySideView => _sideBySideView;
        }

        private sealed class FakeSideBySideView
        {
            private readonly System.Windows.Forms.Control _control;

            public FakeSideBySideView(System.Windows.Forms.Control control)
            {
                _control = control;
            }

            public System.Windows.Forms.Control Control => _control;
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
