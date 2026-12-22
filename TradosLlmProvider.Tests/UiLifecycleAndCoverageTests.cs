using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Media;
using Sdl.FileTypeSupport.Framework.BilingualApi;
using Sdl.FileTypeSupport.Framework.NativeApi;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.Core.Tokenization;
using Sdl.LanguagePlatform.TranslationMemory;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using Sdl.TranslationStudioAutomation.IntegrationApi;
using TradosLlmProvider.Clients;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.DeepSeek;
using TradosLlmProvider.Provider;
using TradosLlmProvider.Quality;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [Collection("PluginRuntimeState")]
    public sealed class UiLifecycleAndCoverageTests : IDisposable
    {
        private static readonly PropertyInfo LocalStorageDirectoryResolverProperty =
            typeof(DpapiSecretStore).GetProperty("LocalStorageDirectoryResolver", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly PropertyInfo UtcNowProviderProperty =
            typeof(PluginRuntimeState).GetProperty("UtcNowProvider", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly PropertyInfo ProviderApiKeyProperty =
            typeof(LlmTranslationProvider).GetProperty("ApiKey", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly PropertyInfo WinFormsUiDialogRunnerProperty =
            typeof(LlmTranslationProviderWinFormsUI).GetProperty("DialogRunner", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly Type WinFormsUiDialogResultType =
            typeof(LlmTranslationProviderWinFormsUI).GetNestedType("SettingsDialogResult", BindingFlags.NonPublic);

        private static readonly MethodInfo ExecuteForDocumentMethod =
            typeof(RetranslateActiveSegmentAction).GetMethod("ExecuteForDocument", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly Type StudioTranslationCacheCleanerType =
            typeof(RetranslateActiveSegmentAction).Assembly.GetType("TradosLlmProvider.UI.StudioTranslationCacheCleaner");

        private static readonly MethodInfo ClearDocumentMethod =
            StudioTranslationCacheCleanerType.GetMethod("ClearDocument", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly MethodInfo TryApplyLatestActiveSegmentResultMethod =
            StudioTranslationCacheCleanerType.GetMethod("TryApplyLatestActiveSegmentResult", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly MethodInfo ClearAllDocumentsMethod =
            StudioTranslationCacheCleanerType.GetMethod("ClearAllDocuments", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly MethodInfo TryDescribeNonHttpErrorMethod =
            typeof(ProviderErrorDescriber).GetMethod("TryDescribeNonHttpError", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo DetachSystemEventsMethod =
            typeof(SettingsView).GetMethod("DetachSystemEvents", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly ConstructorInfo SettingsViewModelInternalCtor =
            typeof(SettingsViewModel).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[]
                {
                    typeof(ProviderSettings),
                    typeof(string),
                    typeof(Func<LlmProviderKind, string, string>),
                    typeof(Func<ProviderSettings, string, IDisposableChatTranslationClient>),
                    typeof(bool),
                    typeof(bool)
                },
                null);

        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;
        private readonly Func<string> _originalStorageResolver = GetLocalStorageDirectoryResolver();

        static UiLifecycleAndCoverageTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        public void Dispose()
        {
            SetLocalStorageDirectoryResolver(_originalStorageResolver);
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
            PluginRuntimeState.IsTranslationEnabled = true;
            SetUtcNowProvider(() => DateTime.UtcNow);
            PluginRuntimeState.ClearCacheBypass();
        }

        // =====================================================================
        // 1. STA WPF SettingsView & WinForms SettingsWindow Lifecycle
        // =====================================================================

        [Fact]
        public void SettingsView_StaLifecycle_SyncsPasswordBox_PopulatesHighContrastBrushes_AndHasCustomInputTemplates()
        {
            RunOnStaThread(() =>
            {
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.OpenAI,
                    UiLanguage = "en"
                };
                var viewModel = new SettingsViewModel(settings, "sk-initial-key");
                var view = new SettingsView
                {
                    DataContext = viewModel
                };

                var passwordBox = view.FindName("ApiKeyPasswordBox") as PasswordBox;
                Assert.NotNull(passwordBox);
                Assert.Equal("sk-initial-key", passwordBox.Password);

                // ViewModel -> PasswordBox sync
                viewModel.ApiKey = "sk-updated-from-vm";
                Assert.Equal("sk-updated-from-vm", passwordBox.Password);

                // PasswordBox -> ViewModel sync
                passwordBox.Password = "sk-typed-in-box";
                Assert.Equal("sk-typed-in-box", viewModel.ApiKey);

                // CreateHighContrastDictionary covers all brush keys from ThemeLight.xaml and ThemeDark.xaml
                var createHcMethod = typeof(SettingsView).GetMethod(
                    "CreateHighContrastDictionary",
                    BindingFlags.Static | BindingFlags.NonPublic);
                Assert.NotNull(createHcMethod);

                var hcDict = Assert.IsType<ResourceDictionary>(createHcMethod.Invoke(null, null));
                var lightDict = new ResourceDictionary
                {
                    Source = new Uri("/TradosLlmProvider;component/UI/Themes/ThemeLight.xaml", UriKind.Relative)
                };
                var darkDict = new ResourceDictionary
                {
                    Source = new Uri("/TradosLlmProvider;component/UI/Themes/ThemeDark.xaml", UriKind.Relative)
                };

                var expectedBrushKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (DictionaryEntry entry in lightDict)
                {
                    if (entry.Key is string key && entry.Value is Brush)
                    {
                        expectedBrushKeys.Add(key);
                    }
                }

                foreach (DictionaryEntry entry in darkDict)
                {
                    if (entry.Key is string key && entry.Value is Brush)
                    {
                        expectedBrushKeys.Add(key);
                    }
                }

                Assert.NotEmpty(expectedBrushKeys);
                foreach (var brushKey in expectedBrushKeys)
                {
                    Assert.True(hcDict.Contains(brushKey), "High-contrast dictionary missing brush key: " + brushKey);
                    Assert.IsAssignableFrom<Brush>(hcDict[brushKey]);
                }

                // Input and PasswordInput styles must define custom ControlTemplates (not default Aero2)
                var inputStyle = Assert.IsType<Style>(view.Resources["Input"]);
                var passwordInputStyle = Assert.IsType<Style>(view.Resources["PasswordInput"]);

                var inputTemplate = FindTemplateSetter(inputStyle);
                var passwordTemplate = FindTemplateSetter(passwordInputStyle);
                Assert.NotNull(inputTemplate);
                Assert.NotNull(passwordTemplate);

                // IsReadOnly trigger on Input template must NOT lower Opacity below 1.0
                foreach (var triggerBase in inputTemplate.Triggers)
                {
                    var trigger = triggerBase as Trigger;
                    if (trigger != null &&
                        trigger.Property == System.Windows.Controls.Primitives.TextBoxBase.IsReadOnlyProperty &&
                        Equals(trigger.Value, true))
                    {
                        foreach (var setterBase in trigger.Setters)
                        {
                            var setter = setterBase as Setter;
                            if (setter != null && setter.Property == UIElement.OpacityProperty)
                            {
                                var opacity = Convert.ToDouble(setter.Value);
                                Assert.True(opacity >= 1.0, "IsReadOnly trigger should not reduce Opacity below 1.0.");
                            }
                        }
                    }
                }

                // DetachSystemEvents must complete cleanly
                Assert.NotNull(DetachSystemEventsMethod);
                DetachSystemEventsMethod.Invoke(view, null);
            });
        }

        [Fact]
        public void SettingsWindow_StaLifecycle_ClampsBoundsOnLoad_HandlesEscapeProcessCmdKey_AndDisposesCleanly()
        {
            RunOnStaThread(() =>
            {
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.OpenAI,
                    UiLanguage = "en"
                };

                using (var window = new SettingsWindow(settings, "sk-init"))
                {
                    window.CreateControl();

                    var onLoadMethod = typeof(SettingsWindow).GetMethod(
                        "OnLoad",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(onLoadMethod);
                    onLoadMethod.Invoke(window, new object[] { EventArgs.Empty });

                    var workingArea = Screen.FromControl(window).WorkingArea;
                    Assert.True(window.MinimumSize.Width > 0 && window.MinimumSize.Height > 0);
                    Assert.True(window.MinimumSize.Width <= workingArea.Width);
                    Assert.True(window.MinimumSize.Height <= workingArea.Height);
                    Assert.True(window.Size.Width <= workingArea.Width);
                    Assert.True(window.Size.Height <= workingArea.Height);

                    var processCmdKeyMethod = typeof(SettingsWindow).GetMethod(
                        "ProcessCmdKey",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    Assert.NotNull(processCmdKeyMethod);

                    var msg = new Message();
                    var args = new object[] { msg, Keys.Escape };
                    var handled = (bool)processCmdKeyMethod.Invoke(window, args);

                    Assert.True(handled);
                    Assert.Equal(DialogResult.Cancel, window.DialogResult);
                }
            });
        }

        // =====================================================================
        // 2. Credential-Prompt Validation Deadlock Regression
        // =====================================================================

        [Fact]
        public void SettingsViewModel_CredentialPrompt_AllowsSavingDespiteInvalidLegacyPromptAndBatchSize_AndStillRejectsInvalidCustomEndpoint()
        {
            var legacySettings = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                Model = "gpt-4.1-mini",
                PromptTemplate = "Legacy prompt without placeholder",
                BatchSize = 999,
                EnableBatch = true,
                UiLanguage = "en"
            };

            var vm = CreateSettingsViewModel(
                legacySettings,
                string.Empty,
                null,
                null,
                useEndpointLoader: true,
                isCredentialPrompt: true);

            Assert.False(vm.IsValid);

            vm.ApiKey = "sk-valid-credential-key";
            Assert.True(vm.IsValid);

            bool? closeAccepted = null;
            vm.CloseRequested += (sender, accepted) => closeAccepted = accepted;
            vm.SaveCommand.Execute(null);

            Assert.Equal(true, closeAccepted);
            Assert.Equal("sk-valid-credential-key", vm.ResultApiKey);

            // Invalid endpoint on Custom in credential-prompt mode MUST still be rejected
            var invalidCustom = new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = "http://remote-insecure.example.com/v1/chat/completions",
                Model = "local-model",
                PromptTemplate = "Legacy prompt without placeholder",
                BatchSize = 999,
                UiLanguage = "en"
            };

            var customVm = CreateSettingsViewModel(
                invalidCustom,
                "sk-custom-key",
                null,
                null,
                useEndpointLoader: true,
                isCredentialPrompt: true);

            Assert.False(customVm.IsValid);
        }

        // =====================================================================
        // 3. LlmTranslationProviderWinFormsUI.Browse credentialStore Retention
        // =====================================================================

        [Fact]
        public void WinFormsUi_Browse_RetainsCredentialStoreAcrossRefreshStatusInfo_WhenLocalDpapiStoreIsEmpty()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunBrowseCredentialStoreRetentionTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunBrowseCredentialStoreRetentionTest()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "trados-llm-browse-store-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);
                var credentialStore = new InMemoryCredentialStore();

                var ui = new LlmTranslationProviderWinFormsUI();
                SetDialogRunner(ui, (owner, settings, existingKey, loader, isCredPrompt) =>
                    new DialogTestResult
                    {
                        Accepted = true,
                        Settings = new ProviderSettings
                        {
                            Provider = LlmProviderKind.OpenAI,
                            Model = "gpt-4.1-mini",
                            UiLanguage = "en"
                        },
                        ApiKey = "sk-store-retained-key"
                    });

                var providers = ui.Browse(
                    null,
                    new[] { new LanguagePair("en-US", "tr-TR") },
                    credentialStore);

                Assert.NotNull(providers);
                Assert.Single(providers);
                var provider = Assert.IsType<LlmTranslationProvider>(providers[0]);

                // Wipe local DPAPI files so the key exists ONLY in the credentialStore
                foreach (var file in Directory.GetFiles(tempDir, "*.dpapi"))
                {
                    File.Delete(file);
                }

                Assert.Empty(Directory.GetFiles(tempDir, "*.dpapi"));

                // RefreshStatusInfo must read from the retained credentialStore and NOT wipe the key
                provider.RefreshStatusInfo();
                Assert.Equal("sk-store-retained-key", GetProviderApiKey(provider));
            }
            finally
            {
                SetLocalStorageDirectoryResolver(_originalStorageResolver);
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        // =====================================================================
        // 4. Non-HTTP Protocol Error Formatting in SettingsViewModel
        // =====================================================================

        [Fact]
        public async Task SettingsViewModel_TestMethods_FormatNonHttpProtocolErrors_ScrubApiKey_AndFallbackOnUnexpectedError()
        {
            const string secretKey = "sk-super-secret-protocol-key";
            var cases = new[]
            {
                new
                {
                    Provider = LlmProviderKind.OpenAI,
                    RawMessage = "OpenAI refused the translation request. secret=" + secretKey,
                    ExpectedFragment = "content policy"
                },
                new
                {
                    Provider = LlmProviderKind.Anthropic,
                    RawMessage = "Anthropic response was truncated (stop_reason: max_tokens). secret=" + secretKey,
                    ExpectedFragment = "token limit"
                },
                new
                {
                    Provider = LlmProviderKind.DeepSeek,
                    RawMessage = "DeepSeek response exceeded maximum allowed size of 4194304 bytes. secret=" + secretKey,
                    ExpectedFragment = "4 MB"
                },
                new
                {
                    Provider = LlmProviderKind.OpenAI,
                    RawMessage = "Unexpected internal crash secret=" + secretKey,
                    ExpectedFragment = "Unexpected error:"
                }
            };

            foreach (var testCase in cases)
            {
                var settings = new ProviderSettings
                {
                    Provider = testCase.Provider,
                    UiLanguage = "en"
                };

                var vm = CreateSettingsViewModel(
                    settings,
                    secretKey,
                    null,
                    (s, key) => new ThrowingFakeChatClient(() => new InvalidOperationException(testCase.RawMessage)),
                    useEndpointLoader: true,
                    isCredentialPrompt: false);

                // 1. TestConnectionAsync
                await vm.TestConnectionAsync();
                Assert.False(vm.TestSucceeded);
                Assert.Contains(testCase.ExpectedFragment, vm.TestResultMessage, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(secretKey, vm.TestResultMessage, StringComparison.Ordinal);

                // 2. TestActiveProfileAsync
                await vm.TestActiveProfileAsync();
                Assert.Contains(testCase.ExpectedFragment, vm.ProfileTestErrorMessage, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(secretKey, vm.ProfileTestErrorMessage, StringComparison.Ordinal);

                // 3. CompareFourProfilesAsync
                await vm.CompareFourProfilesAsync();
                Assert.Contains(testCase.ExpectedFragment, vm.ProfileTestErrorMessage, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(secretKey, vm.ProfileTestErrorMessage, StringComparison.Ordinal);
            }
        }

        // =====================================================================
        // 5. ChatCompletions message.refusal, Past Retry-After, & 4 MB BatchCodec
        // =====================================================================

        [Fact]
        public async Task ChatCompletionsClients_MessageRefusal_ThrowsRefusedError_AndDescriberMapsToContentPolicy()
        {
            const string refusalJson =
                "{\"model\":\"test-model\",\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":null,\"refusal\":\"Policy violation\"}}]}";

            var openAiHandler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(refusalJson, Encoding.UTF8, "application/json")
                }));

            var openAiOptions = new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/chat/completions",
                ApiKey = "sk-test",
                Model = "gpt-4.1-mini",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0
            };

            using (var httpClient = new HttpClient(openAiHandler))
            using (var client = new OpenAiCompatibleChatCompletionsClient(openAiOptions, httpClient))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    client.TranslateAsync(
                        new ChatTranslationRequest
                        {
                            SourceText = "Hello",
                            SourceLanguage = "English",
                            TargetLanguage = "Turkish"
                        },
                        CancellationToken.None));

                Assert.Contains("refused the translation request", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.True(InvokeTryDescribeNonHttpError(
                    LlmProviderKind.OpenAI,
                    ex.Message,
                    "en",
                    null,
                    out var described));
                Assert.Contains("content policy", described, StringComparison.OrdinalIgnoreCase);
            }

            var deepSeekHandler = new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(refusalJson, Encoding.UTF8, "application/json")
                }));

            var deepSeekOptions = new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions",
                ApiKey = "sk-deepseek",
                Model = "deepseek-chat",
                Timeout = TimeSpan.FromSeconds(5),
                MaxRetries = 0
            };

            using (var httpClient = new HttpClient(deepSeekHandler))
            using (var client = new DeepSeekChatTranslationClient(deepSeekOptions, httpClient))
            {
                var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    client.TranslateAsync(
                        new ChatTranslationRequest
                        {
                            SourceText = "Hello",
                            SourceLanguage = "English",
                            TargetLanguage = "Turkish"
                        },
                        CancellationToken.None));

                Assert.Contains("refused the translation request", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.True(InvokeTryDescribeNonHttpError(
                    LlmProviderKind.DeepSeek,
                    ex.Message,
                    "en",
                    null,
                    out var described));
                Assert.Contains("content policy", described, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void GetRetryDelay_PastRetryAfterHttpDate_ReturnsExponentialBackoffInsteadOfZero()
        {
            var getRetryDelayMethod = typeof(JsonChatTranslationClientBase).GetMethod(
                "GetRetryDelay",
                BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(getRetryDelayMethod);

            using (var response = new HttpResponseMessage((HttpStatusCode)429))
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(-5));

                var delay = (TimeSpan)getRetryDelayMethod.Invoke(null, new object[] { response, 0 });
                Assert.True(
                    delay >= TimeSpan.FromMilliseconds(350),
                    "Expected exponential backoff (>= 350ms) for past Retry-After date, got " + delay.TotalMilliseconds + "ms.");
            }
        }

        [Fact]
        public void BatchTranslationCodec_RoundTrip_HandlesPayloadLargerThanDefault2MbSerializerLimit()
        {
            var largeText = new string('a', 2300000);
            var userMessage = BatchTranslationCodec.BuildUserMessage(new[] { largeText });
            Assert.True(userMessage.Length > 2300000);

            var responseJson = "{\"translations\":[\"" + largeText + "\"]}";
            var parsed = BatchTranslationCodec.ParseResponse(responseJson, 1);

            Assert.NotNull(parsed);
            Assert.Single(parsed);
            Assert.Equal(largeText.Length, parsed[0].Length);
        }

        // =====================================================================
        // 6. PluginRuntimeState & ExecuteForDocument Empty/Deleted Guard
        // =====================================================================

        [Fact]
        public void PluginRuntimeState_ScopedBypassEmptyGuard_TtlExpiration_AndSubscriberExceptionIsolation()
        {
            PluginRuntimeState.ClearCacheBypass();

            // Empty / whitespace source must NOT arm a cache bypass
            PluginRuntimeState.RequestCacheBypass(string.Empty);
            Assert.False(PluginRuntimeState.ConsumeCacheBypass("Other segment"));
            Assert.False(PluginRuntimeState.ConsumeCacheBypass());

            PluginRuntimeState.RequestCacheBypass("   \t\r\n  ");
            Assert.False(PluginRuntimeState.ConsumeCacheBypass("Other segment"));
            Assert.False(PluginRuntimeState.ConsumeCacheBypass());

            // 30s TTL via deterministic UtcNowProvider
            var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
            SetUtcNowProvider(() => now);
            PluginRuntimeState.RequestCacheBypass("Target segment");

            now = now.AddSeconds(31);
            Assert.False(PluginRuntimeState.ConsumeCacheBypass("Target segment"));

            // Within TTL still succeeds
            PluginRuntimeState.RequestCacheBypass("Target segment");
            now = now.AddSeconds(29);
            Assert.True(PluginRuntimeState.ConsumeCacheBypass("Target segment"));

            // Subscriber exception isolation on StateChanged
            var stateSecondCalled = 0;
            EventHandler stateThrowing = (s, e) => throw new InvalidOperationException("Boom state");
            EventHandler stateGood = (s, e) => stateSecondCalled++;
            PluginRuntimeState.StateChanged += stateThrowing;
            PluginRuntimeState.StateChanged += stateGood;
            try
            {
                PluginRuntimeState.IsTranslationEnabled = false;
                Assert.Equal(1, stateSecondCalled);
            }
            finally
            {
                PluginRuntimeState.StateChanged -= stateThrowing;
                PluginRuntimeState.StateChanged -= stateGood;
                PluginRuntimeState.IsTranslationEnabled = true;
            }

            // Subscriber exception isolation on UiLanguageChanged
            var langSecondCalled = 0;
            EventHandler langThrowing = (s, e) => throw new InvalidOperationException("Boom lang");
            EventHandler langGood = (s, e) => langSecondCalled++;
            PluginRuntimeState.UiLanguageChanged += langThrowing;
            PluginRuntimeState.UiLanguageChanged += langGood;
            try
            {
                PluginRuntimeState.ActiveUiLanguage = PluginRuntimeState.ActiveUiLanguage == "en" ? "tr" : "en";
                Assert.Equal(1, langSecondCalled);
            }
            finally
            {
                PluginRuntimeState.UiLanguageChanged -= langThrowing;
                PluginRuntimeState.UiLanguageChanged -= langGood;
            }
        }

        [Fact]
        public void RetranslateActiveSegmentAction_ExecuteForDocument_ReturnsEarlyOnDeletedOnlyOrWhitespaceSource()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunExecuteForDocumentEmptyAndDeletedGuardTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunExecuteForDocumentEmptyAndDeletedGuardTest()
        {
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();

            // Case 1: Unlocked segment containing ONLY deleted revision text
            var deleteProps = TestInterfaceProxy.Create<IRevisionProperties>(call =>
                call.MethodName == "get_RevisionType" ? (object)RevisionType.Delete : null);
            var deleteMarker = TestInterfaceProxy.Create<IRevisionMarker>(call =>
                call.MethodName == "get_Properties" ? deleteProps : null);
            var deleteTextProps = TestInterfaceProxy.Create<ITextProperties>(call =>
                call.MethodName == "get_Text" ? "Deleted only text" : null);
            var deletedTextNode = TestInterfaceProxy.Create<IText>(call =>
            {
                if (call.MethodName == "get_Properties")
                {
                    return deleteTextProps;
                }

                if (call.MethodName == "get_Parent")
                {
                    return deleteMarker;
                }

                return null;
            });

            var deletedSource = TestInterfaceProxy.Create<ISegment>(call =>
                call.MethodName == "get_AllSubItems"
                    ? new List<IAbstractMarkupData> { deletedTextNode }
                    : null);

            AssertExecuteForDocumentNoOps(deletedSource);

            // Case 2: Unlocked segment containing ONLY whitespace
            var whitespaceTextProps = TestInterfaceProxy.Create<ITextProperties>(call =>
                call.MethodName == "get_Text" ? "   \t  " : null);
            var whitespaceNode = TestInterfaceProxy.Create<IText>(call =>
                call.MethodName == "get_Properties" ? whitespaceTextProps : null);
            var whitespaceSource = TestInterfaceProxy.Create<ISegment>(call =>
                call.MethodName == "get_AllSubItems"
                    ? new List<IAbstractMarkupData> { whitespaceNode }
                    : null);

            AssertExecuteForDocumentNoOps(whitespaceSource);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AssertExecuteForDocumentNoOps(ISegment sourceSegment)
        {
            var eventSubscriptions = 0;
            var translateCalls = 0;

            var pairProps = TestInterfaceProxy.Create<ISegmentPairProperties>(call =>
            {
                if (call.MethodName == "get_IsLocked")
                {
                    return false;
                }

                if (call.MethodName == "get_Id")
                {
                    return new SegmentId("1");
                }

                return null;
            });

            var pair = TestInterfaceProxy.Create<ISegmentPair>(call =>
            {
                if (call.MethodName == "get_Source")
                {
                    return sourceSegment;
                }

                if (call.MethodName == "get_Properties")
                {
                    return pairProps;
                }

                return null;
            });

            var doc = TestInterfaceProxy.Create<IStudioDocument>(call =>
            {
                if (call.MethodName == "get_ActiveSegmentPair")
                {
                    return pair;
                }

                if (call.MethodName == "add_ActiveSegmentContentIsReady" ||
                    call.MethodName == "add_SegmentTranslated")
                {
                    eventSubscriptions++;
                    return null;
                }

                if (call.MethodName == "TryTranslateActiveSegment")
                {
                    translateCalls++;
                    return true;
                }

                return null;
            });

            ExecuteForDocumentMethod.Invoke(null, new object[] { doc });

            Assert.Equal(0, eventSubscriptions);
            Assert.Equal(0, translateCalls);
            Assert.False(PluginRuntimeState.ConsumeCacheBypass());
        }

        // =====================================================================
        // 7. Live LanguageDirection Token/TagToken & Mixed Batch + CacheCleaner
        // =====================================================================

        [Fact]
        public void LanguageDirection_ExtractsSimpleTokenAndTagToken_AndAlignsMixedBatchSlots()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLanguageDirectionTokenAndBatchTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLanguageDirectionTokenAndBatchTest()
        {
            var pair = new LanguagePair("en-US", "tr-TR");
            var searchSettings = new SearchSettings();
            var serializer = new JavaScriptSerializer();

            // Part A: SimpleToken and TagToken extraction and inline tag preservation
            var capturedSingleRequests = new List<string>();
            using (var singleServer = new CleanLoopbackServer(body =>
            {
                capturedSingleRequests.Add(body);
                return "{\"choices\":[{\"message\":{\"content\":\"Merhaba \\u27E6TAG_0001\\u27E7dünya\\u27E6TAG_0002\\u27E7\"}}]}";
            }))
            {
                var singleProvider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = singleServer.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        EnableBatch = false
                    },
                    string.Empty);
                var singleDirection = (LlmTranslationProviderLanguageDirection)singleProvider.GetLanguageDirection(pair);

                var tokenSegment = new Segment(pair.SourceCulture);
                tokenSegment.Add(new SimpleToken("Hello "));
                tokenSegment.Add(new TagToken(new Tag(TagType.Start, "b", 1)));
                tokenSegment.Add(new SimpleToken("world"));
                tokenSegment.Add(new TagToken(new Tag(TagType.End, "b", 1)));

                var result = singleDirection.SearchSegment(searchSettings, tokenSegment);
                Assert.NotNull(result);
                Assert.Equal(1, result.Count);
                Assert.Single(capturedSingleRequests);

                var singlePayload = (Dictionary<string, object>)serializer.DeserializeObject(capturedSingleRequests[0]);
                var singleMessages = (object[])singlePayload["messages"];
                var singleUserMsg = (Dictionary<string, object>)singleMessages[singleMessages.Length - 1];
                var singleUserContent = (string)singleUserMsg["content"];
                Assert.Contains("Hello", singleUserContent, StringComparison.Ordinal);
                Assert.Contains("world", singleUserContent, StringComparison.Ordinal);
                Assert.Contains("\u27E6TAG_0001\u27E7", singleUserContent, StringComparison.Ordinal);
                Assert.Contains("\u27E6TAG_0002\u27E7", singleUserContent, StringComparison.Ordinal);

                var targetSeg = result[0].MemoryTranslationUnit.TargetSegment;
                Assert.Equal("Merhaba dünya", targetSeg.ToPlain());
                var tags = targetSeg.Elements.OfType<Tag>().ToList();
                Assert.Equal(2, tags.Count);
                Assert.Equal(TagType.Start, tags[0].Type);
                Assert.Equal(TagType.End, tags[1].Type);
            }

            // Part B: Mixed batch slot alignment [plain1, null, whitespaceOnly, plain2] -> 1 HTTP call with 2 items
            var capturedBatchRequests = new List<string>();
            using (var batchServer = new CleanLoopbackServer(body =>
            {
                capturedBatchRequests.Add(body);
                return "{\"choices\":[{\"message\":{\"content\":\"{\\\"translations\\\":[\\\"Merhaba 1\\\",\\\"Merhaba 2\\\"]}\"}}]}";
            }))
            {
                var batchProvider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = batchServer.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        EnableBatch = true,
                        BatchSize = 4
                    },
                    string.Empty);
                var batchDirection = (LlmTranslationProviderLanguageDirection)batchProvider.GetLanguageDirection(pair);

                var plain1 = new Segment(pair.SourceCulture);
                plain1.Add("First segment");
                var whitespaceOnly = new Segment(pair.SourceCulture);
                whitespaceOnly.Add("   \t ");
                var plain2 = new Segment(pair.SourceCulture);
                plain2.Add("Second segment");

                var batchResults = batchDirection.SearchSegments(
                    searchSettings,
                    new[] { plain1, null, whitespaceOnly, plain2 });

                Assert.NotNull(batchResults);
                Assert.Equal(4, batchResults.Length);
                Assert.Single(capturedBatchRequests);

                // Verify the single batch HTTP request contained exactly 2 source strings
                var payload = (Dictionary<string, object>)serializer.DeserializeObject(capturedBatchRequests[0]);
                var messages = (object[])payload["messages"];
                var userMsg = (Dictionary<string, object>)messages[messages.Length - 1];
                var userContent = (string)userMsg["content"];
                var arrayStart = userContent.LastIndexOf('[');
                Assert.True(arrayStart >= 0, "Expected JSON array in batch user message: " + userContent);
                var items = (object[])serializer.DeserializeObject(userContent.Substring(arrayStart));
                Assert.Equal(2, items.Length);
                Assert.Equal("First segment", items[0]);
                Assert.Equal("Second segment", items[1]);

                // Slot 0: plain1 translated
                Assert.Equal(1, batchResults[0].Count);
                Assert.Equal("Merhaba 1", batchResults[0][0].MemoryTranslationUnit.TargetSegment.ToPlain());

                // Slot 1: null -> empty SearchResults
                Assert.NotNull(batchResults[1]);
                Assert.Equal(0, batchResults[1].Count);

                // Slot 2: whitespaceOnly -> empty SearchResults anchored on source
                Assert.NotNull(batchResults[2]);
                Assert.Equal(0, batchResults[2].Count);
                Assert.NotNull(batchResults[2].SourceSegment);
                Assert.Equal(whitespaceOnly.ToPlain(), batchResults[2].SourceSegment.ToPlain());

                // Slot 3: plain2 translated
                Assert.Equal(1, batchResults[3].Count);
                Assert.Equal("Merhaba 2", batchResults[3][0].MemoryTranslationUnit.TargetSegment.ToPlain());
            }
        }

        [Fact]
        public void StudioTranslationCacheCleaner_ReflectionFallbacks_ClearTranslationsCache_TwoParamApply_AndClearAllDocuments()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunStudioTranslationCacheCleanerFallbacksTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunStudioTranslationCacheCleanerFallbacksTest()
        {
            // 1. TranslationsCache (IDictionary.Clear()) fallback when ClearTranslationCache method is absent
            var dictInternalDoc = new TranslationsCacheOnlyInternalDocument();
            dictInternalDoc.TranslationsCache["seg-1"] = "cached-value";
            var dictWrapperDoc = new StubDocumentWrapper(dictInternalDoc, null);

            Assert.True((bool)ClearDocumentMethod.Invoke(null, new object[] { dictWrapperDoc }));
            Assert.Empty(dictInternalDoc.TranslationsCache);

            // 2. 2-parameter ApplySegmentTranslation(targetSegment, searchResult) fallback
            var sourceSeg = new Segment(System.Globalization.CultureInfo.GetCultureInfo("en-US"));
            sourceSeg.Add("Hello");
            var targetSeg = new Segment(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));
            targetSeg.Add("Merhaba");
            var tu = new TranslationUnit(sourceSeg, targetSeg)
            {
                Origin = TranslationUnitOrigin.Nmt,
                OriginSystem = "Trados LLM Provider (OpenAI)"
            };
            var searchResult = new SearchResult(tu);
            var lookupResults = new SearchResults { SourceSegment = sourceSeg };
            lookupResults.Add(searchResult);

            var twoParamInternalDoc = new TwoParamApplyInternalDocument();
            var activeTargetObj = new object();
            var view = new StubSideBySideView(activeTargetObj, new StubActiveResults(lookupResults));
            var applyWrapperDoc = new StubDocumentWrapper(twoParamInternalDoc, view);

            Assert.True((bool)TryApplyLatestActiveSegmentResultMethod.Invoke(null, new object[] { applyWrapperDoc }));
            Assert.Equal(1, twoParamInternalDoc.CallCount);
            Assert.Same(activeTargetObj, twoParamInternalDoc.LastTargetSegment);
            Assert.Same(searchResult, twoParamInternalDoc.LastSearchResult);

            // 3. ClearAllDocuments(stubEditorController) iterating GetDocuments()
            var editorController = (EditorController)FormatterServices.GetUninitializedObject(typeof(EditorController));
            var editorServiceField = typeof(EditorController).GetField(
                "_editorService",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(editorServiceField);

            var documentsGetterCalled = 0;
            var docCollectionType = editorServiceField.FieldType.GetProperty("Documents").PropertyType;
            var iDocumentType = docCollectionType.BaseType.GetGenericArguments()[0];
            var emptyListType = typeof(List<>).MakeGenericType(iDocumentType);
            var emptyDocList = Activator.CreateInstance(emptyListType);
            var emptyDocCollection = Activator.CreateInstance(docCollectionType, new[] { emptyDocList });

            var editorServiceProxy = TestInterfaceProxy.Create(editorServiceField.FieldType, call =>
            {
                if (call.MethodName == "get_Documents")
                {
                    documentsGetterCalled++;
                    return emptyDocCollection;
                }

                return null;
            });

            editorServiceField.SetValue(editorController, editorServiceProxy);
            ClearAllDocumentsMethod.Invoke(null, new object[] { editorController });
            Assert.Equal(1, documentsGetterCalled);
        }

        // =====================================================================
        // 8. SettingsViewModel Live Re-localization, QualityTabIndex, Cancel/Busy,
        //    DpapiSecretStore Empty Custom Delete, & GlossaryFileParser CP1252/#hashtag
        // =====================================================================

        [Fact]
        public async Task SettingsViewModel_LiveRelocalization_QualityTabJump_BusyCanExecute_AndCancelPendingTest()
        {
            var settings = new ProviderSettings
            {
                Provider = LlmProviderKind.OpenAI,
                Model = "gpt-4.1-mini",
                UiLanguage = "en"
            };

            var vm = CreateSettingsViewModel(
                settings,
                "sk-test-key",
                null,
                (s, key) => new DelegateFakeChatClient((req, ct) => Task.FromResult(new ChatTranslationResponse
                {
                    TranslatedText = "Çeviri",
                    Model = s.Model
                })),
                useEndpointLoader: true,
                isCredentialPrompt: false);

            await vm.TestActiveProfileAsync();
            await vm.CompareFourProfilesAsync();

            var enActiveHeader = vm.ActiveProfileTestHeader;
            var enCompareHeader = vm.ProfileComparisonHeader;
            var enProfileNames = vm.ProfileComparisonResults.Select(item => item.ProfileName).ToList();

            Assert.False(string.IsNullOrWhiteSpace(enActiveHeader));
            Assert.False(string.IsNullOrWhiteSpace(enCompareHeader));
            Assert.Equal(4, enProfileNames.Count);

            // Switch UiLanguage from "en" to "tr" and verify live re-localization
            vm.UiLanguage = "tr";

            Assert.NotEqual(enActiveHeader, vm.ActiveProfileTestHeader);
            Assert.NotEqual(enCompareHeader, vm.ProfileComparisonHeader);
            Assert.Equal(4, vm.ProfileComparisonResults.Count);
            Assert.Contains(
                vm.ProfileComparisonResults.Select((item, idx) => item.ProfileName != enProfileNames[idx]),
                changed => changed);

            // QualityTabIndex jump when Connection & Prompt are valid and BatchSizeText is invalid
            vm.SelectedTabIndex = SettingsViewModel.ConnectionTabIndex;
            vm.EnableBatch = true;
            vm.BatchSizeText = "abc";
            vm.SaveCommand.Execute(null);
            Assert.Equal(SettingsViewModel.QualityTabIndex, vm.SelectedTabIndex);

            // Busy state disables SaveCommand while keeping CancelCommand enabled, and CancelCommand cancels in-flight TestActiveProfileAsync
            var startedTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelledObserved = false;

            var busyVm = CreateSettingsViewModel(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                "sk-test-key",
                null,
                (s, key) => new DelegateFakeChatClient(async (req, ct) =>
                {
                    startedTcs.TrySetResult(true);
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelledObserved = true;
                        throw;
                    }

                    return new ChatTranslationResponse { TranslatedText = "Late", Model = s.Model };
                }),
                useEndpointLoader: true,
                isCredentialPrompt: false);

            var testTask = busyVm.TestActiveProfileAsync();
            var started = await Task.WhenAny(startedTcs.Task, Task.Delay(TimeSpan.FromSeconds(3)));
            Assert.Same(startedTcs.Task, started);

            Assert.True(busyVm.IsBusy);
            Assert.False(busyVm.SaveCommand.CanExecute(null));
            Assert.True(busyVm.CancelCommand.CanExecute(null));

            bool? cancelCloseResult = null;
            busyVm.CloseRequested += (sender, accepted) => cancelCloseResult = accepted;
            busyVm.CancelCommand.Execute(null);

            await testTask;
            Assert.True(cancelledObserved);
            Assert.Equal(false, cancelCloseResult);
            Assert.False(busyVm.IsBusy);
        }

        [Fact]
        public void DpapiSecretStore_SaveEmptyCustomApiKey_DeletesApiKeyFileWhilePreservingTrustedMarker()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "trados-llm-custom-del-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);
                var customUri = new Uri("tradosllm://custom");
                const string endpoint = "http://127.0.0.1:11434/v1/chat/completions";

                DpapiSecretStore.SaveApiKey(customUri, null, "sk-custom-secret", endpoint);

                var keyFilesBefore = Directory.GetFiles(tempDir, "custom-*-apikey.dpapi");
                var trustFilesBefore = Directory.GetFiles(tempDir, "custom-*-trusted.dpapi");
                Assert.Single(keyFilesBefore);
                Assert.Single(trustFilesBefore);

                // Saving an empty key must delete the apikey file while preserving the trusted marker
                DpapiSecretStore.SaveApiKey(customUri, null, string.Empty, endpoint);

                var keyFilesAfter = Directory.GetFiles(tempDir, "custom-*-apikey.dpapi");
                var trustFilesAfter = Directory.GetFiles(tempDir, "custom-*-trusted.dpapi");
                Assert.Empty(keyFilesAfter);
                Assert.Single(trustFilesAfter);
                Assert.True(DpapiSecretStore.IsTrustedCustomEndpoint(endpoint, null));
            }
            finally
            {
                SetLocalStorageDirectoryResolver(_originalStorageResolver);
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        [Fact]
        public void GlossaryFileParser_ParseFile_HandlesCp1252Fallback_SkipsHashComment_AndPreservesHashtagTerm()
        {
            var tempFile = Path.Combine(Path.GetTempPath(), "trados-llm-glossary-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                var cp1252 = Encoding.GetEncoding(1252);
                var content = "# comment line to ignore\r\ncafé=kafe\r\n#hashtag=etiket\r\n";
                File.WriteAllBytes(tempFile, cp1252.GetBytes(content));

                var terms = GlossaryFileParser.ParseFile(tempFile);
                Assert.Equal(2, terms.Count);
                Assert.Equal("café", terms[0].Source);
                Assert.Equal("kafe", terms[0].Target);
                Assert.Equal("#hashtag", terms[1].Source);
                Assert.Equal("etiket", terms[1].Target);
            }
            finally
            {
                try { File.Delete(tempFile); } catch { }
            }
        }

        // =====================================================================
        // 9. Behavioral PowerShell Script Tests
        // =====================================================================

        [Fact]
        public void PowerShellScripts_CompareExtensionsAndCollectPluginEvidence_RunCleanlyInIsolatedEnv()
        {
            var repoRoot = FindRepoRoot();
            var compareScript = Path.Combine(repoRoot, "tools", "CompareExtensions.ps1");
            var collectScript = Path.Combine(repoRoot, "tools", "CollectPluginEvidence.ps1");
            Assert.True(File.Exists(compareScript), "CompareExtensions.ps1 not found at " + compareScript);
            Assert.True(File.Exists(collectScript), "CollectPluginEvidence.ps1 not found at " + collectScript);

            var isolatedRoot = Path.Combine(Path.GetTempPath(), "trados-llm-ps-env-" + Guid.NewGuid().ToString("N"));
            var fakeAppData = Path.Combine(isolatedRoot, "AppData");
            var fakeLocalAppData = Path.Combine(isolatedRoot, "LocalAppData");
            var fakeProgramData = Path.Combine(isolatedRoot, "ProgramData");
            Directory.CreateDirectory(fakeAppData);
            Directory.CreateDirectory(fakeLocalAppData);
            Directory.CreateDirectory(fakeProgramData);

            // Copy CollectPluginEvidence.ps1 to isolatedRoot so its _diag output stays inside temp (never polluting repo)
            var isolatedCollectScript = Path.Combine(isolatedRoot, "CollectPluginEvidence.ps1");
            File.Copy(collectScript, isolatedCollectScript, true);

            try
            {
                // 1. CompareExtensions.ps1 in isolated env without Studio dirs
                var compareResult = RunPowerShellScript(compareScript, fakeAppData, fakeLocalAppData, fakeProgramData);
                Assert.Equal(0, compareResult.ExitCode);
                Assert.Contains("No Trados Studio 18 user plugin directories found.", compareResult.StdOut, StringComparison.Ordinal);

                // 2. CollectPluginEvidence.ps1 writes UTF-8 evidence files cleanly
                var collectResult = RunPowerShellScript(isolatedCollectScript, fakeAppData, fakeLocalAppData, fakeProgramData);
                Assert.Equal(0, collectResult.ExitCode);
                Assert.Contains("Evidence written to:", collectResult.StdOut, StringComparison.Ordinal);

                var diagRoot = Path.Combine(isolatedRoot, "_diag");
                Assert.True(Directory.Exists(diagRoot));
                var diagDirs = Directory.GetDirectories(diagRoot);
                Assert.Single(diagDirs);

                var expectedFiles = new[] { "packages.txt", "unpacked.txt", "recent-files.txt", "log-hits.txt" };
                foreach (var fileName in expectedFiles)
                {
                    var fullPath = Path.Combine(diagDirs[0], fileName);
                    Assert.True(File.Exists(fullPath), "Missing evidence file: " + fileName);
                    var bytes = File.ReadAllBytes(fullPath);
                    var strictUtf8 = new UTF8Encoding(false, true);
                    var decoded = strictUtf8.GetString(bytes);
                    Assert.NotNull(decoded);
                }
            }
            finally
            {
                try { Directory.Delete(isolatedRoot, true); } catch { }
            }
        }

        // =====================================================================
        // 10. Install Health Check & Offline UI/Ribbon Boundary Regression Tests
        // =====================================================================

        [Fact]
        public void PluginInstallHealthChecker_DetectsDuplicateUnpackedAndPackagesAndFormatsLocalizedWarning()
        {
            var tempRoot = Path.Combine(Path.GetTempPath(), "trados-health-test-" + Guid.NewGuid().ToString("N"));
            var appData = Path.Combine(tempRoot, "Roaming");
            var localAppData = Path.Combine(tempRoot, "Local");
            try
            {
                var roamingPkg = Path.Combine(appData, "Trados", "Trados Studio", "18", "Plugins", "Packages", "TradosLlmProvider.sdlplugin");
                var roamingUnpacked = Path.Combine(appData, "Trados", "Trados Studio", "18", "Plugins", "Unpacked", "TradosLlmProvider");
                Directory.CreateDirectory(Path.GetDirectoryName(roamingPkg));
                File.WriteAllText(roamingPkg, "pkg");
                Directory.CreateDirectory(roamingUnpacked);

                // Clean single install -> no issues
                var cleanReport = PluginInstallHealthChecker.Inspect(appData, localAppData);
                Assert.False(cleanReport.HasIssues);
                Assert.Equal(string.Empty, PluginInstallHealthChecker.FormatWarning(cleanReport, "en"));

                // Stale second unpacked folder under LocalAppData -> flagged
                var localLegacyUnpacked = Path.Combine(localAppData, "Trados", "Trados Studio", "18", "Plugins", "Unpacked", "Trados LLM Provider");
                Directory.CreateDirectory(localLegacyUnpacked);

                var staleReport = PluginInstallHealthChecker.Inspect(appData, localAppData);
                Assert.True(staleReport.HasIssues);
                Assert.Equal(2, staleReport.UnpackedDirectories.Count);

                var enWarning = PluginInstallHealthChecker.FormatWarning(staleReport, "en");
                var trWarning = PluginInstallHealthChecker.FormatWarning(staleReport, "tr");
                Assert.Contains("InstallOrUpdate.cmd", enWarning, StringComparison.Ordinal);
                Assert.Contains(localLegacyUnpacked, enWarning, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("InstallOrUpdate.cmd", trWarning, StringComparison.Ordinal);
                Assert.NotEqual(enWarning, trWarning);
            }
            finally
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void SettingsWindow_StaLifecycle_HandlesEscapeKeyAndDisposesCleanly()
        {
            Exception threadException = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var settings = new ProviderSettings
                    {
                        Provider = LlmProviderKind.OpenAI,
                        Model = "gpt-6.2-astra",
                        UiLanguage = "en"
                    };

                    using (var window = new SettingsWindow(settings, "sk-sta-test-key"))
                    {
                        var processCmdKey = typeof(SettingsWindow).GetMethod(
                            "ProcessCmdKey",
                            BindingFlags.Instance | BindingFlags.NonPublic);
                        Assert.NotNull(processCmdKey);

                        var msg = new System.Windows.Forms.Message();
                        var args = new object[] { msg, System.Windows.Forms.Keys.Escape };
                        var handled = (bool)processCmdKey.Invoke(window, args);
                        Assert.True(handled);
                        Assert.Equal(System.Windows.Forms.DialogResult.Cancel, window.DialogResult);
                    }
                }
                catch (Exception ex)
                {
                    threadException = ex;
                }
            });

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "STA SettingsWindow lifecycle test timed out.");
            if (threadException != null)
            {
                throw new InvalidOperationException("SettingsWindow STA lifecycle test failed.", threadException);
            }
        }

        [Fact]
        public void StudioTranslationCacheCleaner_UnknownDocumentObject_ReturnsFalseWithoutThrowing()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunUnknownDocumentResilienceTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunUnknownDocumentResilienceTest()
        {
            var unknownDoc = new object();
            Assert.False((bool)ClearDocumentMethod.Invoke(null, new object[] { unknownDoc }));
            Assert.False((bool)TryApplyLatestActiveSegmentResultMethod.Invoke(null, new object[] { unknownDoc }));
            Assert.False((bool)ClearDocumentMethod.Invoke(null, new object[] { null }));
            Assert.False((bool)TryApplyLatestActiveSegmentResultMethod.Invoke(null, new object[] { null }));
        }

        // =====================================================================
        // Helpers & Test Doubles
        // =====================================================================

        private static Func<string> GetLocalStorageDirectoryResolver()
        {
            return (Func<string>)LocalStorageDirectoryResolverProperty.GetValue(null);
        }

        private static void SetLocalStorageDirectoryResolver(Func<string> resolver)
        {
            LocalStorageDirectoryResolverProperty.SetValue(null, resolver);
        }

        private static void SetUtcNowProvider(Func<DateTime> provider)
        {
            UtcNowProviderProperty.SetValue(null, provider);
        }

        private static string GetProviderApiKey(LlmTranslationProvider provider)
        {
            return (string)ProviderApiKeyProperty.GetValue(provider);
        }

        private static SettingsViewModel CreateSettingsViewModel(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string, string> apiKeyLoader,
            Func<ProviderSettings, string, IDisposableChatTranslationClient> clientFactory,
            bool useEndpointLoader,
            bool isCredentialPrompt)
        {
            return (SettingsViewModel)SettingsViewModelInternalCtor.Invoke(new object[]
            {
                settings,
                existingApiKey,
                apiKeyLoader,
                clientFactory,
                useEndpointLoader,
                isCredentialPrompt
            });
        }

        private static bool InvokeTryDescribeNonHttpError(
            LlmProviderKind kind,
            string rawMessage,
            string uiLanguage,
            string secretToScrub,
            out string description)
        {
            var args = new object[] { kind, rawMessage, uiLanguage, secretToScrub, null };
            var matched = (bool)TryDescribeNonHttpErrorMethod.Invoke(null, args);
            description = (string)args[4];
            return matched;
        }

        private sealed class DialogTestResult
        {
            public bool Accepted { get; set; }
            public ProviderSettings Settings { get; set; }
            public string ApiKey { get; set; }
        }

        private static void SetDialogRunner(
            LlmTranslationProviderWinFormsUI ui,
            Func<IWin32Window, ProviderSettings, string, Func<LlmProviderKind, string, string>, bool, DialogTestResult> handler)
        {
            var factoryMethod = typeof(UiLifecycleAndCoverageTests)
                .GetMethod(nameof(CreateTypedDialogRunner), BindingFlags.Static | BindingFlags.NonPublic)
                .MakeGenericMethod(WinFormsUiDialogResultType);
            var typedDelegate = factoryMethod.Invoke(null, new object[] { handler });
            WinFormsUiDialogRunnerProperty.SetValue(ui, typedDelegate);
        }

        private static Func<IWin32Window, ProviderSettings, string, Func<LlmProviderKind, string, string>, bool, TResult> CreateTypedDialogRunner<TResult>(
            Func<IWin32Window, ProviderSettings, string, Func<LlmProviderKind, string, string>, bool, DialogTestResult> handler)
            where TResult : class, new()
        {
            return (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
            {
                var testResult = handler(owner, settings, existingKey, apiKeyLoader, isCredentialPrompt);
                if (testResult == null)
                {
                    return null;
                }

                var result = new TResult();
                var resultType = typeof(TResult);
                resultType.GetProperty("Accepted").SetValue(result, testResult.Accepted);
                resultType.GetProperty("Settings").SetValue(result, testResult.Settings);
                resultType.GetProperty("ApiKey").SetValue(result, testResult.ApiKey);
                return result;
            };
        }

        private static ControlTemplate FindTemplateSetter(Style style)
        {
            foreach (var setterBase in style.Setters)
            {
                var setter = setterBase as Setter;
                if (setter != null && setter.Property == System.Windows.Controls.Control.TemplateProperty)
                {
                    return setter.Value as ControlTemplate;
                }
            }

            return null;
        }

        private static void RunOnStaThread(System.Action action)
        {
            Exception captured = null;
            var thread = new Thread(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally
                {
                    System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();
                }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            if (!thread.Join(TimeSpan.FromSeconds(15)))
            {
                throw new TimeoutException("STA UI test thread timed out.");
            }

            if (captured != null)
            {
                throw new InvalidOperationException("STA UI test failed: " + captured.Message, captured);
            }
        }

        private static string FindRepoRoot()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "BuildPlugin.ps1")))
                {
                    return dir.FullName;
                }

                dir = dir.Parent;
            }

            throw new DirectoryNotFoundException("Could not locate repository root containing BuildPlugin.ps1.");
        }

        private static (int ExitCode, string StdOut, string StdErr) RunPowerShellScript(
            string scriptPath,
            string appData,
            string localAppData,
            string programData)
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + scriptPath + "\"",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.EnvironmentVariables["APPDATA"] = appData;
            psi.EnvironmentVariables["LOCALAPPDATA"] = localAppData;
            psi.EnvironmentVariables["ProgramData"] = programData;

            using (var process = Process.Start(psi))
            {
                var stdoutTask = process.StandardOutput.ReadToEndAsync();
                var stderrTask = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(30000))
                {
                    try { process.Kill(); } catch { }
                    throw new TimeoutException("PowerShell script timed out: " + scriptPath);
                }

                Task.WaitAll(stdoutTask, stderrTask);
                return (process.ExitCode, stdoutTask.Result, stderrTask.Result);
            }
        }

        private sealed class InMemoryCredentialStore : ITranslationProviderCredentialStore
        {
            private readonly Dictionary<string, TranslationProviderCredential> _store =
                new Dictionary<string, TranslationProviderCredential>(StringComparer.OrdinalIgnoreCase);

            public void AddCredential(Uri uri, TranslationProviderCredential credential)
            {
                _store[uri.AbsoluteUri] = credential;
            }

            public void Clear()
            {
                _store.Clear();
            }

            public TranslationProviderCredential GetCredential(Uri uri)
            {
                return _store.TryGetValue(uri.AbsoluteUri, out var cred) ? cred : null;
            }

            public void RemoveCredential(Uri uri)
            {
                _store.Remove(uri.AbsoluteUri);
            }
        }

        private sealed class ThrowingFakeChatClient : IDisposableChatTranslationClient
        {
            private readonly Func<Exception> _exceptionFactory;

            public ThrowingFakeChatClient(Func<Exception> exceptionFactory)
            {
                _exceptionFactory = exceptionFactory;
            }

            public Task<ChatTranslationResponse> TranslateAsync(
                ChatTranslationRequest request,
                CancellationToken cancellationToken)
            {
                return Task.FromException<ChatTranslationResponse>(_exceptionFactory());
            }

            public void Dispose()
            {
            }
        }

        private sealed class DelegateFakeChatClient : IDisposableChatTranslationClient
        {
            private readonly Func<ChatTranslationRequest, CancellationToken, Task<ChatTranslationResponse>> _handler;

            public DelegateFakeChatClient(
                Func<ChatTranslationRequest, CancellationToken, Task<ChatTranslationResponse>> handler)
            {
                _handler = handler;
            }

            public Task<ChatTranslationResponse> TranslateAsync(
                ChatTranslationRequest request,
                CancellationToken cancellationToken)
            {
                return _handler(request, cancellationToken);
            }

            public void Dispose()
            {
            }
        }

        private sealed class StubDocumentWrapper
        {
            private readonly object _sideBySideView;

            public StubDocumentWrapper(object internalDocument, object sideBySideView)
            {
                InternalDocument = internalDocument;
                _sideBySideView = sideBySideView;
            }

            private object InternalDocument { get; }
        }

        private sealed class TranslationsCacheOnlyInternalDocument
        {
            public Dictionary<string, object> TranslationsCache { get; } = new Dictionary<string, object>();
        }

        private sealed class StubSideBySideView
        {
            public StubSideBySideView(object activeTargetSegment, StubActiveResults activeSegmentTranslationResults)
            {
                ActiveTargetSegment = activeTargetSegment;
                ActiveSegmentTranslationResults = activeSegmentTranslationResults;
            }

            public object ActiveTargetSegment { get; }

            public StubActiveResults ActiveSegmentTranslationResults { get; }
        }

        private sealed class StubActiveResults
        {
            public StubActiveResults(SearchResults lookupResults)
            {
                LookupResults = lookupResults;
            }

            public SearchResults LookupResults { get; }
        }

        private sealed class TwoParamApplyInternalDocument
        {
            public int CallCount { get; private set; }
            public object LastTargetSegment { get; private set; }
            public SearchResult LastSearchResult { get; private set; }

            public void ApplySegmentTranslation(object targetSegment, SearchResult searchResult)
            {
                CallCount++;
                LastTargetSegment = targetSegment;
                LastSearchResult = searchResult;
            }
        }

        private sealed class TestInterfaceProxy : RealProxy
        {
            private readonly Func<IMethodCallMessage, object> _handler;

            private TestInterfaceProxy(Type interfaceType, Func<IMethodCallMessage, object> handler)
                : base(interfaceType)
            {
                _handler = handler;
            }

            public static T Create<T>(Func<IMethodCallMessage, object> handler) where T : class
            {
                return (T)new TestInterfaceProxy(typeof(T), handler).GetTransparentProxy();
            }

            public static object Create(Type interfaceType, Func<IMethodCallMessage, object> handler)
            {
                return new TestInterfaceProxy(interfaceType, handler).GetTransparentProxy();
            }

            public override IMessage Invoke(IMessage msg)
            {
                var call = (IMethodCallMessage)msg;
                if (call.MethodName == "GetHashCode")
                {
                    return new ReturnMessage(RuntimeHelpers.GetHashCode(this), null, 0, call.LogicalCallContext, call);
                }

                if (call.MethodName == "Equals" && call.ArgCount == 1)
                {
                    return new ReturnMessage(ReferenceEquals(GetTransparentProxy(), call.Args[0]), null, 0, call.LogicalCallContext, call);
                }

                if (call.MethodName == "ToString")
                {
                    return new ReturnMessage(GetProxiedType().Name, null, 0, call.LogicalCallContext, call);
                }

                var result = _handler(call);
                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }

        private sealed class CleanLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly Func<string, string> _responseFactory;
            private readonly Task _acceptLoop;

            public CleanLoopbackServer(Func<string, string> responseFactory)
            {
                _responseFactory = responseFactory;
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/v1/chat/completions";
                _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            }

            public string BaseUrl { get; }

            private async Task AcceptLoopAsync(CancellationToken ct)
            {
                while (!ct.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        break;
                    }

                    using (client)
                    using (var stream = client.GetStream())
                    {
                        try
                        {
                            var requestBody = await ReadBodyAsync(stream, ct).ConfigureAwait(false);
                            var responseBody = _responseFactory(requestBody);
                            var bodyBytes = Encoding.UTF8.GetBytes(responseBody);
                            var headers =
                                "HTTP/1.1 200 OK\r\n" +
                                "Content-Type: application/json; charset=utf-8\r\n" +
                                "Content-Length: " + bodyBytes.Length + "\r\n" +
                                "Connection: close\r\n\r\n";
                            var headerBytes = Encoding.ASCII.GetBytes(headers);
                            await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct).ConfigureAwait(false);
                            await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length, ct).ConfigureAwait(false);
                            await stream.FlushAsync(ct).ConfigureAwait(false);
                        }
                        catch
                        {
                        }
                    }
                }
            }

            private static async Task<string> ReadBodyAsync(NetworkStream stream, CancellationToken ct)
            {
                var buffer = new byte[4096];
                using (var ms = new MemoryStream())
                {
                    var headerEnd = -1;
                    var contentLength = 0;
                    while (true)
                    {
                        var read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            break;
                        }

                        ms.Write(buffer, 0, read);
                        var data = ms.GetBuffer();
                        var len = (int)ms.Length;
                        if (headerEnd < 0)
                        {
                            headerEnd = FindHeaderEnd(data, len);
                            if (headerEnd >= 0)
                            {
                                var headers = Encoding.ASCII.GetString(data, 0, headerEnd);
                                contentLength = ParseContentLength(headers);
                            }
                        }

                        if (headerEnd >= 0 && len >= headerEnd + 4 + contentLength)
                        {
                            return Encoding.UTF8.GetString(data, headerEnd + 4, contentLength);
                        }
                    }

                    return string.Empty;
                }
            }

            private static int FindHeaderEnd(byte[] data, int length)
            {
                for (var i = 0; i <= length - 4; i++)
                {
                    if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                    {
                        return i;
                    }
                }

                return -1;
            }

            private static int ParseContentLength(string headers)
            {
                var lines = headers.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 1; i < lines.Length; i++)
                {
                    if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = lines[i].Substring("Content-Length:".Length).Trim();
                        if (int.TryParse(val, out var length) && length > 0)
                        {
                            return length;
                        }
                    }
                }

                return 0;
            }

            public void Dispose()
            {
                _cts.Cancel();
                try { _listener.Stop(); } catch { }
                try { _acceptLoop.Wait(TimeSpan.FromSeconds(2)); } catch { }
                _cts.Dispose();
            }
        }
    }
}
