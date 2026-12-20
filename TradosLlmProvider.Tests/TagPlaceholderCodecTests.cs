using System;
using System.Runtime.CompilerServices;
using Sdl.LanguagePlatform.Core;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class TagPlaceholderCodecTests
    {
        static TagPlaceholderCodecTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        [Fact]
        public void EncodeAndRestore_PreservesTagObjectsAroundTranslatedText()
        {
            var startTag = new object();
            var endTag = new object();
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromText("The "),
                TaggedTextElement.FromTag(startTag),
                TaggedTextElement.FromText("red"),
                TaggedTextElement.FromTag(endTag),
                TaggedTextElement.FromText(" car")
            });

            Assert.Equal("The ⟦TAG_0001⟧red⟦TAG_0002⟧ car", encoded.Text);

            var restored = encoded.Restore("Kırmızı ⟦TAG_0001⟧araba⟦TAG_0002⟧");

            Assert.Equal(4, restored.Count);
            Assert.Equal("Kırmızı ", restored[0].Text);
            Assert.Same(startTag, restored[1].TagValue);
            Assert.Equal("araba", restored[2].Text);
            Assert.Same(endTag, restored[3].TagValue);
        }

        [Fact]
        public void Restore_RejectsResponseWithMissingTag()
        {
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromText("Open "),
                TaggedTextElement.FromTag(new object()),
                TaggedTextElement.FromText("file")
            });

            var exception = Assert.Throws<TagIntegrityException>(() => encoded.Restore("Dosyayı aç"));

            Assert.Contains("TAG_0001", exception.Message);
        }

        [Fact]
        public void Restore_AllowsCrossLanguageReorderedTags()
        {
            var firstTag = new object();
            var secondTag = new object();
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromTag(firstTag),
                TaggedTextElement.FromText("first"),
                TaggedTextElement.FromTag(secondTag),
                TaggedTextElement.FromText("second")
            });

            var restored = encoded.Restore("⟦TAG_0002⟧ikinci ⟦TAG_0001⟧birinci");

            Assert.Equal(4, restored.Count);
            Assert.Same(secondTag, restored[0].TagValue);
            Assert.Equal("ikinci ", restored[1].Text);
            Assert.Same(firstTag, restored[2].TagValue);
            Assert.Equal("birinci", restored[3].Text);
        }

        [Fact]
        public void Restore_AllowsIndependentPairedTagReorderingAndRejectsBrokenNesting()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunPairedTagReorderingAndNestingTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunPairedTagReorderingAndNestingTest()
        {
            var startA = new Tag(TagType.Start, "a", 1);
            var endA = new Tag(TagType.End, "a", 1);
            var startB = new Tag(TagType.Start, "b", 2);
            var endB = new Tag(TagType.End, "b", 2);

            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromTag(startA),
                TaggedTextElement.FromText("bold"),
                TaggedTextElement.FromTag(endA),
                TaggedTextElement.FromText(" and "),
                TaggedTextElement.FromTag(startB),
                TaggedTextElement.FromText("italic"),
                TaggedTextElement.FromTag(endB)
            });

            var reordered = encoded.Restore("⟦TAG_0003⟧italik⟦TAG_0004⟧ ve ⟦TAG_0001⟧kalın⟦TAG_0002⟧");
            Assert.Same(startB, reordered[0].TagValue);
            Assert.Same(endB, reordered[2].TagValue);
            Assert.Same(startA, reordered[4].TagValue);
            Assert.Same(endA, reordered[6].TagValue);

            Assert.Throws<TagIntegrityException>(() =>
                encoded.Restore("⟦TAG_0001⟧kalın ⟦TAG_0003⟧italik⟦TAG_0002⟧⟦TAG_0004⟧"));
        }

        [Fact]
        public void EncodeAndRestore_RoundTripsLiteralMarkersInUntaggedAndTaggedText()
        {
            var untagged = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromText("Formula ⟦x⟧ = 1")
            });
            Assert.False(untagged.HasTags);
            Assert.Equal("Formula ⟦x⟧ = 1", untagged.Text);
            var restoredUntagged = untagged.Restore("Formül ⟦x⟧ = 1");
            Assert.Single(restoredUntagged);
            Assert.Equal("Formül ⟦x⟧ = 1", restoredUntagged[0].Text);

            var tag = new object();
            var tagged = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromText("Set ⟦x⟧ "),
                TaggedTextElement.FromTag(tag),
                TaggedTextElement.FromText("value")
            });
            Assert.True(tagged.HasTags);
            Assert.Equal("Set ⟦⟦x⟧⟧ ⟦TAG_0001⟧value", tagged.Text);

            var restoredTagged = tagged.Restore("Ayarla ⟦⟦x⟧⟧ ⟦TAG_0001⟧değer");
            Assert.Equal(3, restoredTagged.Count);
            Assert.Equal("Ayarla ⟦x⟧ ", restoredTagged[0].Text);
            Assert.Same(tag, restoredTagged[1].TagValue);
            Assert.Equal("değer", restoredTagged[2].Text);
        }
    }
}
