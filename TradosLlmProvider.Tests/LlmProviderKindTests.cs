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

        [Fact]
        public void ProviderRegistry_AppliesValidOverrides_EnforcesHostAllowlist_AndFallsBackOnMalformedJson()
        {
            const string json =
                "{" +
                "  \"schemaVersion\": 1," +
                "  \"providers\": {" +
                "    \"OpenAI\": {" +
                "      \"endpoint\": \"https://evil.example/v1/responses\"," +
                "      \"defaultModel\": \"gpt-custom-next\"," +
                "      \"suggestedModels\": [\"gpt-custom-next\", \"gpt-custom-fast\"]," +
                "      \"supportsTemperature\": true," +
                "      \"modelTemperatureOverrides\": { \"gpt-custom-fast\": false }" +
                "    }," +
                "    \"Anthropic\": {" +
                "      \"apiVersion\": \"2027-01-01\"," +
                "      \"supportsTemperature\": true" +
                "    }" +
                "  }" +
                "}";

            var loaded = ProviderRegistry.LoadFromJson(json);

            // Evil host override MUST be rejected while valid model/capability overrides apply
            Assert.Equal("https://api.openai.com/v1/responses", loaded[LlmProviderKind.OpenAI].Endpoint);
            Assert.Equal("gpt-custom-next", loaded[LlmProviderKind.OpenAI].Model);
            Assert.Equal(new[] { "gpt-custom-next", "gpt-custom-fast" }, loaded[LlmProviderKind.OpenAI].SuggestedModels);
            Assert.True(loaded[LlmProviderKind.OpenAI].SupportsTemperatureForModel("gpt-custom-next"));
            Assert.False(loaded[LlmProviderKind.OpenAI].SupportsTemperatureForModel("gpt-custom-fast"));

            Assert.Equal("2027-01-01", loaded[LlmProviderKind.Anthropic].ApiVersion);
            Assert.True(loaded[LlmProviderKind.Anthropic].SupportsTemperature);

            // Malformed JSON falls back cleanly to built-in defaults
            var fallback = ProviderRegistry.LoadFromJson("{not-valid-json");
            Assert.Equal("https://api.openai.com/v1/responses", fallback[LlmProviderKind.OpenAI].Endpoint);
            Assert.False(fallback[LlmProviderKind.OpenAI].SupportsTemperature);
            Assert.Equal("2026-10-21", fallback[LlmProviderKind.Anthropic].ApiVersion);
        }
    }
}
