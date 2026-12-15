using System.Security.Cryptography;
using System.Text;

namespace WloEngine.Application;

public static class AccountRoles
{
    public const string Player = "Player";
    public const string Admin = "Admin";
}

/// <summary>對外帳號資訊，不含密碼雜湊。</summary>
public sealed record AccountInfo(Guid Id, string Username, string Role, DateTimeOffset CreatedAt);

/// <summary>儲存層帳號紀錄。PasswordHash 只在 Application 與 Infrastructure 之間流動。</summary>
public sealed record StoredAccount(Guid Id, string Username, string PasswordHash, string Role,
    DateTimeOffset CreatedAt);

public sealed record AuthSession(string Token, DateTimeOffset ExpiresAt, AccountInfo Account);

/// <summary>角色檔案與世界狀態。座標、等級與進行中戰鬥由伺服器權威保存，重連後據此恢復。</summary>
public sealed record CharacterProfile(
    Guid Id, Guid AccountId, string Name, DateTimeOffset CreatedAt,
    string MapId = "test-map", float X = 0, float Y = 0,
    int Level = 1, long Experience = 0, long Currency = 0,
    Guid? ActiveBattleId = null);

public interface IAccountStore
{
    Task<StoredAccount?> FindByUsernameAsync(string normalizedUsername,
        CancellationToken cancellationToken = default);
    Task<StoredAccount?> FindByIdAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task<bool> TryCreateAsync(StoredAccount account, CancellationToken cancellationToken = default);
    Task CreateSessionAsync(string tokenHash, Guid accountId, DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default);
    Task<StoredAccount?> FindBySessionAsync(string tokenHash, DateTimeOffset now,
        CancellationToken cancellationToken = default);
    Task DeleteSessionAsync(string tokenHash, CancellationToken cancellationToken = default);
}

public interface ICharacterProfileStore
{
    Task<CharacterProfile> CreateAsync(Guid accountId, string name,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CharacterProfile>> ListByAccountAsync(Guid accountId,
        CancellationToken cancellationToken = default);
    Task<CharacterProfile?> FindAsync(Guid characterId, CancellationToken cancellationToken = default);
    Task SaveStateAsync(CharacterProfile profile, CancellationToken cancellationToken = default);
}

/// <summary>
/// 帳號驗證服務。密碼以 PBKDF2-HMAC-SHA256 加鹽雜湊保存，
/// 工作階段權杖只保存 SHA-256 雜湊，明文權杖只回傳給登入者一次。
/// </summary>
public sealed class AuthService(IAccountStore store)
{
    public static readonly TimeSpan SessionLifetime = TimeSpan.FromDays(7);
    private const int Iterations = 210_000;

    public async Task<AccountInfo> RegisterAsync(string username, string password,
        string role = AccountRoles.Player, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeUsername(username);
        ValidatePassword(password);
        if (role is not (AccountRoles.Player or AccountRoles.Admin))
            throw new InvalidDataException("帳號角色無效。");
        var account = new StoredAccount(Guid.NewGuid(), normalized, HashPassword(password), role,
            DateTimeOffset.UtcNow);
        if (!await store.TryCreateAsync(account, cancellationToken))
            throw new InvalidOperationException("此帳號名稱已被使用。");
        return ToInfo(account);
    }

    public async Task<AuthSession> LoginAsync(string username, string password,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeUsername(username);
        var account = await store.FindByUsernameAsync(normalized, cancellationToken);
        // 帳號不存在與密碼錯誤回傳相同訊息，避免列舉帳號。
        if (account == null || !VerifyPassword(password, account.PasswordHash))
            throw new UnauthorizedAccessException("帳號或密碼錯誤。");
        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var expires = DateTimeOffset.UtcNow.Add(SessionLifetime);
        await store.CreateSessionAsync(HashToken(token), account.Id, expires, cancellationToken);
        return new AuthSession(token, expires, ToInfo(account));
    }

    public async Task<AccountInfo?> AuthenticateAsync(string? token,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        var account = await store.FindBySessionAsync(HashToken(token.Trim()), DateTimeOffset.UtcNow,
            cancellationToken);
        return account == null ? null : ToInfo(account);
    }

    public async Task LogoutAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(token))
            await store.DeleteSessionAsync(HashToken(token.Trim()), cancellationToken);
    }

    public static string NormalizeUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new InvalidDataException("請輸入帳號名稱。");
        var normalized = username.Trim().ToLowerInvariant();
        if (normalized.Length is < 3 or > 32 ||
            normalized.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-')))
            throw new InvalidDataException("帳號名稱須為 3 至 32 個英文字母、數字、底線或連字號。");
        return normalized;
    }

    public static void ValidatePassword(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < 8)
            throw new InvalidDataException("密碼至少需要 8 個字元。");
    }

    public static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string stored)
    {
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" ||
            !int.TryParse(parts[1], out var iterations) || iterations <= 0)
            return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations,
                HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static AccountInfo ToInfo(StoredAccount account) =>
        new(account.Id, account.Username, account.Role, account.CreatedAt);

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
