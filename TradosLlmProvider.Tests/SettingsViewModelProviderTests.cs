using System;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class SettingsViewModelProviderTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
        }
        [Fact]
        public void ConstructorUsesConfiguredProviderAndModels()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Anthropic,
                Endpoint = "https://example.test/messages",
                Model = "claude-test"
            };

            var viewModel = new SettingsViewModel(settings, "key");

            Assert.Equal(LlmProviderKind.Anthropic, viewModel.ProviderKind);
            Assert.Contains("claude-sonnet-5-5", viewModel.SuggestedModels);
            Assert.Equal("claude-test", viewModel.Model);
            Assert.Equal("https://example.test/messages", viewModel.Endpoint);
        }

        [Fact]
        public void ChangingProviderLoadsThatProvidersStoredKeyAndKeepsEditedKeys()
        {
            var viewModel = new SettingsViewModel(
                new ProviderSettings(),
                "deepseek-key",
                kind => kind == LlmProviderKind.OpenAI ? "openai-stored" : string.Empty);

            viewModel.ProviderKind = LlmProviderKind.OpenAI;
            Assert.Equal("openai-stored", viewModel.ApiKey);

            viewModel.ApiKey = "openai-edited";
            viewModel.ProviderKind = LlmProviderKind.Anthropic;
            Assert.Equal(string.Empty, viewModel.ApiKey);

            viewModel.ProviderKind = LlmProviderKind.DeepSeek;
            Assert.Equal("deepseek-key", viewModel.ApiKey);

            viewModel.ProviderKind = LlmProviderKind.OpenAI;
            Assert.Equal("openai-edited", viewModel.ApiKey);
        }

        [Fact]
        public void ChangingProviderAppliesProviderDefaults()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "key");

            viewModel.ProviderKind = LlmProviderKind.OpenAI;

            Assert.Equal("https://api.openai.com/v1/responses", viewModel.Endpoint);
            Assert.Equal("gpt-6.2-astra", viewModel.Model);
            Assert.Contains("gpt-6.2-astra", viewModel.SuggestedModels);
            Assert.False(viewModel.SupportsThinkingToggle);
            Assert.Equal(LlmProviderKind.OpenAI, viewModel.BuildSettings().Provider);
        }

        [Fact]
        public void CustomProviderAllowsEmptyApiKey()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "key")
            {
                ProviderKind = LlmProviderKind.Custom,
                ApiKey = string.Empty
            };

            Assert.False(viewModel.RequiresApiKey);
            Assert.True(string.IsNullOrEmpty(viewModel["ApiKey"]));
        }
    }
}
