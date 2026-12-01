using Azure;
using Azure.Communication.Email;
using Microsoft.AspNetCore.Identity;
using PhotoIt.Web.Data;
using System.Text.Encodings.Web;

namespace PhotoIt.Web.Components.Account;

public sealed class AcsIdentityEmailSender(
    EmailClient client,
    IConfiguration configuration,
    ILogger<AcsIdentityEmailSender> logger) : IEmailSender<ApplicationUser>
{
    private readonly string _sender = configuration["Email:Sender"]
        ?? throw new InvalidOperationException("Configure Email:Sender.");

    public Task SendConfirmationLinkAsync(ApplicationUser user, string email, string confirmationLink) =>
        Send(email, "Confirm your email",
            $"<p>Please confirm your account by <a href=\"{confirmationLink}\">clicking here</a>.</p>");

    public Task SendPasswordResetLinkAsync(ApplicationUser user, string email, string resetLink)
    {
        var content = PasswordResetEmailContent.Create(user, email, resetLink);
        return Send(email, content.Subject, content.Html, content.PlainText);
    }

    public Task SendPasswordResetCodeAsync(ApplicationUser user, string email, string resetCode) =>
        Send(email, "Reset your password",
            $"<p>Your reset code: {HtmlEncoder.Default.Encode(resetCode)}</p>");

    private async Task Send(string to, string subject, string html, string? plainText = null)
    {
        try
        {
            if (plainText is null)
                await client.SendAsync(WaitUntil.Started, _sender, to, subject, html);
            else
                await client.SendAsync(WaitUntil.Started, _sender, to, subject, html, plainText);
        }
        catch (RequestFailedException exception)
        {
            logger.LogError(exception, "Azure Communication Services failed to start an identity email send.");
            throw;
        }
    }
}

internal sealed record PasswordResetEmailContent(string Subject, string Html, string PlainText)
{
    public static PasswordResetEmailContent Create(ApplicationUser user, string email, string resetLink)
    {
        var greeting = string.IsNullOrWhiteSpace(user.UserName) ? email : user.UserName;
        var htmlGreeting = HtmlEncoder.Default.Encode(greeting);
        var htmlLink = HtmlEncoder.Default.Encode(resetLink);

        return new PasswordResetEmailContent(
            "Reset your PhotoIt password",
            $"""
            <!doctype html>
            <html>
            <body>
                <p>Hello {htmlGreeting},</p>
                <p>We received a request to reset the password for your PhotoIt account.</p>
                <p><a href="{htmlLink}" style="display:inline-block;padding:12px 20px;background-color:#0d6efd;color:#fff;text-decoration:none;border-radius:4px;font-weight:bold;">Reset Password</a></p>
                <p>If the button doesn't work, copy and paste this link into your browser:<br><a href="{htmlLink}">{htmlLink}</a></p>
                <p>This link expires in one hour.</p>
                <p>If you didn't request a password reset, you can ignore this email and your password won't change.</p>
                <p>Thanks,<br>The PhotoIt Team,<br>📷 PhotoIt</p>
            </body>
            </html>
            """,
            $"""
            Hello {greeting},

            We received a request to reset the password for your PhotoIt account.

            Reset Password: {resetLink}

            If the button doesn't work, copy and paste this link into your browser:
            {resetLink}

            This link expires in one hour.
            If you didn't request a password reset, you can ignore this email and your password won't change.

            Thanks,
            The PhotoIt Team,
            📷 PhotoIt
            """);
    }
}
