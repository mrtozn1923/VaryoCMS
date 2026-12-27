using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Playwright;
using VaryoCms.UiTests.Infrastructure;

namespace VaryoCms.UiTests.Tests;

/// <summary>
/// Hostile HTML that is already in the database (older rows, direct imports) must not run in the admin panel.
/// The rows are written with SQL on purpose, to get past the cleaning done by the public API.
/// </summary>
[Collection("ui")]
public sealed class StoredHtmlTests
{
    private static readonly string[] Payloads =
    [
        "<script>top.__ran='script'</script>",
        "<img src=x onerror=\"top.__ran='img'\">",
        "<svg onload=\"top.__ran='svg'\"></svg>",
        "<iframe srcdoc=\"<script>top.__ran='srcdoc'</script>\"></iframe>",
        "<iframe src=\"javascript:top.__ran='jsframe'\"></iframe>",
        "</textarea><script>top.__ran='breakout'</script><img src=x onerror=\"top.__ran='breakout'\">",
        "<details open ontoggle=\"top.__ran='toggle'\">x</details>",
        "<noscript><p title=\"</noscript><img src=x onerror=top.__ran='noscript'>\">",
    ];

    private readonly UiTestFixture _fixture;

    public StoredHtmlTests(UiTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Stored_scripts_do_not_run_in_the_list_the_editor_or_the_audit_log()
    {
        var (typeId, itemIds) = await InsertItemsAsync();
        await using var context = await PageHelpers.CreateAuthenticatedContextAsync(
            _fixture.Playwright, _fixture.ServerAddress);
        IPage page = await context.NewPageAsync();

        await page.GotoAsync($"{_fixture.ServerAddress}/admin/content-types/{typeId}/items");
        await page.WaitForSelectorAsync(".cms-table");
        await AssertNothingRanAsync(page, "list");

        for (int i = 0; i < itemIds.Count; i++)
        {
            await page.GotoAsync($"{_fixture.ServerAddress}/admin/content-types/{typeId}/items/{itemIds[i]}/edit");
            await page.WaitForSelectorAsync(".tox-edit-area iframe");
            await AssertNothingRanAsync(page, Payloads[i]);
        }

        await page.GotoAsync($"{_fixture.ServerAddress}/admin/logs");
        await page.Locator(".audit-row").First.ClickAsync();
        await AssertNothingRanAsync(page, "audit log");
    }

    private static async Task AssertNothingRanAsync(IPage page, string where)
    {
        await page.WaitForTimeoutAsync(400);   // event-handler payloads run after the failed image request
        string ran = await page.EvaluateAsync<string>("() => String(window.__ran ?? '')");
        Assert.True(ran == "", $"'{ran}' ran in: {where}");
    }

    private async Task<(int TypeId, List<int> ItemIds)> InsertItemsAsync()
    {
        await using var sql = new SqlConnection(_fixture.ConnectionString);
        var type = await sql.QuerySingleAsync<(int TenantId, int Id)>(
            @"SELECT ct.tenant_id, ct.id FROM content_types ct JOIN tenants t ON t.id = ct.tenant_id
              WHERE t.slug = 'dev-tenant' AND ct.slug = 'author'");
        var ids = new List<int>();
        foreach (string html in Payloads)
        {
            int id = await sql.QuerySingleAsync<int>(
                @"INSERT INTO content_items (tenant_id, content_type_id, status)
                  OUTPUT INSERTED.id VALUES (@TenantId, @Id, 'published')", new { type.TenantId, type.Id });
            await sql.ExecuteAsync(
                @"INSERT INTO content_field_values (tenant_id, content_item_id, content_field_id, language_code, value_text)
                  SELECT @TenantId, @itemId, f.id, l.code, @html
                  FROM content_fields f CROSS JOIN (VALUES ('tr'), ('en'), ('all')) l(code)
                  WHERE f.content_type_id = @Id AND f.field_type IN ('Text', 'RichText') AND f.is_deleted = 0",
                new { type.TenantId, type.Id, itemId = id, html });
            await sql.ExecuteAsync(
                @"INSERT INTO audit_logs (tenant_id, action, entity_type, entity_id, entity_name, user_email)
                  VALUES (@TenantId, 'content_item.created', 'ContentItem', @itemId, @html, @html)",
                new { type.TenantId, itemId = id, html });
            ids.Add(id);
        }
        return (type.Id, ids);
    }
}
