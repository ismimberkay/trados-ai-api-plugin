using System;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class BatchAndGlossaryTests
    {
        [Fact]
        public void BuildUserMessage_NumbersEverySegmentOnItsOwnLine()
        {
            var message = BatchTranslationCodec.BuildUserMessage(new[] { "Hello", "Good morning" });

            Assert.Contains("1. Hello", message);
            Assert.Contains("2. Good morning", message);
        }

        [Fact]
        public void ParseResponse_ReadsTranslationsArrayInOrder()
        {
            var parsed = BatchTranslationCodec.ParseResponse("{\"translations\":[\"Merhaba\",\"Günaydın\"]}", 2);

            Assert.Equal(new[] { "Merhaba", "Günaydın" }, parsed);
        }

        [Fact]
        public void ParseResponse_RejectsWrongNumberOfTranslations()
        {
            Assert.Throws<FormatException>(() =>
                BatchTranslationCodec.ParseResponse("{\"translations\":[\"Merhaba\"]}", 2));
        }

        [Fact]
        public void Glossary_FormatsOnlyTermsPresentInSourceText()
        {
            var glossary = GlossaryFormatter.Parse("car=araba\nhouse = ev\n\ninvalid line\n");

            var formatted = GlossaryFormatter.FormatForText(glossary, "The car is red");

            Assert.Contains("car => araba", formatted);
            Assert.DoesNotContain("house", formatted);
        }

        [Fact]
        public void Context_FormatsNeighbouringSegmentsWithPositionLabels()
        {
            var context = ContextFormatter.Format(
                new[] { "First sentence.", "Second sentence." },
                new[] { "Fourth sentence." });

            Assert.Contains("Previous: First sentence.", context);
            Assert.Contains("Previous: Second sentence.", context);
            Assert.Contains("Next: Fourth sentence.", context);
        }
    }
}
