using System;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class ProviderErrorDescriberTests
    {
        [Theory]
        [InlineData("DeepSeek", "DeepSeek")]
        [InlineData("OpenAI", "OpenAI")]
        [InlineData("Anthropic", "Claude")]
        public void UnauthorizedMentionsProviderName(string providerName, string expectedName)
        {
            var kind = (LlmProviderKind)Enum.Parse(typeof(LlmProviderKind), providerName);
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

        [Fact]
        public void Describe_RedactsSecretsAndApiKeysFromRawDetails()
        {
            var raw = "HTTP 400 Bad Request: Bearer sk-liveSecretToken123456 failed with sk-ant-api03-Secret99999 and api_key=my_top_secret_key";
            var message = ProviderErrorDescriber.Describe(LlmProviderKind.OpenAI, raw, "en");

            Assert.DoesNotContain("sk-liveSecretToken123456", message);
            Assert.DoesNotContain("sk-ant-api03-Secret99999", message);
            Assert.DoesNotContain("my_top_secret_key", message);
            Assert.Contains("[REDACTED", message);
        }

        [Fact]
        public void RemoteCustomProviderConnectionFailureDoesNotSuggestLocalServer()
        {
            var message = ProviderErrorDescriber.Describe(
                LlmProviderKind.Custom,
                "Request failed: connection refused",
                "en",
                "https://llm.example.com/v1/chat/completions");

            Assert.DoesNotContain("LM Studio", message);
            Assert.DoesNotContain("Ollama", message);

            var enCustomHttpError = ProviderErrorDescriber.Describe(
                LlmProviderKind.Custom,
                "OpenAI-compatible endpoint returned HTTP 401: unauthorized",
                "en",
                "https://llm.example.com/v1/chat/completions");
            Assert.DoesNotContain("Özel", enCustomHttpError);
            Assert.Contains("Custom", enCustomHttpError);
        }

        [Fact]
        public void Describe_WithNonAsciiUnicodeDigits_DoesNotThrowFormatException()
        {
            var message = ProviderErrorDescriber.Describe(LlmProviderKind.OpenAI, "API returned HTTP \u0664\u0660\u0661", "en");

            Assert.False(string.IsNullOrWhiteSpace(message));
            Assert.Contains("OpenAI", message);
        }

        [Theory]
        [InlineData(400, "en", "rejected the request (400)")]
        [InlineData(402, "en", "insufficient balance (402)")]
        [InlineData(403, "en", "denied access (403)")]
        [InlineData(529, "en", "overloaded (529)")]
        [InlineData(400, "tr", "isteği reddetti (400)")]
        [InlineData(402, "tr", "yeterli bakiye yok (402)")]
        [InlineData(403, "tr", "erişimi engelledi (403)")]
        [InlineData(529, "tr", "aşırı yüklü (529)")]
        public void Describe_FormatsHttp400_402_403_And_529Accurately(int statusCode, string uiLanguage, string expectedFragment)
        {
            var message = ProviderErrorDescriber.Describe(
                LlmProviderKind.Anthropic,
                "Anthropic API request failed with HTTP " + statusCode + " (Error): upstream message",
                uiLanguage);

            Assert.Contains("Claude", message, StringComparison.Ordinal);
            Assert.Contains(expectedFragment, message, StringComparison.Ordinal);
        }
    }
}
