using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;

namespace TradosLlmProvider.Quality
{
    public sealed class SegmentTranslationRequest
    {
        public IReadOnlyList<TaggedTextElement> Elements { get; set; }
        public string SourceLanguage { get; set; }
        public string TargetLanguage { get; set; }
        public IReadOnlyList<string> PreviousSegments { get; set; }
        public IReadOnlyList<string> NextSegments { get; set; }
    }

    public sealed class TranslationPipeline
    {
        private readonly ProviderSettings _settings;
        private readonly IChatTranslationClient _client;
        private readonly TranslationMemoryCache _cache;

        public TranslationPipeline(
            ProviderSettings settings,
            IChatTranslationClient client,
            TranslationMemoryCache cache)
        {
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _client = client ?? throw new ArgumentNullException(nameof(client));
            _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        }

        public async Task<IReadOnlyList<TaggedTextElement>> TranslateAsync(
            SegmentTranslationRequest request,
            CancellationToken cancellationToken)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return Array.Empty<TaggedTextElement>();
            }

            var elements = request.Elements ?? Array.Empty<TaggedTextElement>();
            var encoded = TagPlaceholderCodec.Encode(elements);
            var prompt = _settings.BuildSystemPrompt(
                request.SourceLanguage,
                request.TargetLanguage,
                BuildContext(request),
                BuildGlossary(encoded.Text));

            var cacheKey = _settings.EnableCache
                ? TranslationCacheKey.Create(encoded.Text, request.SourceLanguage, request.TargetLanguage, _settings.Model, prompt)
                : null;

            var plainSourceText = ExtractPlainSourceText(elements);
            var bypassCacheRead = PluginRuntimeState.ConsumeCacheBypass(plainSourceText);
            if (cacheKey != null && !bypassCacheRead && _cache.TryGet(cacheKey, out var cached))
            {
                return encoded.Restore(cached);
            }

            var lastResponse = string.Empty;
            Func<string, CancellationToken, Task<string>> translate = async (text, ct) =>
            {
                lastResponse = await CallClientAsync(text, prompt, request, ct).ConfigureAwait(false);
                return lastResponse;
            };

            var restored = await TagRetryCoordinator.TranslateAsync(encoded, translate, cancellationToken)
                .ConfigureAwait(false);

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return Array.Empty<TaggedTextElement>();
            }

            if (cacheKey != null)
            {
                var cleaned = TranslationOutputCleaner.Clean(lastResponse);
                if (!string.IsNullOrWhiteSpace(cleaned))
                {
                    _cache.Set(cacheKey, cleaned);
                }
            }

            return restored;
        }

        public async Task<string[]> TranslateBatchAsync(
            IReadOnlyList<string> sourceTexts,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            if (sourceTexts == null)
            {
                throw new ArgumentNullException(nameof(sourceTexts));
            }

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                var empty = new string[sourceTexts.Count];
                for (var i = 0; i < empty.Length; i++)
                {
                    empty[i] = string.Empty;
                }

                return empty;
            }

            var response = await _client.TranslateAsync(
                new ChatTranslationRequest
                {
                    SourceText = BatchTranslationCodec.BuildUserMessage(sourceTexts),
                    SourceLanguage = sourceLanguage,
                    TargetLanguage = targetLanguage,
                    SystemPrompt = _settings.BuildSystemPrompt(sourceLanguage, targetLanguage, null, null)
                },
                cancellationToken).ConfigureAwait(false);

            return BatchTranslationCodec.ParseResponse(response.TranslatedText, sourceTexts.Count);
        }

        private async Task<string> CallClientAsync(
            string sourceText,
            string systemPrompt,
            SegmentTranslationRequest request,
            CancellationToken cancellationToken)
        {
            var response = await _client.TranslateAsync(
                new ChatTranslationRequest
                {
                    SourceText = sourceText,
                    SourceLanguage = request.SourceLanguage,
                    TargetLanguage = request.TargetLanguage,
                    SystemPrompt = systemPrompt
                },
                cancellationToken).ConfigureAwait(false);

            return response.TranslatedText ?? string.Empty;
        }

        private string BuildContext(SegmentTranslationRequest request)
        {
            var count = _settings.ContextSegmentCount;
            if (count <= 0)
            {
                return null;
            }

            var formatted = ContextFormatter.Format(
                TakeLast(request.PreviousSegments, count),
                TakeFirst(request.NextSegments, count));

            return string.IsNullOrWhiteSpace(formatted) ? null : formatted;
        }

        private static IReadOnlyList<string> TakeLast(IReadOnlyList<string> source, int count)
        {
            var result = new List<string>();
            if (source == null)
            {
                return result;
            }

            for (var i = Math.Max(0, source.Count - count); i < source.Count; i++)
            {
                result.Add(source[i]);
            }

            return result;
        }

        private static IReadOnlyList<string> TakeFirst(IReadOnlyList<string> source, int count)
        {
            var result = new List<string>();
            if (source == null)
            {
                return result;
            }

            for (var i = 0; i < Math.Min(count, source.Count); i++)
            {
                result.Add(source[i]);
            }

            return result;
        }

        private string BuildGlossary(string sourceText)
        {
            if (string.IsNullOrWhiteSpace(_settings.GlossaryText))
            {
                return null;
            }

            var formatted = GlossaryFormatter.FormatForText(GlossaryFormatter.Parse(_settings.GlossaryText), sourceText);
            return string.IsNullOrWhiteSpace(formatted) ? null : formatted;
        }

        private static string ExtractPlainSourceText(IReadOnlyList<TaggedTextElement> elements)
        {
            if (elements == null || elements.Count == 0)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            for (var i = 0; i < elements.Count; i++)
            {
                var element = elements[i];
                if (element != null && !element.IsTag && !string.IsNullOrEmpty(element.Text))
                {
                    builder.Append(element.Text);
                }
            }

            return builder.ToString();
        }
    }
}
