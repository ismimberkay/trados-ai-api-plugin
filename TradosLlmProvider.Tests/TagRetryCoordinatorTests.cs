using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class TagRetryCoordinatorTests
    {
        [Fact]
        public async Task TranslateAsync_RetriesOnceWhenFirstResponseBreaksTags()
        {
            var calls = 0;
            var encoded = TagPlaceholderCodec.Encode(new[]
            {
                TaggedTextElement.FromTag(new object()),
                TaggedTextElement.FromText("Hello")
            });

            var restored = await TagRetryCoordinator.TranslateAsync(
                encoded,
                (prompt, cancellationToken) =>
                {
                    calls++;
                    return Task.FromResult(calls == 1 ? "Merhaba" : "⟦TAG_0001⟧Merhaba");
                },
                CancellationToken.None);

            Assert.Equal(2, calls);
            Assert.Equal(2, restored.Count);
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
    }
}
