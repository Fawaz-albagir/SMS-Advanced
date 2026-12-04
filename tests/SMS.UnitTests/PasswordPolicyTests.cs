using SMS.Application.Security;

namespace SMS.UnitTests;

public class PasswordPolicyTests
{
    [Theory]
    [InlineData(null, "Password.TooShort")]
    [InlineData("", "Password.TooShort")]
    [InlineData("Ab1", "Password.TooShort")]
    [InlineData("12345678", "Password.NeedsLetter")]
    [InlineData("abcdefgh", "Password.NeedsDigit")]
    public void Rejects_WeakPasswords(string? password, string expected)
        => Assert.Equal(expected, PasswordPolicy.Validate(password));

    [Fact]
    public void Rejects_PasswordContainingUsername()
        => Assert.Equal("Password.ContainsUsername", PasswordPolicy.Validate("MyAdmin2026x", "admin"));

    [Theory]
    [InlineData("Str0ngPass")]
    [InlineData("مدرسة12345a")]   // Arabic letters count as letters
    public void Accepts_ReasonablePasswords(string password)
        => Assert.Null(PasswordPolicy.Validate(password, "bob"));
}
