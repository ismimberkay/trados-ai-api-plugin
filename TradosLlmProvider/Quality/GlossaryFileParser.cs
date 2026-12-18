using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TradosLlmProvider.Quality
{
    public sealed class GlossaryImportResult
    {
        public GlossaryImportResult(string mergedText, int importedCount, int skippedDuplicateCount)
        {
            MergedText = mergedText ?? string.Empty;
            ImportedCount = importedCount;
            SkippedDuplicateCount = skippedDuplicateCount;
        }

        public string MergedText { get; }

        public int ImportedCount { get; }

        public int SkippedDuplicateCount { get; }
    }

    public static class GlossaryFileParser
    {
        public static IReadOnlyList<GlossaryTerm> ParseFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path is required.", nameof(filePath));
            }

            using (var reader = new StreamReader(filePath, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
            {
                return ParseContent(reader.ReadToEnd());
            }
        }

        public static IReadOnlyList<GlossaryTerm> ParseContent(string content)
        {
            var terms = new List<GlossaryTerm>();
            if (string.IsNullOrWhiteSpace(content))
            {
                return terms;
            }

            var cleaned = content[0] == '\uFEFF' ? content.Substring(1) : content;
            var lines = cleaned.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var firstDataLineChecked = false;

            foreach (var rawLine in lines)
            {
                var trimmed = rawLine.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("#", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!TryParseLine(trimmed, out var source, out var target))
                {
                    continue;
                }

                if (!firstDataLineChecked)
                {
                    firstDataLineChecked = true;
                    if (IsHeaderRow(source, target))
                    {
                        continue;
                    }
                }

                terms.Add(new GlossaryTerm(source, target));
            }

            return terms;
        }

        public static GlossaryImportResult Merge(string existingGlossaryText, IReadOnlyList<GlossaryTerm> importedTerms)
        {
            var mergedTerms = new List<GlossaryTerm>();
            var seenSources = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);

            foreach (var existing in GlossaryFormatter.Parse(existingGlossaryText))
            {
                if (seenSources.Add(existing.Source))
                {
                    mergedTerms.Add(existing);
                }
            }

            var importedCount = 0;
            var skippedDuplicateCount = 0;

            if (importedTerms != null)
            {
                foreach (var term in importedTerms)
                {
                    if (term == null || string.IsNullOrWhiteSpace(term.Source) || string.IsNullOrWhiteSpace(term.Target))
                    {
                        continue;
                    }

                    var source = term.Source.Trim();
                    var target = term.Target.Trim();
                    if (seenSources.Add(source))
                    {
                        mergedTerms.Add(new GlossaryTerm(source, target));
                        importedCount++;
                    }
                    else
                    {
                        skippedDuplicateCount++;
                    }
                }
            }

            var builder = new StringBuilder();
            for (var i = 0; i < mergedTerms.Count; i++)
            {
                if (i > 0)
                {
                    builder.AppendLine();
                }

                builder.Append(mergedTerms[i].Source);
                builder.Append('=');
                builder.Append(mergedTerms[i].Target);
            }

            return new GlossaryImportResult(builder.ToString(), importedCount, skippedDuplicateCount);
        }

        private static bool TryParseLine(string line, out string source, out string target)
        {
            source = null;
            target = null;

            if (TrySplitDelimited(line, '\t', out source, out target))
            {
                return true;
            }

            if (!line.StartsWith("\"", StringComparison.Ordinal) && TrySplitEquals(line, out source, out target))
            {
                return true;
            }

            if (TrySplitDelimited(line, ';', out source, out target))
            {
                return true;
            }

            if (TrySplitDelimited(line, ',', out source, out target))
            {
                return true;
            }

            return TrySplitEquals(line, out source, out target);
        }

        private static bool TrySplitEquals(string line, out string source, out string target)
        {
            source = null;
            target = null;

            var index = FindFirstUnquotedChar(line, '=');
            if (index <= 0 || index >= line.Length - 1)
            {
                return false;
            }

            var left = Unquote(line.Substring(0, index).Trim());
            var right = Unquote(line.Substring(index + 1).Trim());
            if (left.Length == 0 || right.Length == 0)
            {
                return false;
            }

            source = left;
            target = right;
            return true;
        }

        private static bool TrySplitDelimited(string line, char delimiter, out string source, out string target)
        {
            source = null;
            target = null;

            if (FindFirstUnquotedChar(line, delimiter) < 0)
            {
                return false;
            }

            var fields = ParseCsvFields(line, delimiter);
            if (fields.Count < 2)
            {
                return false;
            }

            var left = fields[0].Trim();
            var right = fields[1].Trim();
            if (left.Length == 0 || right.Length == 0)
            {
                return false;
            }

            source = left;
            target = right;
            return true;
        }

        private static int FindFirstUnquotedChar(string text, char targetChar)
        {
            var inQuotes = false;
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (c == '"')
                {
                    if (inQuotes && i + 1 < text.Length && text[i + 1] == '"')
                    {
                        i++;
                        continue;
                    }

                    inQuotes = !inQuotes;
                }
                else if (c == targetChar && !inQuotes)
                {
                    return i;
                }
            }

            return -1;
        }

        private static List<string> ParseCsvFields(string line, char delimiter)
        {
            var fields = new List<string>();
            var current = new StringBuilder();
            var inQuotes = false;

            for (var i = 0; i < line.Length; i++)
            {
                var c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            current.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        current.Append(c);
                    }
                }
                else
                {
                    if (c == '"' && current.Length == 0)
                    {
                        inQuotes = true;
                    }
                    else if (c == delimiter)
                    {
                        fields.Add(current.ToString());
                        current.Clear();
                    }
                    else
                    {
                        current.Append(c);
                    }
                }
            }

            fields.Add(current.ToString());
            return fields;
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            {
                return value.Substring(1, value.Length - 2).Replace("\"\"", "\"").Trim();
            }

            return value;
        }

        private static bool IsHeaderRow(string source, string target)
        {
            return (string.Equals(source, "source", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(target, "target", StringComparison.OrdinalIgnoreCase)) ||
                   (string.Equals(source, "kaynak", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(target, "hedef", StringComparison.OrdinalIgnoreCase));
        }
    }
}
