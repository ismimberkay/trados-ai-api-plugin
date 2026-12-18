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

        public static bool IsTranslationEnabled
        {
            get => Volatile.Read(ref _isTranslationEnabled) == 1;
            set
            {
                var next = value ? 1 : 0;
                var previous = Interlocked.Exchange(ref _isTranslationEnabled, next);
                if (previous != next)
                {
                    StateChanged?.Invoke(null, EventArgs.Empty);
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
                    StateChanged?.Invoke(null, EventArgs.Empty);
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
                    StateChanged?.Invoke(null, EventArgs.Empty);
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
                _bypassExpiresUtc = DateTime.UtcNow.Add(ScopedBypassTtl);
            }
        }

        public static void RequestCacheBypass(string segmentSourceText)
        {
            var normalized = NormalizeBypassKey(segmentSourceText);
            lock (BypassSync)
            {
                _bypassArmed = true;
                _bypassTargetKey = string.IsNullOrEmpty(normalized) ? null : normalized;
                _bypassExpiresUtc = DateTime.UtcNow.Add(ScopedBypassTtl);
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

                if (DateTime.UtcNow > _bypassExpiresUtc)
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

        private static string NormalizeBypassKey(string text)
        {
            return (text ?? string.Empty).Trim();
        }
    }
}
