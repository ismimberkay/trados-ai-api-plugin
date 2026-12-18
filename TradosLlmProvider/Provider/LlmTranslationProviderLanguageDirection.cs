using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sdl.Core.Globalization;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemory;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Quality;

namespace TradosLlmProvider.Provider
{
    public sealed class LlmTranslationProviderLanguageDirection : ITranslationProviderLanguageDirection
    {
        private readonly LlmTranslationProvider _provider;
        private readonly LanguagePair _languageDirection;

        public LlmTranslationProviderLanguageDirection(
            LlmTranslationProvider provider,
            LanguagePair languageDirection)
        {
            _provider = provider ?? throw new ArgumentNullException(nameof(provider));
            _languageDirection = languageDirection ?? throw new ArgumentNullException(nameof(languageDirection));
        }

        public ITranslationProvider TranslationProvider => _provider;

        public CultureCode SourceLanguage => _languageDirection.SourceCulture;

        public CultureCode TargetLanguage => _languageDirection.TargetCulture;

        public bool CanReverseLanguageDirection => false;

        public SearchResults SearchSegment(SearchSettings settings, Segment segment)
        {
            return TranslateSegment(segment, null, null);
        }

        public SearchResults[] SearchSegments(SearchSettings settings, Segment[] segments)
        {
            if (segments == null)
            {
                return Array.Empty<SearchResults>();
            }

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return CreateEmptyResultsArray(segments, null);
            }

            if (_provider.Settings.EnableBatch && !ContainsTaggedSegment(segments))
            {
                return TranslatePlainTextBatches(segments, null);
            }

            var results = new SearchResults[segments.Length];
            for (var i = 0; i < segments.Length; i++)
            {
                BuildNeighbourContext(segments, i, out var previous, out var next);
                results[i] = TranslateSegment(segments[i], previous, next);
            }

            return results;
        }

        public SearchResults[] SearchSegmentsMasked(SearchSettings settings, Segment[] segments, bool[] mask)
        {
            if (segments == null)
            {
                return Array.Empty<SearchResults>();
            }

            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return CreateEmptyResultsArray(segments, mask);
            }

            if (_provider.Settings.EnableBatch && !ContainsTaggedSegment(segments))
            {
                return TranslatePlainTextBatches(segments, mask);
            }

            var results = new SearchResults[segments.Length];
            for (var i = 0; i < segments.Length; i++)
            {
                if (mask != null && i < mask.Length && !mask[i])
                {
                    results[i] = null;
                    continue;
                }

                BuildNeighbourContext(segments, i, out var previous, out var next);
                results[i] = TranslateSegment(segments[i], previous, next);
            }

