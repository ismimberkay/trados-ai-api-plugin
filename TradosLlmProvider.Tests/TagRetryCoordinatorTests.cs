using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class TagRetryCoordinatorTests
    {
        static TagRetryCoordinatorTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        [Fact]
        public async Task TranslateAsync_RetriesOnceWhenFirstResponseBreaksTags()
        {
            var calls = 0;
            var receivedTexts = new List<string>();
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromTag(new object()),
                TaggedTextElement.FromText("Hello")
            });

            var restored = await TagRetryCoordinator.TranslateAsync(
                encoded,
                (text, cancellationToken) =>
                {
                    calls++;
                    receivedTexts.Add(text);
                    return Task.FromResult(calls == 1 ? "Merhaba" : "⟦TAG_0001⟧Merhaba");
                },
                CancellationToken.None);

            Assert.Equal(2, calls);
            Assert.Equal(2, restored.Count);
            Assert.Equal(encoded.Text, receivedTexts[0]);
            Assert.Equal(encoded.Text, receivedTexts[1]);
        }

        [Fact]
        public async Task TranslateAsync_ThrowsAfterSecondBrokenResponse()
        {
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromTag(new object()),
                TaggedTextElement.FromText("Hello")
            });

            await Assert.ThrowsAsync<TagIntegrityException>(() =>
                TagRetryCoordinator.TranslateAsync(
                    encoded,
                    (prompt, cancellationToken) => Task.FromResult("Merhaba"),
                    CancellationToken.None));
        }

        [Fact]
        public void AppendTagInstruction_AddsEnglishInstructionsToSystemPromptForTaggedAttempts()
        {
            var untagged = TagRetryCoordinator.AppendTagInstruction("Base prompt", hasTags: false, attempt: 0);
            Assert.Equal("Base prompt", untagged);

            var attempt0 = TagRetryCoordinator.AppendTagInstruction("Base prompt", hasTags: true, attempt: 0);
            Assert.Contains(TagRetryCoordinator.TagPreservationSystemInstruction, attempt0);
            Assert.DoesNotContain(TagRetryCoordinator.TagRetrySystemInstruction, attempt0);

            var attempt1 = TagRetryCoordinator.AppendTagInstruction("Base prompt", hasTags: true, attempt: 1);
            Assert.Contains(TagRetryCoordinator.TagPreservationSystemInstruction, attempt1);
            Assert.Contains(TagRetryCoordinator.TagRetrySystemInstruction, attempt1);
        }
    }
}
