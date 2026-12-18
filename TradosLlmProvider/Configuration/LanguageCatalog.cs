using System;
using System.Collections.Generic;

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
}
