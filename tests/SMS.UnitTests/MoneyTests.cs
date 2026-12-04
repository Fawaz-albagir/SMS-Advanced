using SMS.Shared;

namespace SMS.UnitTests;

public class MoneyTests
{
    [Fact]
    public void FromDecimal_StoresMinorUnits()
    {
        Assert.Equal(1050, Money.FromDecimal(10.5m).Minor);
        Assert.Equal(0, Money.FromDecimal(0m).Minor);
        Assert.Equal(-250, Money.FromDecimal(-2.5m).Minor);
    }

    [Fact]
    public void FromDecimal_RejectsMoreThanTwoDecimals_InsteadOfRounding()
        => Assert.Throws<ArgumentException>(() => Money.FromDecimal(10.005m));

    [Fact]
    public void Arithmetic_IsExact()
    {
        // 0.1 + 0.2 is the classic binary floating-point trap; integer minor units are exact.
        var sum = Money.FromDecimal(0.1m) + Money.FromDecimal(0.2m);
        Assert.Equal(Money.FromDecimal(0.3m), sum);
        Assert.Equal(new Money(70), new Money(100) - new Money(30));
    }

    [Fact]
    public void Arithmetic_OverflowThrowsInsteadOfWrapping()
        => Assert.Throws<OverflowException>(() => new Money(long.MaxValue) + new Money(1));

    [Theory]
    [InlineData(100, 3)]
    [InlineData(-100, 3)]
    [InlineData(1, 4)]
    [InlineData(0, 5)]
    [InlineData(99999, 7)]
    public void Split_SumsExactlyToOriginal(long minor, int parts)
    {
        var pieces = new Money(minor).Split(parts);
        Assert.Equal(parts, pieces.Length);
        Assert.Equal(minor, pieces.Sum(p => p.Minor));
        Assert.True(pieces.Max(p => p.Minor) - pieces.Min(p => p.Minor) <= 1);
    }

    [Fact]
    public void Split_RejectsNonPositiveParts()
        => Assert.Throws<ArgumentOutOfRangeException>(() => Money.Zero.Split(0));

    [Fact]
    public void ToString_UsesTwoDecimalsAndInvariantCulture()
        => Assert.Equal("1,234.50", new Money(123450).ToString());
}
