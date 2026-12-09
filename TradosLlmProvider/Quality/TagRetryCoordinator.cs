using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TradosLlmProvider.Quality
{
    public static class TagRetryCoordinator
    {
        public static async Task<IReadOnlyList<TaggedTextElement>> TranslateAsync(
            EncodedSegment encodedSegment,
            Func<string, CancellationToken, Task<string>> translate,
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
                var prompt = attempt == 0
                    ? encodedSegment.Text
                    : "Önceki yanıt tag yer tutucularını bozdu. Aşağıdaki metni yeniden çevir. Tüm ⟦TAG_XXXX⟧ yer tutucularını eksiksiz ve aynı sırada döndür:\n" + encodedSegment.Text;

                var translated = await translate(prompt, cancellationToken).ConfigureAwait(false);
                var cleaned = TranslationOutputCleaner.Clean(translated);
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
