using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemory;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Provider;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class LiveDirectionRibbonAndUiRegressionTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        static LiveDirectionRibbonAndUiRegressionTests()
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
        public void TagOnlyAndWhitespaceBetweenTagsSegments_ReturnEmptyWithoutApiKey_AndEnabledSearchTextAndUnitTranslate()
        {
            StudioAssemblyResolver.EnsureRegistered();
            WithIsolatedDpapiDirectory(RunTagOnlyAndEnabledSearchOverloadsTest);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunTagOnlyAndEnabledSearchOverloadsTest()
        {
            var pair = new LanguagePair("en-US", "tr-TR");
            var searchSettings = new SearchSettings();

            // DeepSeek without API key: tag-only and whitespace-between-tags segments return empty without throwing
            var noKeyProvider = new LlmTranslationProvider(
                new ProviderSettings { Provider = LlmProviderKind.DeepSeek },
                string.Empty);
            var noKeyDirection = (LlmTranslationProviderLanguageDirection)noKeyProvider.GetLanguageDirection(pair);

            var tagOnlySegment = new Segment(pair.SourceCulture);
            tagOnlySegment.Add(new Tag(TagType.Standalone, "ph", 1));
            var tagOnlyResult = noKeyDirection.SearchSegment(searchSettings, tagOnlySegment);
            Assert.NotNull(tagOnlyResult);
            Assert.Equal(0, tagOnlyResult.Count);

            var whitespaceBetweenTagsSegment = new Segment(pair.SourceCulture);
            whitespaceBetweenTagsSegment.Add(new Tag(TagType.Start, "b", 1));
            whitespaceBetweenTagsSegment.Add("   \t  ");
            whitespaceBetweenTagsSegment.Add(new Tag(TagType.End, "b", 1));
            var whitespaceResult = noKeyDirection.SearchSegment(searchSettings, whitespaceBetweenTagsSegment);
            Assert.NotNull(whitespaceResult);
            Assert.Equal(0, whitespaceResult.Count);

            // Enabled SearchText and SearchTranslationUnit return translated results
            using (var server = new DrainingLoopbackServer(
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n",
                "{\"choices\":[{\"message\":{\"content\":\"Merhaba dünya\"}}]}",
                TimeSpan.Zero))
            {
                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = server.BaseUrl,
                        Model = "local-model",
                        EnableCache = false
                    },
                    string.Empty);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                var textResults = direction.SearchText(searchSettings, "Hello world");
                Assert.NotNull(textResults);
                Assert.Equal(1, textResults.Count);
                Assert.Equal("Merhaba dünya", textResults[0].MemoryTranslationUnit.TargetSegment.ToPlain());

                var sourceSeg = new Segment(pair.SourceCulture);
                sourceSeg.Add("Hello world");
                var tu = new TranslationUnit(sourceSeg, new Segment(pair.TargetCulture));
                var tuResults = direction.SearchTranslationUnit(searchSettings, tu);
                Assert.NotNull(tuResults);
                Assert.Equal(1, tuResults.Count);
                Assert.Equal("Merhaba dünya", tuResults[0].MemoryTranslationUnit.TargetSegment.ToPlain());
            }
        }

        [Fact]
        public void LiveTranslatePlainTextBatches_Handles401TimeoutFailedStatusScrubbingAndMidFlightDisable()
        {
            StudioAssemblyResolver.EnsureRegistered();
            WithIsolatedDpapiDirectory(RunLiveBatchErrorsAndDisableTest);
        }

        private static void WithIsolatedDpapiDirectory(System.Action action)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "trados-dpapi-live-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            var resolverProperty = typeof(DpapiSecretStore).GetProperty(
                "LocalStorageDirectoryResolver",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(resolverProperty);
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLiveBatchErrorsAndDisableTest()
        {
            const string nonSkSecret = "custom-secret-xyz";
            const string confidentialSegment = "CONFIDENTIAL_SOURCE_99";
            var pair = new LanguagePair("en-US", "tr-TR");
            var searchSettings = new SearchSettings();

            Segment[] CreateTwoSegments()
            {
                var s1 = new Segment(pair.SourceCulture);
                s1.Add(confidentialSegment);
                var s2 = new Segment(pair.SourceCulture);
                s2.Add("Second segment");
                return new[] { s1, s2 };
            }

            // 1) Live batch HTTP 401 -> described HttpRequestException scrubbing secret
            using (var server401 = new DrainingLoopbackServer(
                "HTTP/1.1 401 Unauthorized\r\nContent-Type: application/json\r\n",
                "{\"error\":{\"message\":\"Rejected " + nonSkSecret + "\"}}",
                TimeSpan.Zero))
            {
                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = server401.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        EnableBatch = true,
                        BatchSize = 5,
                        ContextSegmentCount = 0,
                        UiLanguage = "en"
                    },
                    nonSkSecret);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                var ex = Assert.Throws<HttpRequestException>(() => direction.SearchSegments(searchSettings, CreateTwoSegments()));
                Assert.Contains("401", ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(nonSkSecret, ex.Message, StringComparison.Ordinal);
            }

            // 2) Live batch timeout -> TimeoutException scrubbing secret
            using (var slowServer = new DrainingLoopbackServer(
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n",
                "{\"choices\":[{\"message\":{\"content\":\"{\\\"translations\\\":[\\\"A\\\",\\\"B\\\"]}\"}}]}",
                TimeSpan.FromSeconds(5)))
            {
                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = slowServer.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        EnableBatch = true,
                        BatchSize = 5,
                        ContextSegmentCount = 0,
                        TimeoutSeconds = 1,
                        UiLanguage = "en"
                    },
                    nonSkSecret);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                var ex = Assert.Throws<TimeoutException>(() => direction.SearchSegments(searchSettings, CreateTwoSegments()));
                Assert.DoesNotContain(nonSkSecret, ex.Message, StringComparison.Ordinal);
            }

            // 3) Live batch HTTP-200 non-choices/failed payload -> InvalidOperationException via DescribeForLiveTranslation scrubbing secret & source text
            using (var failed200Server = new DrainingLoopbackServer(
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n",
                "{\"status\":\"failed\",\"error\":{\"message\":\"Upstream rejected " + nonSkSecret + " for " + confidentialSegment + "\"}}",
                TimeSpan.Zero))
            {
                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = failed200Server.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        EnableBatch = true,
                        BatchSize = 5,
                        ContextSegmentCount = 0,
                        UiLanguage = "en"
                    },
                    nonSkSecret);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                var ex = Assert.Throws<InvalidOperationException>(() => direction.SearchSegments(searchSettings, CreateTwoSegments()));
                Assert.DoesNotContain(nonSkSecret, ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(confidentialSegment, ex.Message, StringComparison.Ordinal);
            }

            // 4) Live batch mid-flight disable -> returns empty SearchResults[]
            using (var requestArrived = new ManualResetEventSlim(false))
            using (var disableServer = new DrainingLoopbackServer(
                "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n",
                "{\"choices\":[{\"message\":{\"content\":\"{\\\"translations\\\":[\\\"A\\\",\\\"B\\\"]}\"}}]}",
                TimeSpan.FromSeconds(5),
                () => requestArrived.Set()))
            {
                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = disableServer.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        EnableBatch = true,
                        BatchSize = 5,
                        ContextSegmentCount = 0,
                        TimeoutSeconds = 10,
                        UiLanguage = "en"
                    },
                    nonSkSecret);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                try
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                    var batchTask = Task.Run(() => direction.SearchSegments(searchSettings, CreateTwoSegments()));
                    Assert.True(requestArrived.Wait(TimeSpan.FromSeconds(5)), "Batch request did not reach loopback server.");

                    PluginRuntimeState.IsTranslationEnabled = false;
                    Assert.True(batchTask.Wait(TimeSpan.FromSeconds(5)), "Batch SearchSegments did not cancel on mid-flight disable.");

                    var batchResults = batchTask.Result;
                    Assert.Equal(2, batchResults.Length);
                    Assert.All(batchResults, r =>
                    {
                        Assert.NotNull(r);
                        Assert.Equal(0, r.Count);
                    });
                }
                finally
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                }
            }
        }

        [Fact]
        public async Task OpenAiHttp200FailedStatusWithNonSkSecretAndSegmentText_DescribeForLiveTranslationScrubsBoth()
        {
            const string nonSkSecret = "custom-secret-xyz";
            const string confidentialSegment = "CONFIDENTIAL_SOURCE_99";
            var failedJson =
                "{\"model\":\"gpt-6.2-astra\",\"status\":\"failed\",\"error\":{\"message\":\"Policy error for " +
                nonSkSecret + " while translating " + confidentialSegment + "\"}}";

            var handler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(failedJson, Encoding.UTF8, "application/json")
                }));

            var options = new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses",
                ApiKey = nonSkSecret,
                Model = "gpt-6.2-astra",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0,
                AllowedHost = "api.openai.com"
            };

            InvalidOperationException rawException;
            using (var httpClient = new HttpClient(handler))
            using (var client = new OpenAiResponsesTranslationClient(options, httpClient))
            {
                rawException = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => client.TranslateAsync(
                        new ChatTranslationRequest
                        {
                            SourceText = confidentialSegment,
                            SourceLanguage = "English",
                            TargetLanguage = "Turkish"
                        },
                        CancellationToken.None));
            }

            Assert.DoesNotContain(nonSkSecret, rawException.Message, StringComparison.Ordinal);

            var describeForLive = typeof(ProviderErrorDescriber).GetMethod(
                "DescribeForLiveTranslation",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(describeForLive);

            var liveMessage = (string)describeForLive.Invoke(
                null,
                new object[]
                {
                    LlmProviderKind.OpenAI,
                    rawException.Message,
                    "en",
                    "https://api.openai.com/v1/responses",
                    nonSkSecret
                });

            Assert.DoesNotContain(nonSkSecret, liveMessage, StringComparison.Ordinal);
            Assert.DoesNotContain(confidentialSegment, liveMessage, StringComparison.Ordinal);
        }

        [Fact]
        public void ExecuteRetranslate_WithQueuedSynchronizationContext_GuardsSegmentChangeAndDisableBeforePostedCallbackRuns()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunQueuedSyncContextRetranslateTests();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunQueuedSyncContextRetranslateTests()
        {
            var executeRetranslate = typeof(RetranslateActiveSegmentAction).GetMethod(
                "ExecuteRetranslate",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(executeRetranslate);

            var pair = new LanguagePair("en-US", "tr-TR");
            var previousContext = SynchronizationContext.Current;
            try
            {
                // 1) Segment changes after ActiveSegmentContentIsReady posts callback, before callback executes
                {
                    var queuedContext = new QueuedSynchronizationContext();
                    SynchronizationContext.SetSynchronizationContext(queuedContext);
                    PluginRuntimeState.IsTranslationEnabled = true;

                    var (doc, internalDoc) = CreateFakeRetranslateDocument(pair);
                    EventHandler readyHandler = null;
                    EventHandler translatedHandler = null;
                    EventHandler changedHandler = null;
                    var currentSegmentId = "10";

                    executeRetranslate.Invoke(null, new object[]
                    {
                        doc,
                        "10",
                        "Hello",
                        (Action<EventHandler>)(h => readyHandler += h),
                        (Action<EventHandler>)(h => readyHandler -= h),
                        (Action<EventHandler>)(h => translatedHandler += h),
                        (Action<EventHandler>)(h => translatedHandler -= h),
                        (Action<EventHandler>)(h => changedHandler += h),
                        (Action<EventHandler>)(h => changedHandler -= h),
                        (Func<string>)(() => currentSegmentId),
                        (System.Action)(() => readyHandler?.Invoke(doc, EventArgs.Empty))
                    });

                    Assert.Equal(1, queuedContext.PendingCount);
                    currentSegmentId = "11";
                    queuedContext.DrainAll();

                    Assert.Equal(0, internalDoc.ApplyCount);
                }

                // 2) LLM disabled after ActiveSegmentContentIsReady posts callback, before callback executes
                {
                    var queuedContext = new QueuedSynchronizationContext();
                    SynchronizationContext.SetSynchronizationContext(queuedContext);
                    PluginRuntimeState.IsTranslationEnabled = true;

                    var (doc, internalDoc) = CreateFakeRetranslateDocument(pair);
                    EventHandler readyHandler = null;
                    EventHandler translatedHandler = null;
                    EventHandler changedHandler = null;

                    executeRetranslate.Invoke(null, new object[]
                    {
                        doc,
                        "20",
                        "Hello",
                        (Action<EventHandler>)(h => readyHandler += h),
                        (Action<EventHandler>)(h => readyHandler -= h),
                        (Action<EventHandler>)(h => translatedHandler += h),
                        (Action<EventHandler>)(h => translatedHandler -= h),
                        (Action<EventHandler>)(h => changedHandler += h),
                        (Action<EventHandler>)(h => changedHandler -= h),
                        (Func<string>)(() => "20"),
                        (System.Action)(() => readyHandler?.Invoke(doc, EventArgs.Empty))
                    });

                    Assert.Equal(1, queuedContext.PendingCount);
                    PluginRuntimeState.IsTranslationEnabled = false;
                    queuedContext.DrainAll();

                    Assert.Equal(0, internalDoc.ApplyCount);
                }

                // 3) Positive control: segment unchanged and LLM still enabled -> ApplySegmentTranslation fires once
                {
                    var queuedContext = new QueuedSynchronizationContext();
                    SynchronizationContext.SetSynchronizationContext(queuedContext);
                    PluginRuntimeState.IsTranslationEnabled = true;

                    var (doc, internalDoc) = CreateFakeRetranslateDocument(pair);
                    EventHandler readyHandler = null;
                    EventHandler translatedHandler = null;
                    EventHandler changedHandler = null;

                    executeRetranslate.Invoke(null, new object[]
                    {
                        doc,
                        "30",
                        "Hello",
                        (Action<EventHandler>)(h => readyHandler += h),
                        (Action<EventHandler>)(h => readyHandler -= h),
                        (Action<EventHandler>)(h => translatedHandler += h),
                        (Action<EventHandler>)(h => translatedHandler -= h),
                        (Action<EventHandler>)(h => changedHandler += h),
                        (Action<EventHandler>)(h => changedHandler -= h),
                        (Func<string>)(() => "30"),
                        (System.Action)(() => readyHandler?.Invoke(doc, EventArgs.Empty))
                    });

                    Assert.Equal(1, queuedContext.PendingCount);
                    queuedContext.DrainAll();

                    Assert.Equal(1, internalDoc.ApplyCount);
                }
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousContext);
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public void SettingsViewModel_ProviderSwitchUpdatesApiKeyHasErrorSynchronously_AndBatchSizeErrorsDistinguishRangeVsInteger()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                UiLanguage = "en",
                EnableBatch = true,
                BatchSize = 5
            };

            var vm = new SettingsViewModel(
                settings,
                "sk-deepseek-valid",
                kind => kind == LlmProviderKind.DeepSeek ? "sk-deepseek-valid" : string.Empty);

            Assert.False(vm.ApiKeyHasError);

            vm.ProviderKind = LlmProviderKind.OpenAI;
            Assert.True(vm.ApiKeyHasError);

            vm.ProviderKind = LlmProviderKind.Custom;
            Assert.False(vm.ApiKeyHasError);

            vm.BatchSizeText = "100";
            Assert.Equal("Batch size must be between 2 and 50.", vm[nameof(SettingsViewModel.BatchSizeText)]);

            vm.BatchSizeText = "abc";
            Assert.Equal("Batch size must be an integer between 2 and 50.", vm[nameof(SettingsViewModel.BatchSizeText)]);
        }

        [Fact]
        public void SettingsViewModel_CredentialPromptDisablesProviderSelectionAndDoesNotMutateActiveUiLanguageOnSave()
        {
            PluginRuntimeState.ActiveUiLanguage = "tr";

            var internalCtor = typeof(SettingsViewModel).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[]
                {
                    typeof(ProviderSettings),
                    typeof(string),
                    typeof(Func<LlmProviderKind, string, string>),
                    typeof(Func<ProviderSettings, string, IDisposableChatTranslationClient>),
                    typeof(bool),
                    typeof(bool)
                },
                null);
            Assert.NotNull(internalCtor);

            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                UiLanguage = "en"
            };

            var vm = (SettingsViewModel)internalCtor.Invoke(new object[]
            {
                settings,
                "sk-openai-valid",
                null,
                null,
                true,
                true
            });

            Assert.True(vm.IsCredentialPrompt);
            Assert.False(vm.IsProviderSelectionEnabled);
            Assert.False(vm.IsEndpointEditable);

            var closeAccepted = false;
            vm.CloseRequested += (_, accepted) => closeAccepted = accepted;
            vm.SaveCommand.Execute(null);

            Assert.True(closeAccepted);
            Assert.Equal("tr", PluginRuntimeState.ActiveUiLanguage);
        }

        [Fact]
        public void WinFormsUI_SupportsTranslationProviderUri_AcceptsTradosLlmAndRejectsHttps()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunSupportsTranslationProviderUriTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunSupportsTranslationProviderUriTest()
        {
            var ui = new LlmTranslationProviderWinFormsUI();
            Assert.True(ui.SupportsTranslationProviderUri(new Uri("tradosllm://openai")));
            Assert.False(ui.SupportsTranslationProviderUri(new Uri("https://openai.com")));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (FakeRetranslateDocumentWrapper doc, FakeRetranslateInternalDocument internalDoc) CreateFakeRetranslateDocument(LanguagePair pair)
        {
            var sourceSeg = new Segment(pair.SourceCulture);
            sourceSeg.Add("Hello");
            var targetSeg = new Segment(pair.TargetCulture);
            targetSeg.Add("Merhaba");

            var results = new SearchResults();
            var unit = new TranslationUnit(sourceSeg, targetSeg)
            {
                Origin = TranslationUnitOrigin.Nmt,
                OriginSystem = "DeepSeek (deepseek-flash)"
            };
            results.Add(new SearchResult(unit));

            var internalDoc = new FakeRetranslateInternalDocument();
            var view = new FakeRetranslateSideBySideView(new object(), new FakeRetranslateLookupResults(results));
            return (new FakeRetranslateDocumentWrapper(internalDoc, view), internalDoc);
        }

        private sealed class QueuedSynchronizationContext : SynchronizationContext
        {
            private readonly Queue<(SendOrPostCallback Callback, object State)> _queue =
                new Queue<(SendOrPostCallback, object)>();

            public int PendingCount => _queue.Count;

            public override void Post(SendOrPostCallback d, object state)
            {
                _queue.Enqueue((d, state));
            }

            public void DrainAll()
            {
                while (_queue.Count > 0)
                {
                    var item = _queue.Dequeue();
                    item.Callback(item.State);
                }
            }
        }

        private sealed class FakeRetranslateDocumentWrapper
        {
            private readonly FakeRetranslateSideBySideView _sideBySideView;

            public FakeRetranslateDocumentWrapper(
                FakeRetranslateInternalDocument internalDocument,
                FakeRetranslateSideBySideView sideBySideView)
            {
                InternalDocument = internalDocument;
                _sideBySideView = sideBySideView;
            }

            private FakeRetranslateInternalDocument InternalDocument { get; }
        }

        private sealed class FakeRetranslateSideBySideView
        {
            public FakeRetranslateSideBySideView(object activeTargetSegment, FakeRetranslateLookupResults activeSegmentTranslationResults)
            {
                ActiveTargetSegment = activeTargetSegment;
                ActiveSegmentTranslationResults = activeSegmentTranslationResults;
            }

            public object ActiveTargetSegment { get; }

            public FakeRetranslateLookupResults ActiveSegmentTranslationResults { get; }
        }

        private sealed class FakeRetranslateLookupResults
        {
            public FakeRetranslateLookupResults(SearchResults lookupResults)
            {
                LookupResults = lookupResults;
            }

            public SearchResults LookupResults { get; }
        }

        private sealed class FakeRetranslateInternalDocument
        {
            public int ApplyCount { get; private set; }

            public void ClearTranslationCache()
            {
            }

            public void ApplySegmentTranslation(object segment, SearchResult searchResult, bool clearSegment)
            {
                ApplyCount++;
            }
        }

        private sealed class DrainingLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly string _statusAndHeaders;
            private readonly string _body;
            private readonly TimeSpan _delay;
            private readonly System.Action _onRequestReceived;
            private readonly Task _acceptLoop;

            public DrainingLoopbackServer(
                string statusAndHeaders,
                string body,
                TimeSpan delay,
                System.Action onRequestReceived = null)
            {
                _statusAndHeaders = statusAndHeaders;
                _body = body;
                _delay = delay;
                _onRequestReceived = onRequestReceived;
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
                                    headerEndIndex = FindHeaderTerminator(rawBytes.GetBuffer(), (int)rawBytes.Length);
                                }

                                if (headerEndIndex >= 0)
                                {
                                    var headerText = Encoding.ASCII.GetString(rawBytes.GetBuffer(), 0, headerEndIndex);
                                    var contentLength = ParseContentLength(headerText);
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

                            _onRequestReceived?.Invoke();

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
