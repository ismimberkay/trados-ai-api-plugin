using System;
using System.Collections.Generic;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.UI
{
    public static class UiLocalization
    {
        public static string NormalizeLanguage(string uiLanguage)
        {
            return LocalizationCatalog.NormalizeLanguage(uiLanguage);
        }

        public static string Get(string uiLanguage, string key)
        {
            return LocalizationCatalog.Get(uiLanguage, key);
        }

        public static string Format(string uiLanguage, string key, params object[] args)
        {
            return LocalizationCatalog.Format(uiLanguage, key, args);
        }

        public static bool IsAutoLanguageLabel(string value)
        {
            return LocalizationCatalog.IsAutoLanguageLabel(value);
        }

        public static ICollection<string> GetKeys(string uiLanguage)
        {
            return new List<string>(LocalizationCatalog.GetKeys(uiLanguage));
        }
    }
}
