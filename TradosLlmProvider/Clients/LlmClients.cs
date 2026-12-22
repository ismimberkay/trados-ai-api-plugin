using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;

namespace TradosLlmProvider.Clients
{
    internal static class SharedHttpClients
    {
        private static readonly Lazy<HttpClient> SharedInstance = new Lazy<HttpClient>(CreateSharedClient);

        public static HttpClient Instance => SharedInstance.Value;

        public static void ConfigureConnectionLease(Uri endpoint)
        {
            if (endpoint == null)
            {
                return;
            }

            if (string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                EnsureTlsIfExplicitlyPinned();
            }

            try
            {
                var servicePoint = ServicePointManager.FindServicePoint(endpoint);
                if (servicePoint != null && servicePoint.ConnectionLeaseTimeout < 0)
                {
                    servicePoint.ConnectionLeaseTimeout = 60000;
                }
            }
            catch
            {
            }
        }

        private static HttpClient CreateSharedClient()
        {
            EnsureTlsIfExplicitlyPinned();
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false
            };

            return new HttpClient(handler, true)
            {
                Timeout = Timeout.InfiniteTimeSpan,
                MaxResponseContentBufferSize = JsonChatTranslationClientBase.MaxResponseBytes + 1024
            };
        }

        private static void EnsureTlsIfExplicitlyPinned()
        {
            var current = ServicePointManager.SecurityProtocol;
            if (current != SecurityProtocolType.SystemDefault)
            {
                var hardened = (current & ~(SecurityProtocolType.Ssl3 | SecurityProtocolType.Tls | SecurityProtocolType.Tls11))
                               | SecurityProtocolType.Tls12;
                if (hardened != current)
                {
                    ServicePointManager.SecurityProtocol = hardened;
                }
            }
        }
    }

    internal static class ErrorSanitizer
    {
        private const int DefaultMaxLength = 300;

        private static readonly Regex UrlUserInfoPattern = new Regex(
            @"\b(https?://)[^/\s@]+@",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex BearerPattern = new Regex(
            @"Bearer\s+[A-Za-z0-9\-._~+/]+=*",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex ApiKeyPrefixPattern = new Regex(
            @"\bsk-(?:ant-|proj-|svcacct-)?[A-Za-z0-9_\-]{6,}\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex CredentialPairPattern = new Regex(
            @"[?&""']?\b(?:api[_-]?key|x-api-key|authorization|access[_-]?token|client[_-]?secret|token|secret|key)[""']?\s*[:=]\s*[""']?(?:(?:Basic|Bearer|Token|ApiKey)\s+)?[^\s""'&,;}{]+[""']?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex WhitespacePattern = new Regex(
            @"[\r\n\t\x00-\x1F\x7F]+",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static string Sanitize(string rawMessage, int maxLength = DefaultMaxLength)
        {
            return Sanitize(rawMessage, null, maxLength);
        }

        public static string Sanitize(string value, string secretToScrub)
        {
            return Sanitize(value, secretToScrub, DefaultMaxLength);
        }

        public static string Sanitize(string value, string secretToScrub, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "No error details returned.";
            }

            var sanitized = value;
            var trimmedSecret = secretToScrub != null ? secretToScrub.Trim() : null;
            if (!string.IsNullOrEmpty(trimmedSecret))
            {
                sanitized = sanitized.Replace(trimmedSecret, "[REDACTED_KEY]");
            }

            sanitized = UrlUserInfoPattern.Replace(sanitized, "$1[REDACTED_CREDENTIAL]@");
            sanitized = BearerPattern.Replace(sanitized, "Bearer [REDACTED]");
            sanitized = ApiKeyPrefixPattern.Replace(sanitized, "[REDACTED_KEY]");
            sanitized = CredentialPairPattern.Replace(sanitized, "[REDACTED_CREDENTIAL]");
            sanitized = WhitespacePattern.Replace(sanitized, " ").Trim();

            if (sanitized.Length == 0)
            {
                return "No error details returned.";
            }

            if (maxLength > 0 && sanitized.Length > maxLength)
            {
                return sanitized.Substring(0, maxLength);
            }

            return sanitized;
        }
    }

    public sealed class LlmClientOptions
    {
        public string Endpoint { get; set; }
        public string ApiKey { get; set; }
        public string Model { get; set; }
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
        public int MaxRetries { get; set; } = 2;
        public double Temperature { get; set; }
        public int? MaxTokens { get; set; }
        public bool AllowInsecureEndpoint { get; set; }
        public bool RequireApiKey { get; set; } = true;
        public string AllowedHost { get; set; }
        public bool? SendTemperature { get; set; }
        public string ApiVersion { get; set; }
    }

    public sealed class NonRetryableHttpRequestException : HttpRequestException
    {
        public NonRetryableHttpRequestException(string message) : base(message)
        {
        }
    }

    public abstract class JsonChatTranslationClientBase : IDisposableChatTranslationClient
    {
        public const int FallbackMaxTokens = 4096;
        internal const int MaxResponseBytes = 4 * 1024 * 1024;
        private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);

        private readonly HttpClient _httpClient;

        protected JsonChatTranslationClientBase(LlmClientOptions options, HttpClient httpClient)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            var endpointUri = ValidateOptions(options);
            Options = new LlmClientOptions
            {
                Endpoint = options.Endpoint,
                ApiKey = options.ApiKey != null ? options.ApiKey.Trim(' ') : null,
                Model = options.Model,
                Timeout = options.Timeout,
                MaxRetries = options.MaxRetries,
                Temperature = options.Temperature,
                MaxTokens = options.MaxTokens,
                AllowInsecureEndpoint = options.AllowInsecureEndpoint,
                RequireApiKey = options.RequireApiKey,
                AllowedHost = options.AllowedHost,
                SendTemperature = options.SendTemperature,
                ApiVersion = options.ApiVersion
            };

            if (httpClient == null)
            {
                SharedHttpClients.ConfigureConnectionLease(endpointUri);
                _httpClient = SharedHttpClients.Instance;
            }
            else
            {
                _httpClient = httpClient;
            }
        }

        protected LlmClientOptions Options { get; }

        protected int EffectiveMaxTokens =>
            Options.MaxTokens.HasValue && Options.MaxTokens.Value > 0
                ? Options.MaxTokens.Value
                : FallbackMaxTokens;

        protected abstract string ProviderName { get; }

        protected virtual string AllowedHost => null;

        public async Task<ChatTranslationResponse> TranslateAsync(
            ChatTranslationRequest request,
            CancellationToken cancellationToken)
        {
            ValidateRequest(request);

            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxResponseBytes };
            var body = serializer.Serialize(CreatePayload(request));
            Exception lastException = null;

            for (var attempt = 0; attempt <= Options.MaxRetries; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using (var httpRequest = new HttpRequestMessage(HttpMethod.Post, Options.Endpoint))
                {
                    ConfigureHeaders(httpRequest);
                    httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    httpRequest.Content = new StringContent(body, Encoding.UTF8, "application/json");

                    HttpResponseMessage response = null;
                    try
                    {
                        string responseBody;
                        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                        {
                            timeoutCts.CancelAfter(Options.Timeout);
                            response = await _httpClient.SendAsync(
                                httpRequest,
                                HttpCompletionOption.ResponseHeadersRead,
                                timeoutCts.Token).ConfigureAwait(false);

                            responseBody = await ReadBoundedResponseStringAsync(
                                response.Content,
                                MaxResponseBytes,
                                timeoutCts.Token).ConfigureAwait(false);
                        }

                        if (response.IsSuccessStatusCode)
                        {
                            if (string.IsNullOrWhiteSpace(responseBody))
                            {
                                throw new InvalidOperationException(ProviderName + " returned an empty response body.");
                            }

                            return ParseSuccess(serializer, responseBody);
                        }

                        var statusCode = (int)response.StatusCode;
                        var transient = statusCode == 429 || (statusCode >= 500 && statusCode <= 599);

                        if (!transient || attempt == Options.MaxRetries)
                        {
                            throw new NonRetryableHttpRequestException(string.Format(
                                "{0} API request failed with HTTP {1} ({2}): {3}",
                                ProviderName,
                                statusCode,
                                ErrorSanitizer.Sanitize(response.ReasonPhrase, Options.ApiKey),
                                TryExtractErrorMessage(serializer, responseBody)));
                        }

                        await Task.Delay(GetRetryDelay(response, attempt), cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (HttpRequestException ex)
                        when (!(ex is NonRetryableHttpRequestException) && attempt < Options.MaxRetries)
                    {
                        lastException = ex;
                        await Task.Delay(CapRetryDelay(GetBackoffDelay(attempt)), cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        var timeoutException = new TimeoutException(ProviderName + " API request timed out.", ex);
                        if (attempt >= Options.MaxRetries)
                        {
                            throw timeoutException;
                        }

                        lastException = timeoutException;
                        await Task.Delay(CapRetryDelay(GetBackoffDelay(attempt)), cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        response?.Dispose();
                    }
                }
            }

            throw lastException ?? new InvalidOperationException(ProviderName + " API request failed after retries.");
        }

        protected abstract Dictionary<string, object> CreatePayload(ChatTranslationRequest request);

        protected abstract void ConfigureHeaders(HttpRequestMessage request);

        protected abstract ChatTranslationResponse ParseSuccess(JavaScriptSerializer serializer, string responseBody);

        protected static string ResolveSystemPrompt(ChatTranslationRequest request)
        {
            if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
            {
                return request.SystemPrompt;
            }

            var source = string.IsNullOrWhiteSpace(request.SourceLanguage)
                ? "the source language"
                : request.SourceLanguage;

            return string.Format(
                "You are a professional translator. Translate the user's text from {0} into {1}. Return only the translated text without explanations, quotes, markdown, or extra formatting.",
                source,
                request.TargetLanguage);
        }

        protected static Dictionary<string, object> AsDictionary(object value)
        {
            return value as Dictionary<string, object>;
        }

        protected Dictionary<string, object> BuildChatCompletionsPayload(ChatTranslationRequest request)
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = Options.Model,
                ["stream"] = false,
                ["messages"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["role"] = "system",
                        ["content"] = ResolveSystemPrompt(request)
                    },
                    new Dictionary<string, object>
                    {
                        ["role"] = "user",
                        ["content"] = request.SourceText
                    }
                }
            };

            if (Options.SendTemperature != false)
            {
                payload["temperature"] = Options.Temperature;
            }

            if (Options.MaxTokens.HasValue && Options.MaxTokens.Value > 0)
            {
                payload["max_tokens"] = Options.MaxTokens.Value;
            }

            return payload;
        }

        protected async Task<string> ReadBoundedResponseStringAsync(
            HttpContent content,
            int maxBytes = MaxResponseBytes,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (content == null)
            {
                return string.Empty;
            }

            if (content.Headers != null &&
                content.Headers.ContentLength.HasValue &&
                content.Headers.ContentLength.Value > maxBytes)
            {
                throw new InvalidOperationException(ProviderName + " API response exceeded maximum allowed size.");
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
            using (var memoryStream = new MemoryStream())
            {
                var buffer = new byte[8192];
                var totalRead = 0;
                int bytesRead;
                try
                {
                    while ((bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        totalRead += bytesRead;
                        if (totalRead > maxBytes)
                        {
                            throw new InvalidOperationException(ProviderName + " API response exceeded maximum allowed size.");
                        }

                        memoryStream.Write(buffer, 0, bytesRead);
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
                catch (IOException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new HttpRequestException(ProviderName + " API response stream failed.", ex);
                }
                catch (WebException) when (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException(cancellationToken);
                }
                catch (WebException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new HttpRequestException(ProviderName + " API response stream failed.", ex);
                }

                cancellationToken.ThrowIfCancellationRequested();

                memoryStream.Position = 0;
                var encoding = ResolveContentEncoding(content);
                using (var reader = new StreamReader(memoryStream, encoding, true))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private static Encoding ResolveContentEncoding(HttpContent content)
        {
            var charset = content.Headers != null && content.Headers.ContentType != null
                ? content.Headers.ContentType.CharSet
                : null;
            if (!string.IsNullOrWhiteSpace(charset))
            {
                try
                {
                    return Encoding.GetEncoding(charset.Trim().Trim('"'));
                }
                catch (ArgumentException)
                {
                }
            }

            return Encoding.UTF8;
        }

        protected Dictionary<string, object> DeserializeJsonObject(JavaScriptSerializer serializer, string responseBody)
        {
            try
            {
                return AsDictionary(serializer.DeserializeObject(responseBody));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            {
                throw new InvalidOperationException(ProviderName + " returned an invalid JSON response.");
            }
        }

        protected ChatTranslationResponse ParseChatCompletionsResponse(
            JavaScriptSerializer serializer,
            string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                throw new InvalidOperationException(ProviderName + " returned an empty response body.");
            }

            var root = DeserializeJsonObject(serializer, responseBody);
            if (root == null ||
                !root.TryGetValue("choices", out var choicesValue) ||
                !(choicesValue is object[] choices) ||
                choices.Length == 0)
            {
                throw new InvalidOperationException(ProviderName + " response did not contain any choices.");
            }

            var firstChoice = AsDictionary(choices[0]);
            if (firstChoice != null &&
                firstChoice.TryGetValue("finish_reason", out var finishVal) &&
                (string.Equals(finishVal as string, "length", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(finishVal as string, "content_filter", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    ProviderName + " response did not complete normally (finish_reason: " + finishVal + ").");
            }

            var message = firstChoice != null && firstChoice.TryGetValue("message", out var messageValue)
                ? AsDictionary(messageValue)
                : null;

            if (message != null &&
                message.TryGetValue("refusal", out var refusalValue) &&
                refusalValue is string refusalText &&
                !string.IsNullOrWhiteSpace(refusalText))
            {
                throw new InvalidOperationException(ProviderName + " refused the translation request.");
            }

            string content = null;
            if (message != null && message.TryGetValue("content", out var contentValue))
            {
                if (contentValue is string contentString)
                {
                    content = contentString;
                }
                else if (contentValue is object[] contentParts)
                {
                    var builder = new StringBuilder();
                    foreach (var part in contentParts)
                    {
                        var partDict = AsDictionary(part);
                        if (partDict != null &&
                            partDict.TryGetValue("type", out var typeValue) &&
                            string.Equals(typeValue as string, "text", StringComparison.Ordinal) &&
                            partDict.TryGetValue("text", out var textValue) &&
                            textValue is string text &&
                            !string.IsNullOrEmpty(text))
                        {
                            builder.Append(text);
                        }
                    }

                    content = builder.ToString();
                }
            }

            if (string.IsNullOrWhiteSpace(content))
            {
                throw new InvalidOperationException(ProviderName + " response did not contain message content.");
            }

            root.TryGetValue("model", out var modelValue);
            return new ChatTranslationResponse
            {
                TranslatedText = content.Trim(),
                Model = modelValue as string ?? Options.Model
            };
        }

        private Uri ValidateOptions(LlmClientOptions options)
        {
            if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint) ||
                !string.IsNullOrEmpty(endpoint.UserInfo))
            {
                throw new ArgumentException("Endpoint must be a valid absolute URL.", nameof(options));
            }

            var isHttps = string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            var isHttp = string.Equals(endpoint.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
            var requiredHost = !string.IsNullOrWhiteSpace(AllowedHost) ? AllowedHost : options.AllowedHost;

            if (!string.IsNullOrWhiteSpace(requiredHost))
            {
                if (!isHttps)
                {
                    throw new ArgumentException("Endpoint must be a valid HTTPS URL.", nameof(options));
                }

                if (!endpoint.IsDefaultPort ||
                    !string.Equals(endpoint.Host, requiredHost, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(
                        string.Format("Endpoint host must be {0}.", requiredHost),
                        nameof(options));
                }
            }
            else if (!isHttps && !(options.AllowInsecureEndpoint && isHttp && ProviderSettings.IsStrictLoopback(endpoint)))
            {
                throw new ArgumentException(
                    options.AllowInsecureEndpoint
                        ? "Endpoint must use HTTPS, or HTTP for loopback addresses only."
                        : "Endpoint must be a valid HTTPS URL.",
                    nameof(options));
            }

            if (!string.IsNullOrEmpty(endpoint.Query) || !string.IsNullOrEmpty(endpoint.Fragment))
            {
                throw new ArgumentException("Endpoint URL cannot contain query parameters or fragments.", nameof(options));
            }

            if (options.RequireApiKey && string.IsNullOrWhiteSpace(options.ApiKey))
            {
                throw new ArgumentException("API key must not be empty.", nameof(options));
            }

            if (!string.IsNullOrWhiteSpace(options.ApiKey) && ProviderSettings.ContainsInvalidApiKeyCharacters(options.ApiKey))
            {
                throw new ArgumentException("API key contains invalid HTTP header characters.", nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.Model))
            {
                throw new ArgumentException("Model must not be empty.", nameof(options));
            }

            if (options.Timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Timeout must be positive.");
            }

            if (options.MaxRetries < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxRetries cannot be negative.");
            }

            return endpoint;
        }

        private static void ValidateRequest(ChatTranslationRequest request)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (string.IsNullOrWhiteSpace(request.SourceText))
            {
                throw new ArgumentException("SourceText must not be empty.", nameof(request));
            }

            if (string.IsNullOrWhiteSpace(request.TargetLanguage))
            {
                throw new ArgumentException("TargetLanguage must not be empty.", nameof(request));
            }
        }

        private string TryExtractErrorMessage(JavaScriptSerializer serializer, string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                return "No error details returned.";
            }

            try
            {
                var root = serializer.DeserializeObject(responseBody) as Dictionary<string, object>;
                if (root != null && root.TryGetValue("error", out var errorValue))
                {
                    if (errorValue is Dictionary<string, object> error &&
                        error.TryGetValue("message", out var message) &&
                        message is string messageText)
                    {
                        return ErrorSanitizer.Sanitize(messageText, Options.ApiKey);
                    }

                    if (errorValue is string errorText)
                    {
                        return ErrorSanitizer.Sanitize(errorText, Options.ApiKey);
                    }
                }
            }
            catch
            {
                return ErrorSanitizer.Sanitize(responseBody, Options.ApiKey);
            }

            return ErrorSanitizer.Sanitize(responseBody, Options.ApiKey);
        }

        private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
        {
            var retryAfter = response.Headers.RetryAfter;
            if (retryAfter != null)
            {
                if (retryAfter.Delta.HasValue && retryAfter.Delta.Value >= TimeSpan.Zero)
                {
                    return CapRetryDelay(retryAfter.Delta.Value);
                }

                if (retryAfter.Date.HasValue)
                {
                    var delay = retryAfter.Date.Value - DateTimeOffset.UtcNow;
                    if (delay > TimeSpan.Zero)
                    {
                        return CapRetryDelay(delay);
                    }
                }
            }

            return CapRetryDelay(GetBackoffDelay(attempt));
        }

        private static TimeSpan CapRetryDelay(TimeSpan delay)
        {
            if (delay <= TimeSpan.Zero)
            {
                return TimeSpan.Zero;
            }

            return delay > MaxRetryDelay ? MaxRetryDelay : delay;
        }

        private static TimeSpan GetBackoffDelay(int attempt)
        {
            var boundedAttempt = Math.Min(Math.Max(attempt, 0), 10);
            return CapRetryDelay(TimeSpan.FromMilliseconds(500 * Math.Pow(2, boundedAttempt)));
        }

        public void Dispose()
        {
        }
    }

    public sealed class OpenAiResponsesTranslationClient : JsonChatTranslationClientBase
    {
        public OpenAiResponsesTranslationClient(LlmClientOptions options, HttpClient httpClient = null)
            : base(options, httpClient)
        {
        }

        protected override string ProviderName => "OpenAI";

        protected override string AllowedHost => ProviderSettings.GetAllowedHost(LlmProviderKind.OpenAI);

        protected override Dictionary<string, object> CreatePayload(ChatTranslationRequest request)
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = Options.Model,
                ["instructions"] = ResolveSystemPrompt(request),
                ["input"] = request.SourceText,
                ["max_output_tokens"] = Math.Max(16, EffectiveMaxTokens),
                ["store"] = false
            };

            if (Options.SendTemperature == true)
            {
                payload["temperature"] = Options.Temperature;
            }

            return payload;
        }

        protected override void ConfigureHeaders(HttpRequestMessage request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiKey);
        }

        protected override ChatTranslationResponse ParseSuccess(JavaScriptSerializer serializer, string responseBody)
        {
            var root = DeserializeJsonObject(serializer, responseBody);
            if (root == null)
            {
                throw new InvalidOperationException("OpenAI response could not be parsed.");
            }

            if (root.TryGetValue("status", out var statusVal))
            {
                var status = statusVal as string;
                if (string.Equals(status, "incomplete", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("OpenAI response was truncated (status: incomplete).");
                }

                if (string.Equals(status, "failed", StringComparison.OrdinalIgnoreCase))
                {
                    var detail = string.Empty;
                    if (root.TryGetValue("error", out var errorVal))
                    {
                        if (errorVal is Dictionary<string, object> errorDict &&
                            errorDict.TryGetValue("message", out var errorMsgVal) &&
                            errorMsgVal is string errorMsg &&
                            !string.IsNullOrWhiteSpace(errorMsg))
                        {
                            detail = ": " + ErrorSanitizer.Sanitize(errorMsg, Options.ApiKey);
                        }
                        else if (errorVal is string errorText && !string.IsNullOrWhiteSpace(errorText))
                        {
                            detail = ": " + ErrorSanitizer.Sanitize(errorText, Options.ApiKey);
                        }
                    }

                    throw new InvalidOperationException("OpenAI response failed" + detail);
                }

                if (!string.IsNullOrWhiteSpace(status) &&
                    !string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "OpenAI response failed (status: " + ErrorSanitizer.Sanitize(status, Options.ApiKey) + ").");
                }
            }

            root.TryGetValue("model", out var modelValue);
            var model = modelValue as string ?? Options.Model;

            var builder = new StringBuilder();
            if (root.TryGetValue("output", out var outputValue) && outputValue is object[] output)
            {
                foreach (var outputItemValue in output)
                {
                    var outputItem = AsDictionary(outputItemValue);
                    if (outputItem == null ||
                        !outputItem.TryGetValue("content", out var contentValue) ||
                        !(contentValue is object[] content))
                    {
                        continue;
                    }

                    foreach (var contentItemValue in content)
                    {
                        var contentItem = AsDictionary(contentItemValue);
                        if (contentItem == null ||
                            !contentItem.TryGetValue("type", out var typeValue))
                        {
                            continue;
                        }

                        var itemType = typeValue as string;
                        if (string.Equals(itemType, "refusal", StringComparison.Ordinal))
                        {
                            throw new InvalidOperationException("OpenAI refused the translation request.");
                        }

                        if (!string.Equals(itemType, "output_text", StringComparison.Ordinal) ||
                            !contentItem.TryGetValue("text", out var textValue) ||
                            !(textValue is string text) ||
                            string.IsNullOrEmpty(text))
                        {
                            continue;
                        }

                        builder.Append(text);
                    }
                }
            }

            if (root.TryGetValue("output_text", out var shortcutValue) &&
                shortcutValue is string shortcut &&
                !string.IsNullOrWhiteSpace(shortcut))
            {
                return new ChatTranslationResponse
                {
                    TranslatedText = shortcut.Trim(),
                    Model = model
                };
            }

            var result = builder.ToString().Trim();
            if (string.IsNullOrWhiteSpace(result))
            {
                throw new InvalidOperationException("OpenAI response did not contain output text.");
            }

            return new ChatTranslationResponse
            {
                TranslatedText = result,
                Model = model
            };
        }
    }

    public sealed class AnthropicMessagesTranslationClient : JsonChatTranslationClientBase
    {
        public const string ApiVersion = "2026-10-21";

        public AnthropicMessagesTranslationClient(LlmClientOptions options, HttpClient httpClient = null)
            : base(options, httpClient)
        {
        }

        protected override string ProviderName => "Anthropic";

        protected override string AllowedHost => ProviderSettings.GetAllowedHost(LlmProviderKind.Anthropic);

        protected override Dictionary<string, object> CreatePayload(ChatTranslationRequest request)
        {
            var payload = new Dictionary<string, object>
            {
                ["model"] = Options.Model,
                ["system"] = ResolveSystemPrompt(request),
                ["max_tokens"] = EffectiveMaxTokens,
                ["messages"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["role"] = "user",
                        ["content"] = request.SourceText
                    }
                }
            };

            if (Options.SendTemperature == true)
            {
                payload["temperature"] = Options.Temperature;
            }

            return payload;
        }

        protected override void ConfigureHeaders(HttpRequestMessage request)
        {
            request.Headers.Add("x-api-key", Options.ApiKey);
            request.Headers.Add(
                "anthropic-version",
                !string.IsNullOrWhiteSpace(Options.ApiVersion) ? Options.ApiVersion : ApiVersion);
        }

        protected override ChatTranslationResponse ParseSuccess(JavaScriptSerializer serializer, string responseBody)
        {
            var root = DeserializeJsonObject(serializer, responseBody);
            if (root == null)
            {
                throw new InvalidOperationException("Anthropic response did not contain content.");
            }

            if (root.TryGetValue("stop_reason", out var stopVal) &&
                (string.Equals(stopVal as string, "max_tokens", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(stopVal as string, "refusal", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("Anthropic response did not complete normally (stop_reason: " + stopVal + ").");
            }

            if (!root.TryGetValue("content", out var contentValue) ||
                !(contentValue is object[] content))
            {
                throw new InvalidOperationException("Anthropic response did not contain content.");
            }

            var builder = new StringBuilder();
            foreach (var itemValue in content)
            {
                var item = AsDictionary(itemValue);
                if (item == null ||
                    !item.TryGetValue("type", out var typeValue) ||
                    !string.Equals(typeValue as string, "text", StringComparison.Ordinal) ||
                    !item.TryGetValue("text", out var textValue) ||
                    !(textValue is string text) ||
                    string.IsNullOrEmpty(text))
                {
                    continue;
                }

                builder.Append(text);
            }

            var result = builder.ToString().Trim();
            if (string.IsNullOrWhiteSpace(result))
            {
                throw new InvalidOperationException("Anthropic response did not contain translated text.");
            }

            root.TryGetValue("model", out var modelValue);
            return new ChatTranslationResponse
            {
                TranslatedText = result,
                Model = modelValue as string ?? Options.Model
            };
        }
    }

    public sealed class OpenAiCompatibleChatCompletionsClient : JsonChatTranslationClientBase
    {
        public OpenAiCompatibleChatCompletionsClient(LlmClientOptions options, HttpClient httpClient = null)
            : base(options, httpClient)
        {
        }

        protected override string ProviderName => "OpenAI-compatible endpoint";

        protected override Dictionary<string, object> CreatePayload(ChatTranslationRequest request)
        {
            return BuildChatCompletionsPayload(request);
        }

        protected override void ConfigureHeaders(HttpRequestMessage request)
        {
            if (!string.IsNullOrWhiteSpace(Options.ApiKey))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiKey);
            }
        }

        protected override ChatTranslationResponse ParseSuccess(JavaScriptSerializer serializer, string responseBody)
        {
            return ParseChatCompletionsResponse(serializer, responseBody);
        }
    }
}
