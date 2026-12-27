-- 005_notification_address.sql
-- Separate recipient for "new form submission" emails (content types with notify_on_create = 1).
-- Empty = keep the previous behaviour and send to from_address. Idempotent: safe to run more than once.

IF COL_LENGTH('tenant_email_settings', 'notification_address') IS NULL
BEGIN
    ALTER TABLE tenant_email_settings
        ADD notification_address NVARCHAR(200) NOT NULL
            CONSTRAINT DF_tenant_email_settings_notification_address DEFAULT '';
END
GO
