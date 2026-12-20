using System;
using System.Reflection;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class SettingsViewModelQualityTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
        }
        [Fact]
        public void BuildSettings_PreservesQualityOptions()
        {
            var settings = new ProviderSettings
            {
                GlossaryText = "car=araba",
                EnableCache = false,
                EnableBatch = true,
                BatchSize = 7,
                ContextSegmentCount = 2
            };
            var viewModel = new SettingsViewModel(settings, "valid-api-key");

            var result = viewModel.BuildSettings();

            Assert.Equal("car=araba", result.GlossaryText);
            Assert.False(result.EnableCache);
            Assert.True(result.EnableBatch);
            Assert.Equal(7, result.BatchSize);
            Assert.Equal(2, result.ContextSegmentCount);
        }

        [Fact]
        public void ApiKeyHasError_IsFalseForConfiguredRequiredKey()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key");

            Assert.False(viewModel.ApiKeyHasError);
        }

        [Fact]
        public void BuildSettings_ReadsEditedQualityOptions()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key");

            SetProperty(viewModel, "GlossaryText", "house=ev");
            SetProperty(viewModel, "EnableCache", false);
            SetProperty(viewModel, "EnableBatch", true);
            SetProperty(viewModel, "BatchSizeText", "4");
            SetProperty(viewModel, "ContextSegmentCountText", "3");

            var result = viewModel.BuildSettings();

            Assert.Equal("house=ev", result.GlossaryText);
            Assert.False(result.EnableCache);
            Assert.True(result.EnableBatch);
            Assert.Equal(4, result.BatchSize);
            Assert.Equal(3, result.ContextSegmentCount);
        }

        [Fact]
        public void BatchSizeValidation_IsIgnoredWhenEnableBatchIsFalse_AndEnforcedWhenTrue()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings { EnableBatch = false }, "valid-api-key");

            viewModel.BatchSizeText = "999";
            Assert.True(string.IsNullOrEmpty(viewModel["BatchSizeText"]));

            var saved = false;
            viewModel.CloseRequested += (sender, result) => saved = result;
            viewModel.SaveCommand.Execute(null);
            Assert.True(saved);

            viewModel.EnableBatch = true;
            Assert.False(string.IsNullOrEmpty(viewModel["BatchSizeText"]));
        }

        [Fact]
        public void SupportsTemperature_IsFalseForOpenAiAndAnthropic_AndTrueForDeepSeekAndCustom()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings { UiLanguage = "en" }, "valid-api-key");
            Assert.True(viewModel.SupportsTemperature);

            viewModel.ProviderKind = LlmProviderKind.OpenAI;
            Assert.False(viewModel.SupportsTemperature);

            viewModel.ProviderKind = LlmProviderKind.Anthropic;
            Assert.False(viewModel.SupportsTemperature);

            viewModel.ProviderKind = LlmProviderKind.Custom;
            Assert.True(viewModel.SupportsTemperature);
            Assert.DoesNotContain("Özel", viewModel.ProviderDisplayName);
        }

        [Fact]
        public void TemperatureValidation_DoesNotBlockSaveWhenSliderIsDisabledOnOpenAiOrAnthropic()
        {
            var openAiVm = new SettingsViewModel(
                new ProviderSettings
                {
                    Provider = LlmProviderKind.OpenAI,
                    Temperature = 3.5,
                    UiLanguage = "en"
                },
                "valid-api-key");

            Assert.False(openAiVm.SupportsTemperature);
            Assert.True(string.IsNullOrEmpty(openAiVm["Temperature"]));
            Assert.True(openAiVm.IsValid);

            var openAiSaved = false;
            openAiVm.CloseRequested += (sender, result) => openAiSaved = result;
            openAiVm.SaveCommand.Execute(null);
            Assert.True(openAiSaved);

            var anthropicVm = new SettingsViewModel(
                new ProviderSettings
                {
                    Provider = LlmProviderKind.Anthropic,
                    Temperature = -1.0,
                    UiLanguage = "en"
                },
                "valid-api-key");

            Assert.False(anthropicVm.SupportsTemperature);
            Assert.True(string.IsNullOrEmpty(anthropicVm["Temperature"]));
            Assert.True(anthropicVm.IsValid);

            var anthropicSaved = false;
            anthropicVm.CloseRequested += (sender, result) => anthropicSaved = result;
            anthropicVm.SaveCommand.Execute(null);
            Assert.True(anthropicSaved);
        }

        private static void SetProperty(object target, string name, object value)
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(property);
            property.SetValue(target, value);
        }
    }
}
