using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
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
        public static IReadOnlyList<GlossaryTerm> Parse(string value)
        {
            var terms = new List<GlossaryTerm>();
            if (string.IsNullOrWhiteSpace(value))
            {
                return terms;
            }

            var lines = value.Replace("\r\n", "\n").Split('\n');
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                var index = trimmed.IndexOf('=');
                if (index <= 0 || index == trimmed.Length - 1)
                {
                    continue;
                }

                var source = trimmed.Substring(0, index).Trim();
                var target = trimmed.Substring(index + 1).Trim();
                if (source.Length > 0 && target.Length > 0)
                {
                    terms.Add(new GlossaryTerm(source, target));
                }
            }

            return terms;
        }

        public static string FormatForText(IReadOnlyList<GlossaryTerm> terms, string sourceText)
        {
            if (terms == null || terms.Count == 0 || string.IsNullOrWhiteSpace(sourceText))
            {
                return string.Empty;
            }

            var matches = terms
                .Where(term => sourceText.IndexOf(term.Source, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .Select(term => term.Source + " => " + term.Target)
                .ToArray();

            return matches.Length == 0 ? string.Empty : string.Join("\n", matches);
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
        public static string BuildUserMessage(IReadOnlyList<string> sourceTexts)
        {
            if (sourceTexts == null)
            {
                throw new ArgumentNullException(nameof(sourceTexts));
            }

            var builder = new StringBuilder();
            builder.AppendLine("Translate each numbered item. Return JSON only in this exact shape: {\"translations\":[\"...\"]}.");
            for (var i = 0; i < sourceTexts.Count; i++)
            {
                builder.Append(i + 1);
                builder.Append(". ");
                builder.AppendLine(sourceTexts[i] ?? string.Empty);
            }

            return builder.ToString().TrimEnd();
        }

        public static string[] ParseResponse(string response, int expectedCount)
        {
            if (expectedCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(expectedCount));
            }

            var serializer = new JavaScriptSerializer();
            var root = serializer.DeserializeObject(response ?? string.Empty) as Dictionary<string, object>;
            if (root == null || !root.TryGetValue("translations", out var translationsObject))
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

                result[i] = TranslationOutputCleaner.Clean(text);
            }

            return result;
        }
    }
}
