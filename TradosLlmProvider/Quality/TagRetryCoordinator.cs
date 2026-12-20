using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TradosLlmProvider.Quality
{
    public static class TagRetryCoordinator
    {
        public const string TagPreservationSystemInstruction =
            "The text contains inline tag placeholders in the form \u27E6TAG_0001\u27E7, \u27E6TAG_0002\u27E7, etc. Preserve every \u27E6TAG_XXXX\u27E7 placeholder verbatim without altering, translating, duplicating, or omitting any placeholder. You may reorder placeholders if required by target-language grammar while keeping paired opening and closing tags properly nested.";

        public const string TagRetrySystemInstruction =
            "The previous response corrupted one or more \u27E6TAG_XXXX\u27E7 placeholders. Translate the text again and include every \u27E6TAG_XXXX\u27E7 placeholder verbatim and exactly once, keeping paired opening and closing tags properly nested.";

        public static string AppendTagInstruction(string baseSystemPrompt, bool hasTags, int attempt)
        {
            var prompt = baseSystemPrompt ?? string.Empty;
            if (!hasTags)
            {
                return prompt;
            }

            var instruction = attempt > 0
                ? TagPreservationSystemInstruction + "\n" + TagRetrySystemInstruction
                : TagPreservationSystemInstruction;

            return string.IsNullOrWhiteSpace(prompt)
                ? instruction
                : prompt + "\n\n" + instruction;
        }

        public static Task<IReadOnlyList<TaggedTextElement>> TranslateAsync(
            EncodedSegment encodedSegment,
            Func<string, CancellationToken, Task<string>> translate,
            CancellationToken cancellationToken)
        {
            if (translate == null)
            {
                throw new ArgumentNullException(nameof(translate));
            }

            return TranslateAsync(
                encodedSegment,
                (text, attempt, ct) => translate(text, ct),
                null,
                cancellationToken);
        }

        public static async Task<IReadOnlyList<TaggedTextElement>> TranslateAsync(
            EncodedSegment encodedSegment,
            Func<string, int, CancellationToken, Task<string>> translate,
            string sourceTextForCleaning,
            CancellationToken cancellationToken)
        {
            if (encodedSegment == null)
            {
                throw new ArgumentNullException(nameof(encodedSegment));
            }

            if (translate == null)
            {
                throw new ArgumentNullException(nameof(translate));
            }

            TagIntegrityException lastException = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var translated = await translate(encodedSegment.Text, attempt, cancellationToken).ConfigureAwait(false);
                var cleaned = TranslationOutputCleaner.Clean(translated, sourceTextForCleaning);
                try
                {
                    return encodedSegment.Restore(cleaned);
                }
                catch (TagIntegrityException ex)
                {
                    lastException = ex;
                }
            }

            throw lastException ?? new TagIntegrityException("Çeviri yanıtındaki tag bütünlüğü doğrulanamadı.");
        }
    }
}
