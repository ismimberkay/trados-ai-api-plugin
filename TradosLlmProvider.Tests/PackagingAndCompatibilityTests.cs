using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class PackagingAndCompatibilityTests
    {
        [Fact]
        public void PluginPackageManifestTargetsStudio18AndLeavesUpperBoundOpen()
        {
            var manifest = XDocument.Load(ProjectFile("TradosLlmProvider", "pluginpackage.manifest.xml"));
            var ns = manifest.Root.Name.Namespace;
            var product = manifest.Root.Element(ns + "RequiredProduct");

            Assert.NotNull(product);
            Assert.Equal("TradosStudio", (string)product.Attribute("name"));
            Assert.Equal("18.0", (string)product.Attribute("minversion"));
            Assert.Null(product.Attribute("maxversion"));
        }

        [Fact]
        public void PluginXmlRegistersFactoryAndWinFormsUiForSameAssemblyVersion()
        {
            var pluginXml = XDocument.Load(ProjectFile("TradosLlmProvider", "TradosLlmProvider.plugin.xml"));
            var pluginVersion = (string)pluginXml.Root.Attribute("version");
            var extensions = pluginXml.Root.Elements("extension").Select(x => (string)x.Attribute("type")).ToArray();

            Assert.Equal("1.1.0.0", pluginVersion);
            Assert.Contains(extensions, x => x.Contains("LlmTranslationProviderFactory") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("LlmTranslationProviderWinFormsUI") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("LlmEditorRibbonGroup") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("ToggleLlmTranslationAction") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("RetranslateActiveSegmentAction") && x.Contains("Version=" + pluginVersion));
            Assert.All(extensions, x => Assert.Matches(@"PublicKeyToken=[0-9a-fA-F]{16}$", x));
        }

        [Fact]
        public void StrongNameSigningIsConfiguredWithStableKeyFile()
        {
            var csproj = File.ReadAllText(ProjectFile("TradosLlmProvider", "TradosLlmProvider.csproj"));
            Assert.Contains("<SignAssembly>true</SignAssembly>", csproj);
            Assert.Contains("<AssemblyOriginatorKeyFile>TradosLlmProvider.snk</AssemblyOriginatorKeyFile>", csproj);
            Assert.True(File.Exists(ProjectFile("TradosLlmProvider", "TradosLlmProvider.snk")));
        }

        [Fact]
        public void AssemblyVersionMatchesPluginAndPackageVersion()
        {
            var assemblyInfo = File.ReadAllText(ProjectFile("TradosLlmProvider", "Properties", "AssemblyInfo.cs"));
            var pluginXml = XDocument.Load(ProjectFile("TradosLlmProvider", "TradosLlmProvider.plugin.xml"));
            var packageManifest = XDocument.Load(ProjectFile("TradosLlmProvider", "pluginpackage.manifest.xml"));
            var packageNs = packageManifest.Root.Name.Namespace;

            var assemblyVersion = Regex.Match(assemblyInfo, "AssemblyVersion\\(\"([^\"]+)\"\\)").Groups[1].Value;
            var fileVersion = Regex.Match(assemblyInfo, "AssemblyFileVersion\\(\"([^\"]+)\"\\)").Groups[1].Value;
            var pluginVersion = (string)pluginXml.Root.Attribute("version");
            var packageVersion = packageManifest.Root.Element(packageNs + "Version").Value;

            Assert.Equal(assemblyVersion, fileVersion);
            Assert.Equal(assemblyVersion, pluginVersion);
            Assert.Equal(assemblyVersion, packageVersion);
        }

        [Fact]
        public void BuildScriptSupportsBuildInstallCleanInstallAndUninstall()
        {
            var script = File.ReadAllText(ProjectFile("BuildPlugin.ps1"));

            Assert.Contains("[switch]$Install", script);
            Assert.Contains("[switch]$CleanInstall", script);
            Assert.Contains("[switch]$Uninstall", script);
            Assert.Contains("Plugins\\Packages", script);
            Assert.Contains("Plugins\\Unpacked", script);
            Assert.Contains("TradosLlmProvider.sdlplugin", script);
        }

        [Fact]
        public void CompatibilityGuideDocumentsForwardCompatibilityAndManualStudioChecks()
        {
            var guide = File.ReadAllText(ProjectFile("docs", "compatibility-and-release.md"));

            Assert.Contains("Trados Studio 2024", guide);
            Assert.Contains("minversion=\"18.0\"", guide);
            Assert.Contains("üst sınır", guide);
            Assert.Contains("Copy Local = false", guide);
            Assert.Contains("Studio18 yolunu koda gömme", guide);
            Assert.Contains("Manuel test kontrol listesi", guide);
            Assert.Contains("RWS AppStore", guide);
        }

        private static string ProjectFile(params string[] parts)
        {
            var directory = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (directory != null)
            {
                var candidate = Path.Combine(new[] { directory.FullName }.Concat(parts).ToArray());
                if (File.Exists(candidate))
                {
                    return candidate;
                }

                var rootMarker = Path.Combine(directory.FullName, "TradosLlmProvider.sln");
                if (File.Exists(rootMarker))
                {
                    return Path.Combine(new[] { directory.FullName }.Concat(parts).ToArray());
                }

                directory = directory.Parent;
            }

            throw new DirectoryNotFoundException("Repository root could not be found.");
        }
    }
}
