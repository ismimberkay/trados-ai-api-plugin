using System;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class TagPlaceholderCodecTests
    {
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
        public void Restore_RejectsResponseWithReorderedTags()
        {
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromTag(new object()),
                TaggedTextElement.FromText("first"),
                TaggedTextElement.FromTag(new object()),
                TaggedTextElement.FromText("second")
            });

            Assert.Throws<TagIntegrityException>(() =>
                encoded.Restore("⟦TAG_0002⟧ikinci⟦TAG_0001⟧birinci"));
        }
    }
}
