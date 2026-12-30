using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Quality;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    internal sealed class FakeDisposableChatClient : IDisposableChatTranslationClient
    {
        private readonly Func<ChatTranslationRequest, int, string> _responder;

        public FakeDisposableChatClient(Func<ChatTranslationRequest, int, string> responder)
        {
            _responder = responder;
        }

        public List<ChatTranslationRequest> Requests { get; } = new List<ChatTranslationRequest>();

        public Task<ChatTranslationResponse> TranslateAsync(ChatTranslationRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new ChatTranslationResponse
            {
                TranslatedText = _responder(request, Requests.Count),
                Model = "fake-model"
            });
        }

        public void Dispose()
        {
        }
    }

    [Collection("PluginRuntimeState")]
    public sealed class PromptPresetsAndGlossaryImportTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
        }
        [Fact]
        public void PromptPresets_AllContainRequiredVariablesAndPassValidation()
        {
            Assert.Equal(5, PromptPresetCatalog.All.Count);

            foreach (var preset in PromptPresetCatalog.All)
            {
                Assert.Contains("{sourceLang}", preset.Template);
                Assert.Contains("{targetLang}", preset.Template);
                Assert.Contains("{context}", preset.Template);
                Assert.Contains("{glossary}", preset.Template);
                Assert.Contains("{text}", preset.Template);

                var errors = SettingsValidator.Validate(
                    new ProviderSettings { PromptTemplate = preset.Template },
                    "valid-key",
                    "en");
                Assert.Empty(errors);
            }
        }

        [Fact]
        public void SelectingPromptPreset_UpdatesPromptTemplate()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings { UiLanguage = "en" }, "valid-key");
            var technical = viewModel.PromptPresets.Single(p => p.Id == "technical");

            viewModel.SelectedPromptPreset = technical;

            Assert.Equal(technical.Template, viewModel.PromptTemplate);
        }

        [Fact]
        public void GlossaryFileParser_ParsesBomQuotedCsvTsvSemicolonEqualsAndSkipsComments()
        {
            var content = "\uFEFF# comment line\n" +
                          "// another comment\n" +
                          "Source;Target\n" +
                          "\"fire, control\";\"atış, kontrol\"\n" +
                          "radar\tradar sistemi\n" +
                          "armored vehicle,zırhlı araç\n" +
                          "brigade=tugay\n" +
                          "\"unit \"\"alpha\"\"\",\"birlik \"\"alfa\"\"\"\n" +
                          "\n";

            var terms = GlossaryFileParser.ParseContent(content);

            Assert.Equal(5, terms.Count);
            Assert.Equal("fire, control", terms[0].Source);
            Assert.Equal("atış, kontrol", terms[0].Target);
            Assert.Equal("radar", terms[1].Source);
            Assert.Equal("radar sistemi", terms[1].Target);
            Assert.Equal("armored vehicle", terms[2].Source);
            Assert.Equal("zırhlı araç", terms[2].Target);
            Assert.Equal("brigade", terms[3].Source);
            Assert.Equal("tugay", terms[3].Target);
            Assert.Equal("unit \"alpha\"", terms[4].Source);
            Assert.Equal("birlik \"alfa\"", terms[4].Target);
        }

        [Fact]
        public void GlossaryFileParser_MergeAppendsAndDeduplicatesWithoutWipingExistingTerms()
        {
            var existing = "car=araba\nhouse=ev";
            var imported = GlossaryFileParser.ParseContent("CAR;otomobil\ntrain;tren\nTrain;hızlı tren");

            var result = GlossaryFileParser.Merge(existing, imported);

            Assert.Equal(1, result.ImportedCount);
            Assert.Equal(2, result.SkippedDuplicateCount);

            var mergedTerms = GlossaryFormatter.Parse(result.MergedText);
            Assert.Equal(3, mergedTerms.Count);
            Assert.Equal("car", mergedTerms[0].Source);
            Assert.Equal("araba", mergedTerms[0].Target);
            Assert.Equal("house", mergedTerms[1].Source);
            Assert.Equal("train", mergedTerms[2].Source);
            Assert.Equal("tren", mergedTerms[2].Target);
        }

        [Fact]
        public void ImportGlossaryFromFile_ReadsUtf8WithBomAndMergesIntoViewModel()
        {
            var tempFile = Path.Combine(Path.GetTempPath(), "trados-glossary-" + Guid.NewGuid().ToString("N") + ".csv");
            try
            {
                File.WriteAllText(
                    tempFile,
                    "Kaynak;Hedef\nbrigade;tugay\ncompany;bölük\n",
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

                var viewModel = new SettingsViewModel(
                    new ProviderSettings
                    {
                        UiLanguage = "en",
                        GlossaryText = "brigade=tugay"
                    },
                    "valid-key");

                viewModel.ImportGlossaryFromFile(tempFile);

                var terms = GlossaryFormatter.Parse(viewModel.GlossaryText);
                Assert.Equal(2, terms.Count);
                Assert.Contains("Imported 1", viewModel.GlossaryImportMessage);
                Assert.Contains("1 duplicate", viewModel.GlossaryImportMessage);
            }
            finally
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        [Fact]
        public void StaticProfileExamples_ProvideFourLocalizedStyleProfilesForTrAndEn()
        {
            var trExamples = PromptPresetCatalog.GetStaticExamples("tr");
            var enExamples = PromptPresetCatalog.GetStaticExamples("en");

            Assert.Equal(4, trExamples.Count);
            Assert.Equal(4, enExamples.Count);
            Assert.Equal(new[] { "formal", "technical", "academic", "localization" }, trExamples.Select(e => e.PresetId).ToArray());
            Assert.Equal(new[] { "formal", "technical", "academic", "localization" }, enExamples.Select(e => e.PresetId).ToArray());
            Assert.All(trExamples, e => Assert.False(string.IsNullOrWhiteSpace(e.Translation)));
            Assert.All(enExamples, e => Assert.False(string.IsNullOrWhiteSpace(e.Translation)));
            Assert.NotEqual(trExamples[0].Translation, enExamples[0].Translation);
        }

        [Fact]
        public async Task TestConnectionAsync_PerformsMinimalApiOnlyCheckIndependentOfCustomPrompt()
        {
            ProviderSettings capturedSettings = null;
            var fakeClient = new FakeDisposableChatClient((req, call) => "OK");
            var settings = new ProviderSettings
            {
                UiLanguage = "en",
                PromptTemplate = "MY_CUSTOM_PROMPT {text}",
                TargetLanguageOverride = "Chinese (Simplified)"
            };
            var viewModel = new SettingsViewModel(
                settings,
                "valid-key",
                null,
                (s, key) =>
                {
                    capturedSettings = s;
                    return fakeClient;
                });

            await viewModel.TestConnectionAsync();

            Assert.True(viewModel.TestSucceeded);
            Assert.Single(fakeClient.Requests);
            Assert.Equal("OK", fakeClient.Requests[0].SourceText);
            Assert.Equal("Reply with OK only.", fakeClient.Requests[0].SystemPrompt);
            Assert.True(capturedSettings.MaxTokens <= 512);
            Assert.Contains("DeepSeek", viewModel.TestResultMessage);
            Assert.Contains("fake-model", viewModel.TestResultMessage);
        }

        [Fact]
        public async Task TestActiveProfileAsync_UsesActivePromptAndLanguageSettings()
        {
            var fakeClient = new FakeDisposableChatClient((req, call) => "Operasyon öncesi kalibre edin.");
            var settings = new ProviderSettings
            {
                UiLanguage = "en",
                PromptTemplate = "CUSTOM_STYLE from {sourceLang} to {targetLang}: {text}",
                SourceLanguageOverride = "English",
                TargetLanguageOverride = "Turkish"
            };
            var viewModel = new SettingsViewModel(settings, "valid-key", null, (s, k) => fakeClient)
            {
                ProfileTestInput = "Calibrate before operation."
            };

            await viewModel.TestActiveProfileAsync();

            Assert.Single(fakeClient.Requests);
            Assert.Equal("Calibrate before operation.", fakeClient.Requests[0].SourceText);
            Assert.Contains("CUSTOM_STYLE", fakeClient.Requests[0].SystemPrompt);
            Assert.Equal("Operasyon öncesi kalibre edin.", viewModel.ActiveProfileTestResult);
            Assert.True(string.IsNullOrEmpty(viewModel.ProfileTestErrorMessage));
        }

        [Fact]
        public async Task CompareFourProfilesAsync_RunsFourSequentialProfileCallsAndPopulatesResults()
        {
            var fakeClient = new FakeDisposableChatClient((req, call) => "Result #" + call);
            var settings = new ProviderSettings
            {
                UiLanguage = "en",
                SourceLanguageOverride = "English",
                TargetLanguageOverride = "Turkish"
            };
            var viewModel = new SettingsViewModel(settings, "valid-key", null, (s, k) => fakeClient)
            {
                ProfileTestInput = "The system must be calibrated."
            };

            await viewModel.CompareFourProfilesAsync();

            Assert.Equal(4, fakeClient.Requests.Count);
            Assert.Equal(4, fakeClient.Requests.Select(r => r.SystemPrompt).Distinct().Count());
            Assert.Equal(4, viewModel.ProfileComparisonResults.Count);
            Assert.Equal("Result #1", viewModel.ProfileComparisonResults[0].OutputText);
            Assert.Equal("Result #4", viewModel.ProfileComparisonResults[3].OutputText);
            Assert.False(viewModel.IsRunningProfileTest);
            Assert.True(string.IsNullOrEmpty(viewModel.ProfileTestErrorMessage));
        }

        [Fact]
        public async Task LiveProfileTests_ShowLocalizedValidationErrorWhenApiKeyMissing()
        {
            var fakeClient = new FakeDisposableChatClient((req, call) => "unused");
            var viewModel = new SettingsViewModel(new ProviderSettings { UiLanguage = "en" }, string.Empty, null, (s, k) => fakeClient)
            {
                ProfileTestInput = "Hello world."
            };

            await viewModel.CompareFourProfilesAsync();

            Assert.Empty(fakeClient.Requests);
            Assert.False(string.IsNullOrWhiteSpace(viewModel.ProfileTestErrorMessage));
        }
    }
}
