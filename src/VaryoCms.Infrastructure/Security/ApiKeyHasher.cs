using System.Security.Cryptography;
using System.Text;
using VaryoCms.Application.Interfaces;

namespace VaryoCms.Infrastructure.Security;

public class ApiKeyHasher : IApiKeyHasher
{
    private const string Prefix = "sha256:";
    private readonly IPasswordHasher _legacy;

    public ApiKeyHasher(IPasswordHasher legacy) => _legacy = legacy;

    public string Hash(string secret)
        => Prefix + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public bool Verify(string secret, string storedHash)
    {
        if (string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(storedHash)) return false;
        if (NeedsUpgrade(storedHash)) return _legacy.Verify(secret, storedHash);

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Hash(secret)), Encoding.ASCII.GetBytes(storedHash));
    }

    public bool NeedsUpgrade(string storedHash) => !storedHash.StartsWith(Prefix, StringComparison.Ordinal);
}
