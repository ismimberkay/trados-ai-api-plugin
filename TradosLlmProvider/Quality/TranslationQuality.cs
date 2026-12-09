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
            "^```(?:[A-Za-z0-9_-]+)?\\s*(.*?)\\s*```$",
            RegexOptions.Compiled | RegexOptions.Singleline);

        private static readonly Regex PrefixRegex = new Regex(
            "^(?:Çeviri|Translation)\\s*:\\s*",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string Clean(string value)
        {
            var result = (value ?? string.Empty).Trim();
            var fenceMatch = CodeFenceRegex.Match(result);
            if (fenceMatch.Success)
            {
                result = fenceMatch.Groups[1].Value.Trim();
            }

            result = PrefixRegex.Replace(result, string.Empty).Trim();

            if (result.Length >= 2 &&
                ((result[0] == '"' && result[result.Length - 1] == '"') ||
                 (result[0] == '“' && result[result.Length - 1] == '”')))
            {
                result = result.Substring(1, result.Length - 2).Trim();
            }

            return result;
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
            var raw = string.Join(
                "\u001F",
                sourceText ?? string.Empty,
                sourceLanguage ?? string.Empty,
                targetLanguage ?? string.Empty,
                model ?? string.Empty,
                prompt ?? string.Empty);

            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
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
