using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using VaryoCms.Application.Interfaces;

namespace VaryoCms.Infrastructure.Security;

// ASP.NET Core Data Protection based: the key ring (dp-keys) lives outside the database, so a leaked
// database backup alone does not reveal the secret.
public class SecretProtector : ISecretProtector
{
    private const string Marker = "enc:v1:";
    private readonly IDataProtector _protector;
    private readonly ILogger<SecretProtector> _logger;

    public SecretProtector(IDataProtectionProvider provider, ILogger<SecretProtector> logger)
    {
        _protector = provider.CreateProtector("VaryoCms.StoredSecrets.v1");
        _logger = logger;
    }

    public string Protect(string plaintext)
        => string.IsNullOrEmpty(plaintext) ? string.Empty : Marker + _protector.Protect(plaintext);

    public string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored) || !stored.StartsWith(Marker, StringComparison.Ordinal)) return stored;
        try
        {
            return _protector.Unprotect(stored[Marker.Length..]);
        }
        catch (CryptographicException ex)
        {
            // Key ring lost or replaced: the secret must be entered again in the admin panel.
            _logger.LogError(ex, "A stored secret could not be decrypted; it must be re-entered.");
            return string.Empty;
        }
    }
}
