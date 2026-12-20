using System;
using System.Globalization;
using System.Threading;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class BatchAndGlossaryTests
    {
        [Fact]
        public void BuildUserMessage_SerializesSegmentsAsJsonArray()
        {
            var message = BatchTranslationCodec.BuildUserMessage(new[] { "Hello", "Good morning" });

            Assert.Contains("[\"Hello\",\"Good morning\"]", message);
        }

        [Fact]
        public void BuildUserMessage_PreservesEmbeddedNumberedLinesInsideSegments()
        {
            var message = BatchTranslationCodec.BuildUserMessage(new[] { "Line 1\n2. Sub-item", "Second segment" });

            Assert.Contains("Line 1\\n2. Sub-item", message);
            Assert.Contains("Second segment", message);
        }

        [Fact]
        public void ParseResponse_ReadsTranslationsArrayInOrder()
        {
            var parsed = BatchTranslationCodec.ParseResponse("{\"translations\":[\"Merhaba\",\"Günaydın\"]}", 2);

            Assert.Equal(new[] { "Merhaba", "Günaydın" }, parsed);
        }

        [Fact]
        public void ParseResponse_ParsesFencedJsonAndSurroundingProse()
        {
            var fenced = "Here is the JSON:\n```json\n{\"translations\":[\"Merhaba\",\"Günaydın\"]}\n```";
            var parsed = BatchTranslationCodec.ParseResponse(fenced, 2);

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
        public void GlossaryFileParser_RoundTripsEqualsInSourceTerm()
        {
            var imported = GlossaryFileParser.ParseContent("A=B;A eşittir B\nnormal;standart");
            Assert.Equal(2, imported.Count);
            Assert.Equal("A=B", imported[0].Source);
            Assert.Equal("A eşittir B", imported[0].Target);

            var merged = GlossaryFileParser.Merge(string.Empty, imported);
            Assert.Contains("A\\=B=A eşittir B", merged.MergedText);

            var reparsed = GlossaryFormatter.Parse(merged.MergedText);
            Assert.Equal(2, reparsed.Count);
            Assert.Equal("A=B", reparsed[0].Source);
            Assert.Equal("A eşittir B", reparsed[0].Target);
        }

        [Fact]
        public void GlossaryMatchingAndMerge_WorkCorrectlyUnderTurkishCulture()
        {
            var previousCulture = Thread.CurrentThread.CurrentCulture;
            var previousUiCulture = Thread.CurrentThread.CurrentUICulture;
            try
            {
                var trCulture = new CultureInfo("tr-TR");
                Thread.CurrentThread.CurrentCulture = trCulture;
                Thread.CurrentThread.CurrentUICulture = trCulture;

                var merged = GlossaryFileParser.Merge(
                    "info=bilgi",
                    GlossaryFileParser.ParseContent("INFO;bilgi2\nindex;dizin"));

                Assert.Equal(1, merged.ImportedCount);
                Assert.Equal(1, merged.SkippedDuplicateCount);

                var parsed = GlossaryFormatter.Parse(merged.MergedText);
                var formatted = GlossaryFormatter.FormatForText(parsed, "Check the INFO and INDEX now.");

                Assert.Contains("info => bilgi", formatted);
                Assert.Contains("index => dizin", formatted);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previousCulture;
                Thread.CurrentThread.CurrentUICulture = previousUiCulture;
            }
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

        [Fact]
        public void ParseResponse_HandlesJsonValuesContainingTripleBackticks()
        {
            var json = "{\"translations\":[\"Kod: ```csharp\\nvar x = 1;\\n```\",\"İkinci\"]}";
            var parsed = BatchTranslationCodec.ParseResponse(json, 2);

            Assert.Equal("Kod: ```csharp\nvar x = 1;\n```", parsed[0]);
            Assert.Equal("İkinci", parsed[1]);
        }

        [Fact]
        public void ParseResponse_HandlesLeadingProseContainingBraces()
        {
            var response = "Note: {context} applied for {pair}. Output: {\"translations\":[\"Merhaba\",\"Dünya\"]}";
            var parsed = BatchTranslationCodec.ParseResponse(response, 2);

            Assert.Equal(new[] { "Merhaba", "Dünya" }, parsed);
        }

        [Fact]
        public void GlossaryFileParser_HandlesQuotedSemicolonsEqualsWithCommasCommaWithSemicolonsAndMultilineValues()
        {
            var quotedSemicolon = GlossaryFileParser.ParseContent("hello,\"world; earth\"");
            Assert.Single(quotedSemicolon);
            Assert.Equal("hello", quotedSemicolon[0].Source);
            Assert.Equal("world; earth", quotedSemicolon[0].Target);

            var equalsWithComma = GlossaryFileParser.ParseContent("force majeure=mücbir sebep, zorlayıcı neden");
            Assert.Single(equalsWithComma);
            Assert.Equal("force majeure", equalsWithComma[0].Source);
            Assert.Equal("mücbir sebep, zorlayıcı neden", equalsWithComma[0].Target);

            var commaWithSemicolon = GlossaryFileParser.ParseContent("hello,merhaba; selam");
            Assert.Single(commaWithSemicolon);
            Assert.Equal("hello", commaWithSemicolon[0].Source);
            Assert.Equal("merhaba; selam", commaWithSemicolon[0].Target);

            var multiline = GlossaryFileParser.ParseContent("term=\"line 1\nline 2\"");
            Assert.Single(multiline);
            Assert.Equal("term", multiline[0].Source);
            Assert.Equal("line 1\nline 2", multiline[0].Target);

            var mergedMultiline = GlossaryFileParser.Merge(string.Empty, multiline);
            var reparsed = GlossaryFormatter.Parse(mergedMultiline.MergedText);
            Assert.Single(reparsed);
            Assert.Equal("term", reparsed[0].Source);
            Assert.Equal("line 1 line 2", reparsed[0].Target);
        }

        [Fact]
        public void GlossaryMatchingAndDeduplication_HandlesTurkishIAndDotlessI_WhilePreservingEnglishApiUnderTrTr()
        {
            var previousCulture = Thread.CurrentThread.CurrentCulture;
            var previousUiCulture = Thread.CurrentThread.CurrentUICulture;
            try
            {
                var trCulture = new CultureInfo("tr-TR");
                Thread.CurrentThread.CurrentCulture = trCulture;
                Thread.CurrentThread.CurrentUICulture = trCulture;

                var turkishTerms = GlossaryFormatter.Parse("işlem=operation\nışık=light");
                var matchedTitleCase = GlossaryFormatter.FormatForText(turkishTerms, "İşlem başladı ve Işık açıldı.");
                Assert.Contains("işlem => operation", matchedTitleCase);
                Assert.Contains("ışık => light", matchedTitleCase);

                var matchedUpperTurkish = GlossaryFormatter.FormatForText(turkishTerms, "İŞLEM tamamlandı, IŞIK yandı.", "Turkish");
                Assert.Contains("işlem => operation", matchedUpperTurkish);
                Assert.Contains("ışık => light", matchedUpperTurkish);

                var mergedTurkish = GlossaryFileParser.Merge(
                    "işlem=operation\nışık=light",
                    GlossaryFileParser.ParseContent("İşlem;process\nIşık;lamp"));
                Assert.Equal(0, mergedTurkish.ImportedCount);
                Assert.Equal(2, mergedTurkish.SkippedDuplicateCount);

                var mergedEnglishApi = GlossaryFileParser.Merge(
                    "api=uygulama arayüzü",
                    GlossaryFileParser.ParseContent("API;arayüz"));
                Assert.Equal(0, mergedEnglishApi.ImportedCount);
                Assert.Equal(1, mergedEnglishApi.SkippedDuplicateCount);

                var matchedEnglishApi = GlossaryFormatter.FormatForText(
                    GlossaryFormatter.Parse("API=uygulama arayüzü"),
                    "Call the api endpoint.",
                    "English");
                Assert.Contains("API => uygulama arayüzü", matchedEnglishApi);

                var matchedEnglishApiAuto = GlossaryFormatter.FormatForText(
                    GlossaryFormatter.Parse("api=uygulama arayüzü"),
                    "Call the API endpoint.");
                Assert.Contains("api => uygulama arayüzü", matchedEnglishApiAuto);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previousCulture;
                Thread.CurrentThread.CurrentUICulture = previousUiCulture;
            }
        }
    }
}
