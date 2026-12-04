using SMS.Application.Common;
using SMS.Domain.Staff;
using SMS.Domain.Students;

namespace SMS.UnitTests;

public class Phase4RulesTests
{
    [Theory]
    [InlineData("  أحمد   محمد  ", "أحمد محمد")]
    [InlineData("a\t b\n c", "a b c")]
    [InlineData(null, "")]
    [InlineData("   ", "")]
    public void Clean_TrimsAndCollapsesWhitespace(string? input, string expected) => Assert.Equal(expected, InputRules.Clean(input));

    [Fact]
    public void CleanOrNull_ReturnsNullForBlank()
    {
        Assert.Null(InputRules.CleanOrNull("  "));
        Assert.Equal("x", InputRules.CleanOrNull(" x "));
    }

    [Theory]
    [InlineData("0912345678", true)]
    [InlineData("+249 91 234 5678", true)]
    [InlineData("(0183) 123-456", false)]       // must start with a digit or +
    [InlineData("12345", false)]                // too short
    [InlineData("09123abc78", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Phone_Validation(string? phone, bool valid) => Assert.Equal(valid, InputRules.IsValidPhone(phone));

    [Theory]
    [InlineData("a@b.co", true)]
    [InlineData("a@b", false)]
    [InlineData("a b@c.com", false)]
    [InlineData("", false)]
    public void Email_Validation(string email, bool valid) => Assert.Equal(valid, InputRules.IsValidEmail(email));

    [Theory]
    [InlineData("ABC-123/4", true)]
    [InlineData("123", false)]
    [InlineData("12 34", false)]
    [InlineData("<script>", false)]
    public void NationalId_Validation(string id, bool valid) => Assert.Equal(valid, InputRules.IsValidNationalId(id));

    [Fact]
    public void StudentQr_RoundTrips_AndRejectsTamperingAndGarbage()
    {
        var payload = StudentQr.Build("S-000042");
        Assert.True(StudentQr.TryParse(payload, out var number));
        Assert.Equal("S-000042", number);

        Assert.False(StudentQr.TryParse(payload.Replace("S-000042", "S-000043"), out _));   // number edited, check no longer matches
        var tampered = payload[..^1] + (payload[^1] == 'A' ? 'B' : 'A');          // last check character changed
        Assert.False(StudentQr.TryParse(tampered, out _));
        Assert.False(StudentQr.TryParse("hello", out _));
        Assert.False(StudentQr.TryParse("SMS1||ABCDEF", out _));
        Assert.False(StudentQr.TryParse(null, out _));
        Assert.False(StudentQr.TryParse("OTHER|S-000042|" + payload.Split('|')[2], out _));
    }

    [Theory]
    [InlineData(StudentStatus.Active, StudentStatus.Withdrawn, true)]
    [InlineData(StudentStatus.Active, StudentStatus.TransferredOut, true)]
    [InlineData(StudentStatus.Active, StudentStatus.Graduated, true)]
    [InlineData(StudentStatus.Active, StudentStatus.Archived, false)]
    [InlineData(StudentStatus.Active, StudentStatus.Active, false)]
    [InlineData(StudentStatus.Withdrawn, StudentStatus.Active, true)]
    [InlineData(StudentStatus.TransferredOut, StudentStatus.Active, true)]
    [InlineData(StudentStatus.Graduated, StudentStatus.Active, false)]
    [InlineData(StudentStatus.Graduated, StudentStatus.Archived, true)]
    [InlineData(StudentStatus.Withdrawn, StudentStatus.Archived, true)]
    [InlineData(StudentStatus.Archived, StudentStatus.Withdrawn, true)]
    [InlineData(StudentStatus.Archived, StudentStatus.Active, false)]
    public void StudentStatus_Transitions(StudentStatus from, StudentStatus to, bool allowed) =>
        Assert.Equal(allowed, StudentStatusRules.CanTransition(from, to));

    [Theory]
    [InlineData(EmployeeStatus.Active, false)]
    [InlineData(EmployeeStatus.OnLeave, false)]
    [InlineData(EmployeeStatus.Resigned, true)]
    [InlineData(EmployeeStatus.Terminated, true)]
    [InlineData(EmployeeStatus.Retired, true)]
    public void EmployeeStatus_IsEnded(EmployeeStatus status, bool ended) => Assert.Equal(ended, EmployeeStatusRules.IsEnded(status));

    [Fact]
    public void ErrorCodes_AreUniqueAndDotted()
    {
        var values = typeof(ErrorCodes).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Equal(values.Count, values.Distinct().Count());
        Assert.All(values, v => Assert.Contains('.', v));
    }
}

public class AttendanceMathTests
{
    [Theory]
    [InlineData(4, 0, 0, 0, true, false, 100.0)]
    [InlineData(1, 1, 1, 1, true, false, 50.0)]     // present + late of 4
    [InlineData(1, 1, 1, 1, false, false, 25.0)]    // present only
    [InlineData(1, 1, 1, 1, true, true, 75.0)]      // present + late + excused
    [InlineData(1, 2, 0, 0, true, false, 33.3)]
    public void Percentage_FollowsPolicy(int p, int a, int l, int e, bool late, bool excused, double expected) =>
        Assert.Equal((decimal)expected, SMS.Application.Attendance.AttendanceMath.Percentage(p, a, l, e, late, excused));

    [Fact]
    public void Percentage_IsNull_WhenNothingRecorded() =>
        Assert.Null(SMS.Application.Attendance.AttendanceMath.Percentage(0, 0, 0, 0, true, false));
}
