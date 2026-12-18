using System;
using System.Collections.Generic;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;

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
        public static readonly IReadOnlyList<PromptPreset> All = new[]
        {
            new PromptPreset(
                "general",
                "PresetGeneral",
                ProviderSettings.DefaultPromptTemplate),
            new PromptPreset(
                "formal",
                "PresetFormal",
                "You are an executive corporate translator. Translate the user's text from {sourceLang} into {targetLang} in a strictly formal, official, and courteous institutional register suitable for executive correspondence and official directives. Use elevated standard vocabulary, polite formal phrasing, and complete structured sentences; avoid casual or colloquial expressions. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}"),
            new PromptPreset(
                "technical",
                "PresetTechnical",
                "You are a senior technical documentation translator. Translate the user's text from {sourceLang} into {targetLang} in a concise, direct, unambiguous engineering and manual style. Prefer exact technical terminology, compact imperative or direct declarative syntax, and preserve all units, identifiers, and codes; eliminate filler words, politeness formulas, and rhetorical phrasing. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}"),
            new PromptPreset(
                "academic",
                "PresetAcademic",
                "You are a scholarly academic translator for peer-reviewed journals. Translate the user's text from {sourceLang} into {targetLang} in an objective, analytical, and formal academic register. Use impersonal constructions, nominalized phrasing, precise scholarly terminology, and formal academic discourse conventions suitable for published research papers. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}"),
            new PromptPreset(
                "localization",
                "PresetLocalization",
                "You are a native-level localization and transcreation specialist. Rewrite the user's text from {sourceLang} into {targetLang} so it sounds completely natural, conversational, and idiomatic, as if originally written by a native speaker for everyday users. Freely adapt sentence structure, word order, and phrasing instead of translating literally, prioritizing smooth readability and natural everyday expressions over word-for-word fidelity. Return only the translated text without explanations, quotes, markdown, or extra formatting. Context: {context}. Glossary: {glossary}. Text: {text}")
        };

        public static readonly IReadOnlyList<PromptPreset> ComparisonProfiles = new[]
        {
            All[1],
            All[2],
            All[3],
            All[4]
        };

        public static string GetStaticExampleSource(string uiLanguage)
        {
            return UiLocalization.NormalizeLanguage(uiLanguage) == ProviderSettings.EnglishUiLanguage
                ? "İşlem başlamadan önce sistem kalibre edilmelidir."
                : "The system must be calibrated before the operation begins.";
        }

        public static IReadOnlyList<PromptStyleExample> GetStaticExamples(string uiLanguage)
        {
            var lang = UiLocalization.NormalizeLanguage(uiLanguage);
            if (lang == ProviderSettings.EnglishUiLanguage)
            {
                return new[]
                {
                    new PromptStyleExample("formal", UiLocalization.Get(lang, "PresetFormal"), "The system must be calibrated prior to the commencement of the operation."),
                    new PromptStyleExample("technical", UiLocalization.Get(lang, "PresetTechnical"), "Calibrate the system before starting the operation."),
                    new PromptStyleExample("academic", UiLocalization.Get(lang, "PresetAcademic"), "System calibration is required prior to initiating the operation."),
                    new PromptStyleExample("localization", UiLocalization.Get(lang, "PresetLocalization"), "Make sure to calibrate the system before you get started.")
                };
            }

            return new[]
            {
                new PromptStyleExample("formal", UiLocalization.Get(lang, "PresetFormal"), "İşlem başlamadan önce sistemin kalibrasyonunun gerçekleştirilmesi gerekmektedir."),
                new PromptStyleExample("technical", UiLocalization.Get(lang, "PresetTechnical"), "Operasyon başlatılmadan önce sistem kalibre edilmelidir."),
                new PromptStyleExample("academic", UiLocalization.Get(lang, "PresetAcademic"), "İşlemin başlamasından önce sistemin kalibre edilmesi zorunludur."),
                new PromptStyleExample("localization", UiLocalization.Get(lang, "PresetLocalization"), "Başlamadan önce sistemi kalibre etmeniz gerekir.")
            };
        }
    }
}
