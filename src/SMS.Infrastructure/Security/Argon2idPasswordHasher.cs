using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using SMS.Application.Abstractions;

namespace SMS.Infrastructure.Security;

/// <summary>
/// Argon2id password hashing. Encoded form: $argon2id$v=19$m=KiB,t=iterations,p=lanes$base64(salt)$base64(hash).
/// Parameters travel with each hash, so they can be strengthened later and old hashes still verify (then get re-hashed at login).
/// </summary>
public sealed class Argon2idPasswordHasher : IPasswordHasher
{
    public const int DefaultMemoryKiB = 32768;   // 32 MiB: safe on modest school PCs
    public const int DefaultIterations = 3;
    public const int DefaultParallelism = 2;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    private readonly int _memoryKiB;
    private readonly int _iterations;
    private readonly int _parallelism;

    public Argon2idPasswordHasher() : this(DefaultMemoryKiB, DefaultIterations, DefaultParallelism) { }

    public Argon2idPasswordHasher(int memoryKiB, int iterations, int parallelism)
    {
        _memoryKiB = memoryKiB;
        _iterations = iterations;
        _parallelism = parallelism;
    }

    public string Hash(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Compute(password, salt, _memoryKiB, _iterations, _parallelism);
        return $"$argon2id$v=19$m={_memoryKiB},t={_iterations},p={_parallelism}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public bool Verify(string password, string encodedHash)
    {
        if (password is null || !TryParse(encodedHash, out var m, out var t, out var p, out var salt, out var expected))
            return false;
        var actual = Compute(password, salt, m, t, p);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public bool NeedsRehash(string encodedHash)
    {
        if (!TryParse(encodedHash, out var m, out var t, out var p, out _, out _)) return true;
        return m < _memoryKiB || t < _iterations || p < _parallelism;
    }

    private static byte[] Compute(string password, byte[] salt, int memoryKiB, int iterations, int parallelism)
    {
        using var argon = new Argon2id(Encoding.UTF8.GetBytes(password))
        {
            Salt = salt,
            MemorySize = memoryKiB,
            Iterations = iterations,
            DegreeOfParallelism = parallelism
        };
        return argon.GetBytes(HashSize);
    }

    private static bool TryParse(string? encoded, out int m, out int t, out int p, out byte[] salt, out byte[] hash)
    {
        m = t = p = 0;
        salt = hash = Array.Empty<byte>();
        if (string.IsNullOrEmpty(encoded)) return false;

        // "", "argon2id", "v=19", "m=..,t=..,p=..", salt, hash
        var parts = encoded.Split('$');
        if (parts.Length != 6 || parts[1] != "argon2id" || parts[2] != "v=19") return false;

        var kv = parts[3].Split(',');
        if (kv.Length != 3) return false;
        if (!TryParam(kv[0], "m=", out m) || !TryParam(kv[1], "t=", out t) || !TryParam(kv[2], "p=", out p)) return false;
        if (m < 8 || t < 1 || p < 1) return false;

        try
        {
            salt = Convert.FromBase64String(parts[4]);
            hash = Convert.FromBase64String(parts[5]);
        }
        catch (FormatException)
        {
            return false;
        }
        return salt.Length >= 8 && hash.Length >= 16;
    }

    private static bool TryParam(string text, string prefix, out int value)
    {
        value = 0;
        return text.StartsWith(prefix, StringComparison.Ordinal)
               && int.TryParse(text.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}
