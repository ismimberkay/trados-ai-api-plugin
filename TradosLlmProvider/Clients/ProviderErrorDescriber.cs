using System.Text.RegularExpressions;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;

namespace TradosLlmProvider.Clients
{
    public static class ProviderErrorDescriber
    {
        private static readonly Regex StatusPattern = new Regex(@"HTTP\s+(\d{3})", RegexOptions.CultureInvariant);

        public static string Describe(LlmProviderKind kind, string rawMessage)
        {
            return Describe(kind, rawMessage, ProviderSettings.DefaultUiLanguage);
        }

        public static string Describe(LlmProviderKind kind, string rawMessage, string uiLanguage)
        {
            var isEnglish = UiLocalization.NormalizeLanguage(uiLanguage) == ProviderSettings.EnglishUiLanguage;
            var name = LlmProviderDefaults.For(kind).DisplayName;
            var message = rawMessage ?? string.Empty;
            var match = StatusPattern.Match(message);

            if (!match.Success)
            {
                if (kind == LlmProviderKind.Custom)
                {
                    return isEnglish
                        ? "Could not reach the local server. Check that LM Studio or Ollama is running and the base URL is correct. Details: " + message
                        : "Yerel sunucuya ulaşılamadı. LM Studio veya Ollama'nın çalıştığını ve base URL'nin doğru olduğunu kontrol edin. Ayrıntı: " + message;
                }

                return isEnglish
                    ? "Could not reach " + name + ". Check your internet connection, proxy/firewall settings, and base URL. Details: " + message
                    : name + " servisine ulaşılamadı. İnternet bağlantınızı, proxy/güvenlik duvarı ayarlarınızı ve base URL'yi kontrol edin. Ayrıntı: " + message;
            }

            var status = int.Parse(match.Groups[1].Value);
            switch (status)
            {
                case 400:
                    return isEnglish
                        ? name + " rejected the request (400). The model name, max tokens, or temperature may be invalid for this model. Details: " + message
                        : name + " isteği reddetti (400). Model adı, max tokens veya temperature bu model için geçersiz olabilir. Ayrıntı: " + message;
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

            return isEnglish
                ? name + " rejected the request (" + status + "). Details: " + message
                : name + " isteği reddetti (" + status + "). Ayrıntı: " + message;
        }
    }
}
