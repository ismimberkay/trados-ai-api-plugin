using System;
using System.Threading;

namespace TradosLlmProvider.Configuration
{
    public static class PluginRuntimeState
    {
        private static readonly TimeSpan ScopedBypassTtl = TimeSpan.FromSeconds(30);
        private static readonly object BypassSync = new object();

        private static int _isTranslationEnabled = 1;
        private static bool _bypassArmed;
        private static string _bypassTargetKey;
        private static DateTime _bypassExpiresUtc;
        private static string _activeUiLanguage = ProviderSettings.DefaultUiLanguage;

        public static event EventHandler StateChanged;

        public static event EventHandler UiLanguageChanged;

        internal static Func<DateTime> UtcNowProvider { get; set; } = () => DateTime.UtcNow;

        public static bool IsTranslationEnabled
        {
            get => Volatile.Read(ref _isTranslationEnabled) == 1;
            set
            {
                var next = value ? 1 : 0;
                var previous = Interlocked.Exchange(ref _isTranslationEnabled, next);
                if (previous != next)
                {
                    InvokeSafely(StateChanged);
                }
            }
        }

        public static string ActiveUiLanguage
        {
            get => Volatile.Read(ref _activeUiLanguage);
            set
            {
                var normalized = ProviderSettings.NormalizeUiLanguage(value);
                var previous = Interlocked.Exchange(ref _activeUiLanguage, normalized);
                if (!string.Equals(previous, normalized, StringComparison.Ordinal))
                {
                    InvokeSafely(UiLanguageChanged);
                }
            }
        }

        public static bool ToggleTranslationEnabled()
        {
            while (true)
            {
                var current = Volatile.Read(ref _isTranslationEnabled);
                var next = current == 1 ? 0 : 1;
                if (Interlocked.CompareExchange(ref _isTranslationEnabled, next, current) == current)
                {
                    InvokeSafely(StateChanged);
                    return next == 1;
                }
            }
        }

        public static void RequestCacheBypass()
        {
            lock (BypassSync)
            {
                _bypassArmed = true;
                _bypassTargetKey = null;
                _bypassExpiresUtc = GetUtcNow().Add(ScopedBypassTtl);
            }
        }

        public static void RequestCacheBypass(string segmentSourceText)
        {
            var normalized = NormalizeBypassKey(segmentSourceText);
            if (string.IsNullOrEmpty(normalized))
            {
                return;
            }

            lock (BypassSync)
            {
                _bypassArmed = true;
                _bypassTargetKey = normalized;
                _bypassExpiresUtc = GetUtcNow().Add(ScopedBypassTtl);
            }
        }

        public static bool ConsumeCacheBypass()
        {
            return ConsumeCacheBypass(null);
        }

        public static bool ConsumeCacheBypass(string segmentSourceText)
        {
            lock (BypassSync)
            {
                if (!_bypassArmed)
                {
                    return false;
                }

                if (GetUtcNow() > _bypassExpiresUtc)
                {
                    _bypassArmed = false;
                    _bypassTargetKey = null;
                    return false;
                }

                if (_bypassTargetKey != null)
                {
                    var candidate = NormalizeBypassKey(segmentSourceText);
                    if (!string.Equals(_bypassTargetKey, candidate, StringComparison.Ordinal))
                    {
                        return false;
                    }
                }

                _bypassArmed = false;
                _bypassTargetKey = null;
                return true;
            }
        }

        public static void ClearCacheBypass()
        {
            lock (BypassSync)
            {
                _bypassArmed = false;
                _bypassTargetKey = null;
            }
        }

        private static DateTime GetUtcNow()
        {
            return (UtcNowProvider ?? (() => DateTime.UtcNow))();
        }

        private static void InvokeSafely(EventHandler handler)
        {
            if (handler == null)
            {
                return;
            }

            var invocationList = handler.GetInvocationList();
            for (var i = 0; i < invocationList.Length; i++)
            {
                try
                {
                    ((EventHandler)invocationList[i])(null, EventArgs.Empty);
                }
                catch
                {
                }
            }
        }

        private static string NormalizeBypassKey(string text)
        {
            return (text ?? string.Empty).Trim();
        }
    }
}
