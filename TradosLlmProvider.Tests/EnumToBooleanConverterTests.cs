using System.Globalization;
using System.Windows.Data;
using TradosLlmProvider.Configuration;
using TradosLlmProvider.UI;
using Xunit;

namespace TradosLlmProvider.Tests
{
    public sealed class EnumToBooleanConverterTests
    {
        [Fact]
        public void ConvertReturnsTrueWhenEnumMatchesParameter()
        {
            var converter = new EnumToBooleanConverter();

            var result = converter.Convert(LlmProviderKind.OpenAI, typeof(bool), "OpenAI", CultureInfo.InvariantCulture);

            Assert.True((bool)result);
        }

        [Fact]
        public void ConvertReturnsFalseWhenEnumDiffersFromParameter()
        {
            var converter = new EnumToBooleanConverter();

            var result = converter.Convert(LlmProviderKind.DeepSeek, typeof(bool), "OpenAI", CultureInfo.InvariantCulture);

            Assert.False((bool)result);
        }

        [Fact]
        public void ConvertBackReturnsEnumValueWhenChecked()
        {
            var converter = new EnumToBooleanConverter();

            var result = converter.ConvertBack(true, typeof(LlmProviderKind), "Anthropic", CultureInfo.InvariantCulture);

            Assert.Equal(LlmProviderKind.Anthropic, result);
        }

        [Fact]
        public void ConvertBackReturnsDoNothingWhenNotChecked()
        {
            var converter = new EnumToBooleanConverter();

            var result = converter.ConvertBack(false, typeof(LlmProviderKind), "Anthropic", CultureInfo.InvariantCulture);

            Assert.Equal(Binding.DoNothing, result);
        }

        [Fact]
        public void ConvertReturnsFalseForUnrecognizedProviderParameter()
        {
            var converter = new EnumToBooleanConverter();

            var result = converter.Convert(LlmProviderKind.DeepSeek, typeof(bool), "Gemini", CultureInfo.InvariantCulture);

            Assert.False((bool)result);
        }

        [Fact]
        public void ConvertBackReturnsDoNothingForUnrecognizedProviderParameter()
        {
            var converter = new EnumToBooleanConverter();

            var result = converter.ConvertBack(true, typeof(LlmProviderKind), "Gemini", CultureInfo.InvariantCulture);

            Assert.Equal(Binding.DoNothing, result);
        }
    }
}
