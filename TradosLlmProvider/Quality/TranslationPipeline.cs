using System;
using System.Collections.Generic;
using System.Globalization;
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
        private static readonly Lazy<Dictionary<string, string>> EnglishNameToTagMap =
            new Lazy<Dictionary<string, string>>(BuildEnglishNameToTagMap);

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

        public Task<IReadOnlyList<TaggedTextElement>> TranslateAsync(
            SegmentTranslationRequest request,
            CancellationToken cancellationToken,
            bool cacheResult = true)
        {
            return TranslateInternalAsync(request, cancellationToken, cacheResult, false);
        }

        private async Task<IReadOnlyList<TaggedTextElement>> TranslateInternalAsync(
            SegmentTranslationRequest request,
            CancellationToken cancellationToken,
            bool cacheResult,
            bool bypassCacheReadOverride)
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
            var plainSourceText = ExtractPlainSourceText(elements);
            if (string.IsNullOrWhiteSpace(plainSourceText))
            {
                return elements;
            }

            if (AreSameLanguage(request.SourceLanguage, request.TargetLanguage))
            {
                return elements;
            }

            var encoded = TagPlaceholderCodec.Encode(elements);
            var basePrompt = _settings.BuildSystemPrompt(
                request.SourceLanguage,
                request.TargetLanguage,
                BuildContext(request),
                BuildGlossary(plainSourceText, request.SourceLanguage));
            var attemptZeroPrompt = TagRetryCoordinator.AppendTagInstruction(basePrompt, encoded.HasTags, 0);

            var cacheKey = _settings.EnableCache
                ? TranslationCacheKey.Create(
                    encoded.Text,
                    request.SourceLanguage,
                    request.TargetLanguage,
                    _settings.Model,
                    attemptZeroPrompt,
                    encoded.TagSignature)
                : null;

            var bypassCacheRead = bypassCacheReadOverride || PluginRuntimeState.ConsumeCacheBypass(plainSourceText);
            if (cacheKey != null && !bypassCacheRead && _cache.TryGet(cacheKey, out var cached))
            {
                try
                {
                    return encoded.Restore(cached);
                }
                catch (TagIntegrityException)
                {
                }
            }

            string cleanedResponse = null;
            IReadOnlyList<TaggedTextElement> restored;

            if (encoded.HasTags)
            {
                var abortedBecauseDisabled = false;
                try
                {
                    restored = await TagRetryCoordinator.TranslateAsync(
                        encoded,
                        async (text, attempt, ct) =>
                        {
                            cleanedResponse = null;
                            if (!PluginRuntimeState.IsTranslationEnabled)
                            {
                                abortedBecauseDisabled = true;
                                throw new OperationCanceledException();
                            }

                            var attemptPrompt = TagRetryCoordinator.AppendTagInstruction(basePrompt, true, attempt);
                            var raw = await CallClientAsync(text, attemptPrompt, request, ct).ConfigureAwait(false);
                            if (!PluginRuntimeState.IsTranslationEnabled)
                            {
                                abortedBecauseDisabled = true;
                                throw new OperationCanceledException();
                            }

                            cleanedResponse = TranslationOutputCleaner.Clean(raw, plainSourceText);
                            return raw;
                        },
                        plainSourceText,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && (abortedBecauseDisabled || !PluginRuntimeState.IsTranslationEnabled))
                {
                    return Array.Empty<TaggedTextElement>();
                }
            }
            else
            {
                restored = null;
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var raw = await CallClientAsync(encoded.Text, attemptZeroPrompt, request, cancellationToken)
                        .ConfigureAwait(false);
                    if (!PluginRuntimeState.IsTranslationEnabled)
                    {
                        return Array.Empty<TaggedTextElement>();
                    }

                    var cleaned = TranslationOutputCleaner.Clean(raw, plainSourceText);
                    if (!string.IsNullOrWhiteSpace(cleaned))
                    {
                        cleanedResponse = cleaned;
                        restored = encoded.Restore(cleaned);
                        break;
                    }
                }

                if (restored == null)
                {
                    throw new InvalidOperationException("Translation model returned an empty response.");
                }
            }

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return Array.Empty<TaggedTextElement>();
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (cacheResult && cacheKey != null && !string.IsNullOrWhiteSpace(cleanedResponse))
            {
                _cache.Set(cacheKey, cleanedResponse);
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

            if (sourceTexts.Count == 0)
            {
                return Array.Empty<string>();
            }

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return CreateEmptyBatchResults(sourceTexts.Count);
            }

            if (AreSameLanguage(sourceLanguage, targetLanguage) || AllWhitespace(sourceTexts))
            {
                var unchanged = new string[sourceTexts.Count];
                for (var i = 0; i < sourceTexts.Count; i++)
                {
                    unchanged[i] = sourceTexts[i] ?? string.Empty;
                }

                return unchanged;
            }

            var results = new string[sourceTexts.Count];
            var uniqueMissTexts = new List<string>();
            var uniqueMissIndices = new List<List<int>>();
            var uniqueMissCacheKeys = new List<TranslationCacheKey>();
            var missIndexByText = new Dictionary<string, int>(StringComparer.Ordinal);
            var bypassedTexts = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < sourceTexts.Count; i++)
            {
                var item = sourceTexts[i] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(item))
                {
                    results[i] = item;
                    continue;
                }

                TranslationCacheKey itemCacheKey = null;
                if (_settings.EnableCache)
                {
                    var itemBasePrompt = _settings.BuildSystemPrompt(
                        sourceLanguage,
                        targetLanguage,
                        null,
                        BuildGlossary(item, sourceLanguage));
                    var itemAttemptZeroPrompt = TagRetryCoordinator.AppendTagInstruction(itemBasePrompt, false, 0);
                    itemCacheKey = TranslationCacheKey.Create(
                        item,
                        sourceLanguage,
                        targetLanguage,
                        _settings.Model,
                        itemAttemptZeroPrompt,
                        string.Empty);
                }

                var normalizedItem = item.Trim();
                var bypass = bypassedTexts.Contains(normalizedItem) || PluginRuntimeState.ConsumeCacheBypass(item);
                if (bypass)
                {
                    bypassedTexts.Add(normalizedItem);
                }

                if (itemCacheKey != null && !bypass && _cache.TryGet(itemCacheKey, out var cached) && !string.IsNullOrWhiteSpace(cached))
                {
                    results[i] = cached;
                    continue;
                }

                if (!missIndexByText.TryGetValue(item, out var uniqueIndex))
                {
                    uniqueIndex = uniqueMissTexts.Count;
                    missIndexByText[item] = uniqueIndex;
                    uniqueMissTexts.Add(item);
                    uniqueMissIndices.Add(new List<int> { i });
                    uniqueMissCacheKeys.Add(itemCacheKey);
                }
                else
                {
                    uniqueMissIndices[uniqueIndex].Add(i);
                }
            }

            if (uniqueMissTexts.Count == 0)
            {
                return results;
            }

            if (uniqueMissTexts.Count == 1)
            {
                var singleTranslated = await TranslateInternalAsync(
                    new SegmentTranslationRequest
                    {
                        Elements = new[] { TaggedTextElement.FromText(uniqueMissTexts[0]) },
                        SourceLanguage = sourceLanguage,
                        TargetLanguage = targetLanguage
                    },
                    cancellationToken,
                    true,
                    true).ConfigureAwait(false);
                if (!PluginRuntimeState.IsTranslationEnabled)
                {
                    return CreateEmptyBatchResults(sourceTexts.Count);
                }

                var singleText = ExtractPlainSourceText(singleTranslated);
                var indices = uniqueMissIndices[0];
                for (var k = 0; k < indices.Count; k++)
                {
                    results[indices[k]] = singleText;
                }

                return results;
            }

            var batchGlossary = BuildGlossary(string.Join("\n", uniqueMissTexts), sourceLanguage);
            var basePrompt = _settings.BuildSystemPrompt(sourceLanguage, targetLanguage, null, batchGlossary);
            var response = await _client.TranslateAsync(
                new ChatTranslationRequest
                {
                    SourceText = BatchTranslationCodec.BuildUserMessage(uniqueMissTexts),
                    SourceLanguage = sourceLanguage,
                    TargetLanguage = targetLanguage,
                    SystemPrompt = BatchTranslationCodec.BuildSystemPrompt(basePrompt, sourceLanguage, targetLanguage, batchGlossary)
                },
                cancellationToken).ConfigureAwait(false);

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return CreateEmptyBatchResults(sourceTexts.Count);
            }

            try
            {
                var parsed = BatchTranslationCodec.ParseResponse(response.TranslatedText, uniqueMissTexts.Count, uniqueMissTexts);
                for (var j = 0; j < uniqueMissIndices.Count; j++)
                {
                    var translatedText = parsed[j];
                    var indices = uniqueMissIndices[j];
                    for (var k = 0; k < indices.Count; k++)
                    {
                        results[indices[k]] = translatedText;
                    }

                    if (PluginRuntimeState.IsTranslationEnabled &&
                        !cancellationToken.IsCancellationRequested &&
                        uniqueMissCacheKeys[j] != null &&
                        !string.IsNullOrWhiteSpace(translatedText))
                    {
                        _cache.Set(uniqueMissCacheKeys[j], translatedText);
                    }
                }

                return results;
            }
            catch (FormatException)
            {
                var fallback = await TranslateBatchFallbackAsync(uniqueMissTexts, sourceLanguage, targetLanguage, cancellationToken)
                    .ConfigureAwait(false);
                for (var j = 0; j < uniqueMissIndices.Count; j++)
                {
                    var indices = uniqueMissIndices[j];
                    for (var k = 0; k < indices.Count; k++)
                    {
                        results[indices[k]] = fallback[j];
                    }
                }

                return results;
            }
        }

        private static string[] CreateEmptyBatchResults(int count)
        {
            var empty = new string[count];
            for (var i = 0; i < empty.Length; i++)
            {
                empty[i] = string.Empty;
            }

            return empty;
        }

        private async Task<string[]> TranslateBatchFallbackAsync(
            IReadOnlyList<string> sourceTexts,
            string sourceLanguage,
            string targetLanguage,
            CancellationToken cancellationToken)
        {
            var results = new string[sourceTexts.Count];
            for (var i = 0; i < sourceTexts.Count; i++)
            {
                if (!PluginRuntimeState.IsTranslationEnabled)
                {
                    results[i] = string.Empty;
                    continue;
                }

                var item = sourceTexts[i] ?? string.Empty;
                if (string.IsNullOrWhiteSpace(item))
                {
                    results[i] = item;
                    continue;
                }

                var translated = await TranslateInternalAsync(
                    new SegmentTranslationRequest
                    {
                        Elements = new[] { TaggedTextElement.FromText(item) },
                        SourceLanguage = sourceLanguage,
                        TargetLanguage = targetLanguage
                    },
                    cancellationToken,
                    false,
                    true).ConfigureAwait(false);

                results[i] = ExtractPlainSourceText(translated);
            }

            return results;
        }

        internal static bool AreSameLanguage(string sourceLanguage, string targetLanguage)
        {
            var source = ParseLanguageForComparison(sourceLanguage);
            var target = ParseLanguageForComparison(targetLanguage);
            if (source.BaseLanguage.Length == 0 || target.BaseLanguage.Length == 0)
            {
                return false;
            }

            if (!string.Equals(source.BaseLanguage, target.BaseLanguage, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (source.Script.Length > 0 &&
                target.Script.Length > 0 &&
                !string.Equals(source.Script, target.Script, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (source.Region.Length > 0 &&
                target.Region.Length > 0 &&
                !string.Equals(source.Region, target.Region, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if ((source.Variant.Length > 0 || target.Variant.Length > 0) &&
                !string.Equals(source.Variant, target.Variant, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        private static ParsedLanguageTag ParseLanguageForComparison(string language)
        {
            var trimmed = (language ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                return ParsedLanguageTag.Empty;
            }

            if (string.Equals(trimmed, "Chinese (Simplified)", StringComparison.OrdinalIgnoreCase))
            {
                return new ParsedLanguageTag("ZH", "HANS", string.Empty, string.Empty);
            }

            if (string.Equals(trimmed, "Chinese (Traditional)", StringComparison.OrdinalIgnoreCase))
            {
                return new ParsedLanguageTag("ZH", "HANT", string.Empty, string.Empty);
            }

            string tag = null;
            if (EnglishNameToTagMap.Value.TryGetValue(trimmed, out var mappedTag) && !string.IsNullOrWhiteSpace(mappedTag))
            {
                tag = mappedTag;
            }
            else
            {
                tag = LanguageCatalog.FormatShortCode(trimmed);
            }

            if (string.IsNullOrWhiteSpace(tag))
            {
                return ParsedLanguageTag.Empty;
            }

            var parts = tag.Split(new[] { '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return ParsedLanguageTag.Empty;
            }

            var rawBase = parts[0].Trim();
            if (rawBase.Length == 0)
            {
                return ParsedLanguageTag.Empty;
            }

            var baseLang = NormalizeBaseLanguageToken(rawBase);
            var script = string.Empty;
            var region = string.Empty;
            List<string> variantTokens = null;

            for (var i = 1; i < parts.Length; i++)
            {
                var part = parts[i].Trim().ToUpperInvariant();
                if (part.Length == 0)
                {
                    continue;
                }

                if (string.Equals(part, "SIMPLIFIED", StringComparison.Ordinal))
                {
                    if (script.Length == 0)
                    {
                        script = "HANS";
                    }
                }
                else if (string.Equals(part, "TRADITIONAL", StringComparison.Ordinal))
                {
                    if (script.Length == 0)
                    {
                        script = "HANT";
                    }
                }
                else if (string.Equals(part, "UK", StringComparison.Ordinal) ||
                         string.Equals(part, "BRITAIN", StringComparison.Ordinal) ||
                         string.Equals(part, "BRITISH", StringComparison.Ordinal))
                {
                    if (region.Length == 0)
                    {
                        region = "GB";
                    }
                }
                else if (string.Equals(part, "USA", StringComparison.Ordinal) ||
                         string.Equals(part, "AMERICAN", StringComparison.Ordinal))
                {
                    if (region.Length == 0)
                    {
                        region = "US";
                    }
                }
                else if (string.Equals(part, "BRAZIL", StringComparison.Ordinal) ||
                         string.Equals(part, "BRAZILIAN", StringComparison.Ordinal))
                {
                    if (region.Length == 0)
                    {
                        region = "BR";
                    }
                }
                else if (string.Equals(part, "PORTUGAL", StringComparison.Ordinal) ||
                         (string.Equals(part, "EUROPEAN", StringComparison.Ordinal) &&
                          string.Equals(baseLang, "PT", StringComparison.Ordinal)))
                {
                    if (region.Length == 0)
                    {
                        region = "PT";
                    }
                }
                else if (string.Equals(part, "CANADA", StringComparison.Ordinal) ||
                         string.Equals(part, "CANADIAN", StringComparison.Ordinal))
                {
                    if (region.Length == 0)
                    {
                        region = "CA";
                    }
                }
                else if (string.Equals(part, "MEXICO", StringComparison.Ordinal) ||
                         string.Equals(part, "MEXICAN", StringComparison.Ordinal))
                {
                    if (region.Length == 0)
                    {
                        region = "MX";
                    }
                }
                else if (script.Length == 0 && string.Equals(baseLang, "ZH", StringComparison.Ordinal) &&
                         (string.Equals(part, "CHS", StringComparison.Ordinal) ||
                          string.Equals(part, "CHT", StringComparison.Ordinal)))
                {
                    script = string.Equals(part, "CHS", StringComparison.Ordinal) ? "HANS" : "HANT";
                }
                else if (region.Length == 0 &&
                         ((part.Length == 2 && IsAllAsciiLetters(part)) ||
                          (part.Length == 3 && IsAllAsciiDigits(part))))
                {
                    region = part;
                }
                else if (script.Length == 0 && part.Length == 4 && IsAllAsciiLetters(part))
                {
                    script = part;
                }
                else
                {
                    if (variantTokens == null)
                    {
                        variantTokens = new List<string>();
                    }

                    variantTokens.Add(part);
                }
            }

            if (string.Equals(baseLang, "ZH", StringComparison.Ordinal) && script.Length == 0 && region.Length > 0)
            {
                if (string.Equals(region, "TW", StringComparison.Ordinal) ||
                    string.Equals(region, "HK", StringComparison.Ordinal) ||
                    string.Equals(region, "MO", StringComparison.Ordinal))
                {
                    script = "HANT";
                }
                else if (string.Equals(region, "CN", StringComparison.Ordinal) ||
                         string.Equals(region, "SG", StringComparison.Ordinal))
                {
                    script = "HANS";
                }
            }

            var variant = variantTokens == null ? string.Empty : string.Join("-", variantTokens);
            return new ParsedLanguageTag(baseLang, script, region, variant);
        }

        private static string NormalizeBaseLanguageToken(string rawBase)
        {
            var shortCode = LanguageCatalog.FormatShortCode(rawBase);
            if (!string.Equals(shortCode, rawBase, StringComparison.OrdinalIgnoreCase))
            {
                var dashIndex = shortCode.IndexOf('-');
                return (dashIndex > 0 ? shortCode.Substring(0, dashIndex) : shortCode).ToUpperInvariant();
            }

            if (EnglishNameToTagMap.Value.TryGetValue(rawBase, out var mappedTag) && !string.IsNullOrWhiteSpace(mappedTag))
            {
                var dashIndex = mappedTag.IndexOf('-');
                return (dashIndex > 0 ? mappedTag.Substring(0, dashIndex) : mappedTag).ToUpperInvariant();
            }

            try
            {
                var culture = CultureInfo.GetCultureInfo(rawBase);
                if (!string.IsNullOrWhiteSpace(culture.TwoLetterISOLanguageName))
                {
                    return culture.TwoLetterISOLanguageName.ToUpperInvariant();
                }
            }
            catch (CultureNotFoundException)
            {
            }

            return rawBase.ToUpperInvariant();
        }

        private static Dictionary<string, string> BuildEnglishNameToTagMap()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var culture in CultureInfo.GetCultures(CultureTypes.AllCultures))
            {
                if (string.IsNullOrWhiteSpace(culture.Name) || string.IsNullOrWhiteSpace(culture.EnglishName))
                {
                    continue;
                }

                if (!map.ContainsKey(culture.EnglishName))
                {
                    map[culture.EnglishName] = culture.Name;
                }
            }

            return map;
        }

        private static bool IsAllAsciiLetters(string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z')))
                {
                    return false;
                }
            }

            return value.Length > 0;
        }

        private static bool IsAllAsciiDigits(string value)
        {
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c < '0' || c > '9')
                {
                    return false;
                }
            }

            return value.Length > 0;
        }

        private struct ParsedLanguageTag
        {
            public static readonly ParsedLanguageTag Empty = new ParsedLanguageTag(string.Empty, string.Empty, string.Empty, string.Empty);

            public ParsedLanguageTag(string baseLanguage, string script, string region, string variant)
            {
                BaseLanguage = baseLanguage ?? string.Empty;
                Script = script ?? string.Empty;
                Region = region ?? string.Empty;
                Variant = variant ?? string.Empty;
            }

            public string BaseLanguage { get; }

            public string Script { get; }

            public string Region { get; }

            public string Variant { get; }
        }

        private static bool AllWhitespace(IReadOnlyList<string> sourceTexts)
        {
            for (var i = 0; i < sourceTexts.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(sourceTexts[i]))
                {
                    return false;
                }
            }

            return true;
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

        private string BuildGlossary(string sourceText, string sourceLanguage)
        {
            if (string.IsNullOrWhiteSpace(_settings.GlossaryText))
            {
                return null;
            }

            var formatted = GlossaryFormatter.FormatForText(
                GlossaryFormatter.Parse(_settings.GlossaryText),
                sourceText,
                sourceLanguage);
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
