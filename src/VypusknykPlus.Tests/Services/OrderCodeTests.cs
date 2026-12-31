using VypusknykPlus.Application.Services;
using Xunit;

namespace VypusknykPlus.Tests.Services;

public class OrderCodeTests
{
    [Fact]
    public void New_IsEightDigits_AndStaysTheSameWhenNormalized()
    {
        for (var i = 0; i < 200; i++)
        {
            var code = OrderCode.New();
            Assert.Matches(@"^[1-9]\d{3}-\d{4}$", code);
            Assert.Equal(code, OrderCode.Normalize(code));
        }
    }

    [Theory]
    [InlineData(" № 48271593 ", "4827-1593")]
    [InlineData("4827 1593", "4827-1593")]
    [InlineData("#4827–1593", "4827-1593")]
    [InlineData("0671234567", "0671234567")]
    [InlineData("4827", "4827")]
    [InlineData(null, "")]
    public void Normalize_AddsTheDashToAnOrderNumberOnly(string? typed, string expected) => Assert.Equal(expected, OrderCode.Normalize(typed));
}
