using System.Net;
using System.Net.Http.Json;
using Dapper;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using VaryoCms.Application.Interfaces;
using VaryoCms.Domain.Entities;
using VaryoCms.Domain.Interfaces.Repositories;
using VaryoCms.IntegrationTests.Infrastructure;

namespace VaryoCms.IntegrationTests.Tests.Security;

/// <summary>Security behaviour that depends on real SQL (atomic updates) or on the full HTTP pipeline.</summary>
[Collection("integration")]
public sealed class SecurityTests : IAsyncLifetime
{
    private const string DemoSecret = "demo123secret";   // published with the demo seed (003)

    private readonly DatabaseFixture _db;
    private CustomWebApplicationFactory _factory = null!;
    private SqlConnection _sql = null!;

    public SecurityTests(DatabaseFixture db) => _db = db;

    public async Task InitializeAsync()
    {
        _factory = new CustomWebApplicationFactory(_db.ConnectionString);
        _sql = new SqlConnection(_db.ConnectionString);
        await _sql.OpenAsync();
    }

    public async Task DisposeAsync()
    {
        await _sql.DisposeAsync();
        await _factory.DisposeAsync();
    }

    private HttpClient HttpsClient() => _factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),   // auth cookies are Secure outside Development
        AllowAutoRedirect = false,
        HandleCookies = true
    });

    [Fact]
    public async Task Parallel_code_guesses_never_exceed_the_attempt_limit_and_a_code_is_redeemed_once()
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ILoginCodeRepository>();
        string email = TestDataFactory.UniqueEmail();
        await repo.UpsertAsync(email, "tenant", 1, "hash", DateTime.UtcNow.AddMinutes(5));
        long id = (await repo.GetActiveAsync(email, "tenant", 1))!.Id;

        bool[] granted = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => repo.TryConsumeAttemptAsync(id, 3)));
        bool[] redeemed = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => repo.MarkUsedAsync(id)));

        Assert.Equal(3, granted.Count(g => g));
        Assert.Single(redeemed, r => r);
    }

    [Fact]
    public async Task Expired_code_grants_no_attempt()
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ILoginCodeRepository>();
        string email = TestDataFactory.UniqueEmail();
        await repo.UpsertAsync(email, "tenant", 1, "hash", DateTime.UtcNow.AddMinutes(-1));
        long id = (await repo.GetActiveAsync(email, "tenant", 1))!.Id;

        Assert.False(await repo.TryConsumeAttemptAsync(id, 3));
    }

    [Fact]
    public async Task Legacy_api_key_keeps_working_and_is_rehashed_on_first_use()
    {
        int id = await _sql.QuerySingleAsync<int>("SELECT id FROM api_credentials WHERE name = 'Demo Blog API Key'");
        Assert.StartsWith("$2", await StoredHashAsync(id));

        Assert.Equal(HttpStatusCode.OK, await ListAsync($"vk_{id}_{DemoSecret}"));
        Assert.StartsWith("sha256:", await StoredHashAsync(id));

        Assert.Equal(HttpStatusCode.OK, await ListAsync($"vk_{id}_{DemoSecret}"));
        Assert.Equal(HttpStatusCode.Unauthorized, await ListAsync($"vk_{id}_wrong"));
    }

    private Task<string> StoredHashAsync(int id)
        => _sql.QuerySingleAsync<string>("SELECT api_key FROM api_credentials WHERE id = @id", new { id });

    private async Task<HttpStatusCode> ListAsync(string key)
    {
        using var client = HttpsClient();
        client.DefaultRequestHeaders.Add("X-API-Key", key);
        return (await client.GetAsync("/api/v1/dev-tenant/blog-post?lang=en")).StatusCode;
    }

    [Fact]
    public async Task Deactivating_a_jwt_credential_rejects_its_tokens()
    {
        var (tenantId, typeId) = await _sql.QuerySingleAsync<(int, int)>(
            @"SELECT ct.tenant_id, ct.id FROM content_types ct JOIN tenants t ON t.id = ct.tenant_id
              WHERE t.slug = 'dev-tenant' AND ct.slug = 'blog-post'");
        int id = await _sql.QuerySingleAsync<int>(
            @"INSERT INTO api_credentials (tenant_id, name, auth_type) OUTPUT INSERTED.id VALUES (@tenantId, 'jwt-test', 'JWT')",
            new { tenantId });
        await _sql.ExecuteAsync(
            "INSERT INTO api_credential_content_types (tenant_id, api_credential_id, content_type_id) VALUES (@tenantId, @id, @typeId)",
            new { tenantId, id, typeId });
        string token = _factory.Services.GetRequiredService<IJwtTokenService>()
            .IssueToken("dev-tenant", new[] { "blog-post" }, TimeSpan.FromMinutes(5), id);
        using var client = HttpsClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/dev-tenant/blog-post?lang=en")).StatusCode);

        await _sql.ExecuteAsync("UPDATE api_credentials SET is_active = 0 WHERE id = @id", new { id });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/dev-tenant/blog-post?lang=en")).StatusCode);
    }

    [Fact]
    public async Task Html_written_through_the_api_is_stored_without_active_content()
    {
        var (tenantId, typeId) = await _sql.QuerySingleAsync<(int, int)>(
            @"SELECT ct.tenant_id, ct.id FROM content_types ct JOIN tenants t ON t.id = ct.tenant_id
              WHERE t.slug = 'dev-tenant' AND ct.slug = 'blog-post'");
        string hash = _factory.Services.GetRequiredService<IApiKeyHasher>().Hash("write-secret");
        int credentialId = await _sql.QuerySingleAsync<int>(
            @"INSERT INTO api_credentials (tenant_id, name, auth_type, api_key) OUTPUT INSERTED.id
              VALUES (@tenantId, 'write-test', 'ApiKey', @hash)", new { tenantId, hash });
        await _sql.ExecuteAsync(
            @"INSERT INTO api_credential_content_types (tenant_id, api_credential_id, content_type_id) VALUES (@tenantId, @credentialId, @typeId);
              UPDATE api_configurations SET allow_create = 1 WHERE content_type_id = @typeId", new { tenantId, credentialId, typeId });
        using var client = HttpsClient();
        client.DefaultRequestHeaders.Add("X-API-Key", $"vk_{credentialId}_write-secret");

        var response = await client.PostAsJsonAsync("/api/v1/dev-tenant/blog-post", new
        {
            lang = "en",
            title = "Hostile post",
            status = "draft",
            fields = new
            {
                title = "Hostile post",
                content = "<p class=\"lead\">Hello <b>you</b></p><script>alert(1)</script><img src=\"/a.png\" onerror=\"alert(1)\">"
            }
        });
        await _sql.ExecuteAsync("UPDATE api_configurations SET allow_create = 0 WHERE content_type_id = @typeId", new { typeId });

        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        string stored = await _sql.QuerySingleAsync<string>(
            @"SELECT TOP 1 v.value_text FROM content_field_values v JOIN content_fields f ON f.id = v.content_field_id
              WHERE f.slug = 'body' AND f.content_type_id = @typeId ORDER BY v.id DESC", new { typeId });
        Assert.Equal("<p class=\"lead\">Hello <b>you</b></p><img src=\"/a.png\">", stored);
    }

    [Fact]
    public async Task Api_docs_credential_is_accepted_in_the_header_but_not_in_the_url()
    {
        int id = await _sql.QuerySingleAsync<int>("SELECT id FROM api_credentials WHERE name = 'Demo Blog API Key'");
        string key = $"vk_{id}_{DemoSecret}";
        using var client = HttpsClient();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.GetAsync($"/api/docs/dev-tenant/manifest?credential={key}")).StatusCode);

        client.DefaultRequestHeaders.Add("X-API-Key", key);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/docs/dev-tenant/manifest")).StatusCode);
    }

    [Theory]
    [InlineData("password_hash = 'changed'")]
    [InlineData("role = 'Viewer'")]
    [InlineData("is_active = 0")]
    public async Task Changing_the_account_ends_its_open_sessions(string change)
    {
        string email = TestDataFactory.UniqueEmail();
        int userId = await _sql.QuerySingleAsync<int>(
            @"INSERT INTO users (tenant_id, email, password_hash, full_name, role)
              OUTPUT INSERTED.id
              SELECT tenant_id, @email, password_hash, 'Test', role FROM users WHERE email = 'admin@dev.local'",
            new { email });
        int tenantId = await _sql.QuerySingleAsync<int>("SELECT tenant_id FROM users WHERE id = @userId", new { userId });
        using var client = HttpsClient();
        await LoginHelper.LoginAsync(client, email, "Admin123!");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);

        await _sql.ExecuteAsync($"UPDATE users SET {change} WHERE id = @userId", new { userId });
        using (var scope = _factory.Services.CreateScope())   // stands in for the 60 s cache lifetime
            scope.ServiceProvider.GetRequiredService<ISessionStampService>().Invalidate(tenantId, userId);

        var response = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/account/login", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Code_step_without_a_completed_password_step_goes_back_to_login()
    {
        using var client = HttpsClient();

        foreach (string path in new[] { "/account/verify-code", "/system/verify-code" })
        {
            var response = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("login", response.Headers.Location!.ToString());
        }
    }

    [Fact]
    public async Task Smtp_password_is_encrypted_in_the_database()
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ITenantEmailSettingsRepository>();
        int tenantId = await _sql.QuerySingleAsync<int>("SELECT id FROM tenants WHERE slug = 'dev-tenant'");
        await repo.UpsertAsync(new TenantEmailSettings
        {
            TenantId = tenantId, SmtpHost = "smtp.test.local", SmtpPort = 587, SmtpUser = "u",
            SmtpPassword = "smtp-pass", FromAddress = "no-reply@test.local", FromName = "Test"
        });

        string stored = await _sql.QuerySingleAsync<string>(
            "SELECT smtp_password FROM tenant_email_settings WHERE tenant_id = @tenantId", new { tenantId });

        Assert.StartsWith("enc:v1:", stored);
        Assert.Equal("smtp-pass", (await repo.GetByTenantIdAsync(tenantId))!.SmtpPassword);
    }

    [Fact]
    public async Task Saving_the_mail_settings_form_without_a_password_keeps_the_stored_one()
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ITenantEmailSettingsRepository>();
        int tenantId = await _sql.QuerySingleAsync<int>("SELECT id FROM tenants WHERE slug = 'dev-tenant'");
        await repo.UpsertAsync(new TenantEmailSettings
        {
            TenantId = tenantId, SmtpHost = "smtp.test.local", SmtpUser = "u", SmtpPassword = "kept-pass",
            FromAddress = "no-reply@test.local", FromName = "Test"
        });
        using var client = HttpsClient();
        await PostFormAsync(client, "/system/login", new() { ["Email"] = "root@system.local", ["Password"] = "Admin123!" });

        var response = await PostFormAsync(client, $"/system/tenants/{tenantId}/email", new()
        {
            ["SmtpHost"] = "smtp.test.local", ["SmtpPort"] = "465", ["SmtpUser"] = "u", ["SmtpPassword"] = "",
            ["FromAddress"] = "no-reply@test.local", ["FromName"] = "Test",
            ["NotificationAddress"] = "owner@test.local", ["CodeExpiryMinutes"] = "5", ["MaxAttempts"] = "3"
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        TenantEmailSettings saved = (await repo.GetByTenantIdAsync(tenantId))!;
        Assert.Equal("kept-pass", saved.SmtpPassword);
        Assert.Equal("owner@test.local", saved.NotificationAddress);
    }

    private static async Task<HttpResponseMessage> PostFormAsync(HttpClient client, string url, Dictionary<string, string> form)
    {
        string html = await client.GetStringAsync(url);
        form["__RequestVerificationToken"] = System.Text.RegularExpressions.Regex.Match(
            html, @"name=""__RequestVerificationToken""[^>]+value=""([^""]+)""").Groups[1].Value;
        return await client.PostAsync(url, new FormUrlEncodedContent(form));
    }

    [Fact]
    public async Task Relations_only_link_existing_items_of_the_same_tenant()
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IPublicApiWriteRepository>();
        var row = await _sql.QueryFirstAsync<(int TenantId, int SourceId, int FieldId, int TargetId)>(
            @"SELECT TOP 1 tenant_id, source_item_id, source_field_id, target_item_id FROM content_field_relations");

        await repo.ReplaceRelationsAsync(row.TenantId, row.SourceId, row.FieldId, new[] { row.TargetId, int.MaxValue });

        var targets = (await _sql.QueryAsync<int>(
            "SELECT target_item_id FROM content_field_relations WHERE source_item_id = @SourceId AND source_field_id = @FieldId",
            new { row.SourceId, row.FieldId })).ToList();
        Assert.Equal(new[] { row.TargetId }, targets);
    }

    [Fact]
    public async Task Maintenance_removes_only_rows_older_than_the_cutoff()
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMaintenanceRepository>();
        string marker = TestDataFactory.UniqueKey("log");
        await _sql.ExecuteAsync(
            "INSERT INTO logs (message, level, time_stamp) VALUES (@marker, 'Error', DATEADD(day, -100, GETUTCDATE())), (@marker, 'Error', GETUTCDATE())",
            new { marker });

        await repo.DeleteLogsBeforeAsync(DateTime.UtcNow.AddDays(-90));

        Assert.Equal(1, await _sql.QuerySingleAsync<int>("SELECT COUNT(*) FROM logs WHERE message = @marker", new { marker }));
    }
}
