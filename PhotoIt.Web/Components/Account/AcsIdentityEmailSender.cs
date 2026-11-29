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

    public Task SendPasswordResetLinkAsync(ApplicationUser user, string email, string resetLink) =>
        Send(email, "Reset your password",
            $"<p>Reset your password by <a href=\"{resetLink}\">clicking here</a>.</p>");

    public Task SendPasswordResetCodeAsync(ApplicationUser user, string email, string resetCode) =>
        Send(email, "Reset your password",
            $"<p>Your reset code: {HtmlEncoder.Default.Encode(resetCode)}</p>");

    private async Task Send(string to, string subject, string html)
    {
        try
        {
            await client.SendAsync(WaitUntil.Started, _sender, to, subject, html);
        }
        catch (RequestFailedException exception)
        {
            logger.LogError(exception, "Azure Communication Services failed to start an identity email send.");
            throw;
        }
    }
}
