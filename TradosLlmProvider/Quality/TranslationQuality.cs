using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TradosLlmProvider.Quality
{
    public static class TranslationOutputCleaner
    {
        private static readonly Regex CodeFenceRegex = new Regex(
            "^```(?:[A-Za-z0-9_-]+[ \\t]*\\r?\\n)?(.*?)```$",
            RegexOptions.Compiled | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly Regex PrefixRegex = new Regex(
            "^(?:Çev[iİ]r[iİ]|Translation|Translated\\s+text)\\s*:\\s*",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex PreambleRegex = new Regex(
            "^(?:(?:Sure,?\\s*)?Here(?:'s|\\s+is)\\s+(?:the\\s+)?(?:[A-Za-z]+\\s+)?translation|[iİ]şte\\s+çev[iİ]r[iİ])\\s*:\\s*",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string Clean(string value)
        {
            return Clean(value, null);
        }

        public static string Clean(string value, string sourceText)
        {
            var result = (value ?? string.Empty).Trim();
            if (result.Length == 0)
            {
                return string.Empty;
            }

            var trimmedSource = (sourceText ?? string.Empty).Trim();
            var sourceHasPrefix = trimmedSource.Length > 0 &&
                                  (PrefixRegex.IsMatch(trimmedSource) || PreambleRegex.IsMatch(trimmedSource));
            var sourceIsQuoted = IsQuotedText(trimmedSource);

            result = UnwrapCodeFence(result);

            if (!sourceHasPrefix)
            {
                result = StripLeadingLabel(result);
            }

            result = UnwrapCodeFence(result);

            if (!sourceHasPrefix)
            {
                result = StripLeadingLabel(result);
            }

            if (!sourceIsQuoted && IsSingleWrappingQuotePair(result))
            {
                result = result.Substring(1, result.Length - 2).Trim();
            }

            return result;
        }

        private static string UnwrapCodeFence(string value)
        {
            var fenceMatch = CodeFenceRegex.Match(value);
            if (!fenceMatch.Success)
            {
                return value;
            }

            var body = fenceMatch.Groups[1].Value;
            if (body.IndexOf("```", StringComparison.Ordinal) >= 0)
            {
                return value;
            }

            return body.Trim();
        }

        private static string StripLeadingLabel(string value)
        {
            var stripped = PreambleRegex.Replace(value, string.Empty).Trim();
            stripped = PrefixRegex.Replace(stripped, string.Empty).Trim();
            return stripped;
        }

        private static bool IsQuotedText(string text)
        {
            if (text.Length < 2)
            {
                return false;
            }

            var first = text[0];
            var last = text[text.Length - 1];
            return (first == '"' && last == '"') ||
                   (first == '“' && last == '”') ||
                   (first == '«' && last == '»') ||
                   (first == '„' && last == '“') ||
                   (first == '»' && last == '«') ||
                   (first == '「' && last == '」') ||
                   (first == '『' && last == '』');
        }

        private static bool IsSingleWrappingQuotePair(string text)
        {
            if (text.Length < 2)
            {
                return false;
            }

            var first = text[0];
            var last = text[text.Length - 1];
            if (first == '"' && last == '"')
            {
                return text.IndexOf('"', 1, text.Length - 2) < 0;
            }

            if (first == '“' && last == '”')
            {
                return text.IndexOf('“', 1, text.Length - 2) < 0 &&
                       text.IndexOf('”', 1, text.Length - 2) < 0;
            }

            return false;
        }
    }

    public sealed class TranslationCacheKey : IEquatable<TranslationCacheKey>
    {
        private TranslationCacheKey(string value)
        {
            Value = value;
        }

        public string Value { get; }

        public static TranslationCacheKey Create(
            string sourceText,
            string sourceLanguage,
            string targetLanguage,
            string model,
            string prompt)
        {
            return Create(sourceText, sourceLanguage, targetLanguage, model, prompt, null);
        }

        public static TranslationCacheKey Create(
            string sourceText,
            string sourceLanguage,
            string targetLanguage,
            string model,
            string prompt,
            string tagSignature)
        {
            var fields = new[]
            {
                sourceText ?? string.Empty,
                sourceLanguage ?? string.Empty,
                targetLanguage ?? string.Empty,
                model ?? string.Empty,
                prompt ?? string.Empty,
                tagSignature ?? string.Empty
            };
            var builder = new StringBuilder();
            for (var i = 0; i < fields.Length; i++)
            {
                builder.Append(fields[i].Length);
                builder.Append(':');
                builder.Append(fields[i]);
            }

            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(builder.ToString()));
                return new TranslationCacheKey(Convert.ToBase64String(hash));
            }
        }

        public bool Equals(TranslationCacheKey other)
        {
            return other != null && string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as TranslationCacheKey);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(Value);
        }
    }

    public sealed class TranslationMemoryCache
    {
        private readonly int _capacity;
        private readonly Dictionary<TranslationCacheKey, LinkedListNode<CacheEntry>> _entries;
        private readonly LinkedList<CacheEntry> _usage;
        private readonly object _syncRoot = new object();

        public TranslationMemoryCache(int capacity)
        {
            if (capacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity));
            }

            _capacity = capacity;
            _entries = new Dictionary<TranslationCacheKey, LinkedListNode<CacheEntry>>();
            _usage = new LinkedList<CacheEntry>();
        }

        public bool TryGet(TranslationCacheKey key, out string value)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            lock (_syncRoot)
            {
                if (!_entries.TryGetValue(key, out var node))
                {
                    value = null;
                    return false;
                }

                _usage.Remove(node);
                _usage.AddFirst(node);
                value = node.Value.Value;
                return true;
            }
        }

        public void Set(TranslationCacheKey key, string value)
        {
            if (key == null)
            {
                throw new ArgumentNullException(nameof(key));
            }

            lock (_syncRoot)
            {
                if (_entries.TryGetValue(key, out var existing))
                {
                    existing.Value.Value = value;
                    _usage.Remove(existing);
                    _usage.AddFirst(existing);
                    return;
                }

                var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, value));
                _usage.AddFirst(node);
                _entries[key] = node;

                if (_entries.Count > _capacity)
                {
                    var last = _usage.Last;
                    _usage.RemoveLast();
                    _entries.Remove(last.Value.Key);
                }
            }
        }

        private sealed class CacheEntry
        {
            public CacheEntry(TranslationCacheKey key, string value)
            {
                Key = key;
                Value = value;
            }

            public TranslationCacheKey Key { get; }

            public string Value { get; set; }
        }
    }
}
