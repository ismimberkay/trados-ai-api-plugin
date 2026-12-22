using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class ModelDiscoveryTests
    {
        [Theory]
        [InlineData(LlmProviderKind.DeepSeek, "https://api.deepseek.com/chat/completions", "https://api.deepseek.com/models")]
        [InlineData(LlmProviderKind.OpenAI, "https://api.openai.com/v1/responses", "https://api.openai.com/v1/models")]
        [InlineData(LlmProviderKind.Anthropic, "https://api.anthropic.com/v1/messages", "https://api.anthropic.com/v1/models")]
        [InlineData(LlmProviderKind.Custom, "http://localhost:1234/v1/chat/completions", "http://localhost:1234/v1/models")]
        [InlineData(LlmProviderKind.Custom, "https://openrouter.ai/api/v1/chat/completions", "https://openrouter.ai/api/v1/models")]
        [InlineData(LlmProviderKind.Custom, "http://127.0.0.1:11434/v1", "http://127.0.0.1:11434/v1/models")]
        public void ResolveModelsEndpoint_ResolvesHostedAndCustomUrls(
            LlmProviderKind provider,
            string endpoint,
            string expectedModelsEndpoint)
        {
            Assert.Equal(expectedModelsEndpoint, ModelDiscoveryClient.ResolveModelsEndpoint(provider, endpoint));
        }

        [Fact]
        public async Task FetchModelsAsync_ParsesOpenAiDataFormat_CachesResult_AndBypassesCacheOnForceRefresh()
        {
            var callCount = 0;
            var handler = new RecordingHttpMessageHandler((request, ct) =>
            {
                callCount++;
                Assert.Equal(HttpMethod.Get, request.Method);
                Assert.Equal("https://api.openai.com/v1/models", request.RequestUri.ToString());
                Assert.Equal("Bearer", request.Headers.Authorization.Scheme);
                Assert.Equal("sk-openai-discovery", request.Headers.Authorization.Parameter);

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{\"data\":[{\"id\":\"gpt-b\"},{\"id\":\"gpt-a\"},{\"id\":\"gpt-b\"}]}",
                        Encoding.UTF8,
                        "application/json")
                });
            });

            using (var http = new HttpClient(handler))
            {
                var client = new ModelDiscoveryClient(http);

                var first = await client.FetchModelsAsync(
                    LlmProviderKind.OpenAI,
                    "https://api.openai.com/v1/responses",
                    "sk-openai-discovery",
                    TimeSpan.FromSeconds(5),
                    CancellationToken.None,
                    forceRefresh: false);

                Assert.Equal(new[] { "gpt-a", "gpt-b" }, first);
                Assert.Equal(1, callCount);

                // Second call hits cache
                var second = await client.FetchModelsAsync(
                    LlmProviderKind.OpenAI,
                    "https://api.openai.com/v1/responses",
                    "sk-openai-discovery",
                    TimeSpan.FromSeconds(5),
                    CancellationToken.None,
                    forceRefresh: false);

                Assert.Equal(new[] { "gpt-a", "gpt-b" }, second);
                Assert.Equal(1, callCount);

                // Force refresh bypasses cache
                await client.FetchModelsAsync(
                    LlmProviderKind.OpenAI,
                    "https://api.openai.com/v1/responses",
                    "sk-openai-discovery",
                    TimeSpan.FromSeconds(5),
                    CancellationToken.None,
                    forceRefresh: true);

                Assert.Equal(2, callCount);
            }
        }

        [Fact]
        public async Task FetchModelsAsync_SendsAnthropicHeadersAndSanitizesErrors()
        {
            const string secretKey = "sk-ant-secret-123456";
            var handler = new RecordingHttpMessageHandler((request, ct) =>
            {
                Assert.Equal("https://api.anthropic.com/v1/models", request.RequestUri.ToString());
                Assert.True(request.Headers.TryGetValues("x-api-key", out var keyValues));
                Assert.Equal(secretKey, keyValues.Single());
                Assert.True(request.Headers.TryGetValues("anthropic-version", out var versionValues));
                Assert.False(string.IsNullOrWhiteSpace(versionValues.Single()));

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("{\"error\":\"Invalid key " + secretKey + "\"}", Encoding.UTF8, "application/json")
                });
            });

            using (var http = new HttpClient(handler))
            {
                var client = new ModelDiscoveryClient(http);
                var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.FetchModelsAsync(
                    LlmProviderKind.Anthropic,
                    "https://api.anthropic.com/v1/messages",
                    secretKey,
                    TimeSpan.FromSeconds(5),
                    CancellationToken.None));

                Assert.DoesNotContain(secretKey, ex.Message, StringComparison.Ordinal);
            }
        }

        [Fact]
        public void ParseModelsJson_SupportsOllamaModelsArrayFormat()
        {
            var models = ModelDiscoveryClient.ParseModelsJson(
                "{\"models\":[{\"name\":\"llama3.2:latest\"},{\"name\":\"qwen2.5:7b\"}]}");

            Assert.Equal(new[] { "llama3.2:latest", "qwen2.5:7b" }, models);
        }

        [Fact]
        public async Task SettingsViewModel_RefreshModelsAsync_UpdatesDropdownAndPreservesCustomModel()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                Model = "my-custom-pinned-model",
                UiLanguage = "en"
            };

            var vm = new SettingsViewModel(settings, "sk-test-key");
            var fakeDiscovery = new StubModelDiscoveryClient(new[] { "gpt-alpha", "gpt-beta" });

            await vm.RefreshModelsAsync(forceRefresh: true, discoveryClientOverride: fakeDiscovery);

            Assert.Equal("my-custom-pinned-model", vm.Model);
            Assert.Contains("my-custom-pinned-model", vm.SuggestedModels);
            Assert.Contains("gpt-alpha", vm.SuggestedModels);
            Assert.Contains("gpt-beta", vm.SuggestedModels);
            Assert.Contains("2", vm.ModelRefreshStatusMessage, StringComparison.Ordinal);
        }

        private sealed class StubModelDiscoveryClient : IModelDiscoveryClient
        {
            private readonly IReadOnlyList<string> _models;

            public StubModelDiscoveryClient(IReadOnlyList<string> models)
            {
                _models = models;
            }

            public Task<IReadOnlyList<string>> FetchModelsAsync(
                LlmProviderKind provider,
                string endpoint,
                string apiKey,
                TimeSpan timeout,
                CancellationToken cancellationToken,
                bool forceRefresh = false)
            {
                return Task.FromResult(_models);
            }
        }
    }
}
