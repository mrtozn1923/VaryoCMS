using VaryoCms.Application.Common;
using VaryoCms.Application.Interfaces;
using VaryoCms.Application.Services;
using VaryoCms.Domain.Entities;
using VaryoCms.Domain.Interfaces.Repositories;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace VaryoCms.Tests.Services;

public class SubmissionNotifierTests
{
    private readonly ITenantEmailSettingsRepository _tenantEmail = Substitute.For<ITenantEmailSettingsRepository>();
    private readonly IEmailSender _emailSender = Substitute.For<IEmailSender>();
    private readonly EmailVerificationSettings _systemSettings = new()
    {
        SmtpHost = "smtp.system.local", FromAddress = "system@test.local"
    };

    private static readonly IReadOnlyList<(string Label, string Value)> Fields = new[] { ("Message", "Hello") };

    private SubmissionNotifier Sut() =>
        new(_tenantEmail, _emailSender, _systemSettings, NullLogger<SubmissionNotifier>.Instance);

    private void TenantSettings(string notificationAddress, string smtpHost = "smtp.tenant.local") =>
        _tenantEmail.GetByTenantIdAsync(1, Arg.Any<CancellationToken>()).Returns(new TenantEmailSettings
        {
            TenantId = 1, SmtpHost = smtpHost, FromAddress = "sender@test.local", NotificationAddress = notificationAddress
        });

    private Task AssertSentTo(string recipient, string? replyTo) =>
        _emailSender.Received(1).SendAsync(
            recipient, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<EmailVerificationSettings>(),
            replyTo, Arg.Any<CancellationToken>());

    [Fact]
    public async Task Sends_to_the_notification_address_and_replies_go_to_the_visitor()
    {
        TenantSettings("owner@test.local");

        await Sut().NotifyNewSubmissionAsync(1, "contact-message", "Hi", Fields, "visitor@test.local");

        await AssertSentTo("owner@test.local", "visitor@test.local");
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Without_a_notification_address_the_from_address_receives_it(string notificationAddress)
    {
        TenantSettings(notificationAddress);

        await Sut().NotifyNewSubmissionAsync(1, "contact-message", "Hi", Fields);

        await AssertSentTo("sender@test.local", null);
    }

    [Fact]
    public async Task Without_tenant_settings_the_system_settings_are_used()
    {
        _tenantEmail.GetByTenantIdAsync(1, Arg.Any<CancellationToken>()).Returns((TenantEmailSettings?)null);

        await Sut().NotifyNewSubmissionAsync(1, "contact-message", "Hi", Fields);

        await AssertSentTo("system@test.local", null);
    }

    [Fact]
    public async Task Nothing_is_sent_when_smtp_is_not_configured()
    {
        TenantSettings("owner@test.local", smtpHost: "");

        await Sut().NotifyNewSubmissionAsync(1, "contact-message", "Hi", Fields);

        await _emailSender.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default!, default!, default, default);
    }

    [Fact]
    public async Task A_mail_failure_does_not_break_the_submission()
    {
        TenantSettings("owner@test.local");
        _emailSender.SendAsync(default!, default!, default!, default!, default, default)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("smtp down"));

        Exception? error = await Record.ExceptionAsync(
            () => Sut().NotifyNewSubmissionAsync(1, "contact-message", "Hi", Fields));

        Assert.Null(error);
    }
}
