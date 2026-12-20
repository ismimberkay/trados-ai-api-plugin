using TradosLlmProvider.Configuration;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class ProviderSettingsTests
    {
        [Fact]
        public void SerializeState_RoundTripsAllStageFourSettings()
        {
            var settings = new ProviderSettings
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                Model = "deepseek-v4-pro",
                TimeoutSeconds = 90,
                Temperature = 0.25,
                MaxTokens = 4096,
                DisableThinking = false,
                PromptTemplate = "Translate {sourceLang} to {targetLang}.\n{text}\n{context}\n{glossary}"
            };

            var restored = ProviderSettings.DeserializeState(settings.SerializeState());

            Assert.Equal(settings.Endpoint, restored.Endpoint);
            Assert.Equal(settings.Model, restored.Model);
            Assert.Equal(settings.TimeoutSeconds, restored.TimeoutSeconds);
            Assert.Equal(settings.Temperature, restored.Temperature, 6);
            Assert.Equal(settings.MaxTokens, restored.MaxTokens);
            Assert.Equal(settings.DisableThinking, restored.DisableThinking);
            Assert.Equal(settings.PromptTemplate, restored.PromptTemplate);
        }

        [Fact]
        public void SerializeState_RoundTripsStageFiveQualitySettings()
        {
            var settings = new ProviderSettings
            {
                GlossaryText = "car=araba\nhouse=ev",
                EnableCache = false,
                EnableBatch = true,
                BatchSize = 8,
                ContextSegmentCount = 3
            };

            var restored = ProviderSettings.DeserializeState(settings.SerializeState());

            Assert.Equal(settings.GlossaryText, restored.GlossaryText);
            Assert.False(restored.EnableCache);
            Assert.True(restored.EnableBatch);
            Assert.Equal(8, restored.BatchSize);
            Assert.Equal(3, restored.ContextSegmentCount);
        }

        [Fact]
        public void DeserializeState_ClampsBatchAndContextLimits()
        {
            var restored = ProviderSettings.DeserializeState(
                "{\"enableBatch\":true,\"batchSize\":100,\"contextSegmentCount\":999}");

            Assert.Equal(50, restored.BatchSize);
            Assert.Equal(10, restored.ContextSegmentCount);
        }

        [Fact]
        public void DeserializeState_ClampsMaxTokensUpperLimit()
        {
            var restored = ProviderSettings.DeserializeState("{\"maxTokens\":2147483647}");

            Assert.Equal(393216, restored.MaxTokens);
        }

        [Fact]
        public void CustomEndpointState_DoesNotPersistQueryOrFragmentCredentials()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://example.com/v1/chat/completions?api_key=secret123#fragment-secret"
            };

            var state = settings.SerializeState();

            Assert.DoesNotContain("secret123", state);
            Assert.DoesNotContain("fragment-secret", state);
            Assert.Contains("https://example.com/v1/chat/completions", state);
        }

        [Fact]
        public void Validate_ReturnsFieldErrorsForInvalidValues()
        {
            var settings = new ProviderSettings
            {
                Endpoint = "http://api.deepseek.com/chat/completions",
                Model = " ",
                TimeoutSeconds = 4,
                Temperature = 2.1,
                MaxTokens = 0,
                PromptTemplate = "Translate without the required text variable"
            };

            var errors = SettingsValidator.Validate(settings, string.Empty);

            Assert.Contains("ApiKey", errors.Keys);
            Assert.Contains("Endpoint", errors.Keys);
            Assert.Contains("Model", errors.Keys);
            Assert.Contains("TimeoutSeconds", errors.Keys);
            Assert.Contains("Temperature", errors.Keys);
            Assert.Contains("MaxTokens", errors.Keys);
            Assert.Contains("PromptTemplate", errors.Keys);
        }

        [Fact]
        public void BuildSystemPrompt_ReplacesLanguageContextAndGlossaryVariables()
        {
            var settings = new ProviderSettings
            {
                PromptTemplate = "Translate from {sourceLang} to {targetLang}. Context: {context}. Terms: {glossary}. Return only the translation of {text}."
            };

            var prompt = settings.BuildSystemPrompt("English", "Turkish", "Previous sentence", "car=araba");

            Assert.Contains("English", prompt);
            Assert.Contains("Turkish", prompt);
            Assert.Contains("Previous sentence", prompt);
            Assert.Contains("car=araba", prompt);
            Assert.DoesNotContain("{text}", prompt);
        }

        [Fact]
        public void TryParseProviderKind_AcceptsEnglishCustomDisplayName()
        {
            Assert.True(ProviderSettings.TryParseProviderKind("Custom (OpenAI-compatible)", out var parsed));
            Assert.Equal(LlmProviderKind.Custom, parsed);
        }
    }
}
