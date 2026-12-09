using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class TranslationQualityTests
    {
        [Theory]
        [InlineData("```text\nMerhaba\n```", "Merhaba")]
        [InlineData("Çeviri: Merhaba", "Merhaba")]
        [InlineData("\"Merhaba\"", "Merhaba")]
        [InlineData("Translation: Hello", "Hello")]
        public void Clean_RemovesCommonModelWrappers(string value, string expected)
        {
            Assert.Equal(expected, TranslationOutputCleaner.Clean(value));
        }

        [Fact]
        public void MemoryCache_UsesSourceLanguagesModelAndPromptAsKey()
        {
            var cache = new TranslationMemoryCache(10);
            var firstKey = TranslationCacheKey.Create("Hello", "en-US", "tr-TR", "model-a", "prompt-a");
            var sameKey = TranslationCacheKey.Create("Hello", "en-US", "tr-TR", "model-a", "prompt-a");
            var differentPrompt = TranslationCacheKey.Create("Hello", "en-US", "tr-TR", "model-a", "prompt-b");

            cache.Set(firstKey, "Merhaba");

            Assert.True(cache.TryGet(sameKey, out var cached));
            Assert.Equal("Merhaba", cached);
            Assert.False(cache.TryGet(differentPrompt, out _));
        }
    }
}
