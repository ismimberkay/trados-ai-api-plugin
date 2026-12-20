using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Sdl.FileTypeSupport.Framework.BilingualApi;
using Sdl.FileTypeSupport.Framework.NativeApi;
using Sdl.LanguagePlatform.Core;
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
    public sealed class HostUiAndEdgeCaseTests : IDisposable
    {
        private static readonly PropertyInfo LocalStorageDirectoryResolverProperty =
            typeof(DpapiSecretStore).GetProperty("LocalStorageDirectoryResolver", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly PropertyInfo ProviderApiKeyProperty =
            typeof(LlmTranslationProvider).GetProperty("ApiKey", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly PropertyInfo WinFormsUiDialogRunnerProperty =
            typeof(LlmTranslationProviderWinFormsUI).GetProperty("DialogRunner", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly Type WinFormsUiDialogResultType =
            typeof(LlmTranslationProviderWinFormsUI).GetNestedType("SettingsDialogResult", BindingFlags.NonPublic);

        private static readonly MethodInfo ExecuteForDocumentMethod =
            typeof(RetranslateActiveSegmentAction).GetMethod("ExecuteForDocument", BindingFlags.Static | BindingFlags.NonPublic);

        private static readonly MethodInfo ExtractPlainSourceTextMethod =
            typeof(RetranslateActiveSegmentAction).Assembly
                .GetType("TradosLlmProvider.UI.StudioTranslationCacheCleaner")
                .GetMethod("ExtractPlainSourceText", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

        private static readonly MethodInfo DescribeForLiveTranslationMethod =
            typeof(ProviderErrorDescriber).GetMethod("DescribeForLiveTranslation", BindingFlags.Static | BindingFlags.NonPublic);

        private readonly string _originalUiLanguage = PluginRuntimeState.ActiveUiLanguage;
        private readonly Func<string> _originalStorageResolver = GetLocalStorageDirectoryResolver();

        static HostUiAndEdgeCaseTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        public void Dispose()
        {
            SetLocalStorageDirectoryResolver(_originalStorageResolver);
            PluginRuntimeState.ActiveUiLanguage = _originalUiLanguage;
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();
        }

        private static Func<string> GetLocalStorageDirectoryResolver()
        {
            return (Func<string>)LocalStorageDirectoryResolverProperty.GetValue(null);
        }

        private static void SetLocalStorageDirectoryResolver(Func<string> resolver)
        {
            LocalStorageDirectoryResolverProperty.SetValue(null, resolver);
        }

        private static string GetProviderApiKey(LlmTranslationProvider provider)
        {
            return (string)ProviderApiKeyProperty.GetValue(provider);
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
            var factoryMethod = typeof(HostUiAndEdgeCaseTests)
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void InvokeExecuteForDocument(IStudioDocument document)
        {
            ExecuteForDocumentMethod.Invoke(null, new object[] { document });
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string InvokeExtractPlainSourceText(ISegment segment)
        {
            return (string)ExtractPlainSourceTextMethod.Invoke(null, new object[] { segment });
        }

        private static string InvokeDescribeForLiveTranslation(
            LlmProviderKind kind,
            string rawMessage,
            string uiLanguage,
            string endpoint,
            string secretToScrub)
        {
            return (string)DescribeForLiveTranslationMethod.Invoke(
                null,
                new object[] { kind, rawMessage, uiLanguage, endpoint, secretToScrub });
        }

        private static SettingsViewModel CreateSettingsViewModel(
            ProviderSettings settings,
            string existingApiKey,
            Func<LlmProviderKind, string, string> apiKeyLoader,
            Func<ProviderSettings, string, IDisposableChatTranslationClient> clientFactory,
            bool useEndpointLoader,
            bool isCredentialPrompt)
        {
            return (SettingsViewModel)Activator.CreateInstance(
                typeof(SettingsViewModel),
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new object[] { settings, existingApiKey, apiKeyLoader, clientFactory, useEndpointLoader, isCredentialPrompt },
                null);
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "TradosLlmHostUiTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private static void DeleteDirectoryQuietly(string path)
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
            {
                return;
            }

            try
            {
                Directory.Delete(path, true);
            }
            catch
            {
            }
        }

        // =========================================================================
        // 1. LlmTranslationProviderWinFormsUI (DialogRunner Seam)
        // =========================================================================

        [Fact]
        public void WinFormsUI_Browse_AcceptedAndCancelled_SavesKeyAndApprovesCustomOrigin()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunWinFormsUiBrowseTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunWinFormsUiBrowseTest()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);
                var store = new InMemoryCredentialStore();
                var ui = new LlmTranslationProviderWinFormsUI();
                var pairs = new[] { new LanguagePair("en-US", "tr-TR") };

                // Cancelled Browse -> returns null, does not persist key
                var sawCredentialPromptFlag = true;
                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                {
                    sawCredentialPromptFlag = isCredentialPrompt;
                    return new DialogTestResult
                    {
                        Accepted = false,
                        Settings = settings,
                        ApiKey = "should-not-save"
                    };
                });

                var cancelledResult = ui.Browse(null, pairs, store);
                Assert.Null(cancelledResult);
                Assert.False(sawCredentialPromptFlag);
                Assert.Equal(string.Empty, DpapiSecretStore.LoadApiKey(new Uri("tradosllm://deepseek"), store));

                // Accepted Browse with Custom provider -> returns provider, saves key, approves custom origin
                const string customEndpoint = "https://custom-browse.example.test/v1/chat/completions";
                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                {
                    Assert.False(isCredentialPrompt);
                    return new DialogTestResult
                    {
                        Accepted = true,
                        Settings = new ProviderSettings
                        {
                            Provider = LlmProviderKind.Custom,
                            Endpoint = customEndpoint,
                            Model = "browse-model",
                            UiLanguage = "en"
                        },
                        ApiKey = "custom-browse-key"
                    };
                });

                var accepted = ui.Browse(null, pairs, store);
                Assert.NotNull(accepted);
                Assert.Single(accepted);
                var created = Assert.IsType<LlmTranslationProvider>(accepted[0]);
                Assert.Equal(LlmProviderKind.Custom, created.Settings.Provider);
                Assert.Equal(customEndpoint, created.Settings.Endpoint);
                Assert.Equal("custom-browse-key", GetProviderApiKey(created));
                Assert.True(created.StatusInfo.Available);
                Assert.Equal("custom-browse-key", DpapiSecretStore.LoadApiKey(new Uri("tradosllm://custom"), store, customEndpoint));
                Assert.True(DpapiSecretStore.IsTrustedCustomEndpoint(customEndpoint, store));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void WinFormsUI_Edit_RejectsNonLlmProvider_AndUpdatesAcceptedConfiguration()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunWinFormsUiEditTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunWinFormsUiEditTest()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);
                var store = new InMemoryCredentialStore();
                var pairs = new[] { new LanguagePair("en-US", "tr-TR") };
                var dialogCalls = 0;

                var ui = new LlmTranslationProviderWinFormsUI();
                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                {
                    dialogCalls++;
                    return new DialogTestResult { Accepted = false };
                });

                // Rejects null and non-LlmTranslationProvider without invoking DialogRunner
                Assert.False(ui.Edit(null, null, pairs, store));
                var foreignProvider = InterfaceProxy.Create<ITranslationProvider>(call => null);
                Assert.False(ui.Edit(null, foreignProvider, pairs, store));
                Assert.Equal(0, dialogCalls);

                // Cancelled Edit -> returns false and leaves provider unchanged
                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.OpenAI,
                        Model = "gpt-6.2-astra",
                        UiLanguage = "en"
                    },
                    "sk-initial-key");
                Assert.False(ui.Edit(null, provider, pairs, store));
                Assert.Equal(1, dialogCalls);
                Assert.Equal("sk-initial-key", GetProviderApiKey(provider));

                // Accepted Edit -> updates provider configuration and saves key
                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                {
                    Assert.False(isCredentialPrompt);
                    Assert.Equal("sk-initial-key", existingKey);
                    return new DialogTestResult
                    {
                        Accepted = true,
                        Settings = new ProviderSettings
                        {
                            Provider = LlmProviderKind.OpenAI,
                            Model = "gpt-6.2-mini",
                            UiLanguage = "en"
                        },
                        ApiKey = "sk-updated-key"
                    };
                });

                Assert.True(ui.Edit(null, provider, pairs, store));
                Assert.Equal("gpt-6.2-mini", provider.Settings.Model);
                Assert.Equal("sk-updated-key", GetProviderApiKey(provider));
                Assert.Equal("sk-updated-key", DpapiSecretStore.LoadApiKey(new Uri("tradosllm://openai"), store));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public void WinFormsUI_GetCredentialsFromUser_ValidatesPromptFlagProviderMatchCustomOriginAndApiKeyLoader()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunWinFormsUiGetCredentialsAndLoaderTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunWinFormsUiGetCredentialsAndLoaderTest()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);
                var store = new InMemoryCredentialStore();
                var ui = new LlmTranslationProviderWinFormsUI();

                // Seed per-provider and per-origin keys to test CreateApiKeyLoader
                const string originA = "https://origin-a.example.test/v1/chat/completions";
                const string originB = "https://origin-b.example.test/v1/chat/completions";
                DpapiSecretStore.SaveApiKey(new Uri("tradosllm://deepseek"), store, "sk-ds-stored");
                DpapiSecretStore.SaveApiKey(new Uri("tradosllm://openai"), store, "sk-oa-stored");
                DpapiSecretStore.SaveApiKey(new Uri("tradosllm://anthropic"), store, "sk-an-stored");
                DpapiSecretStore.SaveApiKey(new Uri("tradosllm://custom"), store, "custom-key-a", originA);
                DpapiSecretStore.SaveApiKey(new Uri("tradosllm://custom"), store, "custom-key-b", originB);

                // Unsupported URI returns false without calling DialogRunner
                var unsupportedInvoked = false;
                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                {
                    unsupportedInvoked = true;
                    return null;
                });
                Assert.False(ui.GetCredentialsFromUser(null, new Uri("https://not-tradosllm.example"), string.Empty, store));
                Assert.False(unsupportedInvoked);

                // Verify isCredentialPrompt == true, CreateApiKeyLoader, and accepted save
                var openAiState = new ProviderSettings
                {
                    Provider = LlmProviderKind.OpenAI,
                    Model = "gpt-6.2-astra",
                    UiLanguage = "en"
                }.SerializeState();

                bool? observedPromptFlag = null;
                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                {
                    observedPromptFlag = isCredentialPrompt;
                    Assert.Equal("sk-oa-stored", existingKey);
                    Assert.Equal("sk-ds-stored", apiKeyLoader(LlmProviderKind.DeepSeek, null));
                    Assert.Equal("sk-oa-stored", apiKeyLoader(LlmProviderKind.OpenAI, null));
                    Assert.Equal("sk-an-stored", apiKeyLoader(LlmProviderKind.Anthropic, null));
                    Assert.Equal("custom-key-a", apiKeyLoader(LlmProviderKind.Custom, originA));
                    Assert.Equal("custom-key-b", apiKeyLoader(LlmProviderKind.Custom, originB));

                    return new DialogTestResult
                    {
                        Accepted = true,
                        Settings = settings,
                        ApiKey = "sk-oa-refreshed"
                    };
                });

                Assert.True(ui.GetCredentialsFromUser(null, new Uri("tradosllm://openai"), openAiState, store));
                Assert.True(observedPromptFlag);
                Assert.Equal("sk-oa-refreshed", DpapiSecretStore.LoadApiKey(new Uri("tradosllm://openai"), store));

                // Provider mismatch in DialogRunner result -> returns false, does not overwrite key
                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                    new DialogTestResult
                    {
                        Accepted = true,
                        Settings = new ProviderSettings { Provider = LlmProviderKind.Anthropic },
                        ApiKey = "sk-tampered-provider"
                    });

                Assert.False(ui.GetCredentialsFromUser(null, new Uri("tradosllm://openai"), openAiState, store));
                Assert.Equal("sk-oa-refreshed", DpapiSecretStore.LoadApiKey(new Uri("tradosllm://openai"), store));

                // Custom origin tampering in DialogRunner result -> returns false, does not overwrite key
                var customStateA = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = originA,
                    Model = "local-a"
                }.SerializeState();

                SetDialogRunner(ui, (owner, settings, existingKey, apiKeyLoader, isCredentialPrompt) =>
                {
                    Assert.True(isCredentialPrompt);
                    return new DialogTestResult
                    {
                        Accepted = true,
                        Settings = new ProviderSettings
                        {
                            Provider = LlmProviderKind.Custom,
                            Endpoint = "https://evil-origin.example.test/v1/chat/completions",
                            Model = "local-a"
                        },
                        ApiKey = "custom-tampered-key"
                    };
                });

                Assert.False(ui.GetCredentialsFromUser(null, new Uri("tradosllm://custom"), customStateA, store));
                Assert.Equal("custom-key-a", DpapiSecretStore.LoadApiKey(new Uri("tradosllm://custom"), store, originA));
                Assert.False(DpapiSecretStore.IsTrustedCustomEndpoint("https://evil-origin.example.test/v1/chat/completions", store));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        // =========================================================================
        // 2. RetranslateActiveSegmentAction.ExecuteForDocument & Deleted Revisions
        // =========================================================================

        [Fact]
        public void ExecuteForDocument_NullOrLockedActiveSegment_IsNoOpWithoutArmingBypassOrTranslating()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunExecuteForDocumentGuardTests();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunExecuteForDocumentGuardTests()
        {
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();

            // 1) ActiveSegmentPair == null -> no-op
            var nullPairTranslateCalls = 0;
            var nullPairDoc = InterfaceProxy.Create<IStudioDocument>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_ActiveSegmentPair":
                        return null;
                    case "TryTranslateActiveSegment":
                        nullPairTranslateCalls++;
                        return null;
                    default:
                        return null;
                }
            });

            InvokeExecuteForDocument(nullPairDoc);
            Assert.Equal(0, nullPairTranslateCalls);
            Assert.False(PluginRuntimeState.ConsumeCacheBypass("Anything"));

            // 2) ActiveSegmentPair.Properties.IsLocked == true -> no-op
            var lockedTranslateCalls = 0;
            var lockedSegment = CreateMarkupSegment(new[] { CreateTextNode("Locked text", null) });
            var lockedProps = InterfaceProxy.Create<ISegmentPairProperties>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_IsLocked":
                        return true;
                    case "get_Id":
                        return new SegmentId("locked-1");
                    default:
                        return null;
                }
            });
            var lockedPair = InterfaceProxy.Create<ISegmentPair>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_Source":
                        return lockedSegment;
                    case "get_Properties":
                        return lockedProps;
                    default:
                        return null;
                }
            });
            var lockedDoc = InterfaceProxy.Create<IStudioDocument>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_ActiveSegmentPair":
                        return lockedPair;
                    case "TryTranslateActiveSegment":
                        lockedTranslateCalls++;
                        return null;
                    default:
                        return null;
                }
            });

            InvokeExecuteForDocument(lockedDoc);
            Assert.Equal(0, lockedTranslateCalls);
            Assert.False(PluginRuntimeState.ConsumeCacheBypass("Locked text"));
        }

        [Fact]
        public void ExecuteForDocument_UnlockedSegment_WiresEventsArmsBypassAndInvokesTryTranslate()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunExecuteForDocumentUnlockedTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunExecuteForDocumentUnlockedTest()
        {
            PluginRuntimeState.IsTranslationEnabled = true;
            PluginRuntimeState.ClearCacheBypass();

            var readyAdded = 0;
            var translatedAdded = 0;
            var changedAdded = 0;
            var translateCalls = 0;
            EventHandler changedHandler = null;

            var unlockedSegment = CreateMarkupSegment(new[] { CreateTextNode("Unlocked source", null) });
            var unlockedProps = InterfaceProxy.Create<ISegmentPairProperties>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_IsLocked":
                        return false;
                    case "get_Id":
                        return new SegmentId("seg-42");
                    default:
                        return null;
                }
            });
            var unlockedPair = InterfaceProxy.Create<ISegmentPair>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_Source":
                        return unlockedSegment;
                    case "get_Properties":
                        return unlockedProps;
                    default:
                        return null;
                }
            });

            var doc = InterfaceProxy.Create<IStudioDocument>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_ActiveSegmentPair":
                        return unlockedPair;
                    case "add_ActiveSegmentContentIsReady":
                        readyAdded++;
                        return null;
                    case "add_SegmentTranslated":
                        translatedAdded++;
                        return null;
                    case "add_ActiveSegmentChanged":
                        changedAdded++;
                        changedHandler = (EventHandler)call.InArgs[0];
                        return null;
                    case "TryTranslateActiveSegment":
                        translateCalls++;
                        return null;
                    default:
                        return null;
                }
            });

            InvokeExecuteForDocument(doc);

            Assert.Equal(1, readyAdded);
            Assert.Equal(1, translatedAdded);
            Assert.Equal(1, changedAdded);
            Assert.Equal(1, translateCalls);
            Assert.True(PluginRuntimeState.ConsumeCacheBypass("Unlocked source"));

            // Cleanly detach handlers via ActiveSegmentChanged
            changedHandler?.Invoke(doc, EventArgs.Empty);
        }

        [Fact]
        public void ExtractPlainSourceText_SkipsDeletedRevisionTextAndKeepsNormalAndInsertedText()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunExtractPlainSourceTextDeletedRevisionTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunExtractPlainSourceTextDeletedRevisionTest()
        {
            var deleteMarker = CreateRevisionMarker(RevisionType.Delete, null);
            var insertMarker = CreateRevisionMarker(RevisionType.Insert, null);

            var normalPrefix = CreateTextNode("Keep ", null);
            var deletedText = CreateTextNode("DELETED_WORDS ", deleteMarker);
            var insertedText = CreateTextNode("inserted ", insertMarker);
            var normalSuffix = CreateTextNode("end.", null);

            var segment = CreateMarkupSegment(new IAbstractMarkupData[]
            {
                normalPrefix,
                deletedText,
                insertedText,
                normalSuffix
            });

            var extracted = InvokeExtractPlainSourceText(segment);
            Assert.Equal("Keep inserted end.", extracted);
            Assert.DoesNotContain("DELETED_WORDS", extracted, StringComparison.Ordinal);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IRevisionMarker CreateRevisionMarker(RevisionType revisionType, IAbstractMarkupDataContainer parent)
        {
            var props = InterfaceProxy.Create<IRevisionProperties>(call =>
            {
                if (call.MethodName == "get_RevisionType")
                {
                    return revisionType;
                }

                return null;
            });

            return InterfaceProxy.Create<IRevisionMarker>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_Properties":
                        return props;
                    case "get_Parent":
                        return parent;
                    default:
                        return null;
                }
            });
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IText CreateTextNode(string text, IAbstractMarkupDataContainer parent)
        {
            var props = InterfaceProxy.Create<ITextProperties>(call =>
            {
                if (call.MethodName == "get_Text")
                {
                    return text;
                }

                return null;
            });

            return InterfaceProxy.Create<IText>(call =>
            {
                switch (call.MethodName)
                {
                    case "get_Properties":
                        return props;
                    case "get_Parent":
                        return parent;
                    default:
                        return null;
                }
            });
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ISegment CreateMarkupSegment(IEnumerable<IAbstractMarkupData> subItems)
        {
            return InterfaceProxy.Create<ISegment>(call =>
            {
                if (call.MethodName == "get_AllSubItems")
                {
                    return subItems;
                }

                return null;
            });
        }

        // =========================================================================
        // 3. Live HTTP 400/422 Scrubbing & Non-HTTP Live Error Categorization
        // =========================================================================

        [Theory]
        [InlineData(400, "Bad Request")]
        [InlineData(422, "Unprocessable Entity")]
        public void LanguageDirection_LiveHttp400And422_OmitsRawUpstreamDetailsAndSecrets(int statusCode, string reasonPhrase)
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLiveHttp400Or422ScrubbingTest(statusCode, reasonPhrase);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLiveHttp400Or422ScrubbingTest(int statusCode, string reasonPhrase)
        {
            const string secret = "custom-secret-777";
            const string confidential = "CONFIDENTIAL_SEGMENT_XYZ";
            var responseBody = "{\"error\":{\"message\":\"Invalid payload with " + secret + " and " + confidential + "\"}}";

            using (var server = new ScriptedLoopbackServer(_ => (statusCode, reasonPhrase, "application/json", responseBody)))
            {
                var settings = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = server.BaseUrl,
                    Model = "local-model",
                    EnableCache = false,
                    UiLanguage = "en"
                };

                var provider = new LlmTranslationProvider(settings, secret);
                var pair = new LanguagePair("en-US", "tr-TR");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var seg = new Segment(pair.SourceCulture);
                seg.Add("Hello");

                var ex = Assert.Throws<HttpRequestException>(() => direction.SearchSegment(new SearchSettings(), seg));
                Assert.Contains(statusCode.ToString(), ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(secret, ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain(confidential, ex.Message, StringComparison.Ordinal);
                Assert.DoesNotContain("Details:", ex.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Theory]
        [InlineData("TAG_INTEGRITY: missing tag", "inline tags")]
        [InlineData("OpenAI refused the translation request.", "content policy")]
        [InlineData("DeepSeek response did not complete normally (finish_reason: content_filter).", "content policy")]
        [InlineData("Anthropic response did not complete normally (stop_reason: refusal).", "content policy")]
        [InlineData("DeepSeek response did not complete normally (finish_reason: length).", "token limit")]
        [InlineData("OpenAI response was truncated (status: incomplete).", "token limit")]
        [InlineData("Anthropic response did not complete normally (stop_reason: max_tokens).", "token limit")]
        [InlineData("OpenAI API response exceeded maximum allowed size.", "4 MB")]
        [InlineData("DeepSeek returned an empty response body.", "empty translation")]
        [InlineData("OpenAI response did not contain output text.", "empty translation")]
        [InlineData("OpenAI response failed: internal error", "failed or invalid")]
        [InlineData("DeepSeek returned an invalid JSON response.", "failed or invalid")]
        [InlineData("OpenAI response could not be parsed.", "failed or invalid")]
        public void ProviderErrorDescriber_DescribeForLiveTranslation_ClassifiesNonHttpErrorsWithoutMisreportingReachability(
            string rawError,
            string expectedPhrase)
        {
            var described = InvokeDescribeForLiveTranslation(
                LlmProviderKind.OpenAI,
                rawError,
                "en",
                "https://api.openai.com/v1/responses",
                "sk-secret");

            Assert.Contains(expectedPhrase, described, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Could not reach", described, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Details:", described, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void LanguageDirection_LiveNonHttpErrors_AreCategorizedAccuratelyWithoutReachabilityMisreport()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLiveNonHttpErrorCategorizationTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLiveNonHttpErrorCategorizationTest()
        {
            var pair = new LanguagePair("en-US", "tr-TR");
            var plainSeg = new Segment(pair.SourceCulture);
            plainSeg.Add("Hello world");

            // 1) Content-policy refusal (finish_reason: content_filter)
            using (var server = new ScriptedLoopbackServer(_ =>
                (200, "OK", "application/json", "{\"choices\":[{\"finish_reason\":\"content_filter\",\"message\":{\"content\":\"x\"}}]}")))
            {
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    CreateCustomDirection(server.BaseUrl, pair).SearchSegment(new SearchSettings(), plainSeg));
                Assert.Contains("content policy", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Could not reach", ex.Message, StringComparison.OrdinalIgnoreCase);
            }

            // 2) Token truncation (finish_reason: length)
            using (var server = new ScriptedLoopbackServer(_ =>
                (200, "OK", "application/json", "{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"cut\"}}]}")))
            {
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    CreateCustomDirection(server.BaseUrl, pair).SearchSegment(new SearchSettings(), plainSeg));
                Assert.Contains("token limit", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Could not reach", ex.Message, StringComparison.OrdinalIgnoreCase);
            }

            // 3) Invalid JSON
            using (var server = new ScriptedLoopbackServer(_ =>
                (200, "OK", "application/json", "{not valid json")))
            {
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    CreateCustomDirection(server.BaseUrl, pair).SearchSegment(new SearchSettings(), plainSeg));
                Assert.Contains("failed or invalid", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Could not reach", ex.Message, StringComparison.OrdinalIgnoreCase);
            }

            // 4) Empty response body
            using (var server = new ScriptedLoopbackServer(_ =>
                (200, "OK", "application/json", string.Empty)))
            {
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    CreateCustomDirection(server.BaseUrl, pair).SearchSegment(new SearchSettings(), plainSeg));
                Assert.Contains("empty", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Could not reach", ex.Message, StringComparison.OrdinalIgnoreCase);
            }

            // 5) Oversized (>4 MB) response body
            var oversizedPayload = new string('x', (4 * 1024 * 1024) + 64);
            using (var server = new ScriptedLoopbackServer(_ =>
                (200, "OK", "application/json", oversizedPayload)))
            {
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    CreateCustomDirection(server.BaseUrl, pair).SearchSegment(new SearchSettings(), plainSeg));
                Assert.Contains("4 MB", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Could not reach", ex.Message, StringComparison.OrdinalIgnoreCase);
            }

            // 6) TAG_INTEGRITY failure on tagged segment
            var taggedSeg = new Segment(pair.SourceCulture);
            taggedSeg.Add(new Tag(TagType.Start, "b", 1));
            taggedSeg.Add("Bold text");
            taggedSeg.Add(new Tag(TagType.End, "b", 1));

            using (var server = new ScriptedLoopbackServer(_ =>
                (200, "OK", "application/json", "{\"choices\":[{\"message\":{\"content\":\"Kalin metin\"}}]}")))
            {
                var ex = Assert.Throws<InvalidOperationException>(() =>
                    CreateCustomDirection(server.BaseUrl, pair).SearchSegment(new SearchSettings(), taggedSeg));
                Assert.Contains("inline tags", ex.Message, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("Could not reach", ex.Message, StringComparison.OrdinalIgnoreCase);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static LlmTranslationProviderLanguageDirection CreateCustomDirection(string endpoint, LanguagePair pair)
        {
            var provider = new LlmTranslationProvider(
                new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = endpoint,
                    Model = "local-model",
                    EnableCache = false,
                    UiLanguage = "en"
                },
                string.Empty);
            return (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
        }

        // =========================================================================
        // 4. RefreshStatusInfo() & LoadState() CredentialStore / In-Memory Lifecycle
        // =========================================================================

        [Fact]
        public void RefreshStatusInfoAndLoadState_PreserveCredentialStoreInMemoryKeyAndReloadApprovedCustomKey()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunRefreshStatusAndLoadStateLifecycleTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunRefreshStatusAndLoadStateLifecycleTest()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);

                // 1) Key ONLY in credentialStore (empty DPAPI dir): RefreshStatusInfo preserves Available == true and key
                var store = new InMemoryCredentialStore();
                var openAiUri = new Uri("tradosllm://openai");
                store.AddCredential(openAiUri, new TranslationProviderCredential(DpapiSecretStore.Protect("sk-store-only-key"), true));
                Assert.Empty(Directory.GetFiles(tempDir, "*.dpapi"));

                var factory = new LlmTranslationProviderFactory();
                var openAiState = new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" }.SerializeState();
                var storeProvider = (LlmTranslationProvider)factory.CreateTranslationProvider(openAiUri, openAiState, store);
                Assert.True(storeProvider.StatusInfo.Available);
                Assert.Equal("sk-store-only-key", GetProviderApiKey(storeProvider));

                storeProvider.RefreshStatusInfo();
                Assert.True(storeProvider.StatusInfo.Available);
                Assert.Equal("sk-store-only-key", GetProviderApiKey(storeProvider));

                // 2) Pure in-memory provider (empty DPAPI dir): RefreshStatusInfo preserves "in-memory-key"
                var inMemoryProvider = new LlmTranslationProvider(
                    new ProviderSettings { Provider = LlmProviderKind.OpenAI, UiLanguage = "en" },
                    "in-memory-key");
                Assert.True(inMemoryProvider.StatusInfo.Available);
                inMemoryProvider.RefreshStatusInfo();
                Assert.True(inMemoryProvider.StatusInfo.Available);
                Assert.Equal("in-memory-key", GetProviderApiKey(inMemoryProvider));

                // 3) Untrusted Custom provider -> approve & save key in credentialStore -> LoadState(sameOrigin) reloads key & Available == true
                const string customEndpoint = "https://reload-origin.example.test/v1/chat/completions";
                var customUri = new Uri("tradosllm://custom");
                var customState = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = customEndpoint,
                    Model = "local-model",
                    UiLanguage = "en"
                }.SerializeState();
                var customStore = new InMemoryCredentialStore();

                var customProvider = (LlmTranslationProvider)factory.CreateTranslationProvider(customUri, customState, customStore);
                Assert.False(customProvider.StatusInfo.Available);
                Assert.Equal(string.Empty, GetProviderApiKey(customProvider));

                DpapiSecretStore.SaveApiKey(customUri, customStore, "custom-reloaded-secret", customEndpoint);
                customProvider.LoadState(customState);

                Assert.True(customProvider.StatusInfo.Available);
                Assert.Equal("custom-reloaded-secret", GetProviderApiKey(customProvider));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        // =========================================================================
        // 5. Query/Fragment Rejection at Deserialization & Client Boundaries
        // =========================================================================

        [Theory]
        [InlineData(LlmProviderKind.OpenAI, "https://api.openai.com/v1/responses?query=1")]
        [InlineData(LlmProviderKind.OpenAI, "https://api.openai.com/v1/responses#frag")]
        [InlineData(LlmProviderKind.DeepSeek, "https://api.deepseek.com/chat/completions?query=1")]
        [InlineData(LlmProviderKind.Anthropic, "https://api.anthropic.com/v1/messages#frag")]
        [InlineData(LlmProviderKind.Custom, "https://custom.example.test/v1/chat/completions?query=1")]
        [InlineData(LlmProviderKind.Custom, "http://localhost:1234/v1/chat/completions#frag")]
        public void IsAllowedEndpoint_RejectsQueryAndFragment(LlmProviderKind provider, string endpoint)
        {
            Assert.False(ProviderSettings.IsAllowedEndpoint(provider, endpoint));
        }

        [Fact]
        public void DeserializeStateAndClientConstructors_RejectQueryAndFragmentInEndpoint()
        {
            const string dirtyState = "{\"provider\":\"OpenAI\",\"endpoint\":\"https://api.openai.com/v1/responses?injected=1#frag\",\"model\":\"gpt-6.2-astra\"}";
            var restored = ProviderSettings.DeserializeState(dirtyState, LlmProviderKind.OpenAI);
            Assert.Equal("https://api.openai.com/v1/responses", restored.Endpoint);

            Assert.Throws<ArgumentException>(() => new DeepSeekChatTranslationClient(new DeepSeekClientOptions
            {
                Endpoint = "https://api.deepseek.com/chat/completions?q=1",
                ApiKey = "sk-test",
                Model = "deepseek-flash"
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiResponsesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.openai.com/v1/responses#frag",
                ApiKey = "sk-test",
                Model = "gpt-6.2-astra",
                AllowedHost = "api.openai.com"
            }));

            Assert.Throws<ArgumentException>(() => new AnthropicMessagesTranslationClient(new LlmClientOptions
            {
                Endpoint = "https://api.anthropic.com/v1/messages?q=1#frag",
                ApiKey = "sk-ant-test",
                Model = "claude-sonnet-5-5",
                AllowedHost = "api.anthropic.com"
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions?q=1",
                Model = "local",
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            }));
        }

        // =========================================================================
        // 6. Remaining Edge & Boundary Branches
        // =========================================================================

        [Fact]
        public void LanguageDirection_NullInputs_BatchWithContextFallback_AndEnabledTranslationUnitOverloads()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunLanguageDirectionEdgeCasesTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunLanguageDirectionEdgeCasesTest()
        {
            var pair = new LanguagePair("en-US", "tr-TR");
            var searchSettings = new SearchSettings();

            var capturedBodies = new List<string>();
            using (var server = new ScriptedLoopbackServer(body =>
            {
                capturedBodies.Add(body);
                return (200, "OK", "application/json", "{\"choices\":[{\"message\":{\"content\":\"Ceviri-" + capturedBodies.Count + "\"}}]}");
            }))
            {
                var provider = new LlmTranslationProvider(
                    new ProviderSettings
                    {
                        Provider = LlmProviderKind.Custom,
                        Endpoint = server.BaseUrl,
                        Model = "local-model",
                        EnableCache = false,
                        EnableBatch = true,
                        BatchSize = 5,
                        ContextSegmentCount = 1,
                        UiLanguage = "en"
                    },
                    string.Empty);
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);

                // Null guards
                Assert.Empty(direction.SearchSegments(searchSettings, null));
                Assert.Empty(direction.SearchSegmentsMasked(searchSettings, null, null));
                Assert.Empty(direction.SearchTranslationUnits(searchSettings, null));
                Assert.Empty(direction.SearchTranslationUnitsMasked(searchSettings, null, null));
                Assert.Equal(0, direction.SearchTranslationUnit(searchSettings, null).Count);
                Assert.Equal(0, direction.SearchSegment(searchSettings, null).Count);

                // EnableBatch == true + ContextSegmentCount > 0 falls back to per-segment context translation
                var s1 = new Segment(pair.SourceCulture);
                s1.Add("First sentence");
                var s2 = new Segment(pair.SourceCulture);
                s2.Add("Second sentence");

                var batchFallbackResults = direction.SearchSegments(searchSettings, new[] { s1, s2 });
                Assert.Equal(2, batchFallbackResults.Length);
                Assert.Equal(2, capturedBodies.Count);
                Assert.Contains("Next: Second sentence", capturedBodies[0], StringComparison.Ordinal);
                Assert.Contains("Previous: First sentence", capturedBodies[1], StringComparison.Ordinal);

                // Enabled SearchTranslationUnits & SearchTranslationUnitsMasked
                capturedBodies.Clear();
                var tu1 = new TranslationUnit(s1.Duplicate(), new Segment(pair.TargetCulture));
                var tu2 = new TranslationUnit(s2.Duplicate(), new Segment(pair.TargetCulture));

                var tuResults = direction.SearchTranslationUnits(searchSettings, new[] { tu1, tu2 });
                Assert.Equal(2, tuResults.Length);
                Assert.Equal(1, tuResults[0].Count);
                Assert.Equal(1, tuResults[1].Count);

                var maskedResults = direction.SearchTranslationUnitsMasked(searchSettings, new[] { tu1, tu2 }, new[] { false, true });
                Assert.Equal(2, maskedResults.Length);
                Assert.Null(maskedResults[0]);
                Assert.NotNull(maskedResults[1]);
                Assert.Equal(1, maskedResults[1].Count);
            }
        }

        [Fact]
        public void LlmTranslationProvider_MismatchOnApprovedCustom_CorruptedTrustMarkers_AndLanguageDirectionGuards()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunProviderEdgeCasesTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RunProviderEdgeCasesTest()
        {
            var tempDir = CreateTempDirectory();
            try
            {
                SetLocalStorageDirectoryResolver(() => tempDir);

                // LoadState with providerMismatch on an approved Custom provider sets Available == false
                const string customEndpoint = "https://approved-custom.example.test/v1/chat/completions";
                var store = new InMemoryCredentialStore();
                DpapiSecretStore.SaveApiKey(new Uri("tradosllm://custom"), store, "custom-secret", customEndpoint);

                var factory = new LlmTranslationProviderFactory();
                var validCustomState = new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = customEndpoint,
                    Model = "local-model"
                }.SerializeState();
                var provider = (LlmTranslationProvider)factory.CreateTranslationProvider(new Uri("tradosllm://custom"), validCustomState, store);
                Assert.True(provider.StatusInfo.Available);

                var mismatchedState = new ProviderSettings
                {
                    Provider = LlmProviderKind.OpenAI,
                    Model = "gpt-6.2-astra"
                }.SerializeState();
                provider.LoadState(mismatchedState);
                Assert.False(provider.StatusInfo.Available);
                Assert.Equal(string.Empty, GetProviderApiKey(provider));

                // SupportsLanguageDirection & GetLanguageDirection null/invalid guards
                Assert.False(provider.SupportsLanguageDirection(null));
                Assert.Throws<ArgumentException>(() => provider.GetLanguageDirection(null));

                // DpapiSecretStore.IsTrustedCustomEndpoint rejects corrupted custom-trust markers & accepts valid custom-*-apikey
                const string endpointWithCorruptTrust = "https://corrupt-trust.example.test/v1/chat/completions";
                var corruptStore = new InMemoryCredentialStore();
                DpapiSecretStore.ApproveCustomEndpoint(endpointWithCorruptTrust, corruptStore);

                // Corrupt both disk marker and store marker
                var markerFiles = Directory.GetFiles(tempDir, "custom-*-trusted.dpapi");
                Assert.NotEmpty(markerFiles);
                foreach (var markerFile in markerFiles)
                {
                    File.WriteAllText(markerFile, "NOT_VALID_BASE64!!!", Encoding.UTF8);
                }

                // Replace trust credential in store with corrupted value
                corruptStore.CorruptAllCredentials("NOT_VALID_BASE64!!!");
                Assert.False(DpapiSecretStore.IsTrustedCustomEndpoint(endpointWithCorruptTrust, corruptStore));

                // Write a valid custom-*-apikey.dpapi file (without trust marker) and verify IsTrustedCustomEndpoint accepts it
                const string endpointWithApiKeyOnly = "https://apikey-trust.example.test/v1/chat/completions";
                var apiKeyOnlyStore = new InMemoryCredentialStore();
                DpapiSecretStore.SaveApiKey(new Uri("tradosllm://custom"), apiKeyOnlyStore, "sk-custom-valid", endpointWithApiKeyOnly);
                // Delete the trusted marker file and remove trust credential from store, leaving only apikey entry
                foreach (var markerFile in Directory.GetFiles(tempDir, "custom-*-trusted.dpapi"))
                {
                    File.Delete(markerFile);
                }

                apiKeyOnlyStore.RemoveTrustCredentials();
                Assert.True(DpapiSecretStore.IsTrustedCustomEndpoint(endpointWithApiKeyOnly, apiKeyOnlyStore));
                // Also test disk-only apikey file fallback (null store)
                Assert.True(DpapiSecretStore.IsTrustedCustomEndpoint(endpointWithApiKeyOnly, null));
            }
            finally
            {
                DeleteDirectoryQuietly(tempDir);
            }
        }

        [Fact]
        public async Task LlmClients_ErrorExtractionCharsetHandlingAndOptionRequestValidation()
        {
            // 1) HTML 502 gateway body & string "error":"..." in TryExtractErrorMessage
            var options = new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                MaxRetries = 0,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            };

            using (var http502 = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)
                {
                    ReasonPhrase = "Bad Gateway",
                    Content = new StringContent("<html><body>502 Bad Gateway</body></html>", Encoding.UTF8, "text/html")
                }))))
            using (var client502 = new OpenAiCompatibleChatCompletionsClient(options, http502))
            {
                var ex = await Assert.ThrowsAnyAsync<HttpRequestException>(
                    () => client502.TranslateAsync(new ChatTranslationRequest { SourceText = "Hi", TargetLanguage = "Turkish" }, CancellationToken.None));
                Assert.Contains("502", ex.Message, StringComparison.Ordinal);
                Assert.Contains("502 Bad Gateway", ex.Message, StringComparison.Ordinal);
            }

            using (var httpStrErr = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("{\"error\":\"plain string error detail\"}", Encoding.UTF8, "application/json")
                }))))
            using (var clientStrErr = new OpenAiCompatibleChatCompletionsClient(options, httpStrErr))
            {
                var ex = await Assert.ThrowsAnyAsync<HttpRequestException>(
                    () => clientStrErr.TranslateAsync(new ChatTranslationRequest { SourceText = "Hi", TargetLanguage = "Turkish" }, CancellationToken.None));
                Assert.Contains("plain string error detail", ex.Message, StringComparison.Ordinal);
            }

            // 2) Content-Type: application/json; charset="iso-8859-1" & invalid charset fallback to UTF-8
            var latin1Bytes = Encoding.GetEncoding("iso-8859-1").GetBytes("{\"choices\":[{\"message\":{\"content\":\"caf\u00E9\"}}]}");
            using (var httpLatin1 = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
            {
                var content = new ByteArrayContent(latin1Bytes);
                content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=\"iso-8859-1\"");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            })))
            using (var clientLatin1 = new OpenAiCompatibleChatCompletionsClient(options, httpLatin1))
            {
                var res = await clientLatin1.TranslateAsync(new ChatTranslationRequest { SourceText = "coffee", TargetLanguage = "French" }, CancellationToken.None);
                Assert.Equal("caf\u00E9", res.TranslatedText);
            }

            var utf8Bytes = Encoding.UTF8.GetBytes("{\"choices\":[{\"message\":{\"content\":\"Merhaba d\u00FCnya\"}}]}");
            using (var httpBadCharset = new HttpClient(new RecordingHttpMessageHandler((req, ct) =>
            {
                var content = new ByteArrayContent(utf8Bytes);
                content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=not-a-real-charset");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            })))
            using (var clientBadCharset = new OpenAiCompatibleChatCompletionsClient(options, httpBadCharset))
            {
                var res = await clientBadCharset.TranslateAsync(new ChatTranslationRequest { SourceText = "Hello", TargetLanguage = "Turkish" }, CancellationToken.None);
                Assert.Equal("Merhaba d\u00FCnya", res.TranslatedText);
            }

            // 3) ValidateOptions: Timeout <= 0, MaxRetries < 0, empty Model, RequireApiKey empty key
            Assert.Throws<ArgumentOutOfRangeException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                Timeout = TimeSpan.Zero,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            }));

            Assert.Throws<ArgumentOutOfRangeException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                MaxRetries = -1,
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "   ",
                AllowInsecureEndpoint = true,
                RequireApiKey = false
            }));

            Assert.Throws<ArgumentException>(() => new OpenAiCompatibleChatCompletionsClient(new LlmClientOptions
            {
                Endpoint = "http://localhost:1234/v1/chat/completions",
                Model = "local",
                ApiKey = "   ",
                AllowInsecureEndpoint = true,
                RequireApiKey = true
            }));

            // 4) ValidateRequest: null, empty SourceText, empty TargetLanguage
            using (var validClient = new OpenAiCompatibleChatCompletionsClient(options))
            {
                await Assert.ThrowsAsync<ArgumentNullException>(() => validClient.TranslateAsync(null, CancellationToken.None));
                await Assert.ThrowsAsync<ArgumentException>(() => validClient.TranslateAsync(
                    new ChatTranslationRequest { SourceText = "   ", TargetLanguage = "Turkish" },
                    CancellationToken.None));
                await Assert.ThrowsAsync<ArgumentException>(() => validClient.TranslateAsync(
                    new ChatTranslationRequest { SourceText = "Hello", TargetLanguage = "   " },
                    CancellationToken.None));
            }
        }

        [Fact]
        public void TagPlaceholderCodec_UnpairedAndOverlappingSourceTags_DoNotEnforceStrictNesting()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunUnpairedAndOverlappingTagsTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunUnpairedAndOverlappingTagsTest()
        {
            // Overlapping source tags: Start(1) Start(2) End(1) End(2)
            var overlappingElements = new[]
            {
                TaggedTextElement.FromTag(new Tag(TagType.Start, "a", 1)),
                TaggedTextElement.FromText("one "),
                TaggedTextElement.FromTag(new Tag(TagType.Start, "b", 2)),
                TaggedTextElement.FromText("two "),
                TaggedTextElement.FromTag(new Tag(TagType.End, "a", 1)),
                TaggedTextElement.FromText("three"),
                TaggedTextElement.FromTag(new Tag(TagType.End, "b", 2))
            };

            var encodedOverlap = TagPlaceholderCodec.Encode(overlappingElements);
            Assert.Contains(":U", encodedOverlap.TagSignature, StringComparison.Ordinal);
            Assert.DoesNotContain(":P", encodedOverlap.TagSignature, StringComparison.Ordinal);

            // Because overlapping anchors are treated as unpaired, Restore accepts valid token presence without pairing exception
            var restoredOverlap = encodedOverlap.Restore(encodedOverlap.Text);
            Assert.Equal(7, restoredOverlap.Count);

            // Unpaired Start(1) with no matching End(1)
            var unpairedElements = new[]
            {
                TaggedTextElement.FromTag(new Tag(TagType.Start, "b", 1)),
                TaggedTextElement.FromText("only start")
            };
            var encodedUnpaired = TagPlaceholderCodec.Encode(unpairedElements);
            Assert.Contains(":U", encodedUnpaired.TagSignature, StringComparison.Ordinal);
            var restoredUnpaired = encodedUnpaired.Restore(encodedUnpaired.Text);
            Assert.Equal(2, restoredUnpaired.Count);
        }

        [Fact]
        public async Task CacheOverwriteMru_DeserializeClamping_BatchCodecInvalidJson_AndMixedWhitespaceSameLangBatch()
        {
            // 1) TranslationMemoryCache.Set overwrite + MRU promotion
            var cache = new TranslationMemoryCache(2);
            var keyA = TranslationCacheKey.Create("A", "en", "tr", "m", "p");
            var keyB = TranslationCacheKey.Create("B", "en", "tr", "m", "p");
            var keyC = TranslationCacheKey.Create("C", "en", "tr", "m", "p");

            cache.Set(keyA, "A1");
            cache.Set(keyB, "B1");
            cache.Set(keyA, "A2"); // Overwrites and promotes A to MRU
            cache.Set(keyC, "C1"); // Should evict B, keeping A and C

            Assert.True(cache.TryGet(keyA, out var valA));
            Assert.Equal("A2", valA);
            Assert.False(cache.TryGet(keyB, out _));
            Assert.True(cache.TryGet(keyC, out var valC));
            Assert.Equal("C1", valC);

            // 2) DeserializeState timeoutSeconds / temperature clamping
            var lowClamped = ProviderSettings.DeserializeState("{\"timeoutSeconds\":1,\"temperature\":-3.5}");
            Assert.Equal(ProviderSettings.MinTimeoutSeconds, lowClamped.TimeoutSeconds);
            Assert.Equal(0.0, lowClamped.Temperature);

            var highClamped = ProviderSettings.DeserializeState("{\"timeoutSeconds\":9999,\"temperature\":9.5}");
            Assert.Equal(ProviderSettings.MaxTimeoutSeconds, highClamped.TimeoutSeconds);
            Assert.Equal(2.0, highClamped.Temperature);

            // 3) BatchTranslationCodec.ParseResponse missing "translations" / non-string element
            Assert.Throws<FormatException>(() => BatchTranslationCodec.ParseResponse("{\"items\":[\"a\"]}", 1));
            Assert.Throws<FormatException>(() => BatchTranslationCodec.ParseResponse("{\"translations\":[123]}", 1));

            // 4) TranslateBatchAsync mixed whitespace ["Hello", "   ", "World"] & same-language batch
            var clientCalls = 0;
            var stubClient = new StubTranslationClient(req =>
            {
                clientCalls++;
                return "{\"translations\":[\"Merhaba\",\"D\u00FCnya\"]}";
            });
            var pipeline = new TranslationPipeline(new ProviderSettings { EnableCache = false }, stubClient, new TranslationMemoryCache(10));

            var mixedResult = await pipeline.TranslateBatchAsync(
                new[] { "Hello", "   ", "World" },
                "English",
                "Turkish",
                CancellationToken.None);
            Assert.Equal(new[] { "Merhaba", "   ", "D\u00FCnya" }, mixedResult);
            Assert.Equal(1, clientCalls);

            // Same-language batch returns unchanged without calling client
            var sameLangResult = await pipeline.TranslateBatchAsync(
                new[] { "Hello", "World" },
                "English",
                "English",
                CancellationToken.None);
            Assert.Equal(new[] { "Hello", "World" }, sameLangResult);
            Assert.Equal(1, clientCalls);
        }

        [Fact]
        public void SettingsViewModel_CredentialPromptMode_CustomEndpointLoaderCaching_AndCommands()
        {
            // 1) IsCredentialPrompt == true disables non-credential editing
            var promptVm = CreateSettingsViewModel(
                new ProviderSettings { Provider = LlmProviderKind.OpenAI },
                "sk-initial",
                null,
                null,
                true,
                isCredentialPrompt: true);

            Assert.True(promptVm.IsCredentialPrompt);
            Assert.False(promptVm.IsFullSettingsMode);
            Assert.False(promptVm.CanEditNonCredentialFields);
            Assert.False(promptVm.IsProviderSelectionEnabled);
            Assert.False(promptVm.IsEndpointEditable);

            // 2) Typing invalid intermediate Custom URLs does NOT invoke apiKeyLoader; valid origin invokes once then hits cache
            var loaderCalls = new List<string>();
            var customVm = CreateSettingsViewModel(
                new ProviderSettings
                {
                    Provider = LlmProviderKind.Custom,
                    Endpoint = "http://localhost:1234/v1/chat/completions",
                    Model = "local-model"
                },
                "initial-local-key",
                (kind, endpoint) =>
                {
                    loaderCalls.Add(kind + "|" + endpoint);
                    return "loaded-for-" + endpoint;
                },
                null,
                true,
                isCredentialPrompt: false);

            // Invalid intermediate URLs must not invoke loader
            customVm.Endpoint = "https://";
            customVm.Endpoint = "http://remote-insecure.example.test/v1/chat/completions";
            customVm.Endpoint = "https://valid.example.test/v1/chat/completions?q=1";
            Assert.Empty(loaderCalls);

            // Valid Custom origin invokes loader once
            const string validOrigin1 = "https://origin-one.example.test/v1/chat/completions";
            customVm.Endpoint = validOrigin1;
            Assert.Single(loaderCalls);
            Assert.Equal("loaded-for-" + validOrigin1, customVm.ApiKey);

            // Switch to another valid origin, then back -> second visit hits in-memory cache
            const string validOrigin2 = "https://origin-two.example.test/v1/chat/completions";
            customVm.Endpoint = validOrigin2;
            Assert.Equal(2, loaderCalls.Count);

            customVm.Endpoint = validOrigin1;
            Assert.Equal(2, loaderCalls.Count);
            Assert.Equal("loaded-for-" + validOrigin1, customVm.ApiKey);

            // 3) CancelCommand, ResetPromptCommand, ToggleApiKeyVisibilityCommand
            bool? closeAccepted = null;
            customVm.CloseRequested += (_, accepted) => closeAccepted = accepted;
            customVm.CancelCommand.Execute(null);
            Assert.False(closeAccepted);

            customVm.PromptTemplate = "Custom template {text}";
            customVm.ResetPromptCommand.Execute(null);
            Assert.Equal(ProviderSettings.DefaultPromptTemplate, customVm.PromptTemplate);

            Assert.False(customVm.IsApiKeyVisible);
            customVm.ToggleApiKeyVisibilityCommand.Execute(null);
            Assert.True(customVm.IsApiKeyVisible);
            customVm.ToggleApiKeyVisibilityCommand.Execute(null);
            Assert.False(customVm.IsApiKeyVisible);
        }

        // =========================================================================
        // Helpers
        // =========================================================================

        private sealed class StubTranslationClient : IChatTranslationClient
        {
            private readonly Func<ChatTranslationRequest, string> _handler;

            public StubTranslationClient(Func<ChatTranslationRequest, string> handler)
            {
                _handler = handler;
            }

            public Task<ChatTranslationResponse> TranslateAsync(ChatTranslationRequest request, CancellationToken cancellationToken)
            {
                return Task.FromResult(new ChatTranslationResponse
                {
                    TranslatedText = _handler(request),
                    Model = "stub-model"
                });
            }
        }

        private sealed class InMemoryCredentialStore : ITranslationProviderCredentialStore
        {
            private readonly Dictionary<Uri, TranslationProviderCredential> _store = new Dictionary<Uri, TranslationProviderCredential>();

            public void AddCredential(Uri uri, TranslationProviderCredential credential)
            {
                _store[uri] = credential;
            }

            public void Clear()
            {
                _store.Clear();
            }

            public TranslationProviderCredential GetCredential(Uri uri)
            {
                return _store.TryGetValue(uri, out var credential) ? credential : null;
            }

            public void RemoveCredential(Uri uri)
            {
                _store.Remove(uri);
            }

            public void CorruptAllCredentials(string corruptedValue)
            {
                var keys = new List<Uri>(_store.Keys);
                foreach (var key in keys)
                {
                    _store[key] = new TranslationProviderCredential(corruptedValue, true);
                }
            }

            public void RemoveTrustCredentials()
            {
                var toRemove = new List<Uri>();
                foreach (var key in _store.Keys)
                {
                    if (string.Equals(key.Host, "custom-trust", StringComparison.OrdinalIgnoreCase))
                    {
                        toRemove.Add(key);
                    }
                }

                foreach (var key in toRemove)
                {
                    _store.Remove(key);
                }
            }
        }

        private sealed class InterfaceProxy : RealProxy
        {
            private readonly Type _interfaceType;
            private readonly Func<IMethodCallMessage, object> _handler;

            private InterfaceProxy(Type interfaceType, Func<IMethodCallMessage, object> handler)
                : base(interfaceType)
            {
                _interfaceType = interfaceType;
                _handler = handler;
            }

            public static T Create<T>(Func<IMethodCallMessage, object> handler) where T : class
            {
                return (T)new InterfaceProxy(typeof(T), handler).GetTransparentProxy();
            }

            public override IMessage Invoke(IMessage msg)
            {
                var call = (IMethodCallMessage)msg;
                object result;
                switch (call.MethodName)
                {
                    case "GetHashCode":
                        result = RuntimeHelpers.GetHashCode(this);
                        break;
                    case "Equals":
                        result = ReferenceEquals(GetTransparentProxy(), call.InArgs[0]);
                        break;
                    case "GetType":
                        result = _interfaceType;
                        break;
                    case "ToString":
                        result = _interfaceType.Name;
                        break;
                    default:
                        result = _handler(call);
                        break;
                }

                return new ReturnMessage(result, null, 0, call.LogicalCallContext, call);
            }
        }

        private sealed class ScriptedLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly Func<string, (int StatusCode, string ReasonPhrase, string ContentType, string Body)> _responder;
            private readonly object _activeHandlersSync = new object();
            private readonly List<TcpClient> _activeClients = new List<TcpClient>();
            private readonly List<Task> _activeHandlers = new List<Task>();
            private readonly Task _loopTask;
            private bool _disposed;

            public ScriptedLoopbackServer(Func<string, (int StatusCode, string ReasonPhrase, string ContentType, string Body)> responder)
            {
                _responder = responder;
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/v1/chat/completions";
                _loopTask = Task.Run(AcceptLoopAsync);
            }

            public string BaseUrl { get; }

            private async Task AcceptLoopAsync()
            {
                while (!_cts.IsCancellationRequested)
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

                    lock (_activeHandlersSync)
                    {
                        if (_disposed)
                        {
                            try { client.Close(); } catch { }
                            break;
                        }

                        _activeClients.Add(client);
                        Task handlerTask = null;
                        handlerTask = Task.Run(async () =>
                        {
                            try
                            {
                                await HandleClientAsync(client, _cts.Token).ConfigureAwait(false);
                            }
                            finally
                            {
                                lock (_activeHandlersSync)
                                {
                                    _activeClients.Remove(client);
                                    _activeHandlers.Remove(handlerTask);
                                }
                            }
                        });
                        _activeHandlers.Add(handlerTask);
                    }
                }
            }

            private async Task HandleClientAsync(TcpClient client, CancellationToken cancellationToken)
            {
                using (client)
                {
                    try
                    {
                        var stream = client.GetStream();
                        var requestBody = await ReadHttpRequestBodyAsync(stream, cancellationToken).ConfigureAwait(false);
                        var response = _responder(requestBody);
                        var bodyBytes = Encoding.UTF8.GetBytes(response.Body ?? string.Empty);
                        var header = string.Format(
                            "HTTP/1.1 {0} {1}\r\nContent-Type: {2}\r\nContent-Length: {3}\r\nConnection: close\r\n\r\n",
                            response.StatusCode,
                            response.ReasonPhrase,
                            response.ContentType,
                            bodyBytes.Length);
                        var headerBytes = Encoding.ASCII.GetBytes(header);
                        await stream.WriteAsync(headerBytes, 0, headerBytes.Length, cancellationToken).ConfigureAwait(false);
                        if (bodyBytes.Length > 0)
                        {
                            await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length, cancellationToken).ConfigureAwait(false);
                        }

                        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                    }
                }
            }

            private static async Task<string> ReadHttpRequestBodyAsync(NetworkStream stream, CancellationToken cancellationToken)
            {
                var buffer = new byte[4096];
                using (var ms = new MemoryStream())
                {
                    var headerEnd = -1;
                    var contentLength = 0;
                    while (!cancellationToken.IsCancellationRequested)
                    {
                        var read = await stream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                        if (read <= 0)
                        {
                            break;
                        }

                        ms.Write(buffer, 0, read);
                        var data = ms.ToArray();
                        if (headerEnd < 0)
                        {
                            headerEnd = FindHeaderEnd(data);
                            if (headerEnd >= 0)
                            {
                                var headers = Encoding.ASCII.GetString(data, 0, headerEnd);
                                contentLength = ParseContentLength(headers);
                            }
                        }

                        if (headerEnd >= 0 && data.Length >= headerEnd + 4 + contentLength)
                        {
                            return Encoding.UTF8.GetString(data, headerEnd + 4, contentLength);
                        }
                    }

                    return string.Empty;
                }
            }

            private static int FindHeaderEnd(byte[] data)
            {
                for (var i = 0; i <= data.Length - 4; i++)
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
                foreach (var line in lines)
                {
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        var value = line.Substring("Content-Length:".Length).Trim();
                        if (int.TryParse(value, out var length))
                        {
                            return length;
                        }
                    }
                }

                return 0;
            }

            public void Dispose()
            {
                TcpClient[] clientsToClose;
                Task[] tasksToDrain;
                lock (_activeHandlersSync)
                {
                    _disposed = true;
                    clientsToClose = _activeClients.ToArray();
                    tasksToDrain = new Task[_activeHandlers.Count + 1];
                    tasksToDrain[0] = _loopTask;
                    for (var i = 0; i < _activeHandlers.Count; i++)
                    {
                        tasksToDrain[i + 1] = _activeHandlers[i];
                    }
                }

                _cts.Cancel();
                try
                {
                    _listener.Stop();
                }
                catch
                {
                }

                foreach (var client in clientsToClose)
                {
                    try
                    {
                        client.Close();
                    }
                    catch
                    {
                    }
                }

                try
                {
                    Task.WhenAll(tasksToDrain).Wait(TimeSpan.FromSeconds(2));
                }
                catch
                {
                }

                _cts.Dispose();
            }
        }
    }
}
