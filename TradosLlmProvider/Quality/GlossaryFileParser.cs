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
        private const long MaxGlossaryFileSizeBytes = 10L * 1024 * 1024;

        public static IReadOnlyList<GlossaryTerm> ParseFile(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ArgumentException("File path is required.", nameof(filePath));
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("Glossary file not found.", filePath);
            }

            byte[] bytes;
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (stream.CanSeek && stream.Length > MaxGlossaryFileSizeBytes)
                {
                    throw new InvalidOperationException("Glossary file exceeds maximum supported size (10 MB).");
                }

                using (var memoryStream = new MemoryStream())
                {
                    var buffer = new byte[81920];
                    long totalRead = 0;
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        totalRead += read;
                        if (totalRead > MaxGlossaryFileSizeBytes)
                        {
                            throw new InvalidOperationException("Glossary file exceeds maximum supported size (10 MB).");
                        }

                        memoryStream.Write(buffer, 0, read);
                    }

                    bytes = memoryStream.ToArray();
                }
            }

            var content = DecodeBytes(bytes);
            var extension = Path.GetExtension(filePath);
            var preferredDelimiter = string.Equals(extension, ".tsv", StringComparison.OrdinalIgnoreCase)
                ? (char?)'\t'
                : null;
            var preferCsvOverEquals = string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase);
            return ParseContentInternal(content, preferredDelimiter, preferCsvOverEquals);
        }

        public static IReadOnlyList<GlossaryTerm> ParseContent(string content)
        {
            return ParseContentInternal(content, null, false);
        }

        private static IReadOnlyList<GlossaryTerm> ParseContentInternal(
            string content,
            char? extensionPreferredDelimiter,
            bool preferCsvOverEquals)
        {
            var terms = new List<GlossaryTerm>();
            if (string.IsNullOrWhiteSpace(content))
            {
                return terms;
            }

            var cleaned = content[0] == '\uFEFF' ? content.Substring(1) : content;
            var normalized = cleaned.Replace("\r\n", "\n").Replace('\r', '\n');
            var records = SplitLogicalRecords(normalized);
            var candidateRecords = new List<string>();

            foreach (var rawRecord in records)
            {
                var trimmed = rawRecord.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                if (trimmed.StartsWith("#", StringComparison.Ordinal) &&
                    (trimmed.Length == 1 || char.IsWhiteSpace(trimmed[1])))
                {
                    continue;
                }

                candidateRecords.Add(trimmed);
            }

            var preferredDelimiter = extensionPreferredDelimiter ?? DetectDocumentDelimiter(candidateRecords);
            var firstDataLineChecked = false;

            foreach (var trimmed in candidateRecords)
            {
                if (!TryParseLine(trimmed, preferredDelimiter, preferCsvOverEquals, out var source, out var target))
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

        private static char? DetectDocumentDelimiter(IReadOnlyList<string> candidateRecords)
        {
            var delimiters = new[] { '\t', ';', ',', '=' };
            var counts = new int[delimiters.Length];
            var recordsWithAnyDelimiter = 0;

            for (var i = 0; i < candidateRecords.Count; i++)
            {
                var line = candidateRecords[i];
                var hasAny = false;
                for (var d = 0; d < delimiters.Length; d++)
                {
                    if (FindFirstUnquotedChar(line, delimiters[d]) >= 0)
                    {
                        counts[d]++;
                        hasAny = true;
                    }
                }

                if (hasAny)
                {
                    recordsWithAnyDelimiter++;
                }
            }

            if (recordsWithAnyDelimiter < 2)
            {
                return null;
            }

            char? consistent = null;
            for (var d = 0; d < delimiters.Length; d++)
            {
                if (counts[d] == recordsWithAnyDelimiter)
                {
                    if (consistent.HasValue)
                    {
                        return null;
                    }

                    consistent = delimiters[d];
                }
            }

            return consistent;
        }

        public static GlossaryImportResult Merge(string existingGlossaryText, IReadOnlyList<GlossaryTerm> importedTerms)
        {
            var mergedTerms = new List<GlossaryTerm>();
            var seenSources = new GlossaryFormatter.GlossaryTermDeduplicator(false);

            foreach (var existing in GlossaryFormatter.Parse(existingGlossaryText))
            {
                if (seenSources.TryAdd(existing.Source))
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

                    var source = NormalizeForStorage(term.Source);
                    var target = NormalizeForStorage(term.Target);
                    if (source.Length == 0 || target.Length == 0)
                    {
                        continue;
                    }

                    if (seenSources.TryAdd(source))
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

                builder.Append(GlossaryFormatter.EscapeSource(mergedTerms[i].Source));
                builder.Append('=');
                builder.Append(mergedTerms[i].Target);
            }

            return new GlossaryImportResult(builder.ToString(), importedCount, skippedDuplicateCount);
        }

        private static string DecodeBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }

            if (bytes.Length >= 4 && bytes[0] == 0xFF && bytes[1] == 0xFE && bytes[2] == 0x00 && bytes[3] == 0x00)
            {
                return Encoding.UTF32.GetString(bytes, 4, bytes.Length - 4);
            }

            if (bytes.Length >= 4 && bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0xFE && bytes[3] == 0xFF)
            {
                return new UTF32Encoding(bigEndian: true, byteOrderMark: false).GetString(bytes, 4, bytes.Length - 4);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            }

            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            }

            var offset = 0;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                offset = 3;
            }

            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            try
            {
                return strictUtf8.GetString(bytes, offset, bytes.Length - offset);
            }
            catch (DecoderFallbackException)
            {
                return DecodeLegacySingleByte(bytes, offset);
            }
        }

        private static string DecodeLegacySingleByte(byte[] bytes, int offset)
        {
            try
            {
                var win1254 = Encoding.GetEncoding(1254, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
                return win1254.GetString(bytes, offset, bytes.Length - offset);
            }
            catch (DecoderFallbackException)
            {
            }
            catch (NotSupportedException)
            {
            }
            catch (ArgumentException)
            {
            }

            return Encoding.GetEncoding(1252).GetString(bytes, offset, bytes.Length - offset);
        }

        private static List<string> SplitLogicalRecords(string normalizedText)
        {
            var records = new List<string>();
            var current = new StringBuilder();
            var inQuotes = false;
            var atFieldStart = true;
            var inCommentLine = false;

            for (var i = 0; i < normalizedText.Length; i++)
            {
                var c = normalizedText[i];
                if (inCommentLine)
                {
                    if (c == '\n')
                    {
                        records.Add(current.ToString());
                        current.Clear();
                        atFieldStart = true;
                        inCommentLine = false;
                    }
                    else
                    {
                        current.Append(c);
                    }

                    continue;
                }

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        current.Append(c);
                        if (i + 1 < normalizedText.Length && normalizedText[i + 1] == '"')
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
                    if (c == '\n')
                    {
                        records.Add(current.ToString());
                        current.Clear();
                        atFieldStart = true;
                    }
                    else if (IsOnlySpaces(current) &&
                             ((c == '/' && i + 1 < normalizedText.Length && normalizedText[i + 1] == '/') ||
                              (c == '#' && (i + 1 >= normalizedText.Length || char.IsWhiteSpace(normalizedText[i + 1])))))
                    {
                        inCommentLine = true;
                        atFieldStart = false;
                        current.Append(c);
                    }
                    else if (c == '"' && atFieldStart)
                    {
                        inQuotes = true;
                        atFieldStart = false;
                        current.Append(c);
                    }
                    else if (c == ',' || c == ';' || c == '\t' || c == '=')
                    {
                        atFieldStart = true;
                        current.Append(c);
                    }
                    else if (c == ' ')
                    {
                        current.Append(c);
                    }
                    else
                    {
                        atFieldStart = false;
                        current.Append(c);
                    }
                }
            }

            if (current.Length > 0)
            {
                records.Add(current.ToString());
            }

            return records;
        }

        private static string NormalizeForStorage(string value)
        {
            return value
                .Replace("\r\n", " ")
                .Replace('\r', ' ')
                .Replace('\n', ' ')
                .Trim();
        }

        private static bool TryParseLine(
            string line,
            char? preferredDelimiter,
            bool preferCsvOverEquals,
            out string source,
            out string target)
        {
            source = null;
            target = null;

            if (preferredDelimiter.HasValue &&
                TrySplitByDelimiter(line, preferredDelimiter.Value, out source, out target))
            {
                return true;
            }

            if (TrySplitDelimited(line, '\t', out source, out target))
            {
                return true;
            }

            var semiIndex = FindFirstUnquotedChar(line, ';');
            var commaIndex = FindFirstUnquotedChar(line, ',');
            var equalsIndex = FindFirstUnquotedChar(line, '=');

            var candidates = new List<KeyValuePair<char, int>>(3);
            if (semiIndex >= 0)
            {
                candidates.Add(new KeyValuePair<char, int>(';', semiIndex));
            }

            if (commaIndex >= 0)
            {
                candidates.Add(new KeyValuePair<char, int>(',', commaIndex));
            }

            if (equalsIndex >= 0)
            {
                candidates.Add(new KeyValuePair<char, int>('=', equalsIndex));
            }

            if (candidates.Count == 0)
            {
                return false;
            }

            var prioritizeCsv = preferCsvOverEquals || line.StartsWith("\"", StringComparison.Ordinal);
            candidates.Sort((a, b) =>
            {
                if (prioritizeCsv)
                {
                    var aIsEquals = a.Key == '=';
                    var bIsEquals = b.Key == '=';
                    if (aIsEquals != bIsEquals)
                    {
                        return aIsEquals ? 1 : -1;
                    }
                }

                return a.Value.CompareTo(b.Value);
            });

            for (var i = 0; i < candidates.Count; i++)
            {
                if (TrySplitByDelimiter(line, candidates[i].Key, out source, out target))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TrySplitByDelimiter(string line, char delimiter, out string source, out string target)
        {
            return delimiter == '='
                ? TrySplitEquals(line, out source, out target)
                : TrySplitDelimited(line, delimiter, out source, out target);
        }

        private static bool TrySplitEquals(string line, out string source, out string target)
        {
            source = null;
            target = null;

            if (!line.StartsWith("\"", StringComparison.Ordinal) &&
                GlossaryFormatter.TryParseEntry(line, out source, out target))
            {
                source = Unquote(source);
                target = Unquote(target);
                return source.Length > 0 && target.Length > 0;
            }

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
            var atFieldStart = true;

            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            i++;
                            continue;
                        }

                        inQuotes = false;
                    }
                }
                else
                {
                    if (c == '"' && atFieldStart)
                    {
                        inQuotes = true;
                        atFieldStart = false;
                    }
                    else if (targetChar == '=' && c == '\\' && i + 1 < text.Length &&
                             (text[i + 1] == '=' || text[i + 1] == '\\'))
                    {
                        atFieldStart = false;
                        i++;
                    }
                    else if (c == targetChar)
                    {
                        return i;
                    }
                    else if (c == ',' || c == ';' || c == '\t' || c == '=')
                    {
                        atFieldStart = true;
                    }
                    else if (c != ' ')
                    {
                        atFieldStart = false;
                    }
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
                    if (c == '"' && IsOnlySpaces(current))
                    {
                        current.Clear();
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

        private static bool IsOnlySpaces(StringBuilder builder)
        {
            for (var i = 0; i < builder.Length; i++)
            {
                if (builder[i] != ' ')
                {
                    return false;
                }
            }

            return true;
        }

        private static string Unquote(string value)
        {
            if (value.Length < 2 || value[0] != '"' || value[value.Length - 1] != '"')
            {
                return value;
            }

            var builder = new StringBuilder(value.Length - 2);
            for (var i = 1; i < value.Length - 1; i++)
            {
                var c = value[i];
                if (c == '"')
                {
                    if (i + 1 < value.Length - 1 && value[i + 1] == '"')
                    {
                        builder.Append('"');
                        i++;
                        continue;
                    }

                    return value;
                }

                builder.Append(c);
            }

            return builder.ToString().Trim();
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
