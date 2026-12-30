using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TradosLlmProvider.Configuration
{
    public sealed class PluginInstallHealthReport
    {
        public PluginInstallHealthReport(
            IReadOnlyList<string> packagePaths,
            IReadOnlyList<string> unpackedDirectories)
        {
            PackagePaths = packagePaths ?? Array.Empty<string>();
            UnpackedDirectories = unpackedDirectories ?? Array.Empty<string>();
        }

        public IReadOnlyList<string> PackagePaths { get; }

        public IReadOnlyList<string> UnpackedDirectories { get; }

        public bool HasIssues => PackagePaths.Count > 1 || UnpackedDirectories.Count > 1;
    }

    public static class PluginInstallHealthChecker
    {
        private const string PackageFileName = "TradosLlmProvider.sdlplugin";
        private static readonly string[] StudioVersionFolders = { "18", "Studio18" };
        private static readonly string[] UnpackedFolderNames = { "TradosLlmProvider", "Trados LLM Provider" };

        public static PluginInstallHealthReport Inspect()
        {
            return Inspect(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        }

        public static PluginInstallHealthReport Inspect(string appDataRoot, string localAppDataRoot)
        {
            return Inspect(appDataRoot, localAppDataRoot, null);
        }

        public static PluginInstallHealthReport Inspect(string appDataRoot, string localAppDataRoot, string programDataRoot)
        {
            var roots = new[] { appDataRoot, localAppDataRoot, programDataRoot }
                .Where(r => !string.IsNullOrWhiteSpace(r))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var packages = new List<string>();
            var unpacked = new List<string>();

            foreach (var root in roots)
            {
                foreach (var studioFolder in StudioVersionFolders)
                {
                    var studioPluginsDir = Path.Combine(root, "Trados", "Trados Studio", studioFolder, "Plugins");
                    var pkgPath = Path.Combine(studioPluginsDir, "Packages", PackageFileName);
                    if (File.Exists(pkgPath))
                    {
                        packages.Add(pkgPath);
                    }

                    var unpackedRoot = Path.Combine(studioPluginsDir, "Unpacked");
                    foreach (var folderName in UnpackedFolderNames)
                    {
                        var unpackedDir = Path.Combine(unpackedRoot, folderName);
                        if (Directory.Exists(unpackedDir))
                        {
                            unpacked.Add(unpackedDir);
                        }
                    }
                }
            }

            return new PluginInstallHealthReport(packages, unpacked);
        }

        public static string FormatWarning(PluginInstallHealthReport report, string uiLanguage)
        {
            if (report == null || !report.HasIssues)
            {
                return string.Empty;
            }

            var detectedPaths = new List<string>();
            if (report.PackagePaths.Count > 1)
            {
                detectedPaths.AddRange(report.PackagePaths);
            }

            if (report.UnpackedDirectories.Count > 1)
            {
                detectedPaths.AddRange(report.UnpackedDirectories);
            }

            return LocalizationCatalog.Format(
                uiLanguage,
                "InstallHealthWarning",
                string.Join("; ", detectedPaths));
        }
    }
}
