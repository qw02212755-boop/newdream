using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using WloEngine.Application;

namespace WloEngine.Server;

/// <summary>
/// 工作階段權杖驗證。REST 使用 Authorization: Bearer，SignalR 使用 access_token 查詢參數。
/// 權杖明文不保存於資料庫，AuthService 只以雜湊比對。
/// </summary>
public sealed class GameSessionAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    AuthService auth)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "GameSession";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = ReadToken();
        if (token == null) return AuthenticateResult.NoResult();
        var account = await auth.AuthenticateAsync(token, Context.RequestAborted);
        if (account == null) return AuthenticateResult.Fail("工作階段無效或已過期。");
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new Claim(ClaimTypes.Name, account.Username),
            new Claim(ClaimTypes.Role, account.Role)
        ], SchemeName);
        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    private string? ReadToken()
    {
        var header = Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return header["Bearer ".Length..].Trim();
        var query = Request.Query["access_token"].ToString();
        return string.IsNullOrWhiteSpace(query) ? null : query;
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid AccountId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new UnauthorizedAccessException("尚未登入。"));
}
