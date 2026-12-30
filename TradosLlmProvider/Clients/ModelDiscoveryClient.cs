using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.Clients
{
    public interface IModelDiscoveryClient
    {
        Task<IReadOnlyList<string>> FetchModelsAsync(
            LlmProviderKind provider,
            string endpoint,
            string apiKey,
            TimeSpan timeout,
            CancellationToken cancellationToken,
            bool forceRefresh = false);
    }

    public sealed class ModelDiscoveryClient : IModelDiscoveryClient
    {
        private const int MaxResponseBytes = 4 * 1024 * 1024;
        private static readonly TimeSpan DefaultCacheTtl = TimeSpan.FromMinutes(10);

        private sealed class CacheEntry
        {
            public CacheEntry(IReadOnlyList<string> models, DateTimeOffset expiresAtUtc)
            {
                Models = models;
                ExpiresAtUtc = expiresAtUtc;
            }

            public IReadOnlyList<string> Models { get; }

            public DateTimeOffset ExpiresAtUtc { get; }
        }

        private readonly HttpClient _httpClient;
        private readonly ConcurrentDictionary<string, CacheEntry> _cache =
            new ConcurrentDictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        public ModelDiscoveryClient(HttpClient httpClient = null)
        {
            _httpClient = httpClient;
        }

        public static string ResolveModelsEndpoint(LlmProviderKind provider, string endpoint)
        {
            if (provider != LlmProviderKind.Custom)
            {
                var configured = LlmProviderDefaults.For(provider).ModelsEndpoint;
                if (!string.IsNullOrWhiteSpace(configured) && ProviderSettings.IsAllowedEndpoint(provider, configured))
                {
                    return configured;
                }

                return null;
            }

            if (string.IsNullOrWhiteSpace(endpoint) ||
                !ProviderSettings.IsAllowedEndpoint(LlmProviderKind.Custom, endpoint) ||
                !Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri))
            {
                return null;
            }

            var authority = uri.GetLeftPart(UriPartial.Authority);
            var path = uri.AbsolutePath.TrimEnd('/');
            if (path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            {
                var prefix = path.Substring(0, path.Length - "/chat/completions".Length);
                return authority + prefix + "/models";
            }

            if (path.EndsWith("/completions", StringComparison.OrdinalIgnoreCase))
            {
                var prefix = path.Substring(0, path.Length - "/completions".Length);
                return authority + prefix + "/models";
            }

            if (path.EndsWith("/responses", StringComparison.OrdinalIgnoreCase))
            {
                var prefix = path.Substring(0, path.Length - "/responses".Length);
                return authority + prefix + "/models";
            }

            if (path.EndsWith("/models", StringComparison.OrdinalIgnoreCase))
            {
                return authority + path;
            }

            if (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            {
                return authority + path + "/models";
            }

            return authority + "/v1/models";
        }

        public async Task<IReadOnlyList<string>> FetchModelsAsync(
            LlmProviderKind provider,
            string endpoint,
            string apiKey,
            TimeSpan timeout,
            CancellationToken cancellationToken,
            bool forceRefresh = false)
        {
            var modelsEndpoint = ResolveModelsEndpoint(provider, endpoint);
            if (string.IsNullOrWhiteSpace(modelsEndpoint))
            {
                throw new ArgumentException("A valid endpoint is required to discover models.", nameof(endpoint));
            }

            var descriptor = LlmProviderDefaults.For(provider);
            var trimmedKey = apiKey != null ? apiKey.Trim(' ') : string.Empty;
            if (descriptor.RequiresApiKey && string.IsNullOrWhiteSpace(trimmedKey))
            {
                throw new ArgumentException("API key is required to discover models.", nameof(apiKey));
            }

            if (!string.IsNullOrWhiteSpace(trimmedKey) && ProviderSettings.ContainsInvalidApiKeyCharacters(trimmedKey))
            {
                throw new ArgumentException("API key contains invalid HTTP header characters.", nameof(apiKey));
            }

            var cacheKey = provider + "|" + modelsEndpoint;
            if (!forceRefresh &&
                _cache.TryGetValue(cacheKey, out var cached) &&
                cached.ExpiresAtUtc > DateTimeOffset.UtcNow)
            {
                return cached.Models;
            }

            var client = _httpClient;
            if (client == null)
            {
                SharedHttpClients.ConfigureConnectionLease(new Uri(modelsEndpoint));
                client = SharedHttpClients.Instance;
            }

            var effectiveTimeout = timeout > TimeSpan.Zero ? timeout : TimeSpan.FromSeconds(15);
            using (var request = new HttpRequestMessage(HttpMethod.Get, modelsEndpoint))
            using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if (provider == LlmProviderKind.Anthropic)
                {
                    request.Headers.Add("x-api-key", trimmedKey);
                    var version = !string.IsNullOrWhiteSpace(descriptor.ApiVersion)
                        ? descriptor.ApiVersion
                        : AnthropicMessagesTranslationClient.ApiVersion;
                    request.Headers.Add("anthropic-version", version);
                }
                else if (!string.IsNullOrWhiteSpace(trimmedKey))
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmedKey);
                }

                timeoutCts.CancelAfter(effectiveTimeout);

                HttpResponseMessage response = null;
                try
                {
                    response = await client.SendAsync(
                        request,
                        HttpCompletionOption.ResponseHeadersRead,
                        timeoutCts.Token).ConfigureAwait(false);

                    var body = await ReadBoundedStringAsync(response.Content, timeoutCts.Token).ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new HttpRequestException(string.Format(
                            "HTTP {0} ({1}): {2}",
                            (int)response.StatusCode,
                            ErrorSanitizer.Sanitize(response.ReasonPhrase, trimmedKey),
                            ErrorSanitizer.Sanitize(body, trimmedKey, 180)));
                    }

                    var models = ParseModelsJson(body);
                    if (models.Count > 0)
                    {
                        _cache[cacheKey] = new CacheEntry(models, DateTimeOffset.UtcNow.Add(DefaultCacheTtl));
                    }

                    return models;
                }
                catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException("Model discovery request timed out.", ex);
                }
                finally
                {
                    response?.Dispose();
                }
            }
        }

        public static IReadOnlyList<string> ParseModelsJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return Array.Empty<string>();
            }

            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxResponseBytes };
            var root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null)
            {
                return Array.Empty<string>();
            }

            var results = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (root.TryGetValue("data", out var dataObj) && dataObj is object[] dataItems)
            {
                ExtractModelIds(dataItems, results, seen);
            }
            else if (root.TryGetValue("models", out var modelsObj) && modelsObj is object[] modelItems)
            {
                ExtractModelIds(modelItems, results, seen);
            }

            results.Sort(StringComparer.OrdinalIgnoreCase);
            return results;
        }

        private static void ExtractModelIds(object[] items, List<string> results, HashSet<string> seen)
        {
            foreach (var item in items)
            {
                if (item is string directName && !string.IsNullOrWhiteSpace(directName))
                {
                    var trimmed = directName.Trim();
                    if (seen.Add(trimmed))
                    {
                        results.Add(trimmed);
                    }

                    continue;
                }

                var dict = item as Dictionary<string, object>;
                if (dict == null)
                {
                    continue;
                }

                string id = null;
                if (dict.TryGetValue("id", out var idObj) && idObj is string idStr && !string.IsNullOrWhiteSpace(idStr))
                {
                    id = idStr.Trim();
                }
                else if (dict.TryGetValue("name", out var nameObj) && nameObj is string nameStr && !string.IsNullOrWhiteSpace(nameStr))
                {
                    id = nameStr.Trim();
                }

                if (!string.IsNullOrEmpty(id) && seen.Add(id))
                {
                    results.Add(id);
                }
            }
        }

        private static async Task<string> ReadBoundedStringAsync(HttpContent content, CancellationToken cancellationToken)
        {
            if (content == null)
            {
                return string.Empty;
            }

            if (content.Headers != null &&
                content.Headers.ContentLength.HasValue &&
                content.Headers.ContentLength.Value > MaxResponseBytes)
            {
                throw new InvalidOperationException("Model discovery response exceeded maximum allowed size.");
            }

            using (var stream = await content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var registration = cancellationToken.Register(() =>
            {
                try
                {
                    stream.Dispose();
                }
                catch
                {
                }
            }))
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192];
                var totalRead = 0;
                int bytesRead;
                try
                {
                    while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        totalRead += bytesRead;
                        if (totalRead > MaxResponseBytes)
                        {
                            throw new InvalidOperationException("Model discovery response exceeded maximum allowed size.");
                        }

                        memory.Write(buffer, 0, bytesRead);
                    }
                }
                catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }
                catch (IOException) when (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }
                catch (WebException) when (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();

                memory.Position = 0;
                using (var reader = new StreamReader(memory, Encoding.UTF8, true))
                {
                    return reader.ReadToEnd();
                }
            }
        }
    }
}
