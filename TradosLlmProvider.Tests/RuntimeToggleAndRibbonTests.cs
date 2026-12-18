using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Sdl.Desktop.IntegrationApi.Extensions.Internal;
using Sdl.LanguagePlatform.Core;
using Sdl.LanguagePlatform.TranslationMemory;
using Sdl.LanguagePlatform.TranslationMemoryApi;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.Provider;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    [CollectionDefinition("PluginRuntimeState", DisableParallelization = true)]
    public sealed class PluginRuntimeStateCollection
    {
    }

    internal static class StudioAssemblyResolver
    {
        private static int _registered;

        public static void EnsureRegistered()
        {
            if (Interlocked.Exchange(ref _registered, 1) == 1)
            {
                return;
            }

            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                var studioDir = Environment.GetEnvironmentVariable("TRADOS_STUDIO18_DIR");
                if (string.IsNullOrWhiteSpace(studioDir))
                {
                    studioDir = Environment.GetEnvironmentVariable("TRADOS_STUDIO18_DIR", EnvironmentVariableTarget.User);
                }

                if (string.IsNullOrWhiteSpace(studioDir))
                {
                    return null;
                }

                var simpleName = new AssemblyName(args.Name).Name;
                var candidate = Path.Combine(studioDir, simpleName + ".dll");
                return File.Exists(candidate) ? Assembly.LoadFrom(candidate) : null;
            };
        }
    }

    [Collection("PluginRuntimeState")]
    public sealed class RuntimeToggleAndRibbonTests
    {
        static RuntimeToggleAndRibbonTests()
        {
            StudioAssemblyResolver.EnsureRegistered();
        }

        private static LanguagePair CreateEnToTr()
        {
            return new LanguagePair("en-US", "tr-TR");
        }

        private static Segment CreateSegment(LanguagePair pair, string text)
        {
            var segment = new Segment(pair.SourceCulture);
            segment.Add(text);
            return segment;
        }

        private static TranslationUnit CreateUnit(LanguagePair pair, string text)
        {
            return new TranslationUnit(CreateSegment(pair, text), new Segment(pair.TargetCulture));
        }

        private static ProviderSettings CreateLoopbackSettings(string endpoint, bool enableBatch)
        {
            return new ProviderSettings
            {
                Provider = LlmProviderKind.Custom,
                Endpoint = endpoint,
                Model = "test-model",
                EnableCache = true,
                EnableBatch = enableBatch,
                BatchSize = 4,
                ContextSegmentCount = 0,
                GlossaryText = string.Empty
            };
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AllSearchOverloads_WhenLlmOff_ReturnEmptyResultsAndMakeZeroHttpCalls(bool enableBatch)
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunAllSearchOverloadsWhenLlmOff(enableBatch);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunAllSearchOverloadsWhenLlmOff(bool enableBatch)
        {
            using (var server = new CountingOpenAiLoopbackServer("Merhaba"))
            {
                var pair = CreateEnToTr();
                var provider = new LlmTranslationProvider(CreateLoopbackSettings(server.BaseUrl, enableBatch), "test-key");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var settings = new SearchSettings();

                try
                {
                    PluginRuntimeState.IsTranslationEnabled = false;

                    var r1 = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.NotNull(r1);
                    Assert.Equal(0, r1.Count);

                    var r2 = direction.SearchText(settings, "Hello");
                    Assert.NotNull(r2);
                    Assert.Equal(0, r2.Count);

                    var r3 = direction.SearchTranslationUnit(settings, CreateUnit(pair, "Hello"));
                    Assert.NotNull(r3);
                    Assert.Equal(0, r3.Count);

                    var r4 = direction.SearchSegments(settings, new[] { CreateSegment(pair, "One"), CreateSegment(pair, "Two") });
                    Assert.Equal(2, r4.Length);
                    Assert.All(r4, sr =>
                    {
                        Assert.NotNull(sr);
                        Assert.Equal(0, sr.Count);
                    });

                    var r5 = direction.SearchSegmentsMasked(
                        settings,
                        new[] { CreateSegment(pair, "One"), CreateSegment(pair, "Two") },
                        new[] { true, false });
                    Assert.Equal(2, r5.Length);
                    Assert.NotNull(r5[0]);
                    Assert.Equal(0, r5[0].Count);
                    Assert.Null(r5[1]);

                    var r6 = direction.SearchTranslationUnits(settings, new[] { CreateUnit(pair, "One"), CreateUnit(pair, "Two") });
                    Assert.Equal(2, r6.Length);
                    Assert.All(r6, sr =>
                    {
                        Assert.NotNull(sr);
                        Assert.Equal(0, sr.Count);
                    });

                    var r7 = direction.SearchTranslationUnitsMasked(
                        settings,
                        new[] { CreateUnit(pair, "One"), CreateUnit(pair, "Two") },
                        new[] { false, true });
                    Assert.Equal(2, r7.Length);
                    Assert.Null(r7[0]);
                    Assert.NotNull(r7[1]);
                    Assert.Equal(0, r7[1].Count);

                    Assert.Equal(0, server.RequestCount);
                }
                finally
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                }
            }
        }

        [Fact]
        public void CachedSegment_WhenLlmOff_ReturnsEmptyWithoutApiCalls_AndResumesFromCacheWhenLlmOn()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunCachedSegmentToggleFlow();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunCachedSegmentToggleFlow()
        {
            using (var server = new CountingOpenAiLoopbackServer("Merhaba"))
            {
                var pair = CreateEnToTr();
                var provider = new LlmTranslationProvider(CreateLoopbackSettings(server.BaseUrl, enableBatch: false), "test-key");
                var direction = (LlmTranslationProviderLanguageDirection)provider.GetLanguageDirection(pair);
                var settings = new SearchSettings();

                try
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                    PluginRuntimeState.ConsumeCacheBypass();

                    var initial = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, initial.Count);
                    Assert.Equal("Merhaba", initial[0].MemoryTranslationUnit.TargetSegment.ToPlain());
                    Assert.Equal(1, server.RequestCount);

                    PluginRuntimeState.IsTranslationEnabled = false;

                    var whileOff = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.NotNull(whileOff);
                    Assert.Equal(0, whileOff.Count);
                    Assert.Equal(1, server.RequestCount);

                    PluginRuntimeState.IsTranslationEnabled = true;

                    var resumed = direction.SearchSegment(settings, CreateSegment(pair, "Hello"));
                    Assert.Equal(1, resumed.Count);
                    Assert.Equal("Merhaba", resumed[0].MemoryTranslationUnit.TargetSegment.ToPlain());
                    Assert.Equal(1, server.RequestCount);
                }
                finally
                {
                    PluginRuntimeState.IsTranslationEnabled = true;
                    PluginRuntimeState.ConsumeCacheBypass();
                }
            }
        }

        [Fact]
        public void ToggleLlmTranslationAction_FlipsRuntimeState_UpdatesPresentation_AndSyncsRetranslateAction()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunToggleActionFlow();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunToggleActionFlow()
        {
            var toggleAction = new ToggleLlmTranslationAction();
            var retranslateAction = new RetranslateActiveSegmentAction();

            try
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ConsumeCacheBypass();

                toggleAction.Initialize();
                retranslateAction.Initialize();

                Assert.True(PluginRuntimeState.IsTranslationEnabled);
                Assert.True(toggleAction.Checked);
                Assert.Equal("LLM: ON", toggleAction.Text);
                Assert.True(retranslateAction.Enabled);

                ((IAction)toggleAction).Execute();

                Assert.False(PluginRuntimeState.IsTranslationEnabled);
                Assert.False(toggleAction.Checked);
                Assert.Equal("LLM: OFF", toggleAction.Text);
                Assert.False(retranslateAction.Enabled);

                ((IAction)retranslateAction).Execute();
                Assert.False(PluginRuntimeState.ConsumeCacheBypass());

                ((IAction)toggleAction).Execute();

                Assert.True(PluginRuntimeState.IsTranslationEnabled);
                Assert.True(toggleAction.Checked);
                Assert.Equal("LLM: ON", toggleAction.Text);
                Assert.True(retranslateAction.Enabled);
            }
            finally
            {
                PluginRuntimeState.IsTranslationEnabled = true;
                PluginRuntimeState.ConsumeCacheBypass();
            }
        }

        [Fact]
        public void StudioTranslationCacheCleaner_ClearsInternalDocumentTranslationCache()
        {
            StudioAssemblyResolver.EnsureRegistered();
            RunStudioTranslationCacheCleanerTest();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RunStudioTranslationCacheCleanerTest()
        {
            var cleanerType = typeof(PluginRuntimeState).Assembly.GetType("TradosLlmProvider.UI.StudioTranslationCacheCleaner");
            Assert.NotNull(cleanerType);
            var clearDocumentMethod = cleanerType.GetMethod("ClearDocument", BindingFlags.Static | BindingFlags.Public);
            Assert.NotNull(clearDocumentMethod);

            var internalDoc = new FakeInternalDocument();
            var wrapperDoc = new FakeDocumentWrapper(internalDoc);

            var cleared = (bool)clearDocumentMethod.Invoke(null, new object[] { wrapperDoc });

            Assert.True(cleared);
            Assert.Equal(1, internalDoc.ClearCount);
        }

        private sealed class FakeDocumentWrapper
        {
            public FakeDocumentWrapper(FakeInternalDocument internalDocument)
            {
                InternalDocument = internalDocument;
            }

            private FakeInternalDocument InternalDocument { get; }
        }

        private sealed class FakeInternalDocument
        {
            public int ClearCount { get; private set; }

            public void ClearTranslationCache()
            {
                ClearCount++;
            }
        }

        private sealed class CountingOpenAiLoopbackServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly CancellationTokenSource _cts = new CancellationTokenSource();
            private readonly string _replyText;
            private readonly Task _acceptLoop;
            private int _requestCount;

            public CountingOpenAiLoopbackServer(string replyText)
            {
                _replyText = replyText;
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/v1";
                _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            }

            public string BaseUrl { get; }

            public int RequestCount => Volatile.Read(ref _requestCount);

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
                        Interlocked.Increment(ref _requestCount);

                        var buffer = new byte[4096];
                        var headerBuilder = new StringBuilder();
                        while (headerBuilder.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
                        {
                            var read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                            if (read <= 0)
                            {
                                break;
                            }

                            headerBuilder.Append(Encoding.ASCII.GetString(buffer, 0, read));
                        }

                        var body = "{\"choices\":[{\"message\":{\"content\":\"" + _replyText + "\"}}]}";
                        var bodyBytes = Encoding.UTF8.GetBytes(body);
                        var responseHeaders =
                            "HTTP/1.1 200 OK\r\n" +
                            "Content-Type: application/json; charset=utf-8\r\n" +
                            "Content-Length: " + bodyBytes.Length + "\r\n" +
                            "Connection: close\r\n\r\n";
                        var headerBytes = Encoding.ASCII.GetBytes(responseHeaders);
                        await stream.WriteAsync(headerBytes, 0, headerBytes.Length, ct).ConfigureAwait(false);
                        await stream.WriteAsync(bodyBytes, 0, bodyBytes.Length, ct).ConfigureAwait(false);
                        await stream.FlushAsync(ct).ConfigureAwait(false);
                    }
                }
            }

            public void Dispose()
            {
                _cts.Cancel();
                try
                {
                    _listener.Stop();
                }
                catch
                {
                }

                try
                {
                    _acceptLoop.Wait(TimeSpan.FromSeconds(2));
                }
                catch
                {
                }

                _cts.Dispose();
            }
        }
    }
}
