using System;
using System.Globalization;
using System.Text.RegularExpressions;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.Clients
{
    public static class ProviderErrorDescriber
    {
        private static readonly Regex StatusPattern = new Regex(@"HTTP\s+([0-9]{3})", RegexOptions.CultureInvariant);
        private static readonly Regex UrlPattern = new Regex(@"https?://[^\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static string Describe(LlmProviderKind kind, string rawMessage)
        {
            return Describe(kind, rawMessage, ProviderSettings.DefaultUiLanguage, null, null);
        }

        public static string Describe(LlmProviderKind kind, string rawMessage, string uiLanguage)
        {
            return Describe(kind, rawMessage, uiLanguage, null, null);
        }

        public static string Describe(
            LlmProviderKind kind,
            string rawMessage,
            string uiLanguage = ProviderSettings.DefaultUiLanguage,
            string endpoint = null,
            string secretToScrub = null)
        {
            return DescribeCore(kind, rawMessage, uiLanguage, endpoint, secretToScrub, includeRawDetails: true);
        }

        internal static string DescribeForLiveTranslation(
            LlmProviderKind kind,
            string rawMessage,
            string uiLanguage,
            string endpoint,
            string secretToScrub = null)
        {
            return DescribeCore(kind, rawMessage, uiLanguage, endpoint, secretToScrub, includeRawDetails: false);
        }

        internal static bool TryDescribeNonHttpError(
            LlmProviderKind kind,
            string rawMessage,
            string uiLanguage,
            string secretToScrub,
            out string description)
        {
            var raw = rawMessage ?? string.Empty;
            if (StatusPattern.IsMatch(raw))
            {
                description = null;
                return false;
            }

            var isEnglish = LocalizationCatalog.NormalizeLanguage(uiLanguage) == ProviderSettings.EnglishUiLanguage;
            var name = LlmProviderDefaults.GetDisplayName(kind, uiLanguage);
            if (!TryGetNonHttpErrorBaseText(raw, name, isEnglish, out var baseText))
            {
                description = null;
                return false;
            }

            description = baseText + (isEnglish ? " Details: " : " Ayrıntı: ") + ErrorSanitizer.Sanitize(raw, secretToScrub, 240);
            return true;
        }

        private static bool TryGetNonHttpErrorBaseText(
            string raw,
            string name,
            bool isEnglish,
            out string baseText)
        {
            bool Contains(string value)
            {
                return raw.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            if (Contains("TAG_INTEGRITY") ||
                (Contains("tag") &&
                 (Contains("placeholder") ||
                  Contains("yer tutucu") ||
                  Contains("etiket") ||
                  Contains("integrity") ||
                  Contains("bütünlü") ||
                  Contains("çifti"))))
            {
                baseText = isEnglish
                    ? "The model failed to preserve inline tags after retry."
                    : "Model yeniden denemeye rağmen satır içi etiketleri koruyamadı.";
                return true;
            }

            var isConnectionRefused = Contains("connection refused") || Contains("actively refused");
            if ((!isConnectionRefused && Contains("refused")) ||
                Contains("stop_reason: refusal") ||
                Contains("finish_reason: content_filter"))
            {
                baseText = isEnglish
                    ? name + " refused to translate this segment due to content policy."
                    : name + " içerik politikası nedeniyle bu segmenti çevirmeyi reddetti.";
                return true;
            }

            if (Contains("truncated") ||
                Contains("status: incomplete") ||
                Contains("stop_reason: max_tokens") ||
                Contains("finish_reason: length"))
            {
                baseText = isEnglish
                    ? name + " response was cut off at the token limit. Increase Max Tokens in settings."
                    : name + " yanıtı token sınırında kesildi. Ayarlardan Maksimum Token değerini artırın.";
                return true;
            }

            if (Contains("exceeded maximum allowed size"))
            {
                baseText = isEnglish
                    ? name + " response exceeded the maximum allowed size (4 MB)."
                    : name + " yanıtı izin verilen maksimum boyutu (4 MB) aştı.";
                return true;
            }

            if (Contains("empty response") || Contains("did not contain"))
            {
                baseText = isEnglish
                    ? name + " returned an empty translation response."
                    : name + " boş bir çeviri yanıtı döndürdü.";
                return true;
            }

            if (Contains("response failed") ||
                Contains("invalid JSON") ||
                Contains("could not be parsed"))
            {
                baseText = isEnglish
                    ? name + " returned a failed or invalid translation response."
                    : name + " başarısız veya geçersiz bir çeviri yanıtı döndürdü.";
                return true;
            }

            baseText = null;
            return false;
        }

        private static string DescribeCore(
            LlmProviderKind kind,
            string rawMessage,
            string uiLanguage,
            string endpoint,
            string secretToScrub,
            bool includeRawDetails)
        {
            var isEnglish = LocalizationCatalog.NormalizeLanguage(uiLanguage) == ProviderSettings.EnglishUiLanguage;
            var name = LlmProviderDefaults.GetDisplayName(kind, uiLanguage);
            var raw = rawMessage ?? string.Empty;
            var match = StatusPattern.Match(raw);

            string AppendDetails(string baseText)
            {
                if (!includeRawDetails)
                {
                    return baseText;
                }

                return baseText + (isEnglish ? " Details: " : " Ayrıntı: ") + ErrorSanitizer.Sanitize(raw, secretToScrub, 240);
            }

            if (!match.Success ||
                !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var status))
            {
                if (TryGetNonHttpErrorBaseText(raw, name, isEnglish, out var nonHttpBase))
                {
                    return AppendDetails(nonHttpBase);
                }

                if (kind == LlmProviderKind.Custom)
                {
                    if (IsLoopbackCustomEndpoint(endpoint, raw))
                    {
                        var baseLocal = isEnglish
                            ? "Could not reach the local server. Check that LM Studio or Ollama is running and the base URL is correct."
                            : "Yerel sunucuya ulaşılamadı. LM Studio veya Ollama'nın çalıştığını ve base URL'nin doğru olduğunu kontrol edin.";
                        return AppendDetails(baseLocal);
                    }

                    var baseRemote = isEnglish
                        ? "Could not reach the custom endpoint. Check your internet connection, proxy/firewall settings, and base URL."
                        : "Özel endpoint'e ulaşılamadı. İnternet bağlantınızı, proxy/güvenlik duvarı ayarlarınızı ve base URL'yi kontrol edin.";
                    return AppendDetails(baseRemote);
                }

                var baseHosted = isEnglish
                    ? "Could not reach " + name + ". Check your internet connection, proxy/firewall settings, and base URL."
                    : name + " servisine ulaşılamadı. İnternet bağlantınızı, proxy/güvenlik duvarı ayarlarınızı ve base URL'yi kontrol edin.";
                return AppendDetails(baseHosted);
            }

            switch (status)
            {
                case 400:
                    var supportsTemperature = LlmProviderDefaults.For(kind).SupportsTemperature;
                    var base400 = supportsTemperature
                        ? (isEnglish
                            ? name + " rejected the request (400). The model name, max tokens, or temperature may be invalid for this model."
                            : name + " isteği reddetti (400). Model adı, maksimum token veya sıcaklık bu model için geçersiz olabilir.")
                        : (isEnglish
                            ? name + " rejected the request (400). The model name or max tokens may be invalid for this model."
                            : name + " isteği reddetti (400). Model adı veya maksimum token bu model için geçersiz olabilir.");
                    return AppendDetails(base400);
                case 401:
                    return isEnglish
                        ? name + " rejected the API key (401). Check that the key was copied without missing or extra characters."
                        : name + " API anahtarını reddetti (401). Anahtarı kopyalarken eksik veya fazla karakter olmadığını kontrol edin.";
                case 402:
                    return isEnglish
                        ? name + " account has insufficient balance (402). Check your billing balance in the provider dashboard."
                        : name + " hesabında yeterli bakiye yok (402). Sağlayıcı panelinden bakiyenizi kontrol edin.";
                case 403:
                    return isEnglish
                        ? name + " denied access (403). Your key may lack permission for this model or region."
                        : name + " erişimi engelledi (403). Anahtarın bu modele veya bölgeye yetkisi olmayabilir.";
                case 404:
                    return isEnglish
                        ? name + " endpoint or model was not found (404). Check the base URL and model name."
                        : name + " endpoint'i veya model bulunamadı (404). Base URL'yi ve model adını kontrol edin.";
                case 429:
                    return isEnglish
                        ? name + " rate limit or quota exceeded (429). Wait a few seconds and retry, or check your account quota limits."
                        : name + " hız sınırı veya kota aşıldı (429). Birkaç saniye bekleyip tekrar deneyin ya da hesabınızın kota limitlerini kontrol edin.";
                case 529:
                    return isEnglish
                        ? name + " is currently overloaded (529). This is temporary; please try again shortly."
                        : name + " şu anda aşırı yüklü (529). Bu geçici bir durumdur, biraz sonra tekrar deneyin.";
            }

            if (status >= 500)
            {
                return isEnglish
                    ? name + " encountered a temporary server error (" + status + "). Please try again shortly."
                    : name + " tarafında geçici bir sunucu hatası oluştu (" + status + "). Biraz sonra tekrar deneyin.";
            }

            var baseOther = isEnglish
                ? name + " rejected the request (" + status + ")."
                : name + " isteği reddetti (" + status + ").";
            return AppendDetails(baseOther);
        }

        private static bool IsLoopbackCustomEndpoint(string endpoint, string rawMessage)
        {
            if (!string.IsNullOrWhiteSpace(endpoint) &&
                Uri.TryCreate(endpoint, UriKind.Absolute, out var endpointUri))
            {
                return ProviderSettings.IsStrictLoopback(endpointUri);
            }

            var urlMatch = UrlPattern.Match(rawMessage ?? string.Empty);
            if (urlMatch.Success &&
                Uri.TryCreate(urlMatch.Value.TrimEnd('.', ',', ';', ')'), UriKind.Absolute, out var messageUri))
            {
                return ProviderSettings.IsStrictLoopback(messageUri);
            }

            return true;
        }
    }
}
