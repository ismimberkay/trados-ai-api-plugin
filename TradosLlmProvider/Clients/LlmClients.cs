using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using TradosLlmProvider.DeepSeek;

namespace TradosLlmProvider.Clients
{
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

        private readonly HttpClient _httpClient;
        private readonly bool _ownsHttpClient;

        protected JsonChatTranslationClientBase(LlmClientOptions options, HttpClient httpClient)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            ValidateOptions(options);

            if (httpClient == null)
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                _httpClient = new HttpClient { Timeout = options.Timeout };
                _ownsHttpClient = true;
            }
            else
            {
                _httpClient = httpClient;
                _ownsHttpClient = false;
            }
        }

        protected LlmClientOptions Options { get; }

        protected int EffectiveMaxTokens =>
            Options.MaxTokens.HasValue && Options.MaxTokens.Value > 0
                ? Options.MaxTokens.Value
                : FallbackMaxTokens;

        protected abstract string ProviderName { get; }

        public async Task<ChatTranslationResponse> TranslateAsync(
            ChatTranslationRequest request,
            CancellationToken cancellationToken)
        {
            ValidateRequest(request);

            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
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
                        response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
                        var responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                        if (response.IsSuccessStatusCode)
                        {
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
                                response.ReasonPhrase,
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
                        await Task.Delay(GetBackoffDelay(attempt), cancellationToken).ConfigureAwait(false);
                    }
                    catch (TaskCanceledException ex)
                        when (!cancellationToken.IsCancellationRequested && attempt < Options.MaxRetries)
                    {
                        lastException = new TimeoutException(ProviderName + " API request timed out.", ex);
                        await Task.Delay(GetBackoffDelay(attempt), cancellationToken).ConfigureAwait(false);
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

        private void ValidateOptions(LlmClientOptions options)
        {
            if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var endpoint))
            {
                throw new ArgumentException("Endpoint must be a valid absolute URL.", nameof(options));
            }

            var isHttps = string.Equals(endpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
            var isHttp = string.Equals(endpoint.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

            if (!isHttps && !(options.AllowInsecureEndpoint && isHttp))
            {
                throw new ArgumentException("Endpoint must be a valid HTTPS URL.", nameof(options));
            }

            if (options.RequireApiKey && string.IsNullOrWhiteSpace(options.ApiKey))
            {
                throw new ArgumentException("API key must not be empty.", nameof(options));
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

        private static string TryExtractErrorMessage(JavaScriptSerializer serializer, string responseBody)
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
                        return messageText;
                    }

                    if (errorValue is string errorText)
                    {
                        return errorText;
                    }
                }
            }
            catch
            {
                return Truncate(responseBody);
            }

            return Truncate(responseBody);
        }

        private static string Truncate(string value)
        {
            return value.Length > 300 ? value.Substring(0, 300) : value;
        }

        private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
        {
            var retryAfter = response.Headers.RetryAfter;
            if (retryAfter != null)
            {
                if (retryAfter.Delta.HasValue && retryAfter.Delta.Value >= TimeSpan.Zero)
                {
                    return retryAfter.Delta.Value;
                }

                if (retryAfter.Date.HasValue)
                {
                    var delay = retryAfter.Date.Value - DateTimeOffset.UtcNow;
                    if (delay > TimeSpan.Zero)
                    {
                        return delay;
                    }

                    return TimeSpan.Zero;
                }
            }

            return GetBackoffDelay(attempt);
        }

        private static TimeSpan GetBackoffDelay(int attempt)
        {
            return TimeSpan.FromMilliseconds(500 * Math.Pow(2, attempt));
        }

        public void Dispose()
        {
            if (_ownsHttpClient)
            {
                _httpClient.Dispose();
            }
        }
    }

    public sealed class OpenAiResponsesTranslationClient : JsonChatTranslationClientBase
    {
        public OpenAiResponsesTranslationClient(LlmClientOptions options, HttpClient httpClient = null)
            : base(options, httpClient)
        {
        }

        protected override string ProviderName => "OpenAI";

        protected override Dictionary<string, object> CreatePayload(ChatTranslationRequest request)
        {
            return new Dictionary<string, object>
            {
                ["model"] = Options.Model,
                ["instructions"] = ResolveSystemPrompt(request),
                ["input"] = request.SourceText,
                ["max_output_tokens"] = EffectiveMaxTokens,
                ["store"] = false
            };
        }

        protected override void ConfigureHeaders(HttpRequestMessage request)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Options.ApiKey);
        }

        protected override ChatTranslationResponse ParseSuccess(JavaScriptSerializer serializer, string responseBody)
        {
            var root = AsDictionary(serializer.DeserializeObject(responseBody));
            if (root == null)
            {
                throw new InvalidOperationException("OpenAI response could not be parsed.");
            }

            root.TryGetValue("model", out var modelValue);
            var model = modelValue as string ?? Options.Model;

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
                            !contentItem.TryGetValue("type", out var typeValue) ||
                            !string.Equals(typeValue as string, "output_text", StringComparison.Ordinal) ||
                            !contentItem.TryGetValue("text", out var textValue) ||
                            !(textValue is string text) ||
                            string.IsNullOrWhiteSpace(text))
                        {
                            continue;
                        }

                        builder.Append(text);
                    }
                }
            }

            if (builder.Length == 0)
            {
                throw new InvalidOperationException("OpenAI response did not contain output text.");
            }

            return new ChatTranslationResponse
            {
                TranslatedText = builder.ToString().Trim(),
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

        protected override Dictionary<string, object> CreatePayload(ChatTranslationRequest request)
        {
            return new Dictionary<string, object>
            {
                ["model"] = Options.Model,
                ["system"] = ResolveSystemPrompt(request),
                ["max_tokens"] = EffectiveMaxTokens,
                ["temperature"] = Options.Temperature,
                ["messages"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["role"] = "user",
                        ["content"] = request.SourceText
                    }
                }
            };
        }

        protected override void ConfigureHeaders(HttpRequestMessage request)
        {
            request.Headers.Add("x-api-key", Options.ApiKey);
            request.Headers.Add("anthropic-version", ApiVersion);
        }

        protected override ChatTranslationResponse ParseSuccess(JavaScriptSerializer serializer, string responseBody)
        {
            var root = AsDictionary(serializer.DeserializeObject(responseBody));
            if (root == null ||
                !root.TryGetValue("content", out var contentValue) ||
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

            if (builder.Length == 0)
            {
                throw new InvalidOperationException("Anthropic response did not contain translated text.");
            }

            root.TryGetValue("model", out var modelValue);
            return new ChatTranslationResponse
            {
                TranslatedText = builder.ToString().Trim(),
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
            var payload = new Dictionary<string, object>
            {
                ["model"] = Options.Model,
                ["temperature"] = Options.Temperature,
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

            if (Options.MaxTokens.HasValue && Options.MaxTokens.Value > 0)
            {
                payload["max_tokens"] = Options.MaxTokens.Value;
            }

            return payload;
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
            var root = AsDictionary(serializer.DeserializeObject(responseBody));
            if (root == null ||
                !root.TryGetValue("choices", out var choicesValue) ||
                !(choicesValue is object[] choices) ||
                choices.Length == 0)
            {
                throw new InvalidOperationException("Response did not contain any choices.");
            }

            var firstChoice = AsDictionary(choices[0]);
            var message = firstChoice != null && firstChoice.TryGetValue("message", out var messageValue)
                ? AsDictionary(messageValue)
                : null;

            if (message == null ||
                !message.TryGetValue("content", out var contentValue) ||
                !(contentValue is string content) ||
                string.IsNullOrWhiteSpace(content))
            {
                throw new InvalidOperationException("Response did not contain message content.");
            }

            root.TryGetValue("model", out var modelValue);
            return new ChatTranslationResponse
            {
                TranslatedText = content.Trim(),
                Model = modelValue as string ?? Options.Model
            };
        }
    }
}
