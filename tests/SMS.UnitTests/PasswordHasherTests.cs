using SMS.Infrastructure.Security;

namespace SMS.UnitTests;

public class PasswordHasherTests
{
    // Cheap parameters keep the suite fast; production defaults are covered by one dedicated test.
    private static Argon2idPasswordHasher Cheap() => new(1024, 1, 1);

    [Fact]
    public void Hash_IsSelfDescribingArgon2id_AndNotThePassword()
    {
        var hash = Cheap().Hash("Str0ngPass");
        Assert.StartsWith("$argon2id$v=19$m=1024,t=1,p=1$", hash);
        Assert.DoesNotContain("Str0ngPass", hash);
    }

    [Fact]
    public void Hash_UsesFreshSaltEveryTime()
    {
        var h = Cheap();
        Assert.NotEqual(h.Hash("Str0ngPass"), h.Hash("Str0ngPass"));
    }

    [Fact]
    public void Verify_AcceptsCorrect_RejectsWrong()
    {
        var h = Cheap();
        var hash = h.Hash("Str0ngPass");
        Assert.True(h.Verify("Str0ngPass", hash));
        Assert.False(h.Verify("Str0ngPass ", hash));
        Assert.False(h.Verify("str0ngpass", hash));
    }

    [Fact]
    public void Verify_HandlesArabicPasswords()
    {
        var h = Cheap();
        var hash = h.Hash("كلمةسر12345");
        Assert.True(h.Verify("كلمةسر12345", hash));
        Assert.False(h.Verify("كلمةسر12346", hash));
    }

    [Theory]
    [InlineData("")]
    [InlineData("plaintext")]
    [InlineData("$argon2id$v=19$m=1024,t=1,p=1$notbase64$alsonot")]
    [InlineData("$argon2i$v=19$m=1024,t=1,p=1$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("$argon2id$v=19$m=0,t=0,p=0$AAAAAAAAAAAAAAAAAAAAAA==$AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    public void Verify_MalformedHash_ReturnsFalse_NeverThrows(string bad)
        => Assert.False(Cheap().Verify("Str0ngPass", bad));

    [Fact]
    public void NeedsRehash_TrueForWeakerParameters_FalseForCurrent()
    {
        var weak = new Argon2idPasswordHasher(512, 1, 1).Hash("Str0ngPass");
        var current = Cheap();
        Assert.True(current.NeedsRehash(weak));
        Assert.False(current.NeedsRehash(current.Hash("Str0ngPass")));
        Assert.True(current.NeedsRehash("garbage"));
    }

    [Fact]
    public void ProductionDefaults_RoundTrip()
    {
        var h = new Argon2idPasswordHasher();
        var hash = h.Hash("Str0ngPass");
        Assert.Contains($"m={Argon2idPasswordHasher.DefaultMemoryKiB}", hash);
        Assert.True(h.Verify("Str0ngPass", hash));
    }
}
