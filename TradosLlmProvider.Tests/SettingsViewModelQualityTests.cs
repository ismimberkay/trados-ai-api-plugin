using System;
using System.Reflection;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class SettingsViewModelQualityTests
    {
        [Fact]
        public void BuildSettings_PreservesQualityOptions()
        {
            var settings = new ProviderSettings
            {
                GlossaryText = "car=araba",
                EnableCache = false,
                EnableBatch = true,
                BatchSize = 7,
                ContextSegmentCount = 2
            };
            var viewModel = new SettingsViewModel(settings, "valid-api-key");

            var result = viewModel.BuildSettings();

            Assert.Equal("car=araba", result.GlossaryText);
            Assert.False(result.EnableCache);
            Assert.True(result.EnableBatch);
            Assert.Equal(7, result.BatchSize);
            Assert.Equal(2, result.ContextSegmentCount);
        }

        [Fact]
        public void BuildSettings_ReadsEditedQualityOptions()
        {
            var viewModel = new SettingsViewModel(new ProviderSettings(), "valid-api-key");

            SetProperty(viewModel, "GlossaryText", "house=ev");
            SetProperty(viewModel, "EnableCache", false);
            SetProperty(viewModel, "EnableBatch", true);
            SetProperty(viewModel, "BatchSizeText", "4");
            SetProperty(viewModel, "ContextSegmentCountText", "3");

            var result = viewModel.BuildSettings();

            Assert.Equal("house=ev", result.GlossaryText);
            Assert.False(result.EnableCache);
            Assert.True(result.EnableBatch);
            Assert.Equal(4, result.BatchSize);
            Assert.Equal(3, result.ContextSegmentCount);
        }

        private static void SetProperty(object target, string name, object value)
        {
            var property = target.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
            Assert.NotNull(property);
            property.SetValue(target, value);
        }
    }
}
