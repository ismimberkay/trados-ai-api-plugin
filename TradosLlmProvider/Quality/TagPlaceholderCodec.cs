using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Sdl.LanguagePlatform.Core;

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
        private readonly HashSet<int> _pairedAnchors;

        internal EncodedSegment(string text, IList<object> tagValues)
        {
            Text = text;
            _tagValues = tagValues;
            _pairedAnchors = ComputePairedAnchors(tagValues);
            TagSignature = ComputeTagSignature(tagValues, _pairedAnchors);
        }

        public string Text { get; }

        public bool HasTags => _tagValues.Count > 0;

        public string TagSignature { get; }

        public IReadOnlyList<TaggedTextElement> Restore(string translatedText)
        {
            var source = translatedText ?? string.Empty;
            if (!HasTags)
            {
                return source.Length == 0
                    ? Array.Empty<TaggedTextElement>()
                    : new[] { TaggedTextElement.FromText(source) };
            }

            var elements = new List<TaggedTextElement>();
            var seen = new HashSet<int>();
            var orderedTagIndices = new List<int>();
            var buffer = new StringBuilder();
            var openMarker = TagPlaceholderCodec.OpenMarker;
            var closeMarker = TagPlaceholderCodec.CloseMarker;

            var index = 0;
            while (index < source.Length)
            {
                if (MatchesAt(source, index, openMarker))
                {
                    if (MatchesAt(source, index + openMarker.Length, openMarker))
                    {
                        buffer.Append(openMarker);
                        index += openMarker.Length * 2;
                        continue;
                    }

                    var tokenStart = index + openMarker.Length;
                    var close = source.IndexOf(closeMarker, tokenStart, StringComparison.Ordinal);
                    if (close < 0)
                    {
                        throw new TagIntegrityException("Çeviri yanıtında kapatılmamış bir tag yer tutucusu var.");
                    }

                    var token = source.Substring(tokenStart, close - tokenStart);
                    var tagIndex = TagPlaceholderCodec.ParseTagIndex(token);
                    if (tagIndex < 1 || tagIndex > _tagValues.Count)
                    {
                        throw new TagIntegrityException(
                            string.Format(CultureInfo.CurrentCulture, "Çeviri yanıtı bilinmeyen bir tag içeriyor: {0}", token));
                    }

                    if (!seen.Add(tagIndex))
                    {
                        throw new TagIntegrityException(
                            string.Format(CultureInfo.CurrentCulture, "Çeviri yanıtında {0} birden fazla kez geçiyor.", token));
                    }

                    orderedTagIndices.Add(tagIndex);

                    if (buffer.Length > 0)
                    {
                        elements.Add(TaggedTextElement.FromText(buffer.ToString()));
                        buffer.Clear();
                    }

                    elements.Add(TaggedTextElement.FromTag(_tagValues[tagIndex - 1]));
                    index = close + closeMarker.Length;
                    continue;
                }

                if (MatchesAt(source, index, closeMarker))
                {
                    if (MatchesAt(source, index + closeMarker.Length, closeMarker))
                    {
                        buffer.Append(closeMarker);
                        index += closeMarker.Length * 2;
                        continue;
                    }
                }

                buffer.Append(source[index]);
                index++;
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

            ValidateTagPairing(orderedTagIndices);

            return elements;
        }

        private void ValidateTagPairing(IList<int> orderedTagIndices)
        {
            if (_pairedAnchors.Count == 0)
            {
                return;
            }

            var openStack = new Stack<int>();
            for (var i = 0; i < orderedTagIndices.Count; i++)
            {
                var tagIndex = orderedTagIndices[i];
                var tag = _tagValues[tagIndex - 1] as Tag;
                if (tag == null || !_pairedAnchors.Contains(tag.Anchor))
                {
                    continue;
                }

                if (tag.Type == TagType.Start)
                {
                    openStack.Push(tag.Anchor);
                }
                else if (tag.Type == TagType.End)
                {
                    if (openStack.Count == 0 || openStack.Peek() != tag.Anchor)
                    {
                        throw new TagIntegrityException(
                            string.Format(
                                CultureInfo.CurrentCulture,
                                "Çeviri yanıtında tag eşleşmesi bozulmuş: {0}",
                                TagPlaceholderCodec.BuildToken(tagIndex)));
                    }

                    openStack.Pop();
                }
            }

            if (openStack.Count > 0)
            {
                throw new TagIntegrityException("Çeviri yanıtında kapatılmamış bir tag çifti var.");
            }
        }

        private static HashSet<int> ComputePairedAnchors(IList<object> tagValues)
        {
            var startCounts = new Dictionary<int, int>();
            var endCounts = new Dictionary<int, int>();
            for (var i = 0; i < tagValues.Count; i++)
            {
                var tag = tagValues[i] as Tag;
                if (tag == null)
                {
                    continue;
                }

                if (tag.Type == TagType.Start)
                {
                    startCounts[tag.Anchor] = startCounts.TryGetValue(tag.Anchor, out var count) ? count + 1 : 1;
                }
                else if (tag.Type == TagType.End)
                {
                    endCounts[tag.Anchor] = endCounts.TryGetValue(tag.Anchor, out var count) ? count + 1 : 1;
                }
            }

            var candidates = new HashSet<int>();
            foreach (var pair in startCounts)
            {
                if (pair.Value == 1 && endCounts.TryGetValue(pair.Key, out var endCount) && endCount == 1)
                {
                    candidates.Add(pair.Key);
                }
            }

            if (candidates.Count == 0)
            {
                return candidates;
            }

            var verified = new HashSet<int>();
            var stack = new Stack<int>();
            for (var i = 0; i < tagValues.Count; i++)
            {
                var tag = tagValues[i] as Tag;
                if (tag == null || !candidates.Contains(tag.Anchor))
                {
                    continue;
                }

                if (tag.Type == TagType.Start)
                {
                    stack.Push(tag.Anchor);
                }
                else if (tag.Type == TagType.End)
                {
                    if (stack.Count > 0 && stack.Peek() == tag.Anchor)
                    {
                        stack.Pop();
                        verified.Add(tag.Anchor);
                    }
                    else
                    {
                        return new HashSet<int>();
                    }
                }
            }

            return stack.Count == 0 ? verified : new HashSet<int>();
        }

        private static string ComputeTagSignature(IList<object> tagValues, HashSet<int> pairedAnchors)
        {
            if (tagValues == null || tagValues.Count == 0)
            {
                return string.Empty;
            }

            var anchorOrdinals = new Dictionary<int, int>();
            var builder = new StringBuilder();
            for (var i = 0; i < tagValues.Count; i++)
            {
                if (i > 0)
                {
                    builder.Append('|');
                }

                var tag = tagValues[i] as Tag;
                if (tag == null)
                {
                    builder.Append("Opaque");
                    continue;
                }

                if (!anchorOrdinals.TryGetValue(tag.Anchor, out var ordinal))
                {
                    ordinal = anchorOrdinals.Count + 1;
                    anchorOrdinals[tag.Anchor] = ordinal;
                }

                builder.Append(tag.Type.ToString());
                builder.Append(':');
                builder.Append(ordinal.ToString(CultureInfo.InvariantCulture));
                builder.Append(pairedAnchors.Contains(tag.Anchor) ? ":P" : ":U");
            }

            return builder.ToString();
        }

        private static bool MatchesAt(string source, int index, string marker)
        {
            return index >= 0
                && index + marker.Length <= source.Length
                && string.Compare(source, index, marker, 0, marker.Length, StringComparison.Ordinal) == 0;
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

            var materialized = new List<TaggedTextElement>();
            var hasTags = false;
            foreach (var element in elements)
            {
                if (element == null)
                {
                    continue;
                }

                materialized.Add(element);
                if (element.IsTag)
                {
                    hasTags = true;
                }
            }

            var builder = new StringBuilder();
            var tagValues = new List<object>();

            for (var i = 0; i < materialized.Count; i++)
            {
                var element = materialized[i];
                if (element.IsTag)
                {
                    tagValues.Add(element.TagValue);
                    var placeholder = OpenMarker + BuildToken(tagValues.Count) + CloseMarker;
                    builder.Append(placeholder);
                }
                else if (!string.IsNullOrEmpty(element.Text))
                {
                    builder.Append(hasTags ? EscapeLiteralMarkers(element.Text) : element.Text);
                }
            }

            return new EncodedSegment(builder.ToString(), tagValues);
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
            return int.TryParse(numberPart, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
                ? value
                : -1;
        }

        private static string EscapeLiteralMarkers(string text)
        {
            if (text.IndexOf(OpenMarker, StringComparison.Ordinal) < 0 &&
                text.IndexOf(CloseMarker, StringComparison.Ordinal) < 0)
            {
                return text;
            }

            return text
                .Replace(OpenMarker, OpenMarker + OpenMarker)
                .Replace(CloseMarker, CloseMarker + CloseMarker);
        }
    }
}
