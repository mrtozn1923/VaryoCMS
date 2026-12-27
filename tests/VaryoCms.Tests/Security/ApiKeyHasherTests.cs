using NSubstitute;
using VaryoCms.Application.Interfaces;
using VaryoCms.Infrastructure.Security;

namespace VaryoCms.Tests.Security;

public class ApiKeyHasherTests
{
    private readonly IPasswordHasher _legacy = Substitute.For<IPasswordHasher>();

    private ApiKeyHasher Sut() => new(_legacy);

    [Fact]
    public void Hash_verifies_only_the_same_secret()
    {
        string hash = Sut().Hash("secret-a");

        Assert.StartsWith("sha256:", hash);
        Assert.DoesNotContain("secret-a", hash);
        Assert.True(Sut().Verify("secret-a", hash));
        Assert.False(Sut().Verify("secret-b", hash));
    }

    [Fact]
    public void Current_hash_never_reaches_the_slow_hasher()
    {
        Sut().Verify("wrong", Sut().Hash("secret"));

        _legacy.DidNotReceive().Verify(Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact]
    public void Legacy_hash_is_verified_with_the_password_hasher_and_flagged_for_upgrade()
    {
        const string stored = "$2a$12$legacy";
        _legacy.Verify("secret", stored).Returns(true);

        Assert.True(Sut().Verify("secret", stored));
        Assert.False(Sut().Verify("other", stored));
        Assert.True(Sut().NeedsUpgrade(stored));
        Assert.False(Sut().NeedsUpgrade(Sut().Hash("secret")));
    }

    [Theory]
    [InlineData("", "sha256:AA")]
    [InlineData("secret", "")]
    [InlineData("secret", "sha256:")]
    [InlineData("secret", "sha256:AA")]
    public void Empty_or_malformed_input_is_rejected(string secret, string stored)
        => Assert.False(Sut().Verify(secret, stored));
}
