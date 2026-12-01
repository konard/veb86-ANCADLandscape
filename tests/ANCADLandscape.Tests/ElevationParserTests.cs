using ANCADLandscape.Extractors;
using Xunit;

namespace ANCADLandscape.Tests
{
    public class ElevationParserTests
    {
        [Theory]
        [InlineData("154.20", 154.20)]
        [InlineData("+154.20", 154.20)]
        [InlineData("154,20 м", 154.20)]
        [InlineData("154,20м", 154.20)]
        [InlineData("H=154.2", 154.2)]
        [InlineData("Н=154,2", 154.2)]
        [InlineData("-3,5", -3.5)]
        [InlineData("−3.5", -3.5)]
        [InlineData("  98 ", 98.0)]
        [InlineData("отм. 120.05\r\nдоп. текст 5", 120.05)]
        public void TryParse_ExtractsFirstNumber(string text, double expected)
        {
            double value;
            Assert.True(ElevationParser.TryParse(text, out value));
            Assert.Equal(expected, value, 10);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("нет отметки")]
        [InlineData("H=")]
        [InlineData("+-")]
        public void TryParse_ReturnsFalseWhenNoNumber(string text)
        {
            double value;
            Assert.False(ElevationParser.TryParse(text, out value));
            Assert.Equal(0.0, value);
        }

        [Fact]
        public void TryParse_RejectsOverflowingNumber()
        {
            double value;
            Assert.False(ElevationParser.TryParse(new string('9', 400), out value));
        }
    }
}
