using System;
using System.Collections.Generic;
using System.Linq;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class LanguageAndLocalizationTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
        }
        [Fact]
        public void DeserializeState_OlderJsonWithoutNewFields_UsesSafeDefaults()
        {
            const string legacyJson = "{\"provider\":\"DeepSeek\",\"endpoint\":\"https://api.deepseek.com/chat/completions\",\"model\":\"deepseek-flash\",\"timeoutSeconds\":60,\"temperature\":0,\"maxTokens\":4096,\"disableThinking\":true}";

            var restored = ProviderSettings.DeserializeState(legacyJson);

            Assert.Equal("tr", restored.UiLanguage);
            Assert.Equal(string.Empty, restored.SourceLanguageOverride);
            Assert.Equal(string.Empty, restored.TargetLanguageOverride);
            Assert.Equal("English", restored.ResolveSourceLanguage("English"));
            Assert.Equal("Turkish", restored.ResolveTargetLanguage("Turkish"));
        }

        [Fact]
        public void SerializeState_RoundTripsUiLanguageAndLanguageOverrides()
        {
            var settings = new ProviderSettings
            {
                UiLanguage = "en",
                SourceLanguageOverride = "Turkish",
                TargetLanguageOverride = "Chinese (Simplified)"
            };

            var restored = ProviderSettings.DeserializeState(settings.SerializeState());

            Assert.Equal("en", restored.UiLanguage);
            Assert.Equal("Turkish", restored.SourceLanguageOverride);
            Assert.Equal("Chinese (Simplified)", restored.TargetLanguageOverride);
            Assert.Equal("Turkish", restored.ResolveSourceLanguage("English"));
            Assert.Equal("Chinese (Simplified)", restored.ResolveTargetLanguage("German"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Otomatik (Trados proje dili)")]
        [InlineData("Auto (Trados project language)")]
        [InlineData("Auto")]
        [InlineData("Otomatik")]
        public void NormalizeLanguageOverride_MapsAutoLabelsToEmptyString(string input)
        {
            Assert.Equal(string.Empty, ProviderSettings.NormalizeLanguageOverride(input));
        }

        [Fact]
        public void TurkishLocalizationUsesTurkishParameterTerms()
        {
            Assert.Equal("Sıcaklık", UiLocalization.Get("tr", "LabelTemperature"));
            Assert.Equal("Maksimum Token", UiLocalization.Get("tr", "LabelMaxTokens"));
            Assert.DoesNotContain("Temperature", UiLocalization.Get("tr", "ErrorTemperatureRange"));
            Assert.DoesNotContain("Max Tokens", UiLocalization.Get("tr", "ErrorMaxTokensRange"));
        }

        [Fact]
        public void SwitchingUiLanguage_PreservesOverridesAndUpdatesAutoLabelOnly()
        {
            var settings = new ProviderSettings
            {
                UiLanguage = "tr",
                SourceLanguageOverride = string.Empty,
                TargetLanguageOverride = "Ottoman Turkish"
            };
            var viewModel = new SettingsViewModel(settings, "valid-key");

            Assert.Equal("Otomatik (Trados proje dili)", viewModel.SourceLanguageText);
            Assert.Equal("Ottoman Turkish", viewModel.TargetLanguageText);

            viewModel.UiLanguage = "en";

            Assert.Equal("Auto (Trados project language)", viewModel.SourceLanguageText);
            Assert.Equal("Ottoman Turkish", viewModel.TargetLanguageText);

            var built = viewModel.BuildSettings();
            Assert.Equal("en", built.UiLanguage);
            Assert.Equal(string.Empty, built.SourceLanguageOverride);
            Assert.Equal("Ottoman Turkish", built.TargetLanguageOverride);
        }

        [Fact]
        public void SwapLanguages_HandlesAutoAndExplicitPairsCleanly()
        {
            var viewModel = new SettingsViewModel(
                new ProviderSettings
                {
                    UiLanguage = "en",
                    SourceLanguageOverride = string.Empty,
                    TargetLanguageOverride = "Chinese (Simplified)"
                },
                "valid-key");

            viewModel.SwapLanguagesCommand.Execute(null);

            Assert.Equal("Chinese (Simplified)", viewModel.SourceLanguageOverride);
            Assert.Equal(string.Empty, viewModel.TargetLanguageOverride);
            Assert.Equal("Chinese (Simplified)", viewModel.SourceLanguageText);
            Assert.Equal("Auto (Trados project language)", viewModel.TargetLanguageText);

            viewModel.SourceLanguageText = "Turkish";
            viewModel.TargetLanguageText = "English";
            viewModel.SwapLanguagesCommand.Execute(null);

            Assert.Equal("English", viewModel.SourceLanguageOverride);
            Assert.Equal("Turkish", viewModel.TargetLanguageOverride);
        }

        [Fact]
        public void ResolveTestConnectionPair_ProvidesSafeFallbacksWhenAuto()
        {
            var bothAuto = SettingsViewModel.ResolveTestConnectionPair(new ProviderSettings());
            Assert.Equal("English", bothAuto.SourceLanguage);
            Assert.Equal("Turkish", bothAuto.TargetLanguage);
            Assert.Equal("Hello", bothAuto.SampleText);

            var targetOnlyEnglish = SettingsViewModel.ResolveTestConnectionPair(new ProviderSettings
            {
                TargetLanguageOverride = "English"
            });
            Assert.Equal("Turkish", targetOnlyEnglish.SourceLanguage);
            Assert.Equal("English", targetOnlyEnglish.TargetLanguage);
            Assert.Equal("Merhaba", targetOnlyEnglish.SampleText);

            var targetOnlyChinese = SettingsViewModel.ResolveTestConnectionPair(new ProviderSettings
            {
                TargetLanguageOverride = "Chinese (Simplified)"
            });
            Assert.Equal("English", targetOnlyChinese.SourceLanguage);
            Assert.Equal("Chinese (Simplified)", targetOnlyChinese.TargetLanguage);
        }

        [Fact]
        public void UiLocalization_TurkishAndEnglishHaveIdenticalKeys()
        {
            var trKeys = new HashSet<string>(UiLocalization.GetKeys("tr"));
            var enKeys = new HashSet<string>(UiLocalization.GetKeys("en"));

            Assert.NotEmpty(trKeys);
            Assert.True(trKeys.SetEquals(enKeys));
            foreach (var key in trKeys)
            {
                Assert.False(string.IsNullOrWhiteSpace(UiLocalization.Get("tr", key)));
                Assert.False(string.IsNullOrWhiteSpace(UiLocalization.Get("en", key)));
            }
        }

        [Fact]
        public void Localization_AppliesToValidationErrorsAndProviderErrorDescriber()
        {
            var enErrors = SettingsValidator.Validate(new ProviderSettings { Model = " " }, string.Empty, "en");
            Assert.Contains("empty", enErrors["Model"]);
            Assert.Contains("empty", enErrors["ApiKey"]);

            var enHttpError = ProviderErrorDescriber.Describe(LlmProviderKind.OpenAI, "HTTP 401: invalid", "en");
            Assert.Contains("rejected the API key", enHttpError);
        }

        [Fact]
        public void Save_SwitchesToOffendingTabAndShowsValidationSummary()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-key")
            {
                SelectedTabIndex = SettingsViewModel.ConnectionTabIndex,
                PromptTemplate = "Missing required placeholder"
            };

            viewModel.SaveCommand.Execute(null);

            Assert.Equal(SettingsViewModel.LanguagePromptTabIndex, viewModel.SelectedTabIndex);
            Assert.False(string.IsNullOrWhiteSpace(viewModel.ValidationSummary));
        }

        [Fact]
        public void BuildDisplayName_FormatsProviderPresetUiLanguageAndLanguageOverrides()
        {
            var technicalTemplate = TradosLlmProvider.Quality.PromptPresetCatalog.All.Single(p => p.Id == "technical").Template;

            var enTechnical = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                UiLanguage = "en",
                PromptTemplate = technicalTemplate
            };
            Assert.Equal("Trados LLM Provider (DeepSeek - Technical)", enTechnical.BuildDisplayName());

            var trTechnicalWithTarget = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                UiLanguage = "tr",
                PromptTemplate = technicalTemplate,
                TargetLanguageOverride = "Chinese (Simplified)"
            };
            Assert.Equal("Trados LLM Provider (DeepSeek - Teknik, -> ZH)", trTechnicalWithTarget.BuildDisplayName());

            var enCustomWithBoth = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                UiLanguage = "en",
                PromptTemplate = "My custom prompt for {text}",
                SourceLanguageOverride = "Turkish",
                TargetLanguageOverride = "English"
            };
            Assert.Equal("Trados LLM Provider (OpenAI - Custom, TR -> EN)", enCustomWithBoth.BuildDisplayName());

            var trCustomWithSource = new ProviderSettings
            {
                Provider = LlmProviderKind.Anthropic,
                UiLanguage = "tr",
                PromptTemplate = "Özel prompt {text}",
                SourceLanguageOverride = "German"
            };
            Assert.Equal("Trados LLM Provider (Claude - Özel, DE ->)", trCustomWithSource.BuildDisplayName());

            var enCustomProvider = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                UiLanguage = "en",
                PromptTemplate = technicalTemplate
            };
            Assert.DoesNotContain("Özel", enCustomProvider.BuildDisplayName());
            Assert.Contains("Custom", enCustomProvider.BuildDisplayName());
        }

        [Fact]
        public void EditingProviderSettings_PreservesUriAndUpdatesDisplayName()
        {
            var initial = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                UiLanguage = "tr"
            };
            var originalUri = initial.ToUri();

            var updated = new ProviderSettings
            {
                Provider = LlmProviderKind.DeepSeek,
                UiLanguage = "en",
                PromptTemplate = TradosLlmProvider.Quality.PromptPresetCatalog.All.Single(p => p.Id == "technical").Template,
                TargetLanguageOverride = "Chinese (Simplified)"
            };

            Assert.Equal(originalUri, updated.ToUri());
            Assert.Equal("Trados LLM Provider (DeepSeek - Technical, -> ZH)", updated.BuildDisplayName());

            var restored = ProviderSettings.DeserializeState(updated.SerializeState());
            Assert.Equal(originalUri, restored.ToUri());
            Assert.Equal(updated.BuildDisplayName(), restored.BuildDisplayName());
        }
    }
}
