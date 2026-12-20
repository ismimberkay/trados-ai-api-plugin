using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class SettingsViewModelTests : IDisposable
    {
        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;

        public void Dispose()
        {
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
        }
        [Fact]
        public void Indexer_ExposesMaxTokensErrorUnderTheBoundPropertyName()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key")
            {
                MaxTokensText = "not-a-number"
            };

            Assert.False(string.IsNullOrEmpty(viewModel["MaxTokensText"]));
        }

        [Fact]
        public void Indexer_ExposesTimeoutErrorUnderTheBoundPropertyName()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key")
            {
                TimeoutSecondsText = "abc"
            };

            Assert.False(string.IsNullOrEmpty(viewModel["TimeoutSecondsText"]));
        }

        [Fact]
        public void Validate_RaisesIndexerChangeNotificationSoErrorBindingsRefresh()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key");
            var changed = new List<string>();
            viewModel.PropertyChanged += (sender, args) => changed.Add(args.PropertyName);

            viewModel.MaxTokensText = "not-a-number";

            Assert.Contains("Item[]", changed);
        }

        [Fact]
        public void ProviderKind_SwitchingAwayFromRemoteCustomAndBack_DoesNotLeakApiKeyToDefaultEndpoint()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://openrouter.ai/api/v1/chat/completions",
                Model = "openrouter/auto"
            };

            var viewModel = new SettingsViewModel(settings, "sk-openrouter-secret", _ => string.Empty);

            viewModel.ProviderKind = LlmProviderKind.DeepSeek;
            viewModel.ProviderKind = LlmProviderKind.Custom;

            Assert.Equal(LlmProviderDefaults.For(LlmProviderKind.Custom).Endpoint, viewModel.Endpoint);
            Assert.Equal(string.Empty, viewModel.ApiKey);
        }

        [Fact]
        public void Endpoint_EditingCustomEndpointOriginDirectly_IsolatesApiKeysPerOrigin()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "https://openrouter.ai/api/v1/chat/completions",
                Model = "openrouter/auto"
            };

            var viewModel = new SettingsViewModel(settings, "sk-openrouter-secret", _ => string.Empty);

            viewModel.Endpoint = "https://openrouter.ai/api/v2/chat/completions";
            Assert.Equal("sk-openrouter-secret", viewModel.ApiKey);

            viewModel.Endpoint = "http://localhost:1234/v1/chat/completions";
            Assert.Equal(string.Empty, viewModel.ApiKey);

            viewModel.Endpoint = "https://openrouter.ai/api/v1/chat/completions";
            Assert.Equal("sk-openrouter-secret", viewModel.ApiKey);
        }

        [Fact]
        public async Task CancelPendingTest_CancelsInFlightConnectionTest()
        {
            var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var viewModel = new SettingsViewModel(
                new ProviderSettings(),
                "valid-api-key",
                null,
                (_, __) => new BlockingDisposableClient(started, cancelled));

            var testTask = viewModel.TestConnectionAsync();
            await started.Task;

            viewModel.CancelPendingTest();
            await testTask;

            Assert.True(cancelled.Task.IsCompleted);
            Assert.False(viewModel.IsTesting);
        }

        private sealed class BlockingDisposableClient : IDisposableChatTranslationClient
        {
            private readonly TaskCompletionSource<bool> _started;
            private readonly TaskCompletionSource<bool> _cancelled;

            public BlockingDisposableClient(
                TaskCompletionSource<bool> started,
                TaskCompletionSource<bool> cancelled)
            {
                _started = started;
                _cancelled = cancelled;
            }

            public async Task<ChatTranslationResponse> TranslateAsync(
                ChatTranslationRequest request,
                CancellationToken cancellationToken)
            {
                _started.TrySetResult(true);
                try
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    _cancelled.TrySetResult(true);
                    throw;
                }

                return new ChatTranslationResponse { TranslatedText = "OK" };
            }

            public void Dispose()
            {
            }
        }
    }
}
