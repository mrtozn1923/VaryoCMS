using Dapper;
using VaryoCms.Application.Interfaces;
using VaryoCms.Domain.Entities;
using VaryoCms.Domain.Interfaces.Repositories;

namespace VaryoCms.Infrastructure.Persistence.Repositories;

public class TenantEmailSettingsRepository : BaseRepository, ITenantEmailSettingsRepository
{
    private readonly ISecretProtector _protector;

    public TenantEmailSettingsRepository(IDbConnectionFactory connectionFactory, ISecretProtector protector)
        : base(connectionFactory) => _protector = protector;

    public async Task<TenantEmailSettings?> GetByTenantIdAsync(int tenantId, CancellationToken ct = default)
    {
        using var conn = CreateConnection();
        var settings = await conn.QueryFirstOrDefaultAsync<TenantEmailSettings>(new CommandDefinition(
            @"SELECT tenant_id, email_verification_enabled, smtp_host, smtp_port, smtp_use_ssl,
                     smtp_user, smtp_password, from_address, from_name, notification_address,
                     code_expiry_minutes, max_attempts, updated_at
              FROM tenant_email_settings WHERE tenant_id = @TenantId",
            new { TenantId = tenantId }, cancellationToken: ct));
        if (settings is not null) settings.SmtpPassword = _protector.Unprotect(settings.SmtpPassword);
        return settings;
    }

    // An empty password keeps the stored one: the settings form never receives the current password back.
    public async Task UpsertAsync(TenantEmailSettings s, CancellationToken ct = default)
    {
        using var conn = CreateConnection();
        await conn.ExecuteAsync(new CommandDefinition(
            @"MERGE tenant_email_settings AS t
              USING (SELECT @TenantId AS tenant_id) AS src ON t.tenant_id = src.tenant_id
              WHEN MATCHED THEN UPDATE SET
                email_verification_enabled = @EmailVerificationEnabled,
                smtp_host = @SmtpHost, smtp_port = @SmtpPort, smtp_use_ssl = @SmtpUseSsl,
                smtp_user = @SmtpUser, smtp_password = COALESCE(NULLIF(@SmtpPassword, ''), t.smtp_password),
                from_address = @FromAddress, from_name = @FromName, notification_address = @NotificationAddress,
                code_expiry_minutes = @CodeExpiryMinutes, max_attempts = @MaxAttempts,
                updated_at = GETUTCDATE()
              WHEN NOT MATCHED THEN INSERT
                (tenant_id, email_verification_enabled, smtp_host, smtp_port, smtp_use_ssl,
                 smtp_user, smtp_password, from_address, from_name, notification_address,
                 code_expiry_minutes, max_attempts, updated_at)
              VALUES
                (@TenantId, @EmailVerificationEnabled, @SmtpHost, @SmtpPort, @SmtpUseSsl,
                 @SmtpUser, @SmtpPassword, @FromAddress, @FromName, @NotificationAddress,
                 @CodeExpiryMinutes, @MaxAttempts, GETUTCDATE());",
            new
            {
                s.TenantId, s.EmailVerificationEnabled, s.SmtpHost, s.SmtpPort, s.SmtpUseSsl,
                s.SmtpUser, SmtpPassword = _protector.Protect(s.SmtpPassword), s.FromAddress, s.FromName,
                s.NotificationAddress, s.CodeExpiryMinutes, s.MaxAttempts
            },
            cancellationToken: ct));
    }
}
