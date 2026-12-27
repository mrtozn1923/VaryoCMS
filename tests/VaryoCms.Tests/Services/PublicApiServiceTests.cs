using System.Text.Json;
using VaryoCms.Application.Common;
using VaryoCms.Application.DTOs.Api;
using VaryoCms.Application.Interfaces;
using VaryoCms.Application.Services;
using VaryoCms.Domain.Entities;
using VaryoCms.Domain.Enums;
using VaryoCms.Domain.Interfaces.Repositories;
using NSubstitute;

namespace VaryoCms.Tests.Services;

public class PublicApiServiceTests
{
    private readonly ITenantStore _tenants = Substitute.For<ITenantStore>();
    private readonly IPublicApiRepository _repo = Substitute.For<IPublicApiRepository>();
    private readonly IPublicApiWriteRepository _writeRepo = Substitute.For<IPublicApiWriteRepository>();
    private readonly IApiKeyHasher _hasher = Substitute.For<IApiKeyHasher>();
    private readonly IJwtTokenService _jwt = Substitute.For<IJwtTokenService>();
    private readonly IResponseCache _cache = Substitute.For<IResponseCache>();
    private readonly IAuditLogger _audit = Substitute.For<IAuditLogger>();
    private readonly ISubmissionNotifier _notifier = Substitute.For<ISubmissionNotifier>();
    private readonly IRichTextSanitizer _sanitizer = Substitute.For<IRichTextSanitizer>();
    private readonly MediaSettings _mediaSettings = new();

    private PublicApiService Sut() => new(_tenants, _repo, _writeRepo, _hasher, _jwt, _cache, _audit, _notifier, _sanitizer, _mediaSettings);

    private static readonly ApiCredentials NoCreds = new(null, null);

    // Wires a happy-path pipeline (tenant + enabled config + empty result).
    // isPublic = true: no credential needed. isPublic = false: credential required.
    private ApiConfiguration HappyPath(bool isPublic = true,
        IReadOnlyList<(ContentField, string?)>? fields = null,
        IReadOnlyList<ContentItem>? items = null)
    {
        _tenants.FindBySlugAsync("acme", Arg.Any<CancellationToken>())
            .Returns(new TenantInfo(1, "acme", "Acme", "tr"));
        var config = new ApiConfiguration
        {
            Id = 99, ContentTypeId = 10, IsEnabled = true, IsPublic = isPublic,
            AllowFiltering = true, AllowSorting = true, AllowPagination = true, CacheSeconds = 0
        };
        _repo.GetEnabledConfigAsync(1, "blog", Arg.Any<CancellationToken>()).Returns(config);
        _repo.GetVisibleFieldsAsync(99, Arg.Any<CancellationToken>())
            .Returns(fields ?? new List<(ContentField, string?)>());
        _repo.GetItemsAsync(Arg.Any<ApiItemQuery>(), Arg.Any<CancellationToken>())
            .Returns(((IReadOnlyList<ContentItem>)(items ?? new List<ContentItem>()), items?.Count ?? 0));
        _repo.GetValuesAsync(Arg.Any<int>(), Arg.Any<IReadOnlyList<int>>(), Arg.Any<string>(),
                Arg.Any<IReadOnlyCollection<int>?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ContentFieldValue>());
        return config;
    }

    [Fact]
    public async Task Unknown_tenant_returns_NotFound()
    {
        _tenants.FindBySlugAsync("nope", Arg.Any<CancellationToken>()).Returns((TenantInfo?)null);
        var r = await Sut().GetListAsync("nope", "blog", new ApiListRequest(), NoCreds);
        Assert.False(r.IsSuccess);
        Assert.Equal("NotFound", r.Error);
    }

