using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.Provider;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class PackagingAndCompatibilityTests
    {
        static PackagingAndCompatibilityTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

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
            StudioAssemblyResolver.EnsureRegistered();
            RunPluginXmlVersionCheck();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunPluginXmlVersionCheck()
        {
            var expectedVersion = typeof(LlmTranslationProvider).Assembly.GetName().Version.ToString();
            var pluginXml = XDocument.Load(ProjectFile("TradosLlmProvider", "TradosLlmProvider.plugin.xml"));
            var pluginVersion = (string)pluginXml.Root.Attribute("version");
            var extensions = pluginXml.Root.Elements("extension").Select(x => (string)x.Attribute("type")).ToArray();

            Assert.Equal(expectedVersion, pluginVersion);
            Assert.Contains(extensions, x => x.Contains("LlmTranslationProviderFactory") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("LlmTranslationProviderWinFormsUI") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("LlmEditorRibbonGroup") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("ToggleLlmTranslationAction") && x.Contains("Version=" + pluginVersion));
            Assert.Contains(extensions, x => x.Contains("RetranslateActiveSegmentAction") && x.Contains("Version=" + pluginVersion));
            Assert.All(extensions, x => Assert.Matches(@"PublicKeyToken=[0-9a-fA-F]{16}$", x));
        }

        [Fact]
        public void CompiledAssemblyMatchesPluginXmlIdentityAndExportsAllFiveExtensionTypes()
        {
            var assembly = typeof(ProviderSettings).Assembly;
            var assemblyName = assembly.GetName();
            var publicKeyToken = string.Concat(assemblyName.GetPublicKeyToken().Select(b => b.ToString("x2")));

            var pluginXml = XDocument.Load(ProjectFile("TradosLlmProvider", "TradosLlmProvider.plugin.xml"));
            var pluginVersion = (string)pluginXml.Root.Attribute("version");
            var extensions = pluginXml.Root.Elements("extension").Select(x => (string)x.Attribute("type")).ToArray();

            Assert.Equal(pluginVersion, assemblyName.Version.ToString());
            Assert.Equal(16, publicKeyToken.Length);
            Assert.Equal(5, extensions.Length);

            foreach (var extension in extensions)
            {
                Assert.Contains("PublicKeyToken=" + publicKeyToken, extension, StringComparison.OrdinalIgnoreCase);
                var typeName = extension.Split(',')[0].Trim();
                Assert.NotNull(assembly.GetType(typeName, throwOnError: false));
            }
        }

        [Fact]
        public void PackagedSdlPlugin_ContainsOnlyExpectedFilesAndExcludesSdkDllsAndPdbs()
        {
            var configuration =
#if DEBUG
                "Debug";
#else
                "Release";
#endif
            var packagePath = ProjectFile("TradosLlmProvider", "bin", configuration, "TradosLlmProvider.sdlplugin");
            var actualEntries = ReadPackageEntries(packagePath)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var expectedEntries = new[]
            {
                "[Content_Types].xml",
                "_rels/.rels",
                "_rels/pluginpackage.manifest.xml.rels",
                "pluginpackage.manifest.xml",
                "TradosLlmProvider.dll",
                "TradosLlmProvider.plugin.resources",
                "TradosLlmProvider.plugin.xml"
            }
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();

            Assert.Equal(expectedEntries, actualEntries, StringComparer.OrdinalIgnoreCase);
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
        public void InstallOrUpdateHelperScript_ChecksStudioProcessAndCleansBothUnpackedFolderNames()
        {
            var script = File.ReadAllText(ProjectFile("InstallOrUpdate.cmd"));

            Assert.Contains("SDLTradosStudio.exe", script);
            Assert.Contains("TradosLlmProvider.sdlplugin", script);
            Assert.Contains("%APPDATA%\\Trados\\Trados Studio\\18\\Plugins\\Packages", script);
            Assert.Contains("%APPDATA%\\Trados\\Trados Studio\\18\\Plugins\\Unpacked", script);
            Assert.Contains("%LOCALAPPDATA%\\Trados\\Trados Studio\\18\\Plugins\\Unpacked", script);
            Assert.Contains("TradosLlmProvider", script);
            Assert.Contains("Trados LLM Provider", script);
        }

        [Fact]
        public void DiagnosticScriptsFailClearlyWhenRequiredArtifactsAreMissing()
        {
            var probe = File.ReadAllText(ProjectFile("tools", "ProbeTypeResolution.ps1"));
            var collector = File.ReadAllText(ProjectFile("tools", "CollectPluginEvidence.ps1"));

            Assert.Contains("exit 1", probe);
            Assert.DoesNotContain("if (Test-Path -LiteralPath $out)", collector);
        }

        [Fact]
        public void PackagedSdlPlugin_EmbeddedDllMatchesBuiltAssemblyVersionAndPublicKeyToken()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunPackagedDllIdentityCheck();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunPackagedDllIdentityCheck()
        {
            var configuration =
#if DEBUG
                "Debug";
#else
                "Release";
#endif
            var packagePath = ProjectFile("TradosLlmProvider", "bin", configuration, "TradosLlmProvider.sdlplugin");
            Assert.True(File.Exists(packagePath), "Expected built package at " + packagePath);

            var builtAssemblyName = typeof(LlmTranslationProvider).Assembly.GetName();
            var builtToken = builtAssemblyName.GetPublicKeyToken();
            Assert.NotNull(builtToken);
            Assert.NotEmpty(builtToken);

            var tempDllPath = Path.Combine(Path.GetTempPath(), "trados-llm-pkg-check-" + Guid.NewGuid().ToString("N") + ".dll");
            try
            {
                using (var archive = ZipFile.OpenRead(packagePath))
                {
                    var dllEntry = archive.GetEntry("TradosLlmProvider.dll");
                    Assert.NotNull(dllEntry);

                    using (var entryStream = dllEntry.Open())
                    using (var fileStream = new FileStream(tempDllPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        entryStream.CopyTo(fileStream);
                    }
                }

                var packagedAssemblyName = System.Reflection.AssemblyName.GetAssemblyName(tempDllPath);
                var packagedToken = packagedAssemblyName.GetPublicKeyToken();

                Assert.Equal(builtAssemblyName.Version, packagedAssemblyName.Version);
                Assert.NotNull(packagedToken);
                Assert.NotEmpty(packagedToken);
                Assert.Equal(builtToken, packagedToken);
            }
            finally
            {
                try
                {
                    if (File.Exists(tempDllPath))
                    {
                        File.Delete(tempDllPath);
                    }
                }
                catch
                {
                }
            }
        }

        [Fact]
        public void DarkThemeComboBoxHoverAndFocusBordersUseHighContrastAccentTextBrush()
        {
            var doc = XDocument.Load(ProjectFile("TradosLlmProvider", "UI", "Themes", "ThemeDark.xaml"));
            var triggers = doc.Descendants()
                .Where(e => e.Name.LocalName == "Trigger")
                .ToArray();

            var comboBorderSettersByTrigger = triggers
                .Select(t => new
                {
                    Property = (string)t.Attribute("Property"),
                    Value = (string)t.Attribute("Value"),
                    Setters = t.Elements()
                        .Where(s => s.Name.LocalName == "Setter"
                                    && string.Equals((string)s.Attribute("TargetName"), "ComboBorder", StringComparison.Ordinal)
                                    && string.Equals((string)s.Attribute("Property"), "BorderBrush", StringComparison.Ordinal))
                        .Select(s => (string)s.Attribute("Value"))
                        .ToArray()
                })
                .Where(x => x.Setters.Length > 0)
                .ToArray();

            Assert.Contains(
                comboBorderSettersByTrigger,
                x => x.Property == "IsMouseOver" && x.Value == "True" && x.Setters.Contains("{DynamicResource AccentTextBrush}"));
            Assert.Contains(
                comboBorderSettersByTrigger,
                x => x.Property == "IsKeyboardFocusWithin" && x.Value == "True" && x.Setters.Contains("{DynamicResource AccentTextBrush}"));
            Assert.DoesNotContain(
                comboBorderSettersByTrigger,
                x => x.Setters.Contains("{DynamicResource AccentBrush}"));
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

        [Fact]
        public void ProbeTypeResolution_ExitsWithCode1AndClearMessage_WhenPluginDllIsMissing()
        {
            WithIsolatedScriptEnvironment(env =>
            {
                var isolatedScript = Path.Combine(env.TempRoot, "ProbeTypeResolution.ps1");
                File.Copy(ProjectFile("tools", "ProbeTypeResolution.ps1"), isolatedScript, overwrite: true);

                var result = RunPowerShellScript(isolatedScript, string.Empty, env);

                Assert.Equal(1, result.ExitCode);
                Assert.Contains("PLUGIN DLL MISSING", result.CombinedOutput, StringComparison.OrdinalIgnoreCase);
            });
        }

        [Fact]
        public void BuildPlugin_Uninstall_RemovesMockInstalledPackageAndUnpackedFolderInIsolatedEnv()
        {
            if (Process.GetProcessesByName("SDLTradosStudio").Length > 0)
            {
                return;
            }

            WithIsolatedScriptEnvironment(env =>
            {
                var packagesDir = Path.Combine(env.AppDataDir, "Trados", "Trados Studio", "18", "Plugins", "Packages");
                var unpackedDir = Path.Combine(env.AppDataDir, "Trados", "Trados Studio", "18", "Plugins", "Unpacked", "TradosLlmProvider");
                Directory.CreateDirectory(packagesDir);
                Directory.CreateDirectory(unpackedDir);

                var mockPackagePath = Path.Combine(packagesDir, "TradosLlmProvider.sdlplugin");
                var mockUnpackedFile = Path.Combine(unpackedDir, "TradosLlmProvider.dll");
                File.WriteAllText(mockPackagePath, "mock-package", Encoding.UTF8);
                File.WriteAllText(mockUnpackedFile, "mock-dll", Encoding.UTF8);

                var result = RunPowerShellScript(ProjectFile("BuildPlugin.ps1"), "-Uninstall", env);

                Assert.Equal(0, result.ExitCode);
                Assert.False(File.Exists(mockPackagePath));
                Assert.False(Directory.Exists(unpackedDir));
            });
        }

        [Fact]
        public void DiagnosePlugin_MissingStudioSdkDir_ExitsZeroAndPrintsDiagnosticSectionWithoutCrashing()
        {
            WithIsolatedScriptEnvironment(env =>
            {
                var result = RunPowerShellScript(
                    ProjectFile("tools", "DiagnosePlugin.ps1"),
                    "-StudioDir \"C:\\__MissingStudioSdkDir__\"",
                    env);

                Assert.Equal(0, result.ExitCode);
                Assert.Contains("=== Recent diagnostic/log hits ===", result.CombinedOutput, StringComparison.Ordinal);
                Assert.DoesNotContain("Cannot invoke method. Method invocation is supported only on core types", result.CombinedOutput, StringComparison.OrdinalIgnoreCase);
            });
        }

        [Fact]
        public void CollectPluginEvidence_CorruptPackage_WritesExportErrorAndStillGeneratesAllEvidenceFiles()
        {
            WithIsolatedScriptEnvironment(env =>
            {
                var scriptDir = Path.Combine(env.TempRoot, "collect");
                Directory.CreateDirectory(scriptDir);
                var isolatedScript = Path.Combine(scriptDir, "CollectPluginEvidence.ps1");
                File.Copy(ProjectFile("tools", "CollectPluginEvidence.ps1"), isolatedScript, overwrite: true);

                var packagesDir = Path.Combine(env.AppDataDir, "Trados", "Trados Studio", "18", "Plugins", "Packages");
                Directory.CreateDirectory(packagesDir);
                File.WriteAllText(
                    Path.Combine(packagesDir, "TradosLlmProvider.sdlplugin"),
                    "not-a-zip",
                    Encoding.UTF8);

                var result = RunPowerShellScript(isolatedScript, string.Empty, env);

                Assert.Equal(0, result.ExitCode);

                var diagRoot = Path.Combine(scriptDir, "_diag");
                Assert.True(Directory.Exists(diagRoot), "Expected _diag output directory to be created.");
                var runDirs = Directory.GetDirectories(diagRoot);
                Assert.Single(runDirs);
                var outDir = runDirs[0];

                var exportErrorPath = Path.Combine(outDir, "our-package", "export-error.txt");
                Assert.True(File.Exists(exportErrorPath), "Expected our-package\\export-error.txt for corrupt package.");
                Assert.False(string.IsNullOrWhiteSpace(File.ReadAllText(exportErrorPath, Encoding.UTF8)));

                Assert.True(File.Exists(Path.Combine(outDir, "packages.txt")));
                Assert.True(File.Exists(Path.Combine(outDir, "unpacked.txt")));
                Assert.True(File.Exists(Path.Combine(outDir, "recent-files.txt")));
                Assert.True(File.Exists(Path.Combine(outDir, "log-hits.txt")));
            });
        }

        private sealed class IsolatedScriptEnvironment
        {
            public string TempRoot { get; set; }
            public string AppDataDir { get; set; }
            public string LocalAppDataDir { get; set; }
            public string ProgramDataDir { get; set; }
            public string PsCacheDir { get; set; }
        }

        private sealed class ScriptExecutionResult
        {
            public int ExitCode { get; set; }
            public string StdOut { get; set; }
            public string StdErr { get; set; }
            public string CombinedOutput => (StdOut ?? string.Empty) + Environment.NewLine + (StdErr ?? string.Empty);
        }

        private static void WithIsolatedScriptEnvironment(Action<IsolatedScriptEnvironment> action)
        {
            var root = Path.Combine(Path.GetTempPath(), "TradosLlmProvider.ScriptTests." + Guid.NewGuid().ToString("N"));
            var env = new IsolatedScriptEnvironment
            {
                TempRoot = root,
                AppDataDir = Path.Combine(root, "AppData"),
                LocalAppDataDir = Path.Combine(root, "LocalAppData"),
                ProgramDataDir = Path.Combine(root, "ProgramData"),
                PsCacheDir = Path.Combine(root, "PsCache")
            };

            Directory.CreateDirectory(env.AppDataDir);
            Directory.CreateDirectory(env.LocalAppDataDir);
            Directory.CreateDirectory(env.ProgramDataDir);
            Directory.CreateDirectory(env.PsCacheDir);

            try
            {
                action(env);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(root))
                    {
                        Directory.Delete(root, recursive: true);
                    }
                }
                catch
                {
                }
            }
        }

        private static ScriptExecutionResult RunPowerShellScript(string scriptPath, string extraArgs, IsolatedScriptEnvironment env)
        {
            var arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\"" +
                (string.IsNullOrWhiteSpace(extraArgs) ? string.Empty : " " + extraArgs);

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = arguments,
                WorkingDirectory = Path.GetDirectoryName(scriptPath) ?? env.TempRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            psi.EnvironmentVariables["APPDATA"] = env.AppDataDir;
            psi.EnvironmentVariables["LOCALAPPDATA"] = env.LocalAppDataDir;
            psi.EnvironmentVariables["ProgramData"] = env.ProgramDataDir;
            psi.EnvironmentVariables["PSModuleAnalysisCachePath"] = Path.Combine(env.PsCacheDir, "ModuleAnalysisCache");

            using (var process = new Process { StartInfo = psi })
            {
                process.Start();
                var stdoutTask = Task.Run(() => process.StandardOutput.ReadToEnd());
                var stderrTask = Task.Run(() => process.StandardError.ReadToEnd());

                if (!process.WaitForExit(30000))
                {
                    try { process.Kill(); } catch { }
                    throw new TimeoutException("PowerShell script timed out: " + scriptPath);
                }

                Task.WaitAll(new Task[] { stdoutTask, stderrTask }, TimeSpan.FromSeconds(5));
                return new ScriptExecutionResult
                {
                    ExitCode = process.ExitCode,
                    StdOut = stdoutTask.IsCompleted ? stdoutTask.Result : string.Empty,
                    StdErr = stderrTask.IsCompleted ? stderrTask.Result : string.Empty
                };
            }
        }

        private static string[] ReadPackageEntries(string packagePath)
        {
            if (!File.Exists(packagePath))
            {
                throw new FileNotFoundException("Expected a built TradosLlmProvider.sdlplugin package.", packagePath);
            }

            using (var archive = ZipFile.OpenRead(packagePath))
            {
                return archive.Entries.Select(e => e.FullName).ToArray();
            }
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