            return results;
        }

        public SearchResults SearchText(SearchSettings settings, string segment)
        {
            var seg = new Segment(SourceLanguage);
            if (!string.IsNullOrEmpty(segment))
            {
                seg.Add(segment);
            }

            return SearchSegment(settings, seg);
        }

        public SearchResults SearchTranslationUnit(SearchSettings settings, TranslationUnit translationUnit)
        {
            return translationUnit == null
                ? new SearchResults()
                : SearchSegment(settings, translationUnit.SourceSegment);
        }

        public SearchResults[] SearchTranslationUnits(SearchSettings settings, TranslationUnit[] translationUnits)
        {
            if (translationUnits == null)
            {
                return Array.Empty<SearchResults>();
            }

            var segments = new Segment[translationUnits.Length];
            for (var i = 0; i < translationUnits.Length; i++)
            {
                segments[i] = translationUnits[i]?.SourceSegment;
            }

            return SearchSegments(settings, segments);
        }

        public SearchResults[] SearchTranslationUnitsMasked(
            SearchSettings settings,
            TranslationUnit[] translationUnits,
            bool[] mask)
        {
            if (translationUnits == null)
            {
                return Array.Empty<SearchResults>();
            }

            var segments = new Segment[translationUnits.Length];
            for (var i = 0; i < translationUnits.Length; i++)
            {
                segments[i] = translationUnits[i]?.SourceSegment;
            }

            return SearchSegmentsMasked(settings, segments, mask);
        }

        private SearchResults TranslateSegment(
            Segment segment,
            IReadOnlyList<string> previousSegments,
            IReadOnlyList<string> nextSegments)
        {
            var results = new SearchResults();
            if (segment == null)
            {
                return results;
            }

            results.SourceSegment = segment.Duplicate();
            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return results;
            }

            EnsureApiKeyConfigured();

            var elements = ExtractElements(segment);
            var encoded = TagPlaceholderCodec.Encode(elements);
            if (string.IsNullOrWhiteSpace(encoded.Text))
            {
                return results;
            }

            var sourceLangName = _provider.Settings.ResolveSourceLanguage(ResolveLanguageDisplayName(SourceLanguage, "source"));
            var targetLangName = _provider.Settings.ResolveTargetLanguage(ResolveLanguageDisplayName(TargetLanguage, "target"));

            using (var client = CreateClient())
            {
                var pipeline = new TranslationPipeline(_provider.Settings, client, _provider.Cache);
                var translatedElements = Task.Run(() => pipeline.TranslateAsync(
                        new SegmentTranslationRequest
                        {
                            Elements = elements,
                            SourceLanguage = sourceLangName,
                            TargetLanguage = targetLangName,
                            PreviousSegments = previousSegments,
                            NextSegments = nextSegments
                        },
                        CancellationToken.None))
                    .GetAwaiter()
                    .GetResult();

                if (!PluginRuntimeState.IsTranslationEnabled || translatedElements.Count == 0)
                {
                    return results;
                }

                var targetSegment = BuildTargetSegment(translatedElements);
                return BuildSearchResults(segment, targetSegment, _provider.Settings.Model);
            }
        }

        private SearchResults[] TranslatePlainTextBatches(Segment[] segments, bool[] mask)
        {
            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return CreateEmptyResultsArray(segments, mask);
            }

            var results = new SearchResults[segments.Length];
            EnsureApiKeyConfigured();

            var selectedIndices = new List<int>();
            var selectedTexts = new List<string>();

            for (var i = 0; i < segments.Length; i++)
            {
                if (mask != null && i < mask.Length && !mask[i])
                {
                    results[i] = null;
                    continue;
                }

                if (segments[i] == null)
                {
                    results[i] = new SearchResults();
                    continue;
                }

                var sourceText = ExtractPlainText(segments[i]);
                if (string.IsNullOrWhiteSpace(sourceText))
                {
                    results[i] = CreateEmptyResults(segments[i]);
                    continue;
                }

                selectedIndices.Add(i);
                selectedTexts.Add(sourceText);
            }

            var sourceLangName = _provider.Settings.ResolveSourceLanguage(ResolveLanguageDisplayName(SourceLanguage, "source"));
            var targetLangName = _provider.Settings.ResolveTargetLanguage(ResolveLanguageDisplayName(TargetLanguage, "target"));
            var batchSize = Math.Max(2, _provider.Settings.BatchSize);

            using (var client = CreateClient())
            {
                var pipeline = new TranslationPipeline(_provider.Settings, client, _provider.Cache);
                for (var offset = 0; offset < selectedIndices.Count; offset += batchSize)
                {
                    var count = Math.Min(batchSize, selectedIndices.Count - offset);
                    var texts = selectedTexts.GetRange(offset, count);
                    var translations = Task.Run(() => pipeline.TranslateBatchAsync(
                            texts,
                            sourceLangName,
                            targetLangName,
                            CancellationToken.None))
                        .GetAwaiter()
                        .GetResult();

                    if (!PluginRuntimeState.IsTranslationEnabled)
                    {
                        return CreateEmptyResultsArray(segments, mask);
                    }

                    for (var j = 0; j < count; j++)
                    {
                        var originalIndex = selectedIndices[offset + j];
                        var targetSegment = new Segment(TargetLanguage);
                        targetSegment.Add(translations[j]);
                        results[originalIndex] = BuildSearchResults(
                            segments[originalIndex],
                            targetSegment,
                            _provider.Settings.Model);
                    }
                }
            }

            return results;
        }

        private SearchResults[] CreateEmptyResultsArray(Segment[] segments, bool[] mask)
        {
            var results = new SearchResults[segments.Length];
            for (var i = 0; i < segments.Length; i++)
            {
                if (mask != null && i < mask.Length && !mask[i])
                {
                    results[i] = null;
                }
                else
                {
                    results[i] = segments[i] == null ? new SearchResults() : CreateEmptyResults(segments[i]);
                }
            }

            return results;
        }

        private SearchResults CreateEmptyResults(Segment sourceSegment)
        {
            var results = new SearchResults
            {
                SourceSegment = sourceSegment.Duplicate()
            };
            return results;
        }

        private void BuildNeighbourContext(
            Segment[] segments,
            int currentIndex,
            out IReadOnlyList<string> previous,
            out IReadOnlyList<string> next)
        {
            var count = _provider.Settings.ContextSegmentCount;
            if (count <= 0)
            {
                previous = Array.Empty<string>();
                next = Array.Empty<string>();
                return;
            }

            var previousValues = new List<string>();
            for (var i = Math.Max(0, currentIndex - count); i < currentIndex; i++)
            {
                var value = ExtractTextForContext(segments[i]);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    previousValues.Add(value);
                }
            }

            var nextValues = new List<string>();
            for (var i = currentIndex + 1; i < Math.Min(segments.Length, currentIndex + count + 1); i++)
            {
                var value = ExtractTextForContext(segments[i]);
                if (!string.IsNullOrWhiteSpace(value))
                {
                    nextValues.Add(value);
                }
            }

            previous = previousValues;
            next = nextValues;
        }

        private static string ExtractTextForContext(Segment segment)
        {
            if (segment == null)
            {
                return null;
            }

            var builder = new StringBuilder();
            foreach (var element in segment.Elements)
            {
                if (element is Text text)
                {
                    builder.Append(text.Value);
                }
            }

            return builder.ToString();
        }

        private static IReadOnlyList<TaggedTextElement> ExtractElements(Segment segment)
        {
            var elements = new List<TaggedTextElement>();
            foreach (var element in segment.Elements)
            {
                if (element is Text text)
                {
                    elements.Add(TaggedTextElement.FromText(text.Value));
                }
                else if (element is Tag tag)
                {
                    elements.Add(TaggedTextElement.FromTag(tag));
                }
                else
                {
                    throw new NotSupportedException(
                        string.Format(
                            "Unsupported segment element '{0}'. Only text and tag elements are supported.",
                            element.GetType().Name));
                }
            }

            return elements;
        }

        private Segment BuildTargetSegment(IReadOnlyList<TaggedTextElement> elements)
        {
            var targetSegment = new Segment(TargetLanguage);
            foreach (var element in elements)
            {
                if (element.IsTag)
                {
                    targetSegment.Add((Tag)element.TagValue);
                }
                else if (!string.IsNullOrEmpty(element.Text))
                {
                    targetSegment.Add(element.Text);
                }
            }

            return targetSegment;
        }

        private static string ExtractPlainText(Segment segment)
        {
            var builder = new StringBuilder();
            foreach (var element in segment.Elements)
            {
                if (element is Text text)
                {
                    builder.Append(text.Value);
                }
                else
                {
                    throw new NotSupportedException(
                        string.Format(
                            "Unsupported segment element '{0}' in batch mode. Disable batch for tagged segments.",
                            element.GetType().Name));
                }
            }

            return builder.ToString();
        }

        private static bool ContainsTaggedSegment(Segment[] segments)
        {
            foreach (var segment in segments)
            {
                if (segment != null && segment.HasTags)
                {
                    return true;
                }
            }

            return false;
        }

        private IDisposableChatTranslationClient CreateClient()
        {
            return ChatTranslationClientFactory.Create(_provider.Settings, _provider.ApiKey);
        }

        private void EnsureApiKeyConfigured()
        {
            var descriptor = LlmProviderDefaults.For(_provider.Settings.Provider);
            if (descriptor.RequiresApiKey && string.IsNullOrWhiteSpace(_provider.ApiKey))
            {
                throw new InvalidOperationException(descriptor.DisplayName + " API key is not configured.");
            }
        }

        private SearchResults BuildSearchResults(
            Segment sourceSegment,
            Segment targetSegment,
            string model)
        {
            var results = new SearchResults
            {
                SourceSegment = sourceSegment.Duplicate()
            };

            var translationUnit = new TranslationUnit(sourceSegment.Duplicate(), targetSegment)
            {
                Origin = TranslationUnitOrigin.Nmt,
                ConfirmationLevel = ConfirmationLevel.Draft,
                OriginSystem = LlmProviderDefaults.For(_provider.Settings.Provider).DisplayName + " (" + model + ")"
            };

            var searchResult = new SearchResult(translationUnit)
            {
                ScoringResult = new ScoringResult
                {
                    BaseScore = 0
                },
                TranslationProposal = translationUnit
            };

            results.Add(searchResult);
            return results;
        }

        private static string ResolveLanguageDisplayName(CultureCode cultureCode, string fallback)
        {
            if (cultureCode == null || string.IsNullOrWhiteSpace(cultureCode.Name))
            {
                return fallback;
            }

            try
            {
                return System.Globalization.CultureInfo.GetCultureInfo(cultureCode.Name).EnglishName;
            }
            catch
            {
                return cultureCode.Name;
            }
        }

        public ImportResult AddTranslationUnit(TranslationUnit translationUnit, ImportSettings settings)
        {
            throw new NotSupportedException("Trados LLM Provider is read-only.");
        }

        public ImportResult[] AddTranslationUnits(TranslationUnit[] translationUnits, ImportSettings settings)
        {
            throw new NotSupportedException("Trados LLM Provider is read-only.");
        }

        public ImportResult[] AddOrUpdateTranslationUnits(
            TranslationUnit[] translationUnits,
            int[] previousTranslationHashes,
            ImportSettings settings)
        {
            throw new NotSupportedException("Trados LLM Provider is read-only.");
        }

        public ImportResult[] AddTranslationUnitsMasked(
            TranslationUnit[] translationUnits,
            ImportSettings settings,
            bool[] mask)
        {
            throw new NotSupportedException("Trados LLM Provider is read-only.");
        }

        public ImportResult[] AddOrUpdateTranslationUnitsMasked(
            TranslationUnit[] translationUnits,
            int[] previousTranslationHashes,
            ImportSettings settings,
            bool[] mask)
        {
            throw new NotSupportedException("Trados LLM Provider is read-only.");
        }

        public ImportResult UpdateTranslationUnit(TranslationUnit translationUnit)
        {
            throw new NotSupportedException("Trados LLM Provider is read-only.");
        }

        public ImportResult[] UpdateTranslationUnits(TranslationUnit[] translationUnits)
        {
            throw new NotSupportedException("Trados LLM Provider is read-only.");
        }
    }
}
