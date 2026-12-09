using System.Collections.Generic;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class SettingsViewModelTests
    {
        [Fact]
        public void Indexer_ExposesMaxTokensErrorUnderTheBoundPropertyName()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key")
            {
                MaxTokensText = "not-a-number"
            };

            Assert.False(string.IsNullOrEmpty(viewModel["MaxTokensText"]));
        }

        [Fact]
        public void Indexer_ExposesTimeoutErrorUnderTheBoundPropertyName()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key")
            {
                TimeoutSecondsText = "abc"
            };

            Assert.False(string.IsNullOrEmpty(viewModel["TimeoutSecondsText"]));
        }

        [Fact]
        public void Validate_RaisesIndexerChangeNotificationSoErrorBindingsRefresh()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key");
            var changed = new List<string>();
            viewModel.PropertyChanged += (sender, args) => changed.Add(args.PropertyName);

            viewModel.MaxTokensText = "not-a-number";

            Assert.Contains("Item[]", changed);
        }
    }
}
