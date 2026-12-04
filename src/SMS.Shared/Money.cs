using System.Globalization;

namespace SMS.Shared;

/// <summary>
/// Monetary amount stored as an integer number of minor units (1 SDG = 100 piastres by default).
/// Integer storage avoids binary floating-point and SQLite decimal rounding problems.
/// Strategy documented in documentation/DATABASE_SCHEMA.md.
/// </summary>
public readonly record struct Money : IComparable<Money>
{
    public const int MinorUnitsPerUnit = 100;

    public long Minor { get; }

    public Money(long minorUnits) => Minor = minorUnits;

    public static Money Zero => new(0);

    /// <summary>Creates Money from a decimal amount; rejects values with more than 2 decimal places instead of silently rounding.</summary>
    public static Money FromDecimal(decimal amount)
    {
        var scaled = amount * MinorUnitsPerUnit;
        if (scaled != decimal.Truncate(scaled))
            throw new ArgumentException("Amount has more than 2 decimal places.", nameof(amount));
        return new Money(checked((long)scaled));
    }

    public decimal ToDecimal() => (decimal)Minor / MinorUnitsPerUnit;

    public bool IsNegative => Minor < 0;
    public bool IsZero => Minor == 0;

    public static Money operator +(Money a, Money b) => new(checked(a.Minor + b.Minor));
    public static Money operator -(Money a, Money b) => new(checked(a.Minor - b.Minor));
    public static Money operator -(Money a) => new(checked(-a.Minor));
    public static bool operator <(Money a, Money b) => a.Minor < b.Minor;
    public static bool operator >(Money a, Money b) => a.Minor > b.Minor;
    public static bool operator <=(Money a, Money b) => a.Minor <= b.Minor;
    public static bool operator >=(Money a, Money b) => a.Minor >= b.Minor;

    public int CompareTo(Money other) => Minor.CompareTo(other.Minor);

    /// <summary>Splits into n parts that sum exactly to the original (remainder spread one minor unit at a time from the first part).</summary>
    public Money[] Split(int parts)
    {
        if (parts <= 0) throw new ArgumentOutOfRangeException(nameof(parts));
        var baseShare = Minor / parts;
        var remainder = Minor % parts;
        var result = new Money[parts];
        for (var i = 0; i < parts; i++)
            result[i] = new Money(baseShare + (i < Math.Abs(remainder) ? Math.Sign(remainder) : 0));
        return result;
    }

    public override string ToString() => ToDecimal().ToString("N2", CultureInfo.InvariantCulture);
}
