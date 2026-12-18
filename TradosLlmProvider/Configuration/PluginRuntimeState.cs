using System;
using System.Threading;

namespace TradosLlmProvider.Configuration
{
    public static class PluginRuntimeState
    {
        private static int _isTranslationEnabled = 1;
        private static int _bypassNextCacheRead;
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
            Interlocked.Exchange(ref _bypassNextCacheRead, 1);
        }

        public static bool ConsumeCacheBypass()
        {
            return Interlocked.Exchange(ref _bypassNextCacheRead, 0) == 1;
        }
    }
}
