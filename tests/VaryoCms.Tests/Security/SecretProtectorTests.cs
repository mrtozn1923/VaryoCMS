using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using VaryoCms.Infrastructure.Security;

namespace VaryoCms.Tests.Security;

public class SecretProtectorTests
{
    private static SecretProtector Sut(IDataProtectionProvider? provider = null)
        => new(provider ?? new EphemeralDataProtectionProvider(), NullLogger<SecretProtector>.Instance);

    [Fact]
    public void Protected_value_round_trips_and_hides_the_plaintext()
    {
        var sut = Sut();

        string stored = sut.Protect("smtp-pass");

        Assert.StartsWith("enc:v1:", stored);
        Assert.DoesNotContain("smtp-pass", stored);
        Assert.Equal("smtp-pass", sut.Unprotect(stored));
    }

    [Fact]
    public void Value_stored_before_encryption_is_returned_unchanged()
        => Assert.Equal("old-plaintext", Sut().Unprotect("old-plaintext"));

    [Fact]
    public void Empty_value_stays_empty() => Assert.Equal(string.Empty, Sut().Protect(string.Empty));

    [Fact]
    public void Value_from_another_key_ring_becomes_empty_instead_of_throwing()
        => Assert.Equal(string.Empty, Sut().Unprotect(Sut().Protect("smtp-pass")));
}
