using Microsoft.Extensions.Caching.Memory;
using NSubstitute;
using VaryoCms.Application.Services;
using VaryoCms.Domain.Interfaces.Repositories;
using VaryoCms.Infrastructure.Caching;

namespace VaryoCms.Tests.Services;

public class SessionStampServiceTests
{
    private readonly ISessionStampRepository _repo = Substitute.For<ISessionStampRepository>();
    private readonly SessionStampService _sut;

    public SessionStampServiceTests()
        => _sut = new SessionStampService(_repo, new MemoryResponseCache(new MemoryCache(new MemoryCacheOptions())));

    [Fact]
    public async Task Stamp_changes_with_the_source_and_never_exposes_it()
    {
        _repo.GetUserSourceAsync(1, 5, Arg.Any<CancellationToken>()).Returns("hash-1|Editor", "hash-2|Editor");

        string? before = await _sut.GetUserStampAsync(1, 5);
        _sut.Invalidate(1, 5);
        string? after = await _sut.GetUserStampAsync(1, 5);

        Assert.NotNull(before);
        Assert.NotEqual(before, after);
        Assert.DoesNotContain("hash", before);
    }

    [Fact]
    public async Task Stamp_is_cached_between_requests()
    {
        _repo.GetUserSourceAsync(1, 5, Arg.Any<CancellationToken>()).Returns("hash|Editor");

        await _sut.GetUserStampAsync(1, 5);
        await _sut.GetUserStampAsync(1, 5);

        await _repo.Received(1).GetUserSourceAsync(1, 5, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Missing_or_inactive_account_has_no_stamp_and_is_cached_too()
    {
        _repo.GetUserSourceAsync(1, 5, Arg.Any<CancellationToken>()).Returns((string?)null);

        Assert.Null(await _sut.GetUserStampAsync(1, 5));
        Assert.Null(await _sut.GetUserStampAsync(1, 5));

        await _repo.Received(1).GetUserSourceAsync(1, 5, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task System_admin_and_tenant_user_with_the_same_id_do_not_share_a_stamp()
    {
        _repo.GetUserSourceAsync(1, 5, Arg.Any<CancellationToken>()).Returns("a|Editor");
        _repo.GetSystemAdminSourceAsync(5, Arg.Any<CancellationToken>()).Returns("b|SystemAdmin");

        Assert.NotEqual(await _sut.GetUserStampAsync(1, 5), await _sut.GetSystemAdminStampAsync(5));
    }

    [Fact]
    public async Task Invalidate_does_not_touch_users_whose_id_starts_with_the_same_digits()
    {
        _repo.GetUserSourceAsync(1, 55, Arg.Any<CancellationToken>()).Returns("a|Editor");
        await _sut.GetUserStampAsync(1, 55);

        _sut.Invalidate(1, 5);
        await _sut.GetUserStampAsync(1, 55);

        await _repo.Received(1).GetUserSourceAsync(1, 55, Arg.Any<CancellationToken>());
    }
}
