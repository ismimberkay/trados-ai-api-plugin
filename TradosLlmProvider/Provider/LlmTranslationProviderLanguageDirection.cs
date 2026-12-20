using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sdl.Core.Globalization;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.Core.Tokenization;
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
            return TranslateSegment(segment, null, null, _provider.GetSnapshot());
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

            var snapshot = _provider.GetSnapshot();
            if (snapshot.Settings.EnableBatch &&
                snapshot.Settings.ContextSegmentCount <= 0 &&
                !ContainsTaggedSegment(segments) &&
                CountSelectedNonEmptySegments(segments, null) >= 2)
            {
                return TranslatePlainTextBatches(segments, null, snapshot);
            }

            var results = new SearchResults[segments.Length];
            for (var i = 0; i < segments.Length; i++)
            {
                BuildNeighbourContext(segments, i, snapshot.Settings, out var previous, out var next);
                results[i] = TranslateSegment(segments[i], previous, next, snapshot);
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

            var snapshot = _provider.GetSnapshot();
            if (snapshot.Settings.EnableBatch &&
                snapshot.Settings.ContextSegmentCount <= 0 &&
                !ContainsTaggedSegment(segments, mask) &&
                CountSelectedNonEmptySegments(segments, mask) >= 2)
            {
                return TranslatePlainTextBatches(segments, mask, snapshot);
            }

            var results = new SearchResults[segments.Length];
            for (var i = 0; i < segments.Length; i++)
            {
                if (!IsSegmentSelected(mask, i))
                {
                    results[i] = null;
                    continue;
                }

                BuildNeighbourContext(segments, i, snapshot.Settings, out var previous, out var next);
                results[i] = TranslateSegment(segments[i], previous, next, snapshot);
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
            IReadOnlyList<string> nextSegments,
            ProviderConfigurationSnapshot snapshot)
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

            if (string.IsNullOrWhiteSpace(ExtractPlainText(segment)))
            {
                return results;
            }

            EnsureApiKeyConfigured(snapshot);

            var elements = ExtractElements(segment);

            var currentSettings = snapshot.Settings;
            var sourceLangName = currentSettings.ResolveSourceLanguage(ResolveLanguageDisplayName(SourceLanguage, "source"));
            var targetLangName = currentSettings.ResolveTargetLanguage(ResolveLanguageDisplayName(TargetLanguage, "target"));

            using (var cancellationScope = new TranslationCancellationScope())
            using (var client = CreateClient(snapshot))
            {
                var pipeline = new TranslationPipeline(currentSettings, client, snapshot.Cache);
                IReadOnlyList<TaggedTextElement> translatedElements;
                try
                {
                    translatedElements = Task.Run(() => pipeline.TranslateAsync(
                            new SegmentTranslationRequest
                            {
                                Elements = elements,
                                SourceLanguage = sourceLangName,
                                TargetLanguage = targetLangName,
                                PreviousSegments = previousSegments,
                                NextSegments = nextSegments
                            },
                            cancellationScope.Token))
                        .GetAwaiter()
                        .GetResult();
                }
                catch (OperationCanceledException) when (cancellationScope.Token.IsCancellationRequested || !PluginRuntimeState.IsTranslationEnabled)
                {
                    return results;
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    throw TranslateProviderException(ex, currentSettings, snapshot.ApiKey);
                }

                if (cancellationScope.Token.IsCancellationRequested ||
                    !PluginRuntimeState.IsTranslationEnabled ||
                    translatedElements.Count == 0)
                {
                    return results;
                }

                var targetSegment = BuildTargetSegment(translatedElements);
                return BuildSearchResults(segment, targetSegment, currentSettings);
            }
        }

        private SearchResults[] TranslatePlainTextBatches(
            Segment[] segments,
            bool[] mask,
            ProviderConfigurationSnapshot snapshot)
        {
            if (!PluginRuntimeState.IsTranslationEnabled)
            {
                return CreateEmptyResultsArray(segments, mask);
            }

            var results = new SearchResults[segments.Length];
            var selectedIndices = new List<int>();
            var selectedTexts = new List<string>();

            for (var i = 0; i < segments.Length; i++)
            {
                if (!IsSegmentSelected(mask, i))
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

            if (selectedIndices.Count == 0)
            {
                return results;
            }

            EnsureApiKeyConfigured(snapshot);

            var currentSettings = snapshot.Settings;
            var sourceLangName = currentSettings.ResolveSourceLanguage(ResolveLanguageDisplayName(SourceLanguage, "source"));
            var targetLangName = currentSettings.ResolveTargetLanguage(ResolveLanguageDisplayName(TargetLanguage, "target"));
            var batchSize = Math.Max(2, currentSettings.BatchSize);

            using (var cancellationScope = new TranslationCancellationScope())
            using (var client = CreateClient(snapshot))
            {
                var pipeline = new TranslationPipeline(currentSettings, client, snapshot.Cache);
                for (var offset = 0; offset < selectedIndices.Count; offset += batchSize)
                {
                    if (!PluginRuntimeState.IsTranslationEnabled || cancellationScope.Token.IsCancellationRequested)
                    {
                        return CreateEmptyResultsArray(segments, mask);
                    }

                    var count = Math.Min(batchSize, selectedIndices.Count - offset);
                    var texts = selectedTexts.GetRange(offset, count);
                    string[] translations;
                    try
                    {
                        translations = Task.Run(() => pipeline.TranslateBatchAsync(
                                texts,
                                sourceLangName,
                                targetLangName,
                                cancellationScope.Token))
                            .GetAwaiter()
                            .GetResult();
                    }
                    catch (OperationCanceledException) when (cancellationScope.Token.IsCancellationRequested || !PluginRuntimeState.IsTranslationEnabled)
                    {
                        return CreateEmptyResultsArray(segments, mask);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException))
                    {
                        throw TranslateProviderException(ex, currentSettings, snapshot.ApiKey);
                    }

                    if (cancellationScope.Token.IsCancellationRequested || !PluginRuntimeState.IsTranslationEnabled)
                    {
                        return CreateEmptyResultsArray(segments, mask);
                    }

                    for (var j = 0; j < count; j++)
                    {
                        var originalIndex = selectedIndices[offset + j];
                        if (translations == null || j >= translations.Length || string.IsNullOrWhiteSpace(translations[j]))
                        {
                            results[originalIndex] = CreateEmptyResults(segments[originalIndex]);
                            continue;
                        }

                        var targetSegment = new Segment(TargetLanguage);
                        targetSegment.Add(translations[j]);
                        results[originalIndex] = BuildSearchResults(
                            segments[originalIndex],
                            targetSegment,
                            currentSettings);
                    }
                }
            }

            return results;
        }

        private static Exception TranslateProviderException(
            Exception ex,
            ProviderSettings currentSettings,
            string apiKey)
        {
            if (ex is HttpRequestException)
            {
                return new HttpRequestException(ProviderErrorDescriber.DescribeForLiveTranslation(
                    currentSettings.Provider,
                    ex.Message,
                    currentSettings.UiLanguage,
                    currentSettings.Endpoint,
                    apiKey));
            }

            if (ex is TimeoutException)
            {
                return new TimeoutException(LocalizationCatalog.Get(currentSettings.UiLanguage, "TestTimeout"));
            }

            var detail = ex is TagIntegrityException
                ? "TAG_INTEGRITY: " + ex.Message
                : ex.Message;
            return new InvalidOperationException(ProviderErrorDescriber.DescribeForLiveTranslation(
                currentSettings.Provider,
                detail,
                currentSettings.UiLanguage,
                currentSettings.Endpoint,
                apiKey));
        }

        private SearchResults[] CreateEmptyResultsArray(Segment[] segments, bool[] mask)
        {
            var results = new SearchResults[segments.Length];
            for (var i = 0; i < segments.Length; i++)
            {
                if (!IsSegmentSelected(mask, i))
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

        private static bool IsSegmentSelected(bool[] mask, int index)
        {
            return mask == null || (index >= 0 && index < mask.Length && mask[index]);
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
            ProviderSettings settings,
            out IReadOnlyList<string> previous,
            out IReadOnlyList<string> next)
        {
            var count = settings.ContextSegmentCount;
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
            return segment == null ? null : ExtractPlainText(segment);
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
                else if (element is TagToken tagToken && tagToken.Tag != null)
                {
                    elements.Add(TaggedTextElement.FromTag(tagToken.Tag));
                }
                else if (element is Token token && !(element is TagToken))
                {
                    if (!string.IsNullOrEmpty(token.Text))
                    {
                        elements.Add(TaggedTextElement.FromText(token.Text));
                    }
                }
                else if (element != null)
                {
                    elements.Add(TaggedTextElement.FromTag(element));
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
                    if (element.TagValue is Tag tag)
                    {
                        targetSegment.Add(tag.Duplicate());
                    }
                    else if (element.TagValue is SegmentElement segmentElement)
                    {
                        targetSegment.Add(segmentElement.Duplicate());
                    }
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
            if (segment == null)
            {
                return string.Empty;
            }

            var builder = new StringBuilder();
            foreach (var element in segment.Elements)
            {
                if (element is Text text)
                {
                    builder.Append(text.Value);
                }
                else if (element is Token token && !(element is TagToken) && !string.IsNullOrEmpty(token.Text))
                {
                    builder.Append(token.Text);
                }
            }

            return builder.ToString();
        }

        private static bool ContainsTaggedSegment(Segment[] segments, bool[] mask = null)
        {
            for (var i = 0; i < segments.Length; i++)
            {
                if (!IsSegmentSelected(mask, i))
                {
                    continue;
                }

                var segment = segments[i];
                if (segment == null)
                {
                    continue;
                }

                if (segment.HasTags)
                {
                    return true;
                }

                foreach (var element in segment.Elements)
                {
                    if (element is Tag || element is TagToken || (!(element is Text) && !(element is Token)))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static int CountSelectedNonEmptySegments(Segment[] segments, bool[] mask)
        {
            var count = 0;
            for (var i = 0; i < segments.Length; i++)
            {
                if (!IsSegmentSelected(mask, i))
                {
                    continue;
                }

                var segment = segments[i];
                if (segment == null)
                {
                    continue;
                }

                var sourceText = ExtractPlainText(segment);
                if (!string.IsNullOrWhiteSpace(sourceText))
                {
                    count++;
                }
            }

            return count;
        }

        private static IDisposableChatTranslationClient CreateClient(ProviderConfigurationSnapshot snapshot)
        {
            return ChatTranslationClientFactory.Create(snapshot.Settings, snapshot.ApiKey);
        }

        private static void EnsureApiKeyConfigured(ProviderConfigurationSnapshot snapshot)
        {
            var uiLanguage = snapshot.Settings.UiLanguage;
            if (snapshot.IsCustomEndpointUntrusted)
            {
                throw new InvalidOperationException(
                    LocalizationCatalog.Get(uiLanguage, "StatusCustomEndpointUntrusted"));
            }

            var descriptor = LlmProviderDefaults.For(snapshot.Settings.Provider);
            if (descriptor.RequiresApiKey && string.IsNullOrWhiteSpace(snapshot.ApiKey))
            {
                var displayName = LlmProviderDefaults.GetDisplayName(snapshot.Settings.Provider, uiLanguage);
                throw new InvalidOperationException(
                    LocalizationCatalog.Format(uiLanguage, "StatusApiKeyMissing", displayName));
            }
        }

        private static SearchResults BuildSearchResults(
            Segment sourceSegment,
            Segment targetSegment,
            ProviderSettings settings)
        {
            var results = new SearchResults
            {
                SourceSegment = sourceSegment.Duplicate()
            };

            var translationUnit = new TranslationUnit(sourceSegment.Duplicate(), targetSegment)
            {
                Origin = TranslationUnitOrigin.Nmt,
                ConfirmationLevel = ConfirmationLevel.Draft,
                OriginSystem = LlmProviderDefaults.GetDisplayName(settings.Provider, settings.UiLanguage) + " (" + settings.Model + ")"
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

        private sealed class TranslationCancellationScope : IDisposable
        {
            private readonly object _sync = new object();
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private bool _disposed;

            public TranslationCancellationScope()
            {
                PluginRuntimeState.StateChanged += OnStateChanged;
                if (!PluginRuntimeState.IsTranslationEnabled)
                {
                    CancelSafely();
                }
            }

            public CancellationToken Token => _cts.Token;

            private void OnStateChanged(object sender, EventArgs e)
            {
                if (!PluginRuntimeState.IsTranslationEnabled)
                {
                    CancelSafely();
                }
            }

            private void CancelSafely()
            {
                lock (_sync)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _cts.Cancel();
                }
            }

            public void Dispose()
            {
                PluginRuntimeState.StateChanged -= OnStateChanged;
                lock (_sync)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    _cts.Dispose();
                }
            }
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
            return new ImportResult(Sdl.LanguagePlatform.TranslationMemory.Action.Discard);
        }

        public ImportResult[] AddTranslationUnits(TranslationUnit[] translationUnits, ImportSettings settings)
        {
            return CreateDiscardedImportResults(translationUnits);
        }

        public ImportResult[] AddOrUpdateTranslationUnits(
            TranslationUnit[] translationUnits,
            int[] previousTranslationHashes,
            ImportSettings settings)
        {
            return CreateDiscardedImportResults(translationUnits);
        }

        public ImportResult[] AddTranslationUnitsMasked(
            TranslationUnit[] translationUnits,
            ImportSettings settings,
            bool[] mask)
        {
            return CreateDiscardedImportResults(translationUnits);
        }

        public ImportResult[] AddOrUpdateTranslationUnitsMasked(
            TranslationUnit[] translationUnits,
            int[] previousTranslationHashes,
            ImportSettings settings,
            bool[] mask)
        {
            return CreateDiscardedImportResults(translationUnits);
        }

        public ImportResult UpdateTranslationUnit(TranslationUnit translationUnit)
        {
            return new ImportResult(Sdl.LanguagePlatform.TranslationMemory.Action.Discard);
        }

        public ImportResult[] UpdateTranslationUnits(TranslationUnit[] translationUnits)
        {
            return CreateDiscardedImportResults(translationUnits);
        }

        private static ImportResult[] CreateDiscardedImportResults(TranslationUnit[] translationUnits)
        {
            if (translationUnits == null || translationUnits.Length == 0)
            {
                return Array.Empty<ImportResult>();
            }

            var results = new ImportResult[translationUnits.Length];
            for (var i = 0; i < results.Length; i++)
            {
                results[i] = new ImportResult(Sdl.LanguagePlatform.TranslationMemory.Action.Discard);
            }

            return results;
        }
    }
}
