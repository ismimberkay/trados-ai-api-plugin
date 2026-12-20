using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sdl.Desktop.IntegrationApi.Extensions.Internal;
using Sdl.FileTypeSupport.Framework.BilingualApi;
using Sdl.FileTypeSupport.Framework.NativeApi;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemory;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using Sdl.TranslationStudioAutomation.IntegrationApi;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.Provider;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [CollectionDefinition("PluginRuntimeState", DisableParallelization = true)]
    public sealed class PluginRuntimeStateCollection
    {
    }

    internal static class StudioAssemblyResolver
    {
        private static int _registered;

        public static void EnsureRegistered()
        {
            if (Interlocked.Exchange(ref _registered, 1) == 1)
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                var studioDir = Environment.GetEnvironmentVariable("TRADOS_STUDIO18_DIR");
                if (string.IsNullOrWhiteSpace(studioDir))
                {
                    studioDir = Environment.GetEnvironmentVariable("TRADOS_STUDIO18_DIR", EnvironmentVariableTarget.User);
                }

                if (string.IsNullOrWhiteSpace(studioDir))
                {
                    studioDir = @"C:\Program Files (x86)\Trados\Trados Studio\Studio18";
                }

                var simpleName = new AssemblyName(args.Name).Name;
                var candidate = Path.Combine(studioDir, simpleName + ".dll");
                return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
            };
        }
    }

    [Collection("PluginRuntimeState")]
    public sealed class RuntimeToggleAndRibbonTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        static RuntimeToggleAndRibbonTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();
        }

        private static LanguagePair CreateEnToTr()
        {
            return new LanguagePair("en-US", "tr-TR");
        }

        private static Segment CreateSegment(LanguagePair pair, string text)
        {
            var segment = new Segment(pair.SourceCulture);
            segment.Add(text);
            return segment;
        }

        private static TranslationUnit CreateUnit(LanguagePair pair, string text)
        {
            return new TranslationUnit(CreateSegment(pair, text), new Segment(pair.TargetCulture));
        }

        private static ProviderSettings CreateLoopbackSettings(string endpoint, bool enableBatch)
        {
            return new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = endpoint,
                Model = "test-model",
                EnableCache = true,
                EnableBatch = enableBatch,
                BatchSize = 4,
                ContextSegmentCount = 0,
                GlossaryText = string.Empty
            };
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AllSearchOverloads_WhenLlmOff_ReturnEmptyResultsAndMakeZeroHttpCalls(bool enableBatch)
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunAllSearchOverloadsWhenLlmOff(enableBatch);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunAllSearchOverloadsWhenLlmOff(bool enableBatch)
        {
            using (var server = new CountingOpenAiLoopbackServer("Merhaba"))
            {
                var pair = CreateEnToTr();
                var provider = new LlmTranslationProvider(CreateLoopbackSettings(server.BaseUrl, enableBatch), "test-key");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var settings = new SearchSettings();

                try
                {
                    PluginRuntimeState.IsTranslationEnabled = false;

                    var r1 = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.NotNull(r1);
                    Assert.Equal(0, r1.Count);

                    var r2 = direction.SearchText(settings, "Hello");
                    Assert.NotNull(r2);
                    Assert.Equal(0, r2.Count);

                    var r3 = direction.SearchTranslationUnit(settings, CreateUnit(pair, "Hello"));
                    Assert.NotNull(r3);
                    Assert.Equal(0, r3.Count);

                    var r4 = direction.SearchSegments(settings, new[] { CreateSegment(pair, "One"), CreateSegment(pair, "Two") });
                    Assert.Equal(2, r4.Length);
                    Assert.All(r4, sr =>
                    {
                        Assert.NotNull(sr);
                        Assert.Equal(0, sr.Count);
                    });

                    var r5 = direction.SearchSegmentsMasked(
                        settings,
                        new[] { CreateSegment(pair, "One"), CreateSegment(pair, "Two") },
                        new[] { true, false });
                    Assert.Equal(2, r5.Length);
                    Assert.NotNull(r5[0]);
                    Assert.Equal(0, r5[0].Count);
                    Assert.Null(r5[1]);

                    var r6 = direction.SearchTranslationUnits(settings, new[] { CreateUnit(pair, "One"), CreateUnit(pair, "Two") });
                    Assert.Equal(2, r6.Length);
                    Assert.All(r6, sr =>
                    {
                        Assert.NotNull(sr);
                        Assert.Equal(0, sr.Count);
                    });

                    var r7 = direction.SearchTranslationUnitsMasked(
                        settings,
                        new[] { CreateUnit(pair, "One"), CreateUnit(pair, "Two") },
                        new[] { false, true });
                    Assert.Equal(2, r7.Length);
                    Assert.Null(r7[0]);
                    Assert.NotNull(r7[1]);
                    Assert.Equal(0, r7[1].Count);

                    Assert.Equal(0, server.RequestCount);
                }
                finally
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                }
            }
        }

        [Fact]
        public void CachedSegment_WhenLlmOff_ReturnsEmptyWithoutApiCalls_AndResumesFromCacheWhenLlmOn()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunCachedSegmentToggleFlow();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunCachedSegmentToggleFlow()
        {
            using (var server = new CountingOpenAiLoopbackServer("Merhaba"))
            {
                var pair = CreateEnToTr();
                var provider = new LlmTranslationProvider(CreateLoopbackSettings(server.BaseUrl, enableBatch: false), "test-key");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var settings = new SearchSettings();

                try
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                    PluginRuntimeState.ClearCacheBypass();

                    var initial = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, initial.Count);
                    Assert.Equal("Merhaba", initial[0].MemoryTranslationUnit.TargetSegment.ToPlain());
                    Assert.Equal(1, server.RequestCount);

                    PluginRuntimeState.IsTranslationEnabled = false;

                    var whileOff = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.NotNull(whileOff);
                    Assert.Equal(0, whileOff.Count);
                    Assert.Equal(1, server.RequestCount);

                    PluginRuntimeState.IsTranslationEnabled = true;

                    var resumed = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, resumed.Count);
                    Assert.Equal("Merhaba", resumed[0].MemoryTranslationUnit.TargetSegment.ToPlain());
                    Assert.Equal(1, server.RequestCount);
                }
                finally
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                    PluginRuntimeState.ClearCacheBypass();
                }
            }
        }

        [Fact]
        public void ToggleLlmTranslationAction_FlipsRuntimeState_UpdatesPresentation_AndSyncsRetranslateAction()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunToggleActionFlow();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunToggleActionFlow()
        {
            var toggleAction = new ToggleLlmTranslationAction();
            var retranslateAction = new RetranslateActiveSegmentAction();
            var originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                toggleAction.Initialize();
                retranslateAction.Initialize();

                Assert.True(PluginRuntimeState.IsTranslationEnabled);
                Assert.True(toggleAction.Checked);
                Assert.Equal("LLM: ON", toggleAction.Text);
                Assert.True(retranslateAction.Enabled);

                ((IAction)toggleAction).Execute();

                Assert.False(PluginRuntimeState.IsTranslationEnabled);
                Assert.False(toggleAction.Checked);
                Assert.Equal("LLM: OFF", toggleAction.Text);
                Assert.False(retranslateAction.Enabled);

                ((IAction)retranslateAction).Execute();
                Assert.False(PluginRuntimeState.ConsumeCacheBypass());

                ((IAction)toggleAction).Execute();

                Assert.True(PluginRuntimeState.IsTranslationEnabled);
                Assert.True(toggleAction.Checked);
                Assert.Equal("LLM: ON", toggleAction.Text);
                Assert.True(retranslateAction.Enabled);
            }
            finally
            {
                InvokeDetachRuntimeState(toggleAction);
                InvokeDetachRuntimeState(retranslateAction);
                PluginRuntimeState.ActiveUiLanguage = originalUiLanguage;
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        private static void InvokeDetachRuntimeState(object action)
        {
            var detach = action?.GetType().GetMethod("DetachRuntimeState", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            detach?.Invoke(action, null);
        }

        [Fact]
        public void StudioTranslationCacheCleaner_ClearsInternalDocumentTranslationCache()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunStudioTranslationCacheCleanerTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunStudioTranslationCacheCleanerTest()
        {
            var cleanerType = typeof(PluginRuntimeState).Assembly.GetType("TradosLlmProvider.UI.StudioTranslationCacheCleaner");
            Assert.NotNull(cleanerType);
            var clearDocumentMethod = cleanerType.GetMethod("ClearDocument", BindingFlags.Static | BindingFlags.Public);
            Assert.NotNull(clearDocumentMethod);

            var internalDoc = new FakeInternalDocument();
            var wrapperDoc = new FakeDocumentWrapper(internalDoc, null);

            var cleared = (bool)clearDocumentMethod.Invoke(null, new object[] { wrapperDoc });

            Assert.True(cleared);
            Assert.Equal(1, internalDoc.ClearCount);
        }

        [Fact]
        public void StudioTranslationCacheCleaner_AppliesLatestNmtResultWithClearSegment_AndSkipsWhenEmpty()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunTryApplyLatestActiveSegmentResultTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunTryApplyLatestActiveSegmentResultTest()
        {
            var cleanerType = typeof(PluginRuntimeState).Assembly.GetType("TradosLlmProvider.UI.StudioTranslationCacheCleaner");
            var applyMethod = cleanerType.GetMethod("TryApplyLatestActiveSegmentResult", BindingFlags.Static | BindingFlags.Public);
            Assert.NotNull(applyMethod);

            var pair = CreateEnToTr();
            var internalDoc = new FakeInternalDocument();

            var emptyView = new FakeSideBySideView(new object(), new FakeTranslationResults(new SearchResults()));
            var emptyWrapper = new FakeDocumentWrapper(internalDoc, emptyView);
            Assert.False((bool)applyMethod.Invoke(null, new object[] { emptyWrapper }));
            Assert.Equal(0, internalDoc.ApplyCount);

            var results = new SearchResults();
            var nmtUnit = new TranslationUnit(CreateSegment(pair, "Hello"), CreateSegment(pair, "Yeni çeviri"))
            {
                Origin = TranslationUnitOrigin.Nmt
            };
            results.Add(new SearchResult(nmtUnit));

            var targetNode = new object();
            var populatedView = new FakeSideBySideView(targetNode, new FakeTranslationResults(results));
            var populatedWrapper = new FakeDocumentWrapper(internalDoc, populatedView);

            Assert.True((bool)applyMethod.Invoke(null, new object[] { populatedWrapper }));
            Assert.Equal(1, internalDoc.ApplyCount);
            Assert.Same(targetNode, internalDoc.LastAppliedSegment);
            Assert.True(internalDoc.LastClearSegmentFlag);
        }

        [Fact]
        public async Task ScopedCacheBypass_IsNotStolenByInterveningLookAheadSegment()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
                request.SourceText == "Active segment" ? "Fresh active #" + call : "LookAhead #" + call);
            var cache = new TradosLlmProvider.Quality.TranslationMemoryCache(16);
            var settings = new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                ContextSegmentCount = 0,
                GlossaryText = string.Empty
            };
            var pipeline = new TradosLlmProvider.Quality.TranslationPipeline(settings, client, cache);

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                var initialActive = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Active segment") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);
                var initialNeighbor = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Neighbor segment") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal(2, client.CallCount);
                Assert.Equal("Fresh active #1", initialActive[0].Text);
                Assert.Equal("LookAhead #2", initialNeighbor[0].Text);

                PluginRuntimeState.RequestCacheBypass("Active segment");

                var neighborLookAhead = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Neighbor segment") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal(2, client.CallCount);
                Assert.Equal("LookAhead #2", neighborLookAhead[0].Text);

                var retranslatedActive = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Active segment") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal(3, client.CallCount);
                Assert.Equal("Fresh active #3", retranslatedActive[0].Text);

                var cachedAfterRetranslate = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Active segment") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal(3, client.CallCount);
                Assert.Equal("Fresh active #3", cachedAfterRetranslate[0].Text);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public async Task Retranslate_AfterProfileChange_UsesNewPromptAndUpdatesResult()
        {
            var formalPreset = TradosLlmProvider.Quality.PromptPresetCatalog.All[1];
            var technicalPreset = TradosLlmProvider.Quality.PromptPresetCatalog.All[2];
            var client = new RecordingChatTranslationClient((request, call) =>
                request.SystemPrompt.Contains("technical") || request.SystemPrompt.Contains("Technical")
                    ? "Teknik çeviri"
                    : "Resmi çeviri");
            var cache = new TradosLlmProvider.Quality.TranslationMemoryCache(16);
            var settings = new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                PromptTemplate = formalPreset.Template,
                ContextSegmentCount = 0,
                GlossaryText = string.Empty
            };

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                var formalPipeline = new TradosLlmProvider.Quality.TranslationPipeline(settings, client, cache);
                var first = await formalPipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Initialize the module.") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal(1, client.CallCount);
                Assert.Equal("Resmi çeviri", first[0].Text);

                settings.PromptTemplate = technicalPreset.Template;
                PluginRuntimeState.RequestCacheBypass("Initialize the module.");

                var technicalPipeline = new TradosLlmProvider.Quality.TranslationPipeline(settings, client, cache);
                var second = await technicalPipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Initialize the module.") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal(2, client.CallCount);
                Assert.NotEqual(client.Requests[0].SystemPrompt, client.Requests[1].SystemPrompt);
                Assert.Equal("Teknik çeviri", second[0].Text);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public async Task Retranslate_WhenClientFailsOrReturnsEmpty_DoesNotCorruptExistingCache()
        {
            var mode = "ok";
            var client = new RecordingChatTranslationClient((request, call) =>
            {
                if (mode == "throw")
                {
                    throw new InvalidOperationException("Simulated API failure");
                }

                if (mode == "empty")
                {
                    return "   ";
                }

                return "Orijinal çeviri";
            });
            var cache = new TradosLlmProvider.Quality.TranslationMemoryCache(16);
            var settings = new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                ContextSegmentCount = 0,
                GlossaryText = string.Empty
            };
            var pipeline = new TradosLlmProvider.Quality.TranslationPipeline(settings, client, cache);

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                var initial = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Hello") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);
                Assert.Equal("Orijinal çeviri", initial[0].Text);

                mode = "throw";
                PluginRuntimeState.RequestCacheBypass("Hello");
                await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Hello") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None));

                mode = "empty";
                PluginRuntimeState.RequestCacheBypass("Hello");
                await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Hello") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None));

                mode = "throw";
                var afterFailures = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = new[] { TradosLlmProvider.Quality.TaggedTextElement.FromText("Hello") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);

                Assert.Equal("Orijinal çeviri", afterFailures[0].Text);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public async Task ScopedCacheBypass_MatchesTaggedSegmentPlainTextFromBilingualApi()
        {
            StudioAssemblyResolver.EnsureRegistered();
            await RunTaggedBypassMatchTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static async Task RunTaggedBypassMatchTest()
        {
            var cleanerType = typeof(PluginRuntimeState).Assembly.GetType("TradosLlmProvider.UI.StudioTranslationCacheCleaner");
            var extractMethod = cleanerType.GetMethod("ExtractPlainSourceText", BindingFlags.Static | BindingFlags.Public);
            Assert.NotNull(extractMethod);

            var bilingualSegment = new FakeBilingualSegment(
                new IAbstractMarkupData[]
                {
                    new FakeTextItem("Click "),
                    new FakeTagPlaceholderItem(),
                    new FakeTextItem("here")
                },
                "Click <tag/>here");

            var extracted = (string)extractMethod.Invoke(null, new object[] { bilingualSegment });
            Assert.Equal("Click here", extracted);

            var client = new RecordingChatTranslationClient((request, call) =>
                request.SourceText.Replace("Click ", call == 1 ? "İlk " : "Yeni "));
            var cache = new TradosLlmProvider.Quality.TranslationMemoryCache(16);
            var settings = new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                ContextSegmentCount = 0,
                GlossaryText = string.Empty
            };
            var pipeline = new TradosLlmProvider.Quality.TranslationPipeline(settings, client, cache);
            var elements = new[]
            {
                TradosLlmProvider.Quality.TaggedTextElement.FromText("Click "),
                TradosLlmProvider.Quality.TaggedTextElement.FromTag("TAG_OBJ"),
                TradosLlmProvider.Quality.TaggedTextElement.FromText("here")
            };

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                var first = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = elements,
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);
                Assert.Equal(1, client.CallCount);
                Assert.Equal("İlk ", first[0].Text);

                PluginRuntimeState.RequestCacheBypass(extracted);

                var second = await pipeline.TranslateAsync(
                    new TradosLlmProvider.Quality.SegmentTranslationRequest
                    {
                        Elements = elements,
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);
                Assert.Equal(2, client.CallCount);
                Assert.Equal("Yeni ", second[0].Text);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public void RetranslateExecuteForDocument_WhenTargetNonEmpty_AppliesOnActiveSegmentContentIsReady()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunRetranslateNonEmptyDocumentFlow();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunRetranslateNonEmptyDocumentFlow()
        {
            var executeRetranslate = typeof(RetranslateActiveSegmentAction).GetMethod(
                "ExecuteRetranslate",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(executeRetranslate);

            var pair = CreateEnToTr();
            var internalDoc = new FakeInternalDocument();
            var freshResults = new SearchResults();
            var freshUnit = new TranslationUnit(CreateSegment(pair, "Hello"), CreateSegment(pair, "Yeni çeviri"))
            {
                Origin = TranslationUnitOrigin.Nmt
            };
            freshResults.Add(new SearchResult(freshUnit));

            var targetNode = new object();
            var view = new FakeSideBySideView(targetNode, new FakeTranslationResults(freshResults));
            var docWrapper = new FakeDocumentWrapper(internalDoc, view);

            EventHandler readyHandlers = null;
            EventHandler translatedHandlers = null;
            EventHandler changedHandlers = null;
            var lookupCalls = 0;

            var prevContext = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                executeRetranslate.Invoke(
                    null,
                    new object[]
                    {
                        docWrapper,
                        "seg-1",
                        "Hello",
                        new Action<EventHandler>(h => readyHandlers += h),
                        new Action<EventHandler>(h => readyHandlers -= h),
                        new Action<EventHandler>(h => translatedHandlers += h),
                        new Action<EventHandler>(h => translatedHandlers -= h),
                        new Action<EventHandler>(h => changedHandlers += h),
                        new Action<EventHandler>(h => changedHandlers -= h),
                        new Func<string>(() => "seg-1"),
                        new System.Action(() =>
                        {
                            lookupCalls++;
                            readyHandlers?.Invoke(docWrapper, EventArgs.Empty);
                        })
                    });

                Assert.Equal(1, internalDoc.ClearCount);
                Assert.Equal(1, lookupCalls);
                Assert.Equal(1, internalDoc.ApplyCount);
                Assert.Same(targetNode, internalDoc.LastAppliedSegment);
                Assert.True(internalDoc.LastClearSegmentFlag);
                Assert.Null(readyHandlers);
                Assert.Null(translatedHandlers);
                Assert.Null(changedHandlers);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prevContext);
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public void RetranslateExecuteForDocument_RepeatedClicksDetachPriorSubscriptionAndFireCallbackOnce()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunRepeatedRetranslateClickTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunRepeatedRetranslateClickTest()
        {
            var executeRetranslate = typeof(RetranslateActiveSegmentAction).GetMethod(
                "ExecuteRetranslate",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(executeRetranslate);

            var pair = CreateEnToTr();
            var internalDoc = new FakeInternalDocument();
            var freshResults = new SearchResults();
            var freshUnit = new TranslationUnit(CreateSegment(pair, "Hello"), CreateSegment(pair, "Yeni çeviri"))
            {
                Origin = TranslationUnitOrigin.Nmt
            };
            freshResults.Add(new SearchResult(freshUnit));

            var targetNode = new object();
            var view = new FakeSideBySideView(targetNode, new FakeTranslationResults(freshResults));
            var docWrapper = new FakeDocumentWrapper(internalDoc, view);

            EventHandler readyHandlers = null;
            EventHandler translatedHandlers = null;
            EventHandler changedHandlers = null;
            var lookupCalls = 0;

            var prevContext = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                object[] BuildArgs() => new object[]
                {
                    docWrapper,
                    "seg-1",
                    "Hello",
                    new Action<EventHandler>(h => readyHandlers += h),
                    new Action<EventHandler>(h => readyHandlers -= h),
                    new Action<EventHandler>(h => translatedHandlers += h),
                    new Action<EventHandler>(h => translatedHandlers -= h),
                    new Action<EventHandler>(h => changedHandlers += h),
                    new Action<EventHandler>(h => changedHandlers -= h),
                    new Func<string>(() => "seg-1"),
                    new System.Action(() => lookupCalls++)
                };

                executeRetranslate.Invoke(null, BuildArgs());
                executeRetranslate.Invoke(null, BuildArgs());

                Assert.Equal(2, lookupCalls);
                Assert.NotNull(readyHandlers);
                Assert.Single(readyHandlers.GetInvocationList());
                Assert.NotNull(translatedHandlers);
                Assert.Single(translatedHandlers.GetInvocationList());
                Assert.NotNull(changedHandlers);
                Assert.Single(changedHandlers.GetInvocationList());

                readyHandlers.Invoke(docWrapper, EventArgs.Empty);

                Assert.Equal(1, internalDoc.ApplyCount);
                Assert.Null(readyHandlers);
                Assert.Null(translatedHandlers);
                Assert.Null(changedHandlers);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prevContext);
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public void ExecuteRetranslate_GuardsAppliedByStudioSegmentChangeAndTriggerFailure()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunExecuteRetranslateGuardsTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunExecuteRetranslateGuardsTest()
        {
            var executeRetranslate = typeof(RetranslateActiveSegmentAction).GetMethod(
                "ExecuteRetranslate",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(executeRetranslate);

            var pair = CreateEnToTr();
            FakeDocumentWrapper CreateDocWrapper(out FakeInternalDocument internalDoc)
            {
                internalDoc = new FakeInternalDocument();
                var freshResults = new SearchResults();
                var freshUnit = new TranslationUnit(CreateSegment(pair, "Hello"), CreateSegment(pair, "Yeni çeviri"))
                {
                    Origin = TranslationUnitOrigin.Nmt
                };
                freshResults.Add(new SearchResult(freshUnit));
                var view = new FakeSideBySideView(new object(), new FakeTranslationResults(freshResults));
                return new FakeDocumentWrapper(internalDoc, view);
            }

            var prevContext = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                // (a) Firing translatedHandlers sets appliedByStudio so readyHandlers does NOT call ApplySegmentTranslation a second time
                {
                    var docWrapper = CreateDocWrapper(out var internalDoc);
                    EventHandler readyHandlers = null;
                    EventHandler translatedHandlers = null;
                    EventHandler changedHandlers = null;

                    executeRetranslate.Invoke(null, new object[]
                    {
                        docWrapper, "seg-1", "Hello",
                        new Action<EventHandler>(h => readyHandlers += h),
                        new Action<EventHandler>(h => readyHandlers -= h),
                        new Action<EventHandler>(h => translatedHandlers += h),
                        new Action<EventHandler>(h => translatedHandlers -= h),
                        new Action<EventHandler>(h => changedHandlers += h),
                        new Action<EventHandler>(h => changedHandlers -= h),
                        new Func<string>(() => "seg-1"),
                        new System.Action(() =>
                        {
                            translatedHandlers?.Invoke(docWrapper, EventArgs.Empty);
                            readyHandlers?.Invoke(docWrapper, EventArgs.Empty);
                        })
                    });

                    Assert.Equal(0, internalDoc.ApplyCount);
                    Assert.Null(readyHandlers);
                    Assert.Null(translatedHandlers);
                    Assert.Null(changedHandlers);
                }

                // (b) getCurrentSegmentId() returning "seg-2" when targetSegmentId == "seg-1" skips ApplySegmentTranslation
                {
                    var docWrapper = CreateDocWrapper(out var internalDoc);
                    EventHandler readyHandlers = null;
                    EventHandler translatedHandlers = null;
                    EventHandler changedHandlers = null;

                    executeRetranslate.Invoke(null, new object[]
                    {
                        docWrapper, "seg-1", "Hello",
                        new Action<EventHandler>(h => readyHandlers += h),
                        new Action<EventHandler>(h => readyHandlers -= h),
                        new Action<EventHandler>(h => translatedHandlers += h),
                        new Action<EventHandler>(h => translatedHandlers -= h),
                        new Action<EventHandler>(h => changedHandlers += h),
                        new Action<EventHandler>(h => changedHandlers -= h),
                        new Func<string>(() => "seg-2"),
                        new System.Action(() => readyHandlers?.Invoke(docWrapper, EventArgs.Empty))
                    });

                    Assert.Equal(0, internalDoc.ApplyCount);
                    Assert.Null(readyHandlers);
                    Assert.Null(translatedHandlers);
                    Assert.Null(changedHandlers);
                }

                // (c) Firing changedHandlers detaches all handlers and clears PluginRuntimeState cache bypass
                {
                    var docWrapper = CreateDocWrapper(out var internalDoc);
                    EventHandler readyHandlers = null;
                    EventHandler translatedHandlers = null;
                    EventHandler changedHandlers = null;

                    executeRetranslate.Invoke(null, new object[]
                    {
                        docWrapper, "seg-1", "Hello",
                        new Action<EventHandler>(h => readyHandlers += h),
                        new Action<EventHandler>(h => readyHandlers -= h),
                        new Action<EventHandler>(h => translatedHandlers += h),
                        new Action<EventHandler>(h => translatedHandlers -= h),
                        new Action<EventHandler>(h => changedHandlers += h),
                        new Action<EventHandler>(h => changedHandlers -= h),
                        new Func<string>(() => "seg-1"),
                        new System.Action(() => { })
                    });

                    Assert.NotNull(changedHandlers);
                    changedHandlers.Invoke(docWrapper, EventArgs.Empty);

                    Assert.Null(readyHandlers);
                    Assert.Null(translatedHandlers);
                    Assert.Null(changedHandlers);
                    Assert.False(PluginRuntimeState.ConsumeCacheBypass("Hello"));
                    Assert.Equal(0, internalDoc.ApplyCount);
                }

                // (d) triggerLookup throwing detaches all handlers and clears cache bypass
                {
                    var docWrapper = CreateDocWrapper(out var internalDoc);
                    EventHandler readyHandlers = null;
                    EventHandler translatedHandlers = null;
                    EventHandler changedHandlers = null;

                    var tie = Assert.Throws<TargetInvocationException>(() => executeRetranslate.Invoke(null, new object[]
                    {
                        docWrapper, "seg-1", "Hello",
                        new Action<EventHandler>(h => readyHandlers += h),
                        new Action<EventHandler>(h => readyHandlers -= h),
                        new Action<EventHandler>(h => translatedHandlers += h),
                        new Action<EventHandler>(h => translatedHandlers -= h),
                        new Action<EventHandler>(h => changedHandlers += h),
                        new Action<EventHandler>(h => changedHandlers -= h),
                        new Func<string>(() => "seg-1"),
                        new System.Action(() => throw new InvalidOperationException("Lookup boom"))
                    }));

                    Assert.IsType<InvalidOperationException>(tie.InnerException);
                    Assert.Null(readyHandlers);
                    Assert.Null(translatedHandlers);
                    Assert.Null(changedHandlers);
                    Assert.False(PluginRuntimeState.ConsumeCacheBypass("Hello"));
                    Assert.Equal(0, internalDoc.ApplyCount);
                }
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prevContext);
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public void ReadOnlyLanguageDirectionWriteMethods_ReturnDiscardWithoutThrowing()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunReadOnlyWriteMethodsTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunReadOnlyWriteMethodsTest()
        {
            var pair = CreateEnToTr();
            var provider = new LlmTranslationProvider(new ProviderSettings(), "test-key");
            var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
            var units = new[] { CreateUnit(pair, "One"), CreateUnit(pair, "Two") };
            var importSettings = new ImportSettings();

            var singleAdd = direction.AddTranslationUnit(units[0], importSettings);
            Assert.NotNull(singleAdd);
            Assert.Equal(Sdl.LanguagePlatform.TranslationMemory.Action.Discard, singleAdd.Action);

            var batchAdd = direction.AddTranslationUnits(units, importSettings);
            Assert.Equal(2, batchAdd.Length);
            Assert.All(batchAdd, r => Assert.Equal(Sdl.LanguagePlatform.TranslationMemory.Action.Discard, r.Action));

            var addOrUpdate = direction.AddOrUpdateTranslationUnits(units, new[] { 1, 2 }, importSettings);
            Assert.Equal(2, addOrUpdate.Length);
            Assert.All(addOrUpdate, r => Assert.Equal(Sdl.LanguagePlatform.TranslationMemory.Action.Discard, r.Action));

            var maskedAdd = direction.AddTranslationUnitsMasked(units, importSettings, new[] { true, false });
            Assert.Equal(2, maskedAdd.Length);
            Assert.All(maskedAdd, r => Assert.Equal(Sdl.LanguagePlatform.TranslationMemory.Action.Discard, r.Action));

            var maskedAddOrUpdate = direction.AddOrUpdateTranslationUnitsMasked(units, new[] { 1, 2 }, importSettings, new[] { true, false });
            Assert.Equal(2, maskedAddOrUpdate.Length);
            Assert.All(maskedAddOrUpdate, r => Assert.Equal(Sdl.LanguagePlatform.TranslationMemory.Action.Discard, r.Action));

            var singleUpdate = direction.UpdateTranslationUnit(units[0]);
            Assert.NotNull(singleUpdate);
            Assert.Equal(Sdl.LanguagePlatform.TranslationMemory.Action.Discard, singleUpdate.Action);

            var batchUpdate = direction.UpdateTranslationUnits(units);
            Assert.Equal(2, batchUpdate.Length);
            Assert.All(batchUpdate, r => Assert.Equal(Sdl.LanguagePlatform.TranslationMemory.Action.Discard, r.Action));

            Assert.Empty(direction.AddTranslationUnits(null, importSettings));
            Assert.Empty(direction.UpdateTranslationUnits(Array.Empty<TranslationUnit>()));
        }

        [Fact]
        public void UpdateConfigurationAndLoadState_ResetProviderTranslationCache()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunProviderCacheResetTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunProviderCacheResetTest()
        {
            using (var server = new CountingOpenAiLoopbackServer("Merhaba"))
            {
                var pair = CreateEnToTr();
                var settings = CreateLoopbackSettings(server.BaseUrl, enableBatch: false);
                var provider = new LlmTranslationProvider(settings, "test-key");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var searchSettings = new SearchSettings();

                try
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                    PluginRuntimeState.ClearCacheBypass();

                    var first = direction.SearchSegment(searchSettings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, first.Count);
                    Assert.Equal(1, server.RequestCount);

                    var cached = direction.SearchSegment(searchSettings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, cached.Count);
                    Assert.Equal(1, server.RequestCount);

                    provider.UpdateConfiguration(settings, "test-key");
                    var afterUpdate = direction.SearchSegment(searchSettings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, afterUpdate.Count);
                    Assert.Equal(2, server.RequestCount);

                    provider.LoadState(provider.SerializeState());
                    var afterLoadState = direction.SearchSegment(searchSettings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, afterLoadState.Count);
                    Assert.Equal(3, server.RequestCount);
                }
                finally
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                    PluginRuntimeState.ClearCacheBypass();
                }
            }
        }

        private sealed class FakeTextProperties : ITextProperties
        {
            public FakeTextProperties(string text)
            {
                Text = text;
            }

            public string Text { get; set; }

            public object Clone() => new FakeTextProperties(Text);
        }

        private sealed class FakeTextItem : IText
        {
            public FakeTextItem(string text)
            {
                Properties = new FakeTextProperties(text);
            }

            public ITextProperties Properties { get; set; }
            public IAbstractMarkupDataContainer Parent { get; set; }
            public int IndexInParent => 0;
            public ISegment ParentSegment => null;
            public IParagraph ParentParagraph => null;
            public int UniqueId { get; set; }
            public void AcceptVisitor(IMarkupDataVisitor visitor) { }
            public object Clone() => new FakeTextItem(Properties.Text);
            public void RemoveFromParent() { }
            public IText Split(int beforeIndex) => null;
        }

        private sealed class FakeTagPlaceholderItem : IAbstractMarkupData
        {
            public IAbstractMarkupDataContainer Parent { get; set; }
            public int IndexInParent => 0;
            public ISegment ParentSegment => null;
            public IParagraph ParentParagraph => null;
            public int UniqueId { get; set; }
            public void AcceptVisitor(IMarkupDataVisitor visitor) { }
            public object Clone() => new FakeTagPlaceholderItem();
            public void RemoveFromParent() { }
        }

        private sealed class FakeBilingualSegment : ISegment
        {
            private readonly IEnumerable<IAbstractMarkupData> _items;
            private readonly string _toStringValue;

            public FakeBilingualSegment(IEnumerable<IAbstractMarkupData> items, string toStringValue)
            {
                _items = items;
                _toStringValue = toStringValue;
            }

            public ISegmentPairProperties Properties { get; set; }
            public IEnumerable<IAbstractMarkupData> AllSubItems => _items;
            public bool CanBeSplit => false;
            public IEnumerable<Location> Locations => Array.Empty<Location>();
            public IAbstractMarkupDataContainer Parent { get; set; }
            public int IndexInParent => 0;
            public ISegment ParentSegment => this;
            public IParagraph ParentParagraph => null;
            public IParagraphUnit ParentParagraphUnit => null;
            public int UniqueId { get; set; }
            public int Count => 0;
            public bool IsReadOnly => true;
            public IAbstractMarkupData this[int index] { get => null; set { } }
            public void AcceptVisitor(IMarkupDataVisitor visitor) { }
            public void Add(IAbstractMarkupData item) { }
            public void Clear() { }
            public object Clone() => this;
            public bool Contains(IAbstractMarkupData item) => false;
            public void CopyTo(IAbstractMarkupData[] array, int arrayIndex) { }
            public Location Find(Predicate<Location> match) => null;
            public Location Find(Location startLocation, Predicate<Location> match) => null;
            public IAbstractMarkupData Find(Predicate<IAbstractMarkupData> match) => null;
            public IEnumerable<Location> GetLocationsFrom(Location startingLocation) => Array.Empty<Location>();
            public void ForEachSubItem(Action<IAbstractMarkupData> action) { }
            public IEnumerator<IAbstractMarkupData> GetEnumerator() => _items.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _items.GetEnumerator();
            public int IndexOf(IAbstractMarkupData item) => -1;
            public void Insert(int index, IAbstractMarkupData item) { }
            public void MoveAllItemsTo(IAbstractMarkupDataContainer destinationContainer) { }
            public void MoveAllItemsTo(IAbstractMarkupDataContainer destinationContainer, int insertIndex) { }
            public void MoveItemsTo(IAbstractMarkupDataContainer destinationContainer, int startIndex, int count) { }
            public void MoveItemsTo(IAbstractMarkupDataContainer destinationContainer, int destinationIndex, int startIndex, int count) { }
            public bool Remove(IAbstractMarkupData item) => false;
            public void RemoveAt(int index) { }
            public void RemoveFromParent() { }
            public IAbstractMarkupDataContainer Split(int beforeIndex) => null;
            public override string ToString() => _toStringValue;
        }

        private sealed class FakeDocumentWrapper
        {
            private readonly FakeSideBySideView _sideBySideView;

            public FakeDocumentWrapper(FakeInternalDocument internalDocument, FakeSideBySideView sideBySideView)
            {
                InternalDocument = internalDocument;
                _sideBySideView = sideBySideView;
            }

            private FakeInternalDocument InternalDocument { get; }
        }

        private sealed class FakeSideBySideView
        {
            public FakeSideBySideView(object activeTargetSegment, FakeTranslationResults activeSegmentTranslationResults)
            {
                ActiveTargetSegment = activeTargetSegment;
                ActiveSegmentTranslationResults = activeSegmentTranslationResults;
            }

            public object ActiveTargetSegment { get; }

            public FakeTranslationResults ActiveSegmentTranslationResults { get; }
        }

        private sealed class FakeTranslationResults
        {
            public FakeTranslationResults(SearchResults lookupResults)
            {
                LookupResults = lookupResults;
            }

            public SearchResults LookupResults { get; }
        }

        private sealed class FakeInternalDocument
        {
            public int ClearCount { get; private set; }

            public int ApplyCount { get; private set; }

            public object LastAppliedSegment { get; private set; }

            public bool LastClearSegmentFlag { get; private set; }

            public void ClearTranslationCache()
            {
                ClearCount++;
            }

            public void ApplySegmentTranslation(object segment, SearchResult searchResult, bool clearSegment)
            {
                ApplyCount++;
                LastAppliedSegment = segment;
                LastClearSegmentFlag = clearSegment;
            }
        }

        private sealed class CountingOpenAiLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly string _replyText;
            private readonly Task _acceptLoop;
            private int _requestCount;

            public CountingOpenAiLoopbackServer(string replyText)
            {
                _replyText = replyText;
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

                                    bodyBytesRead += read;
                                }
                            }

                            var body = "{\"choices\":[{\"message\":{\"content\":\"" + _replyText + "\"}}]}";
                            var bodyBytes = Encoding.UTF8.GetBytes(body);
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
                try
                {
                    _listener.Stop();
                }
                catch
                {
                }

                try
                {
                    _acceptLoop.Wait(TimeSpan.FromSeconds(2));
                }
                catch
                {
                }

                _cts.Dispose();
            }
        }
    }
}
