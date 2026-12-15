namespace WloEngine.Application;

// 這是服務端意圖與狀態，實際客戶端欄位和錯誤碼由各版本轉接器處理。
public enum LoginStage { Connected, Authenticated, Roster, MapPending, Closed }
public enum LoginResult { SignedIn, LoginFailed, LoginRequired, Characters, InvalidOrder, NotOwned, MapUnsupported, Unknown }
public record RosterEntry(Guid Id, string Name, int Level);
public record LoginReply(LoginResult Result, RosterEntry[]? Characters = null);

public sealed class PcLogin(AuthService auth, ICharacterProfileStore profiles) : IAsyncDisposable
{
    private AuthSession? session;
    private HashSet<Guid> offered = [];
    public LoginStage Stage { get; private set; } = LoginStage.Connected;
    public CharacterProfile? Selected { get; private set; }

    public async Task<LoginReply> SignIn(string username, string password, CancellationToken ct)
    {
        if (Stage != LoginStage.Connected) return new(LoginResult.InvalidOrder);
        try
        {
            session = await auth.LoginAsync(username, password, ct);
            Stage = LoginStage.Authenticated;
            return new(LoginResult.SignedIn);
        }
        catch (Exception e) when (e is InvalidDataException or UnauthorizedAccessException)
        {
            return new(LoginResult.LoginFailed);
        }
    }

    private async Task<AccountInfo?> Account(CancellationToken ct)
    {
        if (session == null) return null;
        var account = await auth.AuthenticateAsync(session.Token, ct);
        if (account == null) await DisposeAsync();
        return account;
    }

    public async Task<LoginReply> List(CancellationToken ct)
    {
        if (await Account(ct) is not { } account) return new(LoginResult.LoginRequired);
        if (Stage is not (LoginStage.Authenticated or LoginStage.Roster)) return new(LoginResult.InvalidOrder);
        var rows = await profiles.ListByAccountAsync(account.Id, ct);
        var entries = rows.Where(p => p.AccountId == account.Id)
            .Select(p => new RosterEntry(p.Id, p.Name, p.Level)).ToArray();
        offered = entries.Select(p => p.Id).ToHashSet();
        Stage = LoginStage.Roster;
        return new(LoginResult.Characters, entries);
    }

    public async Task<LoginReply> Select(Guid id, CancellationToken ct)
    {
        if (await Account(ct) is not { } account) return new(LoginResult.LoginRequired);
        if (Stage != LoginStage.Roster) return new(LoginResult.InvalidOrder);
        if (!offered.Contains(id) || await profiles.FindAsync(id, ct) is not { } profile || profile.AccountId != account.Id)
            return new(LoginResult.NotOwned);
        Selected = profile;
        Stage = LoginStage.MapPending;
        return new(LoginResult.MapUnsupported);
    }

    public async ValueTask DisposeAsync()
    {
        var token = session?.Token;
        session = null;
        Selected = null;
        offered.Clear();
        Stage = LoginStage.Closed;
        if (token != null) await auth.LogoutAsync(token);
    }
}
