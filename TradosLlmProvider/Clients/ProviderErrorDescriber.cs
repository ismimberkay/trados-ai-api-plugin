using System.Text.RegularExpressions;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.Clients
{
    public static class ProviderErrorDescriber
    {
        private static readonly Regex StatusPattern = new Regex(@"HTTP\s+(\d{3})", RegexOptions.CultureInvariant);

        public static string Describe(LlmProviderKind kind, string rawMessage)
        {
            var name = LlmProviderDefaults.For(kind).DisplayName;
            var message = rawMessage ?? string.Empty;
            var match = StatusPattern.Match(message);

            if (!match.Success)
            {
                if (kind == LlmProviderKind.Custom)
                {
                    return "Yerel sunucuya ulaşılamadı. LM Studio veya Ollama'nın çalıştığını ve base URL'nin doğru olduğunu kontrol edin. Ayrıntı: " + message;
                }

                return name + " servisine ulaşılamadı. İnternet bağlantınızı, proxy/güvenlik duvarı ayarlarınızı ve base URL'yi kontrol edin. Ayrıntı: " + message;
            }

            var status = int.Parse(match.Groups[1].Value);
            switch (status)
            {
                case 400:
                    return name + " isteği reddetti (400). Model adı, max tokens veya temperature bu model için geçersiz olabilir. Ayrıntı: " + message;
                case 401:
                    return name + " API anahtarını reddetti (401). Anahtarı kopyalarken eksik veya fazla karakter olmadığını kontrol edin.";
                case 402:
                    return name + " hesabında yeterli bakiye yok (402). Sağlayıcı panelinden bakiyenizi kontrol edin.";
                case 403:
                    return name + " erişimi engelledi (403). Anahtarın bu modele veya bölgeye yetkisi olmayabilir.";
                case 404:
                    return name + " endpoint'i veya model bulunamadı (404). Base URL'yi ve model adını kontrol edin.";
                case 429:
                    return name + " hız sınırı veya kota aşıldı (429). Birkaç saniye bekleyip tekrar deneyin ya da hesabınızın kota limitlerini kontrol edin.";
                case 529:
                    return name + " şu anda aşırı yüklü (529). Bu geçici bir durumdur, biraz sonra tekrar deneyin.";
            }

            if (status >= 500)
            {
                return name + " tarafında geçici bir sunucu hatası oluştu (" + status + "). Biraz sonra tekrar deneyin.";
            }

            return name + " isteği reddetti (" + status + "). Ayrıntı: " + message;
        }
    }
}
