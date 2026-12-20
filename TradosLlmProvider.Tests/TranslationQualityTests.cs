using System.Globalization;
using System.Threading;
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
        public void Clean_PreservesMultipleQuotedItemsAndQuotedSourceSegments()
        {
            Assert.Equal("\"Save\" and \"Cancel\"", TranslationOutputCleaner.Clean("\"Save\" and \"Cancel\""));
            Assert.Equal("\"Kaydet\" ve \"İptal\"", TranslationOutputCleaner.Clean("\"Kaydet\" ve \"İptal\"", "Click \"Save\" and \"Cancel\""));
            Assert.Equal("\"Merhaba\"", TranslationOutputCleaner.Clean("\"Merhaba\"", "\"Hello\""));
            Assert.Equal("“Merhaba”", TranslationOutputCleaner.Clean("“Merhaba”", "“Hello”"));
        }

        [Fact]
        public void Clean_UnwrapsSingleLineFencesAndPreservesMultiBlockFences()
        {
            Assert.Equal("Merhaba", TranslationOutputCleaner.Clean("```Merhaba```"));
            Assert.Equal("Hello world", TranslationOutputCleaner.Clean("```Hello world```"));

            const string multiBlock = "```first```\nmiddle\n```second```";
            Assert.Equal(multiBlock, TranslationOutputCleaner.Clean(multiBlock));
        }

        [Fact]
        public void Clean_StripsUppercaseEnglishPrefixesUnderTurkishCulture()
        {
            var previousCulture = Thread.CurrentThread.CurrentCulture;
            var previousUiCulture = Thread.CurrentThread.CurrentUICulture;
            try
            {
                var trCulture = new CultureInfo("tr-TR");
                Thread.CurrentThread.CurrentCulture = trCulture;
                Thread.CurrentThread.CurrentUICulture = trCulture;

                Assert.Equal("Hello", TranslationOutputCleaner.Clean("TRANSLATION: Hello"));
                Assert.Equal("Hello", TranslationOutputCleaner.Clean("HERE IS THE TRANSLATION: Hello"));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previousCulture;
                Thread.CurrentThread.CurrentUICulture = previousUiCulture;
            }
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

        [Fact]
        public void TranslationCacheKey_DoesNotCollideWhenFieldsContainSeparators()
        {
            var first = TranslationCacheKey.Create("a\u001Fb", "en", "tr", "m", "p", "s");
            var second = TranslationCacheKey.Create("a", "b\u001Fen", "tr", "m", "p", "s");

            Assert.NotEqual(first, second);
        }

        [Fact]
        public void MemoryCache_EvictsLeastRecentlyUsedEntryWhenCapacityExceeded()
        {
            var cache = new TranslationMemoryCache(2);
            var keyA = TranslationCacheKey.Create("A", "en", "tr", "m", "p");
            var keyB = TranslationCacheKey.Create("B", "en", "tr", "m", "p");
            var keyC = TranslationCacheKey.Create("C", "en", "tr", "m", "p");

            cache.Set(keyA, "A1");
            cache.Set(keyB, "B1");
            Assert.True(cache.TryGet(keyA, out _));

            cache.Set(keyC, "C1");

            Assert.True(cache.TryGet(keyA, out var valA));
            Assert.Equal("A1", valA);
            Assert.False(cache.TryGet(keyB, out _));
            Assert.True(cache.TryGet(keyC, out var valC));
            Assert.Equal("C1", valC);
        }
    }
}
