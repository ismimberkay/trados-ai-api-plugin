using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TradosLlmProvider.Quality
{
    public sealed class TagIntegrityException : Exception
    {
        public TagIntegrityException(string message)
            : base(message)
        {
        }
    }

    public sealed class TaggedTextElement
    {
        private TaggedTextElement(string text, object tagValue, bool isTag)
        {
            Text = text;
            TagValue = tagValue;
            IsTag = isTag;
        }

        public string Text { get; }

        public object TagValue { get; }

        public bool IsTag { get; }

        public static TaggedTextElement FromText(string text)
        {
            return new TaggedTextElement(text ?? string.Empty, null, false);
        }

        public static TaggedTextElement FromTag(object tagValue)
        {
            if (tagValue == null)
            {
                throw new ArgumentNullException(nameof(tagValue));
            }

            return new TaggedTextElement(null, tagValue, true);
        }
    }

    public sealed class EncodedSegment
    {
        private readonly IList<object> _tagValues;
        private readonly IList<string> _placeholders;

        internal EncodedSegment(string text, IList<object> tagValues, IList<string> placeholders)
        {
            Text = text;
            _tagValues = tagValues;
            _placeholders = placeholders;
        }

        public string Text { get; }

        public bool HasTags => _tagValues.Count > 0;

        public IReadOnlyList<string> Placeholders => (IReadOnlyList<string>)_placeholders;

        public IReadOnlyList<TaggedTextElement> Restore(string translatedText)
        {
            var source = translatedText ?? string.Empty;
            var elements = new List<TaggedTextElement>();
            var seen = new List<int>();
            var buffer = new StringBuilder();

            var index = 0;
            while (index < source.Length)
            {
                var open = source.IndexOf(TagPlaceholderCodec.OpenMarker, index, StringComparison.Ordinal);
                if (open < 0)
                {
                    buffer.Append(source, index, source.Length - index);
                    break;
                }

                var close = source.IndexOf(TagPlaceholderCodec.CloseMarker, open, StringComparison.Ordinal);
                if (close < 0)
                {
                    throw new TagIntegrityException("Çeviri yanıtında kapatılmamış bir tag yer tutucusu var.");
                }

                buffer.Append(source, index, open - index);

                var tokenStart = open + TagPlaceholderCodec.OpenMarker.Length;
                var token = source.Substring(tokenStart, close - tokenStart);
                var tagIndex = TagPlaceholderCodec.ParseTagIndex(token);
                if (tagIndex < 1 || tagIndex > _tagValues.Count)
                {
                    throw new TagIntegrityException(
                        string.Format(CultureInfo.CurrentCulture, "Çeviri yanıtı bilinmeyen bir tag içeriyor: {0}", token));
                }

                if (seen.Contains(tagIndex))
                {
                    throw new TagIntegrityException(
                        string.Format(CultureInfo.CurrentCulture, "Çeviri yanıtında {0} birden fazla kez geçiyor.", token));
                }

                if (seen.Count > 0 && tagIndex < seen[seen.Count - 1])
                {
                    throw new TagIntegrityException(
                        string.Format(CultureInfo.CurrentCulture, "Çeviri yanıtında tag sırası bozulmuş: {0}", token));
                }

                seen.Add(tagIndex);

                if (buffer.Length > 0)
                {
                    elements.Add(TaggedTextElement.FromText(buffer.ToString()));
                    buffer.Clear();
                }

                elements.Add(TaggedTextElement.FromTag(_tagValues[tagIndex - 1]));
                index = close + TagPlaceholderCodec.CloseMarker.Length;
            }

            if (buffer.Length > 0)
            {
                elements.Add(TaggedTextElement.FromText(buffer.ToString()));
            }

            if (seen.Count != _tagValues.Count)
            {
                var missing = new List<string>();
                for (var i = 1; i <= _tagValues.Count; i++)
                {
                    if (!seen.Contains(i))
                    {
                        missing.Add(TagPlaceholderCodec.BuildToken(i));
                    }
                }

                throw new TagIntegrityException(
                    string.Format(
                        CultureInfo.CurrentCulture,
                        "Çeviri yanıtında eksik tag var: {0}",
                        string.Join(", ", missing)));
            }

            return elements;
        }
    }

    public static class TagPlaceholderCodec
    {
        public const string OpenMarker = "\u27E6";
        public const string CloseMarker = "\u27E7";
        private const string TokenPrefix = "TAG_";

        public static EncodedSegment Encode(IEnumerable<TaggedTextElement> elements)
        {
            if (elements == null)
            {
                throw new ArgumentNullException(nameof(elements));
            }

            var builder = new StringBuilder();
            var tagValues = new List<object>();
            var placeholders = new List<string>();

            foreach (var element in elements)
            {
                if (element == null)
                {
                    continue;
                }

                if (element.IsTag)
                {
                    tagValues.Add(element.TagValue);
                    var placeholder = OpenMarker + BuildToken(tagValues.Count) + CloseMarker;
                    placeholders.Add(placeholder);
                    builder.Append(placeholder);
                }
                else
                {
                    builder.Append(element.Text);
                }
            }

            return new EncodedSegment(builder.ToString(), tagValues, placeholders);
        }

        public static string BuildToken(int oneBasedIndex)
        {
            return TokenPrefix + oneBasedIndex.ToString("0000", CultureInfo.InvariantCulture);
        }

        internal static int ParseTagIndex(string token)
        {
            if (string.IsNullOrEmpty(token) || !token.StartsWith(TokenPrefix, StringComparison.Ordinal))
            {
                return -1;
            }

            var numberPart = token.Substring(TokenPrefix.Length);
            return int.TryParse(numberPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : -1;
        }
    }
}
