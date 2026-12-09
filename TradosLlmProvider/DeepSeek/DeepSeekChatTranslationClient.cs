using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace TradosLlmProvider.DeepSeek
{
    public sealed class ChatTranslationRequest
    {
        public string SourceText { get; set; }
        public string SourceLanguage { get; set; }
        public string TargetLanguage { get; set; }
        public string SystemPrompt { get; set; }
    }

    public sealed class ChatTranslationResponse
    {
        public string TranslatedText { get; set; }
        public string Model { get; set; }
    }

    public interface IChatTranslationClient
    {
        Task<ChatTranslationResponse> TranslateAsync(
            ChatTranslationRequest request,
            CancellationToken cancellationToken);
    }

    public interface IDisposableChatTranslationClient : IChatTranslationClient, IDisposable
    {
    }

    public sealed class DeepSeekClientOptions
    {
        public string Endpoint { get; set; } = "https://api.deepseek.com/chat/completions";
        public string ApiKey { get; set; }
        public string Model { get; set; } = "deepseek-flash";
        public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);
        public int MaxRetries { get; set; } = 2;
        public double Temperature { get; set; } = 0.0;
        public int? MaxTokens { get; set; }
        public bool DisableThinking { get; set; } = true;
    }

    public sealed class DeepSeekChatTranslationClient : IDisposableChatTranslationClient
    {
        private readonly DeepSeekClientOptions _options;
        private readonly HttpClient _httpClient;
        private readonly bool _ownsHttpClient;

        public DeepSeekChatTranslationClient(DeepSeekClientOptions options, HttpClient httpClient = null)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.Endpoint))
            {
                throw new ArgumentException("DeepSeek endpoint must not be empty.", nameof(options));
            }

            if (!Uri.TryCreate(options.Endpoint, UriKind.Absolute, out var uri) ||
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("DeepSeek endpoint must be a valid HTTPS URL.", nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.ApiKey))
            {
                throw new ArgumentException("DeepSeek API key must not be empty.", nameof(options));
            }

            if (string.IsNullOrWhiteSpace(options.Model))
            {
                throw new ArgumentException("DeepSeek model must not be empty.", nameof(options));
            }

            if (options.Timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "Timeout must be positive.");
            }

            if (options.MaxRetries < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), "MaxRetries cannot be negative.");
            }

            _options = options;
            if (httpClient != null)
            {
                _httpClient = httpClient;
                _ownsHttpClient = false;
            }
            else
            {
                // Ensure TLS 1.2+ on .NET Framework 4.8
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                _httpClient = new HttpClient
                {
                    Timeout = options.Timeout
                };
                _ownsHttpClient = true;
            }
        }

        public async Task<ChatTranslationResponse> TranslateAsync(
            ChatTranslationRequest request,
            CancellationToken cancellationToken)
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

            var systemPrompt = string.IsNullOrWhiteSpace(request.SystemPrompt)
                ? BuildDefaultSystemPrompt(request.SourceLanguage, request.TargetLanguage)
                : request.SystemPrompt;

            var payload = new Dictionary<string, object>
            {
                ["model"] = _options.Model,
                ["temperature"] = _options.Temperature,
                ["stream"] = false,
                ["messages"] = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["role"] = "system",
                        ["content"] = systemPrompt
                    },
                    new Dictionary<string, object>
                    {
                        ["role"] = "user",
                        ["content"] = request.SourceText
                    }
                }
            };

            if (_options.MaxTokens.HasValue && _options.MaxTokens.Value > 0)
            {
                payload["max_tokens"] = _options.MaxTokens.Value;
            }

            if (_options.DisableThinking)
            {
                payload["thinking"] = new Dictionary<string, object> { ["type"] = "disabled" };
            }

            var serializer = new JavaScriptSerializer
            {
                MaxJsonLength = int.MaxValue
            };
            var jsonBody = serializer.Serialize(payload);

            Exception lastException = null;
            for (var attempt = 0; attempt <= _options.MaxRetries; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                using (var httpRequest = new HttpRequestMessage(HttpMethod.Post, _options.Endpoint))
                {
                    httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
                    httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    httpRequest.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

                    HttpResponseMessage response = null;
                    try
                    {
                        response = await _httpClient.SendAsync(httpRequest, cancellationToken).ConfigureAwait(false);
                        var responseBody = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                        if (response.IsSuccessStatusCode)
                        {
                            return ParseSuccessResponse(serializer, responseBody);
                        }

                        var statusCode = (int)response.StatusCode;
                        var isTransient = statusCode == 429 || (statusCode >= 500 && statusCode <= 599);

                        if (!isTransient || attempt == _options.MaxRetries)
                        {
                            var apiError = TryExtractErrorMessage(serializer, responseBody);
                            throw new NonRetryableHttpRequestException(
                                string.Format(
                                    "DeepSeek API request failed with HTTP {0} ({1}): {2}",
                                    statusCode,
                                    response.ReasonPhrase,
                                    apiError ?? "No error details returned."));
                        }

                        var delay = GetRetryDelay(response, attempt);
                        await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (HttpRequestException ex) when (!(ex is NonRetryableHttpRequestException) && attempt < _options.MaxRetries)
                    {
                        lastException = ex;
                        await Task.Delay(GetBackoffDelay(attempt), cancellationToken).ConfigureAwait(false);
                    }
                    catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested && attempt < _options.MaxRetries)
                    {
                        lastException = new TimeoutException("DeepSeek API request timed out.", ex);
                        await Task.Delay(GetBackoffDelay(attempt), cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        response?.Dispose();
                    }
                }
            }

            throw lastException ?? new InvalidOperationException("DeepSeek API request failed after retries.");
        }

        private sealed class NonRetryableHttpRequestException : HttpRequestException
        {
            public NonRetryableHttpRequestException(string message)
                : base(message)
            {
            }
        }

        private static string BuildDefaultSystemPrompt(string sourceLanguage, string targetLanguage)
        {
            var sourcePart = string.IsNullOrWhiteSpace(sourceLanguage)
                ? "the source language"
                : sourceLanguage;

            return string.Format(
                "You are a professional translator. Translate the user's text from {0} into {1}. " +
                "Return only the translated text without explanations, quotes, or extra formatting.",
                sourcePart,
                targetLanguage);
        }

        private ChatTranslationResponse ParseSuccessResponse(JavaScriptSerializer serializer, string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                throw new InvalidOperationException("DeepSeek API returned an empty response body.");
            }

            var root = serializer.DeserializeObject(responseBody) as Dictionary<string, object>;
            if (root == null)
            {
                throw new InvalidOperationException("DeepSeek API returned an invalid JSON object.");
            }

            if (!root.TryGetValue("choices", out var choicesObj) || !(choicesObj is object[] choices) || choices.Length == 0)
            {
                throw new InvalidOperationException("DeepSeek API response did not contain any choices.");
            }

            var firstChoice = choices[0] as Dictionary<string, object>;
            if (firstChoice == null ||
                !firstChoice.TryGetValue("message", out var messageObj) ||
                !(messageObj is Dictionary<string, object> message))
            {
                throw new InvalidOperationException("DeepSeek API response choice did not contain a message.");
            }

            if (!message.TryGetValue("content", out var contentObj) || !(contentObj is string content) || string.IsNullOrWhiteSpace(content))
            {
                throw new InvalidOperationException("DeepSeek API response message did not contain translated content.");
            }

            root.TryGetValue("model", out var modelObj);
            return new ChatTranslationResponse
            {
                TranslatedText = content.Trim(),
                Model = modelObj as string ?? _options.Model
            };
        }

        private static string TryExtractErrorMessage(JavaScriptSerializer serializer, string responseBody)
        {
            if (string.IsNullOrWhiteSpace(responseBody))
            {
                return null;
            }

            try
            {
                var root = serializer.DeserializeObject(responseBody) as Dictionary<string, object>;
                if (root != null &&
                    root.TryGetValue("error", out var errorObj) &&
                    errorObj is Dictionary<string, object> errorDict &&
                    errorDict.TryGetValue("message", out var msgObj))
                {
                    return msgObj as string;
                }
            }
            catch
            {
                // Ignore JSON parse errors on error payloads.
            }

            return responseBody.Length > 300 ? responseBody.Substring(0, 300) : responseBody;
        }

        private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
        {
            if (response.Headers.RetryAfter != null)
            {
                if (response.Headers.RetryAfter.Delta.HasValue && response.Headers.RetryAfter.Delta.Value > TimeSpan.Zero)
                {
                    return response.Headers.RetryAfter.Delta.Value;
                }

                if (response.Headers.RetryAfter.Date.HasValue)
                {
                    var delta = response.Headers.RetryAfter.Date.Value - DateTimeOffset.UtcNow;
                    if (delta > TimeSpan.Zero)
                    {
                        return delta;
                    }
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
}
