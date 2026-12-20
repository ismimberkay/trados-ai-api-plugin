using System;
using TradosLlmProvider.Configuration;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class LlmProviderKindTests
    {
        [Theory]
        [InlineData("DeepSeek", "https://api.deepseek.com/chat/completions")]
        [InlineData("OpenAI", "https://api.openai.com/v1/responses")]
        [InlineData("Anthropic", "https://api.anthropic.com/v1/messages")]
        [InlineData("Custom", "http://localhost:1234/v1/chat/completions")]
        public void DefaultsProvideEndpointPerProvider(string providerName, string expectedEndpoint)
        {
            var kind = (LlmProviderKind)Enum.Parse(typeof(LlmProviderKind), providerName);
            var defaults = LlmProviderDefaults.For(kind);

            Assert.Equal(expectedEndpoint, defaults.Endpoint);
            Assert.False(string.IsNullOrWhiteSpace(defaults.Model));
            Assert.NotEmpty(defaults.SuggestedModels);
        }

        [Fact]
        public void DefaultsProvideDistinctDisplayNames()
        {
            var deepSeek = LlmProviderDefaults.For(LlmProviderKind.DeepSeek).DisplayName;
            var openAi = LlmProviderDefaults.For(LlmProviderKind.OpenAI).DisplayName;
            var anthropic = LlmProviderDefaults.For(LlmProviderKind.Anthropic).DisplayName;
            var custom = LlmProviderDefaults.For(LlmProviderKind.Custom).DisplayName;

            Assert.Equal("DeepSeek", deepSeek);
            Assert.Equal("OpenAI", openAi);
            Assert.Equal("Claude", anthropic);
            Assert.Equal("Özel (OpenAI uyumlu)", custom);
        }

        [Fact]
        public void CustomProviderAllowsPlainHttpEndpointForLocalServers()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "http://localhost:11434/v1/chat/completions"
            };

            var errors = SettingsValidator.Validate(settings, "local-key");

            Assert.False(errors.ContainsKey("Endpoint"));
        }

        [Fact]
        public void HostedProvidersRequireHttpsEndpoint()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                Endpoint = "http://api.openai.com/v1/responses"
            };

            var errors = SettingsValidator.Validate(settings, "key");

            Assert.True(errors.ContainsKey("Endpoint"));
        }

        [Fact]
        public void ProviderUriCarriesProviderKindWithoutApiKey()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Anthropic,
                Model = "claude-sonnet-5-5"
            };

            var uri = settings.ToUri();

            Assert.Equal(ProviderSettings.UriScheme, uri.Scheme);
            Assert.Equal("anthropic", uri.Host);
            Assert.DoesNotContain("claude-sonnet-5-5", uri.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void EachProviderGetsItsOwnCredentialUri()
        {
            var deepSeek = new ProviderSettings { Provider = LlmProviderKind.DeepSeek }.ToUri();
            var openAi = new ProviderSettings { Provider = LlmProviderKind.OpenAI }.ToUri();

            Assert.NotEqual(deepSeek.ToString(), openAi.ToString());
        }

        [Fact]
        public void SerializedStateRoundTripsProviderKind()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                Endpoint = "https://api.openai.com/v1/responses",
                Model = "gpt-6.2-astra"
            };

            var restored = ProviderSettings.DeserializeState(settings.SerializeState());

            Assert.Equal(LlmProviderKind.OpenAI, restored.Provider);
            Assert.Equal("https://api.openai.com/v1/responses", restored.Endpoint);
            Assert.Equal("gpt-6.2-astra", restored.Model);
        }

        [Fact]
        public void CustomProviderRejectsNonLoopbackHttpEndpoint()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "http://192.168.1.50:1234/v1/chat/completions"
            };

            var errors = SettingsValidator.Validate(settings, string.Empty);

            Assert.True(errors.ContainsKey("Endpoint"));
            Assert.False(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, settings.Endpoint));
            Assert.True(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, "https://custom.example.com/v1/chat/completions"));
            Assert.True(ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, "http://127.0.0.1:11434/v1/chat/completions"));
        }

        [Fact]
        public void ApplyProviderDefaultsReplacesEndpointAndModel()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek
            };

            settings.ApplyProviderDefaults(LlmProviderKind.Anthropic);

            Assert.Equal(LlmProviderKind.Anthropic, settings.Provider);
            Assert.Equal("https://api.anthropic.com/v1/messages", settings.Endpoint);
            Assert.Equal(LlmProviderDefaults.For(LlmProviderKind.Anthropic).Model, settings.Model);
        }
    }
}
