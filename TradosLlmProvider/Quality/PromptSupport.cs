using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace TradosLlmProvider.Quality
{
    public sealed class GlossaryTerm
    {
        public GlossaryTerm(string source, string target)
        {
            Source = source;
            Target = target;
        }

        public string Source { get; }

        public string Target { get; }
    }

    public static class GlossaryFormatter
    {
        private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");
        private static readonly CompareInfo TurkishCompareInfo = TurkishCulture.CompareInfo;
        private static readonly StringComparer TurkishStringComparer = StringComparer.Create(TurkishCulture, true);

        public static string EscapeSource(string source)
        {
            if (string.IsNullOrEmpty(source))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(source.Length);
            for (var i = 0; i < source.Length; i++)
            {
                var c = source[i];
                if (c == '\\' || c == '=')
                {
                    builder.Append('\\');
                }

                builder.Append(c);
            }

            return builder.ToString();
        }

        public static IReadOnlyList<GlossaryTerm> Parse(string value)
        {
            var terms = new List<GlossaryTerm>();
            if (string.IsNullOrWhiteSpace(value))
            {
                return terms;
            }

            var lines = value.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (TryParseEntry(trimmed, out var source, out var target))
                {
                    terms.Add(new GlossaryTerm(source, target));
                }
            }

            return terms;
        }

        internal static bool TryParseEntry(string line, out string source, out string target)
        {
            source = null;
            target = null;

            var sourceBuilder = new StringBuilder();
            var separatorIndex = -1;

            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (c == '\\' && i + 1 < line.Length)
                {
                    var next = line[i + 1];
                    if (next == '=' || next == '\\')
                    {
                        sourceBuilder.Append(next);
                        i++;
                        continue;
                    }
                }

                if (c == '=')
                {
                    separatorIndex = i;
                    break;
                }

                sourceBuilder.Append(c);
            }

            if (separatorIndex <= 0 || separatorIndex >= line.Length - 1)
            {
                return false;
            }

            var parsedSource = sourceBuilder.ToString().Trim();
            var parsedTarget = line.Substring(separatorIndex + 1).Trim();
            if (parsedSource.Length == 0 || parsedTarget.Length == 0)
            {
                return false;
            }

            source = parsedSource;
            target = parsedTarget;
            return true;
        }

        public static string FormatForText(IReadOnlyList<GlossaryTerm> terms, string sourceText)
        {
            return FormatForText(terms, sourceText, null);
        }

        public static string FormatForText(IReadOnlyList<GlossaryTerm> terms, string sourceText, string sourceLanguage)
        {
            if (terms == null || terms.Count == 0 || string.IsNullOrWhiteSpace(sourceText))
            {
                return string.Empty;
            }

            var forceTurkish = IsTurkishLanguage(sourceLanguage);
            var isExplicitNonTurkish = !string.IsNullOrWhiteSpace(sourceLanguage) && !forceTurkish;
            var normalizedSourceText = NormalizeForMatching(sourceText);
            var sourceHasTurkishLetters = !isExplicitNonTurkish && ContainsTurkishSpecificLetter(normalizedSourceText);
            var seen = new GlossaryTermDeduplicator(forceTurkish, isExplicitNonTurkish);
            var matched = new List<GlossaryTerm>();

            for (var i = 0; i < terms.Count; i++)
            {
                var term = terms[i];
                if (term == null || string.IsNullOrWhiteSpace(term.Source) || string.IsNullOrWhiteSpace(term.Target))
                {
                    continue;
                }

                var normalizedSource = term.Source.Trim();
                if (!seen.TryAdd(normalizedSource))
                {
                    continue;
                }

                var matchTerm = NormalizeForMatching(normalizedSource);
                if (ContainsWholeTerm(normalizedSourceText, matchTerm, forceTurkish, isExplicitNonTurkish, sourceHasTurkishLetters))
                {
                    matched.Add(new GlossaryTerm(normalizedSource, term.Target.Trim()));
                }
            }

            if (matched.Count == 0)
            {
                return string.Empty;
            }

            var ordered = matched
                .OrderByDescending(term => term.Source.Length)
                .Select(term => term.Source + " => " + term.Target)
                .ToArray();

            return string.Join("\n", ordered);
        }

        internal static bool IsTurkishLanguage(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                return false;
            }

            var trimmed = language.Trim();
            if (string.Equals(trimmed, "tr", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("tr-", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("tr_", StringComparison.OrdinalIgnoreCase) ||
                trimmed.IndexOf("turkish", StringComparison.OrdinalIgnoreCase) >= 0 ||
                trimmed.IndexOf("türkçe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                TurkishCompareInfo.IndexOf(trimmed, "türkçe", CompareOptions.IgnoreCase) >= 0)
            {
                return true;
            }

            var parenStart = trimmed.IndexOf('(');
            if (parenStart >= 0)
            {
                var inside = trimmed.Substring(parenStart + 1).TrimEnd(')', ' ');
                if (string.Equals(inside, "tr", StringComparison.OrdinalIgnoreCase) ||
                    inside.StartsWith("tr-", StringComparison.OrdinalIgnoreCase) ||
                    inside.StartsWith("tr_", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        internal static bool ContainsTurkishSpecificLetter(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            for (var i = 0; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case 'İ':
                    case 'ı':
                    case 'ğ':
                    case 'Ğ':
                    case 'ş':
                    case 'Ş':
                        return true;
                }
            }

            return false;
        }

        private static bool ContainsTurkishI(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            for (var i = 0; i < text.Length; i++)
            {
                if (text[i] == 'İ' || text[i] == 'ı')
                {
                    return true;
                }
            }

            return false;
        }

        internal sealed class GlossaryTermDeduplicator
        {
            private readonly bool _forceTurkish;
            private readonly bool _isExplicitNonTurkish;
            private readonly HashSet<string> _ordinalSeen;
            private readonly HashSet<string> _allTurkishSeen;
            private readonly HashSet<string> _turkishSpecificSeen;

            public GlossaryTermDeduplicator(bool forceTurkish)
                : this(forceTurkish, false)
            {
            }

            public GlossaryTermDeduplicator(bool forceTurkish, bool isExplicitNonTurkish)
            {
                _forceTurkish = forceTurkish;
                _isExplicitNonTurkish = isExplicitNonTurkish;
                _allTurkishSeen = new HashSet<string>(TurkishStringComparer);
                if (!forceTurkish)
                {
                    _ordinalSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _turkishSpecificSeen = new HashSet<string>(TurkishStringComparer);
                }
            }

            public bool TryAdd(string term)
            {
                if (_forceTurkish)
                {
                    return _allTurkishSeen.Add(term);
                }

                var useTurkishComparer = _isExplicitNonTurkish
                    ? ContainsTurkishI(term)
                    : ContainsTurkishSpecificLetter(term);

                if (useTurkishComparer)
                {
                    if (!_allTurkishSeen.Add(term))
                    {
                        return false;
                    }

                    _turkishSpecificSeen.Add(term);
                    return true;
                }

                if (_ordinalSeen.Contains(term) || _turkishSpecificSeen.Contains(term))
                {
                    return false;
                }

                _ordinalSeen.Add(term);
                _allTurkishSeen.Add(term);
                return true;
            }
        }

        private static string NormalizeForMatching(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            var stripped = value.IndexOf('\u00AD') >= 0
                ? value.Replace("\u00AD", string.Empty)
                : value;

            try
            {
                return stripped.IsNormalized(NormalizationForm.FormC)
                    ? stripped
                    : stripped.Normalize(NormalizationForm.FormC);
            }
            catch (ArgumentException)
            {
                return stripped;
            }
        }

        private static bool ContainsWholeTerm(
            string sourceText,
            string term,
            bool forceTurkish,
            bool isExplicitNonTurkish,
            bool sourceHasTurkishLetters)
        {
            if (term.Length == 0 || sourceText.Length == 0)
            {
                return false;
            }

            if (forceTurkish)
            {
                return ContainsWholeTermWithCompareInfo(sourceText, term, TurkishCompareInfo);
            }

            if (isExplicitNonTurkish)
            {
                if (ContainsTurkishI(term))
                {
                    return ContainsWholeTermWithCompareInfo(sourceText, term, TurkishCompareInfo);
                }

                return ContainsWholeTermOrdinal(sourceText, term);
            }

            if (ContainsTurkishSpecificLetter(term))
            {
                return ContainsWholeTermWithCompareInfo(sourceText, term, TurkishCompareInfo);
            }

            if (ContainsWholeTermOrdinal(sourceText, term))
            {
                return true;
            }

            return sourceHasTurkishLetters && ContainsWholeTermWithCompareInfo(sourceText, term, TurkishCompareInfo);
        }

        private static bool ContainsWholeTermOrdinal(string sourceText, string term)
        {
            var searchStart = 0;
            while (searchStart <= sourceText.Length - term.Length)
            {
                var index = sourceText.IndexOf(term, searchStart, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                {
                    return false;
                }

                var endIndex = index + term.Length;
                if (HasValidTermBoundaries(sourceText, index, endIndex))
                {
                    return true;
                }

                searchStart = index + 1;
            }

            return false;
        }

        private static bool ContainsWholeTermWithCompareInfo(string sourceText, string term, CompareInfo compareInfo)
        {
            var searchStart = 0;
            while (searchStart < sourceText.Length)
            {
                var index = compareInfo.IndexOf(
                    sourceText,
                    term,
                    searchStart,
                    sourceText.Length - searchStart,
                    CompareOptions.IgnoreCase);
                if (index < 0)
                {
                    return false;
                }

                var endIndex = FindMatchedEndIndex(sourceText, index, term, compareInfo);
                if (endIndex < 0)
                {
                    searchStart = index + 1;
                    continue;
                }

                if (HasValidTermBoundaries(sourceText, index, endIndex))
                {
                    return true;
                }

                searchStart = index + 1;
            }

            return false;
        }

        private static int FindMatchedEndIndex(string sourceText, int startIndex, string term, CompareInfo compareInfo)
        {
            var maxLength = sourceText.Length - startIndex;
            var expectedLength = term.Length;

            if (expectedLength <= maxLength &&
                compareInfo.Compare(sourceText, startIndex, expectedLength, term, 0, term.Length, CompareOptions.IgnoreCase) == 0)
            {
                return startIndex + expectedLength;
            }

            for (var delta = 1; expectedLength - delta >= 1 || expectedLength + delta <= maxLength; delta++)
            {
                var longer = expectedLength + delta;
                if (longer <= maxLength &&
                    compareInfo.Compare(sourceText, startIndex, longer, term, 0, term.Length, CompareOptions.IgnoreCase) == 0)
                {
                    return startIndex + longer;
                }

                var shorter = expectedLength - delta;
                if (shorter >= 1 && shorter <= maxLength &&
                    compareInfo.Compare(sourceText, startIndex, shorter, term, 0, term.Length, CompareOptions.IgnoreCase) == 0)
                {
                    return startIndex + shorter;
                }
            }

            return -1;
        }

        private static bool HasValidTermBoundaries(string sourceText, int startIndex, int endIndex)
        {
            var leftBoundaryOk = startIndex == 0 ||
                                 !IsWordChar(sourceText[startIndex - 1]) ||
                                 IsCjkOrKana(sourceText[startIndex - 1]) ||
                                 IsCjkOrKana(sourceText[startIndex]);

            var rightBoundaryOk = endIndex == sourceText.Length ||
                                  !IsWordChar(sourceText[endIndex]) ||
                                  IsCjkOrKana(sourceText[endIndex]) ||
                                  IsCjkOrKana(sourceText[endIndex - 1]);

            return leftBoundaryOk && rightBoundaryOk;
        }

        private static bool IsCjkOrKana(char c)
        {
            return (c >= '\u4E00' && c <= '\u9FFF') ||
                   (c >= '\u3400' && c <= '\u4DBF') ||
                   (c >= '\uF900' && c <= '\uFAFF') ||
                   (c >= '\u3040' && c <= '\u309F') ||
                   (c >= '\u30A0' && c <= '\u30FF') ||
                   (c >= '\uFF66' && c <= '\uFF9F');
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }
    }

    public static class ContextFormatter
    {
        public static string Format(IEnumerable<string> previousSegments, IEnumerable<string> nextSegments)
        {
            var lines = new List<string>();
            if (previousSegments != null)
            {
                foreach (var segment in previousSegments.Where(value => !string.IsNullOrWhiteSpace(value)))
                {
                    lines.Add("Previous: " + segment.Trim());
                }
            }

            if (nextSegments != null)
            {
                foreach (var segment in nextSegments.Where(value => !string.IsNullOrWhiteSpace(value)))
                {
                    lines.Add("Next: " + segment.Trim());
                }
            }

            return string.Join("\n", lines);
        }
    }

    public static class BatchTranslationCodec
    {
        private const int MaxBatchJsonChars = 4 * 1024 * 1024;

        private static readonly Regex OuterCodeFenceRegex = new Regex(
            "^```(?:[A-Za-z0-9_-]+[ \\t]*\\r?\\n|\\r?\\n)?(.*)```$",
            RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        public static string BuildSystemPrompt(string sourceLanguage, string targetLanguage, string glossary = null)
        {
            var builder = new StringBuilder();
            builder.Append("You are a professional translator. Translate every string in the user's JSON array from ");
            builder.Append(sourceLanguage ?? string.Empty);
            builder.Append(" into ");
            builder.Append(targetLanguage ?? string.Empty);
            builder.Append(". Return ONLY a valid JSON object in this exact shape: {\"translations\":[\"...\"]}. Preserve the exact array length and order. Do not include markdown code fences, explanations, or any text outside the JSON object.");

            if (!string.IsNullOrWhiteSpace(glossary))
            {
                builder.Append(" Glossary:\n");
                builder.Append(glossary);
            }

            return builder.ToString();
        }

        public static string BuildSystemPrompt(
            string baseSystemPrompt,
            string sourceLanguage,
            string targetLanguage,
            string glossary)
        {
            if (string.IsNullOrWhiteSpace(baseSystemPrompt))
            {
                return BuildSystemPrompt(sourceLanguage, targetLanguage, glossary);
            }

            var builder = new StringBuilder();
            builder.Append(baseSystemPrompt.Trim());
            builder.Append("\n\nBatch output format requirements: Translate every string in the user's JSON array from ");
            builder.Append(sourceLanguage ?? string.Empty);
            builder.Append(" into ");
            builder.Append(targetLanguage ?? string.Empty);
            builder.Append(". Override any plain-text-only formatting rule above for the response wrapper: return ONLY a valid JSON object in this exact shape: {\"translations\":[\"...\"]}. Preserve the exact array length and order. Do not include markdown code fences, explanations, or any text outside the JSON object.");

            if (!string.IsNullOrWhiteSpace(glossary) &&
                baseSystemPrompt.IndexOf(glossary, StringComparison.Ordinal) < 0)
            {
                builder.Append("\nGlossary:\n");
                builder.Append(glossary);
            }

            return builder.ToString();
        }

        public static string BuildUserMessage(IReadOnlyList<string> sourceTexts)
        {
            if (sourceTexts == null)
            {
                throw new ArgumentNullException(nameof(sourceTexts));
            }

            var items = new string[sourceTexts.Count];
            for (var i = 0; i < sourceTexts.Count; i++)
            {
                items[i] = sourceTexts[i] ?? string.Empty;
            }

            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxBatchJsonChars };
            return "Translate each string in this JSON array in order. Return JSON only in this exact shape: {\"translations\":[\"...\"]}.\n" +
                   serializer.Serialize(items);
        }

        public static string[] ParseResponse(string response, int expectedCount)
        {
            return ParseResponse(response, expectedCount, null);
        }

        public static string[] ParseResponse(string response, int expectedCount, IReadOnlyList<string> sourceTexts)
        {
            if (expectedCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(expectedCount));
            }

            var root = DeserializeRootObject(response);
            if (!root.TryGetValue("translations", out var translationsObject))
            {
                throw new FormatException("Batch çeviri yanıtında translations dizisi yok.");
            }

            var values = translationsObject as object[];
            if (values == null || values.Length != expectedCount)
            {
                throw new FormatException("Batch çeviri yanıtındaki çeviri sayısı beklenen sayıyla eşleşmiyor.");
            }

            var result = new string[values.Length];
            for (var i = 0; i < values.Length; i++)
            {
                if (!(values[i] is string text))
                {
                    throw new FormatException("Batch çeviri yanıtında metin olmayan bir değer var.");
                }

                var source = sourceTexts != null && i < sourceTexts.Count ? sourceTexts[i] : null;
                var cleaned = TranslationOutputCleaner.Clean(text, source);
                var expectNonEmpty = sourceTexts == null || i >= sourceTexts.Count || !string.IsNullOrWhiteSpace(source);
                if (expectNonEmpty && string.IsNullOrWhiteSpace(cleaned))
                {
                    throw new FormatException("Batch çeviri yanıtında boş bir çeviri öğesi var.");
                }

                result[i] = cleaned;
            }

            return result;
        }

        private static Dictionary<string, object> DeserializeRootObject(string response)
        {
            var trimmed = (response ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                throw new FormatException("Batch çeviri yanıtı geçerli JSON değil.");
            }

            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxBatchJsonChars };

            if (trimmed[0] == '{' &&
                TryDeserializeDictionary(serializer, trimmed, out var directRoot) &&
                directRoot.ContainsKey("translations"))
            {
                return directRoot;
            }

            var candidate = trimmed;
            var fenceMatch = OuterCodeFenceRegex.Match(trimmed);
            if (fenceMatch.Success)
            {
                var unfenced = fenceMatch.Groups[1].Value.Trim();
                if (unfenced.Length > 0)
                {
                    if (unfenced[0] == '{' &&
                        TryDeserializeDictionary(serializer, unfenced, out var fencedRoot) &&
                        fencedRoot.ContainsKey("translations"))
                    {
                        return fencedRoot;
                    }

                    candidate = unfenced;
                }
            }

            var extracted = ExtractJsonObject(candidate, serializer);
            if (extracted != null)
            {
                return extracted;
            }

            if (!ReferenceEquals(candidate, trimmed))
            {
                extracted = ExtractJsonObject(trimmed, serializer);
                if (extracted != null)
                {
                    return extracted;
                }
            }

            throw new FormatException("Batch çeviri yanıtı geçerli JSON değil.");
        }

        private static Dictionary<string, object> ExtractJsonObject(string text, JavaScriptSerializer serializer)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('}') < 0)
            {
                return null;
            }

            const int MaxCandidateDeserializeAttempts = 16;
            var openBraces = new Stack<int>();
            var inString = false;
            var escaped = false;
            var totalAttempts = 0;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inString = true;
                    }
                    else if (c == '{')
                    {
                        openBraces.Push(i);
                    }
                    else if (c == '}' && openBraces.Count > 0)
                    {
                        var start = openBraces.Pop();
                        var length = i - start + 1;
                        if (text.IndexOf("\"translations\"", start, length, StringComparison.Ordinal) >= 0)
                        {
                            totalAttempts++;
                            var candidate = text.Substring(start, length);
                            if (TryDeserializeDictionary(serializer, candidate, out var dict) &&
                                dict.ContainsKey("translations"))
                            {
                                return dict;
                            }

                            if (totalAttempts >= MaxCandidateDeserializeAttempts)
                            {
                                break;
                            }
                        }
                    }
                }
            }

            var keyIndex = text.IndexOf("\"translations\"", StringComparison.Ordinal);
            var keyScans = 0;
            while (keyIndex > 0 &&
                   keyScans < MaxCandidateDeserializeAttempts &&
                   totalAttempts < MaxCandidateDeserializeAttempts)
            {
                keyScans++;
                var probe = keyIndex - 1;
                while (probe >= 0 && totalAttempts < MaxCandidateDeserializeAttempts)
                {
                    var start = text.LastIndexOf('{', probe);
                    if (start < 0)
                    {
                        break;
                    }

                    totalAttempts++;
                    var sliced = SliceBalancedJsonObject(text, start);
                    if (!string.IsNullOrEmpty(sliced) &&
                        TryDeserializeDictionary(serializer, sliced, out var dict) &&
                        dict.ContainsKey("translations"))
                    {
                        return dict;
                    }

                    probe = start - 1;
                }

                keyIndex = text.IndexOf("\"translations\"", keyIndex + 14, StringComparison.Ordinal);
            }

            return null;
        }

        private static bool TryDeserializeDictionary(
            JavaScriptSerializer serializer,
            string json,
            out Dictionary<string, object> dictionary)
        {
            try
            {
                dictionary = serializer.DeserializeObject(json) as Dictionary<string, object>;
                return dictionary != null;
            }
            catch (ArgumentException)
            {
                dictionary = null;
                return false;
            }
            catch (InvalidOperationException)
            {
                dictionary = null;
                return false;
            }
        }

        private static string SliceBalancedJsonObject(string text, int start)
        {
            if (start < 0 || start >= text.Length || text[start] != '{')
            {
                return null;
            }

            var depth = 0;
            var inString = false;
            var escaped = false;

            for (var i = start; i < text.Length; i++)
            {
                var c = text[i];
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (c == '\\')
                    {
                        escaped = true;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                }
                else
                {
                    if (c == '"')
                    {
                        inString = true;
                    }
                    else if (c == '{')
                    {
                        depth++;
                    }
                    else if (c == '}')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return text.Substring(start, i - start + 1);
                        }
                    }
                }
            }

            return null;
        }
    }
}