    [Fact]
    public async Task Disabled_or_missing_config_returns_NotFound()
    {
        _tenants.FindBySlugAsync("acme", Arg.Any<CancellationToken>()).Returns(new TenantInfo(1, "acme", "Acme", "tr"));
        _repo.GetEnabledConfigAsync(1, "blog", Arg.Any<CancellationToken>()).Returns((ApiConfiguration?)null);
        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), NoCreds);
        Assert.Equal("NotFound", r.Error);
    }

    [Fact]
    public async Task Public_content_type_succeeds_without_credentials()
    {
        HappyPath(isPublic: true);
        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), NoCreds);
        Assert.True(r.IsSuccess);
    }

    [Fact]
    public async Task Protected_content_type_without_credentials_returns_Unauthorized()
    {
        HappyPath(isPublic: false);
        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), NoCreds);
        Assert.Equal("Unauthorized", r.Error);
    }

    [Fact]
    public async Task ApiKey_auth_requires_matching_key()
    {
        HappyPath(isPublic: false);
        // Good key: vk_7_correctsecret (id=7, secret="correctsecret")
        _repo.GetApiKeyGrantHashAsync(1, 7, 10, Arg.Any<CancellationToken>())
            .Returns("stored-hash");
        _hasher.Verify("correctsecret", "stored-hash").Returns(true);

        var ok = await Sut().GetListAsync("acme", "blog", new ApiListRequest(),
            new ApiCredentials("vk_7_correctsecret", null));
        Assert.True(ok.IsSuccess);

        // Wrong secret portion
        _repo.GetApiKeyGrantHashAsync(1, 7, 10, Arg.Any<CancellationToken>())
            .Returns("stored-hash");
        _hasher.Verify("wrongsecret", "stored-hash").Returns(false);
        var bad = await Sut().GetListAsync("acme", "blog", new ApiListRequest(),
            new ApiCredentials("vk_7_wrongsecret", null));
        Assert.Equal("Unauthorized", bad.Error);

        // No key at all
        var none = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), NoCreds);
        Assert.Equal("Unauthorized", none.Error);
    }

    [Fact]
    public async Task ApiKey_not_covering_this_content_type_returns_Unauthorized()
    {
        HappyPath(isPublic: false);
        // Grant lookup returns null — credential doesn't cover this CT
        _repo.GetApiKeyGrantHashAsync(1, 7, 10, Arg.Any<CancellationToken>())
            .Returns((string?)null);

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(),
            new ApiCredentials("vk_7_anysecret", null));
        Assert.Equal("Unauthorized", r.Error);
    }

    [Fact]
    public async Task Jwt_auth_uses_token_service()
    {
        HappyPath(isPublic: false);
        _jwt.ValidateToken("tok", "acme", "blog").Returns(true);
        _jwt.ExtractClaims("tok").Returns((true, "acme", new[] { "blog" }, (int?)7));
        _repo.IsJwtCredentialActiveAsync(1, 7, 10, Arg.Any<CancellationToken>()).Returns(true);

        var ok = await Sut().GetListAsync("acme", "blog", new ApiListRequest(),
            new ApiCredentials(null, "tok"));
        Assert.True(ok.IsSuccess);

        _jwt.ValidateToken("bad", "acme", "blog").Returns(false);
        var bad = await Sut().GetListAsync("acme", "blog", new ApiListRequest(),
            new ApiCredentials(null, "bad"));
        Assert.Equal("Unauthorized", bad.Error);
    }

    [Fact]
    public async Task Sorting_disabled_falls_back_to_default_column()
    {
        var config = HappyPath(isPublic: true);
        config.AllowSorting = false;
        ApiItemQuery? captured = null;
        _repo.GetItemsAsync(Arg.Do<ApiItemQuery>(q => captured = q), Arg.Any<CancellationToken>())
            .Returns(((IReadOnlyList<ContentItem>)new List<ContentItem>(), 0));

        await Sut().GetListAsync("acme", "blog", new ApiListRequest { Sort = "title:desc" }, NoCreds);

        Assert.Equal("created_at", captured!.SortItemColumn);
        Assert.Null(captured.SortFieldId);
    }

    [Fact]
    public async Task Item_column_sort_is_passed_through()
    {
        HappyPath(isPublic: true);
        ApiItemQuery? captured = null;
        _repo.GetItemsAsync(Arg.Do<ApiItemQuery>(q => captured = q), Arg.Any<CancellationToken>())
            .Returns(((IReadOnlyList<ContentItem>)new List<ContentItem>(), 0));

        await Sut().GetListAsync("acme", "blog", new ApiListRequest { Sort = "id:asc" }, NoCreds);

        Assert.Equal("id", captured!.SortItemColumn);
        Assert.False(captured.SortDesc);
    }

    [Fact]
    public async Task Relation_field_expands_to_id_and_display_value()
    {
        var relationField = new ContentField
        {
            Id = 20, Slug = "category", FieldType = FieldType.Relation,
            OptionsJson = "{\"target_content_type_id\":3,\"display_field_slug\":\"title\"}"
        };
        var item = new ContentItem { Id = 1, Slug = "post", Status = "published" };
        HappyPath(isPublic: true,
            fields: new List<(ContentField, string?)> { (relationField, null) },
            items: new List<ContentItem> { item });

        _repo.GetRelationsAsync(1, Arg.Any<IReadOnlyList<int>>(), Arg.Any<CancellationToken>())
            .Returns(new List<(int, int, int)> { (1, 20, 5) });
        _repo.GetDisplayValuesAsync(1, 3, "title", Arg.Any<IReadOnlyList<int>>(), "tr", Arg.Any<CancellationToken>())
            .Returns(new Dictionary<int, string> { [5] = "Technology" });

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), NoCreds);

        Assert.True(r.IsSuccess);
        var json = JsonSerializer.Serialize(r.Value!.Data[0].Fields["category"]);
        Assert.Contains("\"id\":5", json);
        Assert.Contains("Technology", json);
    }

    // --- fields= projection is pushed down to the value query -------------------------------

    private static readonly ContentField TitleField = new() { Id = 31, Slug = "title", FieldType = FieldType.Text };
    private static readonly ContentField BodyField = new() { Id = 32, Slug = "body", FieldType = FieldType.RichText };

    [Fact]
    public async Task Fields_projection_loads_only_requested_field_values()
    {
        var item = new ContentItem { Id = 1, Slug = "post", Status = "published" };
        HappyPath(isPublic: true,
            fields: new List<(ContentField, string?)> { (TitleField, null), (BodyField, null) },
            items: new List<ContentItem> { item });
        _repo.GetValuesAsync(1, Arg.Any<IReadOnlyList<int>>(), "tr",
                Arg.Any<IReadOnlyCollection<int>?>(), Arg.Any<CancellationToken>())
            .Returns(new List<ContentFieldValue>
            {
                new() { ContentItemId = 1, ContentFieldId = 31, LanguageCode = "tr", ValueText = "Hello" }
            });

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest { Fields = "title" }, NoCreds);

        Assert.True(r.IsSuccess);
        // The large body field is not read from the database at all...
        await _repo.Received(1).GetValuesAsync(1, Arg.Any<IReadOnlyList<int>>(), "tr",
            Arg.Is<IReadOnlyCollection<int>?>(ids => ids != null && ids.Count == 1 && ids.Contains(31)),
            Arg.Any<CancellationToken>());
        // ...and the response carries only the projected key.
        Assert.Equal(new[] { "title" }, r.Value!.Data[0].Fields.Keys);
    }

    [Fact]
    public async Task Without_fields_all_visible_field_values_are_loaded()
    {
        var item = new ContentItem { Id = 1, Slug = "post", Status = "published" };
        HappyPath(isPublic: true,
            fields: new List<(ContentField, string?)> { (TitleField, null), (BodyField, null) },
            items: new List<ContentItem> { item });

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), NoCreds);

        Assert.True(r.IsSuccess);
        await _repo.Received(1).GetValuesAsync(1, Arg.Any<IReadOnlyList<int>>(), "tr",
            Arg.Is<IReadOnlyCollection<int>?>(ids => ids == null), Arg.Any<CancellationToken>());
        Assert.Equal(new[] { "title", "body" }, r.Value!.Data[0].Fields.Keys);
    }

    [Fact]
    public async Task Projection_with_only_unknown_keys_reads_no_values()
    {
        var item = new ContentItem { Id = 1, Slug = "post", Status = "published" };
        HappyPath(isPublic: true,
            fields: new List<(ContentField, string?)> { (TitleField, null), (BodyField, null) },
            items: new List<ContentItem> { item });

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest { Fields = "nope" }, NoCreds);

        Assert.True(r.IsSuccess);
        await _repo.Received(1).GetValuesAsync(1, Arg.Any<IReadOnlyList<int>>(), "tr",
            Arg.Is<IReadOnlyCollection<int>?>(ids => ids != null && ids.Count == 0), Arg.Any<CancellationToken>());
        Assert.Empty(r.Value!.Data[0].Fields);
    }

    [Theory]
    [InlineData(7, false)]     // credential deactivated, deleted or no longer grants the content type
    [InlineData(null, true)]   // token issued before credential ids were embedded: cannot be revoked
    public async Task Jwt_is_rejected_when_its_credential_is_not_active(int? credentialId, bool active)
    {
        HappyPath(isPublic: false);
        _jwt.ValidateToken("tok", "acme", "blog").Returns(true);
        _jwt.ExtractClaims("tok").Returns((true, "acme", new[] { "blog" }, credentialId));
        _repo.IsJwtCredentialActiveAsync(1, 7, 10, Arg.Any<CancellationToken>()).Returns(active);

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), new ApiCredentials(null, "tok"));

        Assert.Equal("Unauthorized", r.Error);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Legacy_key_hash_is_upgraded_after_a_successful_verification(bool legacy, int upgrades)
    {
        HappyPath(isPublic: false);
        _repo.GetApiKeyGrantHashAsync(1, 7, 10, Arg.Any<CancellationToken>()).Returns("stored");
        _hasher.Verify("s3cret", "stored").Returns(true);
        _hasher.NeedsUpgrade("stored").Returns(legacy);
        _hasher.Hash("s3cret").Returns("sha256:new");

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest(), new ApiCredentials("vk_7_s3cret", null));

        Assert.True(r.IsSuccess);
        await _repo.Received(upgrades).UpgradeApiKeyHashAsync(1, 7, "stored", "sha256:new", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Unknown_query_parameters_do_not_create_new_cache_entries()
    {
        HappyPath().CacheSeconds = 60;
        var keys = new List<string>();
        _cache.When(c => c.Set(Arg.Any<string>(), Arg.Any<ApiListResponse>(), Arg.Any<TimeSpan>()))
              .Do(ci => keys.Add(ci.ArgAt<string>(0)));

        await Sut().GetListAsync("acme", "blog", new ApiListRequest(), NoCreds);
        await Sut().GetListAsync("acme", "blog", new ApiListRequest
        {
            Sort = "no-such-field:asc",
            Filters = new Dictionary<string, string> { ["no-such-field"] = Guid.NewGuid().ToString() }
        }, NoCreds);

        Assert.Equal(2, keys.Count);
        Assert.Equal(keys[0], keys[1]);
    }

    [Fact]
    public async Task Huge_page_number_is_clamped()
    {
        HappyPath();

        var r = await Sut().GetListAsync("acme", "blog", new ApiListRequest { Page = int.MaxValue }, NoCreds);

        Assert.True(r.IsSuccess);
        await _repo.Received(1).GetItemsAsync(
            Arg.Is<ApiItemQuery>(q => q.Skip >= 0 && q.Take > 0), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("turkish", null)]
    [InlineData("t'", null)]
    [InlineData("tr", "too-long")]
    public async Task Create_rejects_values_that_do_not_fit_the_columns(string lang, string? title)
    {
        HappyPath().AllowCreate = true;
        _repo.GetApiKeyGrantHashAsync(1, 7, 10, Arg.Any<CancellationToken>()).Returns("sha256:x");
        _hasher.Verify("s3cret", "sha256:x").Returns(true);
        var body = new ApiWriteRequest { Lang = lang, Title = title is null ? "ok" : new string('x', 501) };

        var r = await Sut().CreateAsync("acme", "blog", body, new ApiCredentials("vk_7_s3cret", null));

        Assert.StartsWith("Validation:", r.Error);
        await _writeRepo.DidNotReceiveWithAnyArgs().InsertItemAsync(default, default, default, default!, default);
    }

    private void AllowWrites(ApiConfiguration config, params ContentField[] fields)
    {
        config.AllowCreate = config.AllowUpdate = true;
        _repo.GetApiKeyGrantHashAsync(1, 7, 10, Arg.Any<CancellationToken>()).Returns("sha256:x");
        _hasher.Verify("s3cret", "sha256:x").Returns(true);
        _writeRepo.GetContentTypeFieldsAsync(1, 10, Arg.Any<CancellationToken>()).Returns(fields.ToList());
        _writeRepo.GetItemByIdAsync(1, 10, 5, Arg.Any<CancellationToken>()).Returns(new ContentItem { Id = 5, Status = "published" });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rich_text_is_cleaned_before_it_is_stored_and_other_fields_are_not_touched(bool create)
    {
        var body = new ContentField { Id = 51, Slug = "body", Name = "Body", FieldType = FieldType.RichText };
        var note = new ContentField { Id = 52, Slug = "note", Name = "Note", FieldType = FieldType.Markdown };
        AllowWrites(HappyPath(fields: new List<(ContentField, string?)> { (body, null), (note, null) }), body, note);
        _sanitizer.Clean("<b>raw</b>").Returns("<b>clean</b>");
        var request = new ApiWriteRequest
        {
            Lang = "tr", Title = "Hi",
            Fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                JsonSerializer.Serialize(new { body = "<b>raw</b>", note = "a < b" }))
        };
        IReadOnlyList<ContentFieldValue>? stored = null;
        await _writeRepo.SaveValuesAsync(1, Arg.Any<int>(),
            Arg.Do<IReadOnlyList<ContentFieldValue>>(v => stored = v), Arg.Any<CancellationToken>());

        var credentials = new ApiCredentials("vk_7_s3cret", null);
        if (create) await Sut().CreateAsync("acme", "blog", request, credentials);
        else await Sut().UpdateAsync("acme", "blog", 5, request, credentials);

        Assert.NotNull(stored);
        Assert.Equal("<b>clean</b>", stored.Single(v => v.ContentFieldId == 51).ValueText);
        Assert.Equal("a < b", stored.Single(v => v.ContentFieldId == 52).ValueText);
        _sanitizer.DidNotReceive().Clean("a < b");
    }

    [Fact]
    public async Task Required_rich_text_with_nothing_left_after_cleaning_is_rejected()
    {
        var body = new ContentField { Id = 51, Slug = "body", Name = "Body", FieldType = FieldType.RichText, IsRequired = true };
        AllowWrites(HappyPath(fields: new List<(ContentField, string?)> { (body, null) }), body);
        _sanitizer.Clean(Arg.Any<string>()).Returns("");
        var request = new ApiWriteRequest
        {
            Lang = "tr", Title = "Hi",
            Fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"body":"<script>x</script>"}""")
        };

        var result = await Sut().CreateAsync("acme", "blog", request, new ApiCredentials("vk_7_s3cret", null));

        Assert.False(result.IsSuccess);
        await _writeRepo.DidNotReceive().InsertItemAsync(
            Arg.Any<int>(), Arg.Any<int>(), Arg.Any<string?>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("visitor@test.local", "visitor@test.local")]
    [InlineData("", null)]
    public async Task Create_on_an_inbox_type_notifies_with_the_senders_address(string email, string? expectedReplyTo)
    {
        var nameField = new ContentField { Id = 41, Slug = "name", Name = "Name", FieldType = FieldType.Text };
        var emailField = new ContentField { Id = 42, Slug = "email", Name = "E-mail", FieldType = FieldType.Email };
        ApiConfiguration config = HappyPath(fields: new List<(ContentField, string?)> { (nameField, null), (emailField, null) });
        config.AllowCreate = true;
        config.NotifyOnCreate = true;
        _repo.GetApiKeyGrantHashAsync(1, 7, 10, Arg.Any<CancellationToken>()).Returns("sha256:x");
        _hasher.Verify("s3cret", "sha256:x").Returns(true);
        _writeRepo.GetContentTypeFieldsAsync(1, 10, Arg.Any<CancellationToken>())
            .Returns(new List<ContentField> { nameField, emailField });
        var body = new ApiWriteRequest
        {
            Lang = "tr", Title = "Hi",
            Fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                JsonSerializer.Serialize(new { name = "Visitor", email }))
        };

        await Sut().CreateAsync("acme", "blog", body, new ApiCredentials("vk_7_s3cret", null));

        await _notifier.Received(1).NotifyNewSubmissionAsync(1, "blog", "Hi",
            Arg.Any<IReadOnlyList<(string Label, string Value)>>(), expectedReplyTo, Arg.Any<CancellationToken>());
    }
}
