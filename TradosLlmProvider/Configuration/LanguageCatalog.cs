using System;
using System.Collections.Generic;
using System.Globalization;

namespace TradosLlmProvider.Configuration
{
    public static class LanguageCatalog
    {
        public static readonly IReadOnlyList<string> DefaultLanguages = new[]
        {
            "Turkish",
            "English",
            "Chinese (Simplified)",
            "Chinese (Traditional)",
            "German",
            "French",
            "Spanish",
            "Russian",
            "Arabic",
            "Japanese",
            "Korean",
            "Italian"
        };

        private static readonly IReadOnlyDictionary<string, string> ShortCodes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Turkish"] = "TR",
            ["English"] = "EN",
            ["Chinese (Simplified)"] = "ZH",
            ["Chinese (Traditional)"] = "ZH-TW",
            ["Chinese"] = "ZH",
            ["German"] = "DE",
            ["French"] = "FR",
            ["Spanish"] = "ES",
            ["Russian"] = "RU",
            ["Arabic"] = "AR",
            ["Japanese"] = "JA",
            ["Korean"] = "KO",
            ["Italian"] = "IT"
        };

        public static string FormatShortCode(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                return string.Empty;
            }

            var trimmed = language.Trim();
            return ShortCodes.TryGetValue(trimmed, out var code) ? code : trimmed;
        }
    }

    internal static class LocalizationCatalog
    {
        private static readonly IReadOnlyDictionary<string, string> Turkish = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WindowTitle"] = "Trados LLM Provider - Ayarlar",
            ["UiLanguageLabel"] = "Arayüz Dili",
            ["TabConnection"] = "Bağlantı",
            ["TabLanguagePrompt"] = "Dil & Prompt",
            ["TabQuality"] = "Kalite",

            ["CardProvider"] = "SAĞLAYICI",
            ["ProviderCustom"] = "Özel (OpenAI uyumlu)",
            ["ProviderHint"] = "Sağlayıcı değiştirildiğinde base URL ve model listesi o sağlayıcının varsayılanlarıyla güncellenir. Her sağlayıcının API anahtarı ayrı ve şifreli saklanır.",

            ["CardApiKey"] = "API ANAHTARI",
            ["ApiKeyOptionalHint"] = "Yerel sunucular (LM Studio, Ollama) genellikle anahtar istemez. Sunucunuz anahtar bekliyorsa yine de girebilirsiniz.",
            ["LabelApiKey"] = "API Anahtarı",
            ["ButtonShow"] = "Göster",
            ["ButtonHide"] = "Gizle",
            ["ToggleApiKeyAccessibleNameShow"] = "API anahtarını göster",
            ["ToggleApiKeyAccessibleNameHide"] = "API anahtarını gizle",

            ["CardConnection"] = "BAĞLANTI AYARLARI",
            ["LabelModel"] = "Model",
            ["LabelBaseUrl"] = "Base URL",

            ["CardParameters"] = "PARAMETRELER",
            ["LabelTemperature"] = "Sıcaklık",
            ["TemperatureUnsupportedHint"] = "Bu sağlayıcıda temperature parametresi API isteklerine dahil edilmez.",
            ["LabelMaxTokens"] = "Maksimum Token",
            ["LabelTimeout"] = "Zaman Aşımı (sn)",
            ["CheckDisableThinking"] = "Thinking modunu devre dışı bırak (çeviri için önerilir)",

            ["CardLanguages"] = "ÇEVİRİ DİLLERİ",
            ["LabelSourceLanguage"] = "Kaynak Dil",
            ["LabelTargetLanguage"] = "Hedef Dil",
            ["ButtonSwapLanguages"] = "⇄ Değiştir",
            ["SwapLanguagesAccessibleName"] = "Kaynak ve hedef dilleri değiştir",
            ["AutoLanguageOption"] = "Otomatik (Trados proje dili)",
            ["LanguagesHint"] = "Otomatik seçiliyken Trados projesinin dil çifti kullanılır. İsterseniz listeden bir dil seçebilir veya özel bir dil/lehçe yazabilirsiniz.",

            ["CardPrompt"] = "PROMPT ŞABLONU",
            ["LabelPromptPreset"] = "Hazır Profil",
            ["ButtonResetPrompt"] = "Varsayılana sıfırla",
            ["PromptVariablesHint"] = "Değişkenler: {sourceLang} kaynak dil, {targetLang} hedef dil, {text} çevrilecek metin, {context} komşu segmentler (Bağlam segment sayısı 0 ise boş), {glossary} kaynak metinde geçen terimler.",

            ["PresetGeneral"] = "Genel / Dengeli",
            ["PresetFormal"] = "Resmi & Kurumsal",
            ["PresetTechnical"] = "Teknik",
            ["PresetAcademic"] = "Akademik",
            ["PresetLocalization"] = "Yerelleştirme / Doğal",
            ["PresetCustom"] = "Özel",

            ["CardQuality"] = "KALİTE",
            ["LabelGlossary"] = "Terim listesi (her satır kaynak=hedef)",
            ["ButtonImportGlossary"] = "Dosyadan Yükle...",
            ["GlossaryFileFilter"] = "Terimce Dosyaları (*.txt;*.csv;*.tsv)|*.txt;*.csv;*.tsv|Tüm Dosyalar (*.*)|*.*",
            ["GlossaryImportSummary"] = "{0} terim eklendi ({1} yinelenen atlandı).",
            ["GlossaryImportEmpty"] = "Dosyada geçerli terim bulunamadı.",
            ["GlossaryImportFailed"] = "Terimce dosyası okunamadı: {0}",
            ["LabelContextSegments"] = "Bağlam segmenti",
            ["ContextSegmentsHint"] = "Önceki ve sonraki kaç segmentin bağlam olarak gönderileceği. Yalnızca toplu çeviri (Pre-translate, Batch Translate) sırasında kullanılabilir; editörde tek segment çevirirken Studio komşu segmentleri sağlamaz.",
            ["CheckEnableCache"] = "Bellek içi önbelleği kullan (aynı segment, dil çifti, model ve prompt için)",
            ["CheckEnableBatch"] = "Batch modu: birden çok segmenti tek istekte gönder (yalnızca tag içermeyen segmentlerde)",
            ["LabelBatchSize"] = "Batch boyutu",
            ["BatchHint"] = "Batch daha az istek ve daha düşük maliyet sağlar; dönen segment sayısı uyuşmazsa otomatik olarak tekil segment çevirisine geçilir.",

            ["PrivacyNotice"] = "Gizlilik: Çevrilen segmentler {0} servisine gönderilir. Gizli veya kişisel veri içeren projelerde sağlayıcının gizlilik politikasını ve veri işleme koşullarını inceleyin.",

            ["ButtonTestConnection"] = "Bağlantıyı Test Et",
            ["ButtonCancel"] = "İptal",
            ["ButtonSave"] = "Kaydet",

            ["ValidationFixBeforeSave"] = "Kaydetmeden önce işaretli alanları düzeltin.",
            ["ValidationSummarySingle"] = "Doğrulama hatası: {0}",
            ["ValidationSummaryMultiple"] = "{0} doğrulama hatası var. İlk hata: {1}",
            ["TestInvalidFields"] = "Test için API anahtarı, base URL, model, maksimum token, sıcaklık ve zaman aşımı alanları geçerli olmalıdır.",
            ["TestInProgress"] = "Bağlantı test ediliyor...",
            ["TestSuccess"] = "{0} bağlantısı başarılı ({1}).",
            ["TestTimeout"] = "İstek zaman aşımına uğradı. Ağ bağlantınızı ve base URL'yi kontrol edin.",
            ["TestUnexpectedError"] = "Beklenmeyen hata: {0}",

            ["CardProfileExamples"] = "PROFİL ÖRNEKLERİ VE CANLI TEST",
            ["LabelStaticExampleSource"] = "Örnek cümle:",
            ["LabelLiveTestInput"] = "Test cümlesi",
            ["ButtonTestActiveProfile"] = "Seçili Profili Test Et",
            ["ButtonCompareFourProfiles"] = "4 Profili Test Et",
            ["ProfileTestEmptyInput"] = "Test etmek için bir cümle girin.",
            ["ProfileTestInvalidConnection"] = "Profil testi için bağlantı ayarları (API anahtarı, base URL, model, maksimum token, sıcaklık ve zaman aşımı) geçerli olmalıdır.",
            ["ProfileTestInvalidPrompt"] = "Seçili profil testi için prompt şablonu {text} değişkenini içermelidir.",
            ["ProfileTestRunningSingle"] = "Seçili profil test ediliyor ({0} → {1})...",
            ["ProfileTestRunningCompare"] = "4 profil karşılaştırılıyor ({0}/{1})...",
            ["ProfileTestActiveResultHeader"] = "Seçili profil sonucu ({0} → {1}):",
            ["ProfileTestCompareResultHeader"] = "4 profil canlı karşılaştırma ({0} → {1}):",

            ["ErrorApiKeyRequired"] = "API anahtarı boş bırakılamaz.",
            ["ErrorEndpointInvalid"] = "Geçerli bir URL girin.",
            ["ErrorEndpointCustomScheme"] = "Özel endpoint HTTP veya HTTPS kullanmalıdır.",
            ["ErrorEndpointHttpsRequired"] = "Barındırılan sağlayıcı URL'si HTTPS kullanmalıdır.",
            ["ErrorEndpointQueryNotSupported"] = "Uç nokta URL'si sorgu parametresi (?...) veya parça (#...) içeremez.",
            ["ErrorModelRequired"] = "Model adı boş bırakılamaz.",
            ["ErrorTimeoutRange"] = "Zaman aşımı 5 ile 600 saniye arasında olmalıdır.",
            ["ErrorTimeoutInteger"] = "Zaman aşımı bir tam sayı olmalıdır.",
            ["ErrorTemperatureRange"] = "Sıcaklık 0 ile 2 arasında olmalıdır.",
            ["ErrorMaxTokensRange"] = "Maksimum Token 1 ile 393216 arasında olmalıdır.",
            ["ErrorMaxTokensRangeOpenAi"] = "OpenAI için Maksimum Token 16 ile 393216 arasında olmalıdır.",
            ["ErrorMaxTokensInteger"] = "Maksimum Token bir tam sayı olmalıdır.",
            ["ErrorPromptMissingText"] = "Prompt şablonu {text} değişkenini içermelidir.",
            ["ErrorBatchSizeRange"] = "Batch boyutu 2 ile 50 arasında olmalıdır.",
            ["ErrorBatchSizeInteger"] = "Batch boyutu 2 ile 50 arasında bir tam sayı olmalıdır.",
            ["ErrorContextCountRange"] = "Bağlam segment sayısı 0 ile 10 arasında olmalıdır.",
            ["ErrorApiKeyInvalidChars"] = "API anahtarı satır sonu veya geçersiz kontrol karakterleri içeremez.",
            ["RibbonToggleEnabledTooltip"] = "Trados LLM Provider çevirisi etkin. Duraklatmak için tıklayın.",
            ["RibbonToggleDisabledTooltip"] = "Trados LLM Provider çevirisi duraklatıldı (API çağrısı yapılmaz). Devam etmek için tıklayın.",
            ["RibbonRetranslateText"] = "Yeniden Çevir",
            ["RibbonRetranslateTooltip"] = "Önbelleği atla ve etkin segment için yeni bir LLM çevirisi iste.",
            ["ProviderTypeDescription"] = "Segmentleri DeepSeek, OpenAI, Claude veya özel bir OpenAI uyumlu API kullanarak çevirir.",
            ["StatusReady"] = "Hazır",
            ["StatusApiKeyMissing"] = "{0} API anahtarı yapılandırılmadı.",
            ["StatusCustomEndpointUntrusted"] = "Özel uç nokta yerel olarak onaylanmadı. İnceleyip kaydetmek için sağlayıcı ayarlarını açın.",
            ["InstallHealthWarning"] = "Birden fazla veya eski eklenti kurulum klasörü algılandı ({0}). Temiz yükseltme için Trados Studio'yu kapatıp InstallOrUpdate.cmd betiğini çalıştırın veya eski Unpacked klasörlerini silin.",
            ["ButtonRefreshModels"] = "Yenile",
            ["ModelsRefreshAccessibleName"] = "Sağlayıcıdan kullanılabilir modelleri yenile",
            ["ModelsRefreshing"] = "Modeller alınıyor...",
            ["ModelsRefreshedCount"] = "{0} model yüklendi.",
            ["ModelsRefreshFailed"] = "Model listesi alınamadı: {0}"
        };

        private static readonly IReadOnlyDictionary<string, string> English = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["WindowTitle"] = "Trados LLM Provider - Settings",
            ["UiLanguageLabel"] = "UI Language",
            ["TabConnection"] = "Connection",
            ["TabLanguagePrompt"] = "Language & Prompt",
            ["TabQuality"] = "Quality",

            ["CardProvider"] = "PROVIDER",
            ["ProviderCustom"] = "Custom (OpenAI-compatible)",
            ["ProviderHint"] = "Switching providers updates the base URL and suggested models to that provider's defaults. Each provider's API key is stored separately and encrypted.",

            ["CardApiKey"] = "API KEY",
            ["ApiKeyOptionalHint"] = "Local servers (LM Studio, Ollama) usually do not require a key. You can still enter one if your server expects authentication.",
            ["LabelApiKey"] = "API Key",
            ["ButtonShow"] = "Show",
            ["ButtonHide"] = "Hide",
            ["ToggleApiKeyAccessibleNameShow"] = "Show API key",
            ["ToggleApiKeyAccessibleNameHide"] = "Hide API key",

            ["CardConnection"] = "CONNECTION SETTINGS",
            ["LabelModel"] = "Model",
            ["LabelBaseUrl"] = "Base URL",

            ["CardParameters"] = "PARAMETERS",
            ["LabelTemperature"] = "Temperature",
            ["TemperatureUnsupportedHint"] = "Temperature is omitted from API requests for this provider.",
            ["LabelMaxTokens"] = "Max Tokens",
            ["LabelTimeout"] = "Timeout (sec)",
            ["CheckDisableThinking"] = "Disable thinking mode (recommended for translation)",

            ["CardLanguages"] = "TRANSLATION LANGUAGES",
            ["LabelSourceLanguage"] = "Source Language",
            ["LabelTargetLanguage"] = "Target Language",
            ["ButtonSwapLanguages"] = "⇄ Swap",
            ["SwapLanguagesAccessibleName"] = "Swap source and target languages",
            ["AutoLanguageOption"] = "Auto (Trados project language)",
            ["LanguagesHint"] = "When set to Auto, the active Trados project language pair is used. You can pick any language from the list or type a custom language/dialect.",

            ["CardPrompt"] = "PROMPT TEMPLATE",
            ["LabelPromptPreset"] = "Preset",
            ["ButtonResetPrompt"] = "Reset to default",
            ["PromptVariablesHint"] = "Variables: {sourceLang} source language, {targetLang} target language, {text} text to translate, {context} neighboring segments (empty if Context segments is 0), {glossary} matching terms from the glossary.",

            ["PresetGeneral"] = "General / Balanced",
            ["PresetFormal"] = "Formal & Corporate",
            ["PresetTechnical"] = "Technical",
            ["PresetAcademic"] = "Academic",
            ["PresetLocalization"] = "Localization / Natural",
            ["PresetCustom"] = "Custom",

            ["CardQuality"] = "QUALITY",
            ["LabelGlossary"] = "Glossary (one source=target per line)",
            ["ButtonImportGlossary"] = "Import File...",
            ["GlossaryFileFilter"] = "Glossary Files (*.txt;*.csv;*.tsv)|*.txt;*.csv;*.tsv|All Files (*.*)|*.*",
            ["GlossaryImportSummary"] = "Imported {0} term(s) ({1} duplicate(s) skipped).",
            ["GlossaryImportEmpty"] = "No valid glossary terms were found in the file.",
            ["GlossaryImportFailed"] = "Failed to read glossary file: {0}",
            ["LabelContextSegments"] = "Context segments",
            ["ContextSegmentsHint"] = "How many previous and next segments to send as context. Only available during batch translation (Pre-translate, Batch Translate); Studio does not provide neighboring segments for single-segment editor lookups.",
            ["CheckEnableCache"] = "Use in-memory cache (for identical segment, language pair, model, and prompt)",
            ["CheckEnableBatch"] = "Batch mode: send multiple segments in a single request (plain-text segments only)",
            ["LabelBatchSize"] = "Batch size",
            ["BatchHint"] = "Batching reduces requests and cost; if the returned segment count mismatches, translation automatically falls back to single-segment mode.",

            ["PrivacyNotice"] = "Privacy: Translated segments are sent to {0}. Review the provider's privacy policy and data processing terms before using it on confidential or personal data.",

            ["ButtonTestConnection"] = "Test Connection",
            ["ButtonCancel"] = "Cancel",
            ["ButtonSave"] = "Save",

            ["ValidationFixBeforeSave"] = "Fix the highlighted fields before saving.",
            ["ValidationSummarySingle"] = "Validation error: {0}",
            ["ValidationSummaryMultiple"] = "{0} validation errors. First error: {1}",
            ["TestInvalidFields"] = "API key, base URL, model, max tokens, temperature, and timeout must be valid before testing.",
            ["TestInProgress"] = "Testing connection...",
            ["TestSuccess"] = "{0} connection succeeded ({1}).",
            ["TestTimeout"] = "Request timed out. Check your network connection and base URL.",
            ["TestUnexpectedError"] = "Unexpected error: {0}",

            ["CardProfileExamples"] = "PROFILE EXAMPLES & LIVE PROFILE TEST",
            ["LabelStaticExampleSource"] = "Sample sentence:",
            ["LabelLiveTestInput"] = "Test sentence",
            ["ButtonTestActiveProfile"] = "Test Active",
            ["ButtonCompareFourProfiles"] = "Compare 4 Profiles",
            ["ProfileTestEmptyInput"] = "Enter a sentence to test.",
            ["ProfileTestInvalidConnection"] = "Connection settings (API key, base URL, model, max tokens, temperature, and timeout) must be valid before running a profile test.",
            ["ProfileTestInvalidPrompt"] = "Prompt template must contain the {text} variable to test the active profile.",
            ["ProfileTestRunningSingle"] = "Testing active profile ({0} → {1})...",
            ["ProfileTestRunningCompare"] = "Comparing 4 profiles ({0}/{1})...",
            ["ProfileTestActiveResultHeader"] = "Active profile result ({0} → {1}):",
            ["ProfileTestCompareResultHeader"] = "Live 4-profile comparison ({0} → {1}):",

            ["ErrorApiKeyRequired"] = "API key cannot be empty.",
            ["ErrorEndpointInvalid"] = "Enter a valid URL.",
            ["ErrorEndpointCustomScheme"] = "Custom endpoint must use HTTP or HTTPS.",
            ["ErrorEndpointHttpsRequired"] = "Hosted provider URL must use HTTPS.",
            ["ErrorEndpointQueryNotSupported"] = "Endpoint URL cannot contain query parameters (?...) or fragments (#...).",
            ["ErrorModelRequired"] = "Model name cannot be empty.",
            ["ErrorTimeoutRange"] = "Timeout must be between 5 and 600 seconds.",
            ["ErrorTimeoutInteger"] = "Timeout must be an integer.",
            ["ErrorTemperatureRange"] = "Temperature must be between 0 and 2.",
            ["ErrorMaxTokensRange"] = "Max Tokens must be between 1 and 393216.",
            ["ErrorMaxTokensRangeOpenAi"] = "For OpenAI, Max Tokens must be between 16 and 393216.",
            ["ErrorMaxTokensInteger"] = "Max Tokens must be an integer.",
            ["ErrorPromptMissingText"] = "Prompt template must contain the {text} variable.",
            ["ErrorBatchSizeRange"] = "Batch size must be between 2 and 50.",
            ["ErrorBatchSizeInteger"] = "Batch size must be an integer between 2 and 50.",
            ["ErrorContextCountRange"] = "Context segment count must be between 0 and 10.",
            ["ErrorApiKeyInvalidChars"] = "API key cannot contain line breaks or invalid control characters.",
            ["RibbonToggleEnabledTooltip"] = "Trados LLM Provider translation is enabled. Click to pause.",
            ["RibbonToggleDisabledTooltip"] = "Trados LLM Provider translation is paused (no API calls). Click to resume.",
            ["RibbonRetranslateText"] = "Re-translate",
            ["RibbonRetranslateTooltip"] = "Bypass cache and request a fresh LLM translation for the active segment.",
            ["ProviderTypeDescription"] = "Translates segments using DeepSeek, OpenAI, Claude or a custom OpenAI-compatible API.",
            ["StatusReady"] = "Ready",
            ["StatusApiKeyMissing"] = "{0} API key is not configured.",
            ["StatusCustomEndpointUntrusted"] = "Custom endpoint is not locally approved. Open provider settings to review and save.",
            ["InstallHealthWarning"] = "Multiple or stale plugin installation folders detected ({0}). Close Trados Studio and run InstallOrUpdate.cmd (or remove stale Unpacked folders) for a clean upgrade.",
            ["ButtonRefreshModels"] = "Refresh",
            ["ModelsRefreshAccessibleName"] = "Refresh available models from provider",
            ["ModelsRefreshing"] = "Fetching models...",
            ["ModelsRefreshedCount"] = "Loaded {0} models.",
            ["ModelsRefreshFailed"] = "Could not fetch models: {0}"
        };

        public static string NormalizeLanguage(string uiLanguage)
        {
            if (string.IsNullOrWhiteSpace(uiLanguage))
            {
                return ProviderSettings.DefaultUiLanguage;
            }

            var normalized = uiLanguage.Trim().ToLowerInvariant();
            return normalized == ProviderSettings.EnglishUiLanguage || normalized.StartsWith("en-", StringComparison.Ordinal)
                ? ProviderSettings.EnglishUiLanguage
                : ProviderSettings.DefaultUiLanguage;
        }

        public static string Get(string uiLanguage, string key)
        {
            var table = NormalizeLanguage(uiLanguage) == ProviderSettings.EnglishUiLanguage ? English : Turkish;
            if (table.TryGetValue(key, out var value))
            {
                return value;
            }

            return key;
        }

        public static string Format(string uiLanguage, string key, params object[] args)
        {
            return string.Format(CultureInfo.CurrentCulture, Get(uiLanguage, key), args);
        }

        public static bool IsAutoLanguageLabel(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return true;
            }

            var trimmed = value.Trim();
            return string.Equals(trimmed, Turkish["AutoLanguageOption"], StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, English["AutoLanguageOption"], StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "Auto", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "Otomatik", StringComparison.OrdinalIgnoreCase);
        }

        public static ICollection<string> GetKeys(string uiLanguage)
        {
            var table = NormalizeLanguage(uiLanguage) == ProviderSettings.EnglishUiLanguage ? English : Turkish;
            return new List<string>(table.Keys);
        }
    }
}
