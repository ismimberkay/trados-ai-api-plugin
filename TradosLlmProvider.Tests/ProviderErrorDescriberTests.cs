using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class ProviderErrorDescriberTests
    {
        [Theory]
        [InlineData(LlmProviderKind.DeepSeek, "DeepSeek")]
        [InlineData(LlmProviderKind.OpenAI, "OpenAI")]
        [InlineData(LlmProviderKind.Anthropic, "Claude")]
        public void UnauthorizedMentionsProviderName(LlmProviderKind kind, string expectedName)
        {
            var message = ProviderErrorDescriber.Describe(kind, "DeepSeek API returned HTTP 401: invalid key");

            Assert.Contains(expectedName, message);
            Assert.Contains("anahtar", message);
        }

        [Fact]
        public void CustomProviderConnectionFailureSuggestsLocalServer()
        {
            var message = ProviderErrorDescriber.Describe(LlmProviderKind.Custom, "Request failed: connection refused");

            Assert.Contains("LM Studio", message);
            Assert.Contains("Ollama", message);
        }

        [Fact]
        public void RateLimitExplainsQuota()
        {
            var message = ProviderErrorDescriber.Describe(LlmProviderKind.OpenAI, "OpenAI API returned HTTP 429: rate limit");

            Assert.Contains("429", message);
            Assert.Contains("OpenAI", message);
        }

        [Fact]
        public void ServerErrorIsReportedAsTemporary()
        {
            var message = ProviderErrorDescriber.Describe(LlmProviderKind.Anthropic, "Anthropic API returned HTTP 503: overloaded");

            Assert.Contains("Claude", message);
            Assert.Contains("geçici", message);
        }

        [Fact]
        public void AnthropicNotFoundHintsModelName()
        {
            var message = ProviderErrorDescriber.Describe(LlmProviderKind.Anthropic, "Anthropic API returned HTTP 404: model not found");

            Assert.Contains("model", message);
        }
    }
}
