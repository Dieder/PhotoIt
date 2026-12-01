using PhotoIt.Web.Components.Account;
using PhotoIt.Web.Data;
using Xunit;

namespace PhotoIt.Web.Tests;

public class PasswordResetEmailTests
{
    [Fact]
    public void Create_IncludesRequestedResetContentInHtmlAndPlainText()
    {
        const string resetLink = "https://photoit.example/reset?code=abc&return=%2Faccount";
        var user = new ApplicationUser { UserName = "alice" };

        var content = PasswordResetEmailContent.Create(user, "alice@example.com", resetLink);

        Assert.Equal("Reset your PhotoIt password", content.Subject);
        Assert.Contains("Hello alice,", content.Html);
        Assert.Contains("We received a request to reset the password for your PhotoIt account.", content.Html);
        Assert.Contains("href=\"https://photoit.example/reset?code=abc&amp;return=%2Faccount\"", content.Html);
        Assert.Contains(">Reset Password</a>", content.Html);
        Assert.Contains("copy and paste this link into your browser", content.Html);
        Assert.Contains("This link expires in one hour.", content.Html);
        Assert.Contains("you can ignore this email and your password won't change.", content.Html);
        Assert.Contains("Thanks,<br>The PhotoIt Team,<br>📷 PhotoIt", content.Html);

        Assert.Contains("Reset Password: " + resetLink, content.PlainText);
        Assert.Contains(resetLink, content.PlainText);
        Assert.Contains("This link expires in one hour.", content.PlainText);
        Assert.Contains("you can ignore this email and your password won't change.", content.PlainText);
        Assert.Contains("Thanks,\nThe PhotoIt Team,\n📷 PhotoIt", content.PlainText.ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("alice<&\"", "alice&lt;&amp;&quot;")]
    [InlineData(" ", "alice@example.com")]
    [InlineData(null, "alice@example.com")]
    public void Create_UsesUsernameOrEmailAndEncodesHtmlValues(string? username, string expectedGreeting)
    {
        var user = new ApplicationUser { UserName = username };
        const string resetLink = "https://photoit.example/reset?next=<script>&code=abc";

        var content = PasswordResetEmailContent.Create(user, "alice@example.com", resetLink);

        Assert.Contains($"Hello {expectedGreeting},", content.Html);
        Assert.Contains("href=\"https://photoit.example/reset?next=&lt;script&gt;&amp;code=abc\"", content.Html);
        Assert.Contains(resetLink, content.PlainText);
    }
}
