using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Sdl.LanguagePlatform.Core;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    internal sealed class RecordingChatTranslationClient : IChatTranslationClient
    {
        private readonly Func<ChatTranslationRequest, int, string> _responder;

        public RecordingChatTranslationClient(Func<ChatTranslationRequest, int, string> responder)
        {
            _responder = responder;
        }

        public List<ChatTranslationRequest> Requests { get; } = new List<ChatTranslationRequest>();

        public int CallCount => Requests.Count;

        public Task<ChatTranslationResponse> TranslateAsync(
            ChatTranslationRequest request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            var text = _responder(request, Requests.Count);
            return Task.FromResult(new ChatTranslationResponse
            {
                TranslatedText = text,
                Model = "test-model"
            });
        }
    }

    [Collection("PluginRuntimeState")]
    public sealed class TranslationPipelineTests
    {
        static TranslationPipelineTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        private static ProviderSettings CreateSettings()
        {
            return new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                ContextSegmentCount = 0,
                GlossaryText = string.Empty
            };
        }

        private static SegmentTranslationRequest CreateRequest(params TaggedTextElement[] elements)
        {
            return new SegmentTranslationRequest
            {
                Elements = elements,
                SourceLanguage = "English",
                TargetLanguage = "Turkish"
            };
        }

        [Fact]
        public async Task TranslateAsync_CleansOutputAndRestoresTags()
        {
            var tag = new object();
            var client = new RecordingChatTranslationClient((request, call) => "Çeviri: ⟦TAG_0001⟧Merhaba dünya");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromTag(tag), TaggedTextElement.FromText("Hello world")),
                CancellationToken.None);

            Assert.Equal(2, result.Count);
            Assert.Same(tag, result[0].TagValue);
            Assert.Equal("Merhaba dünya", result[1].Text);
        }

        [Fact]
        public async Task TranslateAsync_ServesSecondIdenticalCallFromCache()
        {
            var client = new RecordingChatTranslationClient((request, call) => "Merhaba");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            await pipeline.TranslateAsync(CreateRequest(TaggedTextElement.FromText("Hello")), CancellationToken.None);
            var second = await pipeline.TranslateAsync(CreateRequest(TaggedTextElement.FromText("Hello")), CancellationToken.None);

            Assert.Equal(1, client.CallCount);
            Assert.Equal("Merhaba", second[0].Text);
        }

        [Fact]
        public async Task TranslateAsync_DoesNotUseCacheWhenDisabled()
        {
            var settings = CreateSettings();
            settings.EnableCache = false;
            var client = new RecordingChatTranslationClient((request, call) => "Merhaba");
            var pipeline = new TranslationPipeline(settings, client, new TranslationMemoryCache(16));

            await pipeline.TranslateAsync(CreateRequest(TaggedTextElement.FromText("Hello")), CancellationToken.None);
            await pipeline.TranslateAsync(CreateRequest(TaggedTextElement.FromText("Hello")), CancellationToken.None);

            Assert.Equal(2, client.CallCount);
        }

        [Theory]
        [InlineData("en", "English")]
        [InlineData("tr-TR", "Turkish")]
        public async Task TranslateAsync_TreatsLanguageAliasesAsSameLanguage(string source, string target)
        {
            var client = new RecordingChatTranslationClient((request, call) => "Should not be called");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = new[] { TaggedTextElement.FromText("Original") },
                    SourceLanguage = source,
                    TargetLanguage = target
                },
                CancellationToken.None);

            Assert.Equal("Original", result[0].Text);
            Assert.Equal(0, client.CallCount);
        }

        [Fact]
        public async Task TranslateAsync_DoesNotTreatChineseScriptVariantsAsSameLanguage()
        {
            var client = new RecordingChatTranslationClient((request, call) => "軟件");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = new[] { TaggedTextElement.FromText("软件") },
                    SourceLanguage = "Chinese (Simplified)",
                    TargetLanguage = "Chinese (Traditional)"
                },
                CancellationToken.None);

            Assert.Equal("軟件", result[0].Text);
            Assert.Equal(1, client.CallCount);
        }

        [Fact]
        public async Task TranslateAsync_PutsMatchingGlossaryTermsIntoSystemPrompt()
        {
            var settings = CreateSettings();
            settings.GlossaryText = "car=araba\nhouse=ev";
            var client = new RecordingChatTranslationClient((request, call) => "Araba kırmızı");
            var pipeline = new TranslationPipeline(settings, client, new TranslationMemoryCache(16));

            await pipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromText("The car is red")),
                CancellationToken.None);

            var prompt = client.Requests[0].SystemPrompt;
            Assert.Contains("car => araba", prompt);
            Assert.DoesNotContain("house => ev", prompt);
        }

        [Fact]
        public async Task TranslateAsync_LimitsContextToConfiguredSegmentCount()
        {
            var settings = CreateSettings();
            settings.ContextSegmentCount = 1;
            var client = new RecordingChatTranslationClient((chatRequest, call) => "Merhaba");
            var pipeline = new TranslationPipeline(settings, client, new TranslationMemoryCache(16));

            var request = CreateRequest(TaggedTextElement.FromText("Hello"));
            request.PreviousSegments = new[] { "Far away sentence.", "Nearest sentence." };
            request.NextSegments = new[] { "Following sentence.", "Later sentence." };

            await pipeline.TranslateAsync(request, CancellationToken.None);

            var prompt = client.Requests[0].SystemPrompt;
            Assert.Contains("Previous: Nearest sentence.", prompt);
            Assert.DoesNotContain("Far away sentence.", prompt);
            Assert.Contains("Next: Following sentence.", prompt);
            Assert.DoesNotContain("Later sentence.", prompt);
        }

        [Fact]
        public async Task TranslateAsync_RetriesOnceWhenModelDropsTag()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
                call == 1 ? "Merhaba" : "⟦TAG_0001⟧Merhaba");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromTag(new object()), TaggedTextElement.FromText("Hello")),
                CancellationToken.None);

            Assert.Equal(2, client.CallCount);
            Assert.Equal(2, result.Count);
            Assert.Contains(TagRetryCoordinator.TagPreservationSystemInstruction, client.Requests[0].SystemPrompt);
            Assert.Contains(TagRetryCoordinator.TagRetrySystemInstruction, client.Requests[1].SystemPrompt);
            Assert.Equal("⟦TAG_0001⟧Hello", client.Requests[0].SourceText);
            Assert.Equal("⟦TAG_0001⟧Hello", client.Requests[1].SourceText);
        }

        [Fact]
        public async Task TranslateBatchAsync_SendsJsonArrayRequestAndReturnsEachTranslation()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
                "{\"translations\":[\"Merhaba\",\"Günaydın\"]}");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateBatchAsync(
                new[] { "Hello", "Good morning" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(1, client.CallCount);
            Assert.Contains("[\"Hello\",\"Good morning\"]", client.Requests[0].SourceText);
            Assert.Equal(new[] { "Merhaba", "Günaydın" }, result);
        }

        [Fact]
        public async Task TranslateBatchAsync_FencedJsonAndEmbeddedNumberedLines_ParseCleanly()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
                "```json\n{\"translations\":[\"Satır 1\\n2. Alt öğe\",\"İkinci segment\"]}\n```");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateBatchAsync(
                new[] { "Line 1\n2. Sub-item", "Second segment" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(1, client.CallCount);
            Assert.Equal(new[] { "Satır 1\n2. Alt öğe", "İkinci segment" }, result);
        }

        [Fact]
        public async Task TranslateBatchAsync_FallsBackPerSegmentWhenBatchCountMismatches()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
            {
                if (call == 1)
                {
                    return "{\"translations\":[\"Sadece tek\"]}";
                }

                return request.SourceText == "Hello" ? "Merhaba" : "Günaydın";
            });
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateBatchAsync(
                new[] { "Hello", "Good morning" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(3, client.CallCount);
            Assert.Equal(new[] { "Merhaba", "Günaydın" }, result);
        }

        [Fact]
        public async Task TranslateBatchAsync_FallbackDoesNotPopulateCache()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
            {
                if (call == 1)
                {
                    return "{\"translations\":[\"Sadece tek\"]}";
                }

                return request.SourceText == "Hello" ? "Merhaba" : "Günaydın";
            });
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            await pipeline.TranslateBatchAsync(
                new[] { "Hello", "Good morning" },
                "English",
                "Turkish",
                CancellationToken.None);
            var callsAfterBatch = client.CallCount;

            await pipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromText("Hello")),
                CancellationToken.None);

            Assert.Equal(callsAfterBatch + 1, client.CallCount);
        }

        [Fact]
        public async Task TranslateAsync_ConsecutiveIdenticalTaggedSegments_ReturnNonEmptyTranslationOnCacheHitWithCurrentTags()
        {
            var firstTag = new object();
            var secondTag = new object();
            var client = new RecordingChatTranslationClient((request, call) => "⟦TAG_0001⟧Merhaba");
            var cache = new TranslationMemoryCache(16);
            var settings = CreateSettings();

            var firstPipeline = new TranslationPipeline(settings, client, cache);
            var first = await firstPipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromTag(firstTag), TaggedTextElement.FromText("Hello")),
                CancellationToken.None);

            var secondPipeline = new TranslationPipeline(settings, client, cache);
            var second = await secondPipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromTag(secondTag), TaggedTextElement.FromText("Hello")),
                CancellationToken.None);

            Assert.Equal(1, client.CallCount);
            Assert.Equal(2, first.Count);
            Assert.Equal(2, second.Count);
            Assert.Same(firstTag, first[0].TagValue);
            Assert.Same(secondTag, second[0].TagValue);
            Assert.Equal("Merhaba", second[1].Text);
        }

        [Fact]
        public async Task TranslateAsync_DoesNotCacheEmptyTranslationResponse()
        {
            var returnEmpty = true;
            var client = new RecordingChatTranslationClient((request, call) => returnEmpty ? "   " : "Merhaba");
            var cache = new TranslationMemoryCache(16);
            var pipeline = new TranslationPipeline(CreateSettings(), client, cache);

            await Assert.ThrowsAsync<InvalidOperationException>(() => pipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromText("Hello")),
                CancellationToken.None));
            Assert.Equal(2, client.CallCount);

            returnEmpty = false;
            var second = await pipeline.TranslateAsync(
                CreateRequest(TaggedTextElement.FromText("Hello")),
                CancellationToken.None);

            Assert.Equal(3, client.CallCount);
            Assert.Single(second);
            Assert.Equal("Merhaba", second[0].Text);
        }

        [Fact]
        public async Task TranslateAsync_WhenRuntimeToggleDisabled_ShortCircuitsWithoutApiOrCacheAndResumesWhenReenabled()
        {
            var client = new RecordingChatTranslationClient((request, call) => "Merhaba");
            var cache = new TranslationMemoryCache(16);
            var settings = CreateSettings();
            var pipeline = new TranslationPipeline(settings, client, cache);

            try
            {
                PluginRuntimeState.IsTranslationEnabled = false;
                var disabledResult = await pipeline.TranslateAsync(
                    CreateRequest(TaggedTextElement.FromText("Hello")),
                    CancellationToken.None);

                Assert.Empty(disabledResult);
                Assert.Equal(0, client.CallCount);

                PluginRuntimeState.IsTranslationEnabled = true;
                var resumedResult = await pipeline.TranslateAsync(
                    CreateRequest(TaggedTextElement.FromText("Hello")),
                    CancellationToken.None);

                Assert.Equal(1, client.CallCount);
                Assert.Single(resumedResult);
                Assert.Equal("Merhaba", resumedResult[0].Text);

                var cachedResult = await pipeline.TranslateAsync(
                    CreateRequest(TaggedTextElement.FromText("Hello")),
                    CancellationToken.None);

                Assert.Equal(1, client.CallCount);
                Assert.Equal("Merhaba", cachedResult[0].Text);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
            }
        }

        [Fact]
        public async Task TranslateBatchAsync_WhenRuntimeToggleDisabled_ShortCircuitsWithoutApiAndResumesWhenReenabled()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
                "{\"translations\":[\"Merhaba\",\"Günaydın\"]}");
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            try
            {
                PluginRuntimeState.IsTranslationEnabled = false;
                var disabledResult = await pipeline.TranslateBatchAsync(
                    new[] { "Hello", "Good morning" },
                    "English",
                    "Turkish",
                    CancellationToken.None);

                Assert.Equal(0, client.CallCount);
                Assert.Equal(new[] { string.Empty, string.Empty }, disabledResult);

                var toggledBackOn = PluginRuntimeState.ToggleTranslationEnabled();
                Assert.True(toggledBackOn);

                var resumedResult = await pipeline.TranslateBatchAsync(
                    new[] { "Hello", "Good morning" },
                    "English",
                    "Turkish",
                    CancellationToken.None);

                Assert.Equal(1, client.CallCount);
                Assert.Equal(new[] { "Merhaba", "Günaydın" }, resumedResult);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
            }
        }

        [Fact]
        public async Task TranslateAsync_OneShotCacheBypass_ForcesFreshCallUpdatesCacheAndResumesCacheHits()
        {
            var client = new RecordingChatTranslationClient((request, call) => call == 1 ? "İlk çeviri" : "Yeni çeviri");
            var cache = new TranslationMemoryCache(16);
            var pipeline = new TranslationPipeline(CreateSettings(), client, cache);

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();

                var first = await pipeline.TranslateAsync(
                    CreateRequest(TaggedTextElement.FromText("Hello")),
                    CancellationToken.None);
                var secondCached = await pipeline.TranslateAsync(
                    CreateRequest(TaggedTextElement.FromText("Hello")),
                    CancellationToken.None);

                Assert.Equal(1, client.CallCount);
                Assert.Equal("İlk çeviri", first[0].Text);
                Assert.Equal("İlk çeviri", secondCached[0].Text);

                PluginRuntimeState.RequestCacheBypass();
                var bypassed = await pipeline.TranslateAsync(
                    CreateRequest(TaggedTextElement.FromText("Hello")),
                    CancellationToken.None);

                Assert.Equal(2, client.CallCount);
                Assert.Equal("Yeni çeviri", bypassed[0].Text);

                var subsequentCached = await pipeline.TranslateAsync(
                    CreateRequest(TaggedTextElement.FromText("Hello")),
                    CancellationToken.None);

                Assert.Equal(2, client.CallCount);
                Assert.Equal("Yeni çeviri", subsequentCached[0].Text);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ClearCacheBypass();
            }
        }

        [Fact]
        public async Task TranslateAsync_CacheKeyDistinguishesStandaloneVsPairedTagTopology()
        {
            StudioAssemblyResolver.EnsureRegistered();
            await RunTagTopologyCacheTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static async Task RunTagTopologyCacheTest()
        {
            var standalone1 = new Tag(TagType.Standalone, "s1", 1);
            var standalone2 = new Tag(TagType.Standalone, "s2", 2);
            var startTag = new Tag(TagType.Start, "b", 1);
            var endTag = new Tag(TagType.End, "b", 1);

            var client = new RecordingChatTranslationClient((request, call) =>
                call == 1 ? "⟦TAG_0002⟧Merhaba⟦TAG_0001⟧" : "⟦TAG_0001⟧Merhaba⟦TAG_0002⟧");
            var cache = new TranslationMemoryCache(16);
            var pipeline = new TranslationPipeline(CreateSettings(), client, cache);

            var standaloneResult = await pipeline.TranslateAsync(
                CreateRequest(
                    TaggedTextElement.FromTag(standalone1),
                    TaggedTextElement.FromText("Hello"),
                    TaggedTextElement.FromTag(standalone2)),
                CancellationToken.None);

            var pairedResult = await pipeline.TranslateAsync(
                CreateRequest(
                    TaggedTextElement.FromTag(startTag),
                    TaggedTextElement.FromText("Hello"),
                    TaggedTextElement.FromTag(endTag)),
                CancellationToken.None);

            Assert.Equal(2, client.CallCount);
            Assert.Same(standalone2, standaloneResult[0].TagValue);
            Assert.Same(standalone1, standaloneResult[2].TagValue);
            Assert.Same(startTag, pairedResult[0].TagValue);
            Assert.Equal("Merhaba", pairedResult[1].Text);
            Assert.Same(endTag, pairedResult[2].TagValue);
        }

        [Fact]
        public async Task TranslateBatchAsync_HonorsConfiguredPromptTemplate()
        {
            var settings = CreateSettings();
            settings.PromptTemplate = "CUSTOM_MILITARY_TONE translate {sourceLang} to {targetLang}. Context: {context}. Glossary: {glossary}. Text: {text}";
            var client = new RecordingChatTranslationClient((request, call) =>
                "{\"translations\":[\"Merhaba\",\"Dünya\"]}");
            var pipeline = new TranslationPipeline(settings, client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateBatchAsync(
                new[] { "Hello", "World" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(1, client.CallCount);
            Assert.Contains("CUSTOM_MILITARY_TONE", client.Requests[0].SystemPrompt);
            Assert.Equal(new[] { "Merhaba", "Dünya" }, result);
        }

        [Fact]
        public async Task TranslateBatchAsync_FallsBackPerSegmentWhenBatchItemIsEmptyOrWhitespace()
        {
            var client = new RecordingChatTranslationClient((request, call) =>
            {
                if (call == 1)
                {
                    return "{\"translations\":[\"Merhaba\",\"   \"]}";
                }

                return request.SourceText == "Hello" ? "Merhaba" : "Günaydın";
            });
            var pipeline = new TranslationPipeline(CreateSettings(), client, new TranslationMemoryCache(16));

            var result = await pipeline.TranslateBatchAsync(
                new[] { "Hello", "Good morning" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(3, client.CallCount);
            Assert.Equal(new[] { "Merhaba", "Günaydın" }, result);
        }
    }
}
