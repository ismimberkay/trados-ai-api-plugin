using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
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

    public sealed class TranslationPipelineTests
    {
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
        }

        [Fact]
        public async Task TranslateBatchAsync_SendsOneNumberedRequestAndReturnsEachTranslation()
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
            Assert.Contains("1. Hello", client.Requests[0].SourceText);
            Assert.Equal(new[] { "Merhaba", "Günaydın" }, result);
        }
    }
}
