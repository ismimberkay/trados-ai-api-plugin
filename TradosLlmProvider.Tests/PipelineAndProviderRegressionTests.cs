using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.Provider;
using TradosLlmProvider.Quality;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class PipelineAndProviderRegressionTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        static PipelineAndProviderRegressionTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();
        }

        [Fact]
        public async Task CustomPromptWithoutGlossaryPlaceholder_AppendsGlossaryAndSharesBatchAndSingleCacheKey()
        {
            var settings = new ProviderSettings
            {
                Model = "test-model",
                PromptTemplate = "Translate {text} to {targetLang}.",
                GlossaryText = "Widget=Parça",
                EnableCache = true,
                EnableBatch = true,
                ContextSegmentCount = 0
            };

            var systemPrompt = settings.BuildSystemPrompt("English", "Turkish", null, "Widget => Parça");
            Assert.Contains("\nGlossary:\nWidget => Parça", systemPrompt, StringComparison.Ordinal);

            var client = new RecordingChatTranslationClient((req, call) =>
                "{\"translations\":[\"Parça alfa\",\"Parça beta\"]}");
            var cache = new TranslationMemoryCache(32);
            var pipeline = new TranslationPipeline(settings, client, cache);

            var batchResults = await pipeline.TranslateBatchAsync(
                new[] { "Widget alpha", "Widget beta" },
                "English",
                "Turkish",
                CancellationToken.None);

            Assert.Equal(new[] { "Parça alfa", "Parça beta" }, batchResults);
            Assert.Equal(1, client.CallCount);

            var singleResult = await pipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = new[] { TaggedTextElement.FromText("Widget alpha") },
                    SourceLanguage = "English",
                    TargetLanguage = "Turkish"
                },
                CancellationToken.None);

            Assert.Equal(1, client.CallCount);
            Assert.Single(singleResult);
            Assert.Equal("Parça alfa", singleResult[0].Text);
        }

        [Fact]
        public async Task TranslateBatchAsync_SingleMissMidFlightDisable_ReturnsAllEmptyWithoutLeakingCachedEntry()
        {
            var settings = new ProviderSettings
            {
                Model = "test-model",
                EnableCache = true,
                EnableBatch = true,
                ContextSegmentCount = 0
            };

            var client = new RecordingChatTranslationClient((req, call) =>
            {
                if (req.SourceText == "Cached")
                {
                    return "Önbellekte";
                }

                PluginRuntimeState.IsTranslationEnabled = false;
                return "Yeni";
            });

            var cache = new TranslationMemoryCache(32);
            var pipeline = new TranslationPipeline(settings, client, cache);

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;

                var warmed = await pipeline.TranslateAsync(
                    new SegmentTranslationRequest
                    {
                        Elements = new[] { TaggedTextElement.FromText("Cached") },
                        SourceLanguage = "English",
                        TargetLanguage = "Turkish"
                    },
                    CancellationToken.None);
                Assert.Equal("Önbellekte", warmed[0].Text);
                Assert.Equal(1, client.CallCount);

                var batchResults = await pipeline.TranslateBatchAsync(
                    new[] { "Cached", "Uncached" },
                    "English",
                    "Turkish",
                    CancellationToken.None);

                Assert.Equal(2, client.CallCount);
                Assert.Equal(new[] { string.Empty, string.Empty }, batchResults);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
            }
        }

        [Theory]
        [InlineData("Chinese-Simplified", "Chinese-Traditional")]
        [InlineData("Portuguese - Brazil", "Portuguese - Portugal")]
        [InlineData("English - US", "English - UK")]
        [InlineData("Arabic - Gulf", "Arabic - Egyptian")]
        public async Task AreSameLanguage_DialectAndScriptPairsTranslateInsteadOfShortCircuiting(
            string sourceLanguage,
            string targetLanguage)
        {
            var client = new RecordingChatTranslationClient((req, call) => "Translated");
            var pipeline = new TranslationPipeline(
                new ProviderSettings { Model = "test-model", EnableCache = false },
                client,
                new TranslationMemoryCache(8));

            var result = await pipeline.TranslateAsync(
                new SegmentTranslationRequest
                {
                    Elements = new[] { TaggedTextElement.FromText("Sample text") },
                    SourceLanguage = sourceLanguage,
                    TargetLanguage = targetLanguage
                },
                CancellationToken.None);

            Assert.Equal(1, client.CallCount);
            Assert.Single(result);
            Assert.Equal("Translated", result[0].Text);
        }

        [Fact]
        public void RefreshStatusInfo_PicksUpRotatedKeyAndClearsDeletedKeyFromDpapiSecretStore()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunRefreshStatusInfoKeyRotationTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunRefreshStatusInfoKeyRotationTest()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "trados-refresh-key-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            var resolverProperty = typeof(DpapiSecretStore).GetProperty(
                "LocalStorageDirectoryResolver",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(resolverProperty);

            var apiKeyProp = typeof(LlmTranslationProvider).GetProperty(
                "ApiKey",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(apiKeyProp);

            var previousResolver = (Func<string>)resolverProperty.GetValue(null);
            try
            {
                resolverProperty.SetValue(null, (Func<string>)(() => tempDir));

                var settings = new ProviderSettings { Provider = LlmProviderKind.DeepSeek };
                var uri = settings.ToUri();
                DpapiSecretStore.SaveApiKey(uri, null, "sk-old");

                var provider = new LlmTranslationProvider(settings, "sk-old");
                Assert.Equal("sk-old", (string)apiKeyProp.GetValue(provider));
                Assert.True(provider.StatusInfo.Available);

                DpapiSecretStore.SaveApiKey(uri, null, "sk-new");
                provider.RefreshStatusInfo();
                Assert.Equal("sk-new", (string)apiKeyProp.GetValue(provider));
                Assert.True(provider.StatusInfo.Available);

                DpapiSecretStore.SaveApiKey(uri, null, string.Empty);
                provider.RefreshStatusInfo();
                Assert.Equal(string.Empty, (string)apiKeyProp.GetValue(provider));
                Assert.False(provider.StatusInfo.Available);
            }
            finally
            {
                resolverProperty.SetValue(null, previousResolver);
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
        }
    }
}
