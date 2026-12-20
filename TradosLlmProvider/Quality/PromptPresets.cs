using System;
using System.Collections.Generic;
using System.Linq;
using TradosLlmProvider.Configuration;

namespace TradosLlmProvider.Quality
{
    public sealed class PromptPreset
    {
        public PromptPreset(string id, string nameKey, string template)
        {
            Id = id ?? throw new ArgumentNullException(nameof(id));
            NameKey = nameKey ?? throw new ArgumentNullException(nameof(nameKey));
            Template = template ?? throw new ArgumentNullException(nameof(template));
        }

        public string Id { get; }

        public string NameKey { get; }

        public string Template { get; }
    }

    public sealed class PromptStyleExample
    {
        public PromptStyleExample(string presetId, string profileName, string translation)
        {
            PresetId = presetId;
            ProfileName = profileName;
            Translation = translation;
        }

        public string PresetId { get; }

        public string ProfileName { get; }

        public string Translation { get; }
    }

    public static class PromptPresetCatalog
    {
        public static readonly IReadOnlyList<PromptPreset> All =
            BuiltInPromptPresetDefinition.All
                .Select(d => new PromptPreset(d.Id, d.NameKey, d.Template))
                .ToArray();

        public static readonly IReadOnlyList<PromptPreset> ComparisonProfiles = new[]
        {
            All[1],
            All[2],
            All[3],
            All[4]
        };

        public static string GetStaticExampleSource(string uiLanguage)
        {
            return ProviderSettings.NormalizeUiLanguage(uiLanguage) == ProviderSettings.EnglishUiLanguage
                ? "İşlem başlamadan önce sistem kalibre edilmelidir."
                : "The system must be calibrated before the operation begins.";
        }

        public static IReadOnlyList<PromptStyleExample> GetStaticExamples(string uiLanguage)
        {
            var lang = ProviderSettings.NormalizeUiLanguage(uiLanguage);
            if (lang == ProviderSettings.EnglishUiLanguage)
            {
                return new[]
                {
                    new PromptStyleExample("formal", LocalizationCatalog.Get(lang, "PresetFormal"), "The system must be calibrated prior to the commencement of the operation."),
                    new PromptStyleExample("technical", LocalizationCatalog.Get(lang, "PresetTechnical"), "Calibrate the system before starting the operation."),
                    new PromptStyleExample("academic", LocalizationCatalog.Get(lang, "PresetAcademic"), "System calibration is required prior to initiating the operation."),
                    new PromptStyleExample("localization", LocalizationCatalog.Get(lang, "PresetLocalization"), "Make sure to calibrate the system before you get started.")
                };
            }

            return new[]
            {
                new PromptStyleExample("formal", LocalizationCatalog.Get(lang, "PresetFormal"), "İşlem başlamadan önce sistemin kalibrasyonunun gerçekleştirilmesi gerekmektedir."),
                new PromptStyleExample("technical", LocalizationCatalog.Get(lang, "PresetTechnical"), "Operasyon başlatılmadan önce sistem kalibre edilmelidir."),
                new PromptStyleExample("academic", LocalizationCatalog.Get(lang, "PresetAcademic"), "İşlemin başlamasından önce sistemin kalibre edilmesi zorunludur."),
                new PromptStyleExample("localization", LocalizationCatalog.Get(lang, "PresetLocalization"), "Başlamadan önce sistemi kalibre etmeniz gerekir.")
            };
        }
    }
}
