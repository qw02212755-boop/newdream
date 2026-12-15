using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
using WloEngine.Protocol;

namespace WloEngine.Client.Godot;

/// <summary>
/// 與 ASP.NET Core 權威伺服器的連線：REST 登入取得工作階段權杖，
/// SignalR 以權杖連接 Hub。不使用 Godot 高階多人 RPC 連接非 Godot 伺服器；
/// 所有請求帶協定版本與冪等鍵，遊戲結果以伺服器回傳為準。
/// </summary>
public sealed class GameClient : IAsyncDisposable
{
    private readonly HttpClient _http = new();
    private HubConnection? _connection;
    private string? _token;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;
    public event Action<PlayerPosition>? PlayerMoved;

    private sealed record AuthResponse(string Token);
    public sealed record CharacterInfo(Guid Id, string Name, string MapId, float X, float Y,
        int Level, long Experience, long Currency, Guid? ActiveBattleId);

    public async Task LoginAsync(string serverUrl, string username, string password,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(new Uri(new Uri(serverUrl), "/auth/login"),
            new { Username = username, Password = password }, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("登入失敗，請確認帳號密碼。");
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(cancellationToken)
            ?? throw new InvalidOperationException("登入回應無效。");
        _token = auth.Token;
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);

        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(serverUrl), ProtocolInfo.HubPath), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult(_token);
            })
            .WithAutomaticReconnect()
            .Build();
        _connection.On<PlayerPosition>("PlayerMoved",
            position => PlayerMoved?.Invoke(position));
        await _connection.StartAsync(cancellationToken);
        await _connection.InvokeAsync<ServerWelcome>("Hello",
            new ClientHello(ProtocolInfo.Version, "0.3.0-dev", Guid.NewGuid()),
            cancellationToken);
    }

    public async Task<CharacterInfo[]> ListCharactersAsync(string serverUrl,
        CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<CharacterInfo[]>(
            new Uri(new Uri(serverUrl), "/characters"), cancellationToken) ?? [];

    public async Task<CharacterInfo> CreateCharacterAsync(string serverUrl, string name,
        CancellationToken cancellationToken = default)
    {
        var response = await _http.PostAsJsonAsync(new Uri(new Uri(serverUrl), "/characters"),
            new { Name = name }, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<CharacterInfo>(cancellationToken)
            ?? throw new InvalidOperationException("建立角色回應無效。");
    }

    public Task<WorldSnapshot> EnterWorldAsync(Guid characterId,
        CancellationToken cancellationToken = default) =>
        Connection.InvokeAsync<WorldSnapshot>("EnterWorld",
            new EnterWorldRequest(ProtocolInfo.Version, Guid.NewGuid(), characterId),
            cancellationToken);

    public Task<PlayerPosition> MoveAsync(Guid characterId, string mapId,
        float directionX, float directionY, long sequence,
        CancellationToken cancellationToken = default) =>
        Connection.InvokeAsync<PlayerPosition>("Move",
            new MoveIntent(ProtocolInfo.Version, Guid.NewGuid(), characterId, mapId,
                directionX, directionY, sequence),
            cancellationToken);

    public Task<BattleStartedMessage> StartEncounterAsync(Guid characterId,
        CancellationToken cancellationToken = default) =>
        Connection.InvokeAsync<BattleStartedMessage>("StartEncounter",
            new EncounterRequest(ProtocolInfo.Version, Guid.NewGuid(), characterId),
            cancellationToken);

    public Task<BattleResultMessage> AttackAsync(Guid battleId,
        CancellationToken cancellationToken = default) =>
        Connection.InvokeAsync<BattleResultMessage>("SubmitBattleCommand",
            new BattleCommandMessage(ProtocolInfo.Version, Guid.NewGuid(), battleId,
                "hero", "Attack", "slime"),
            cancellationToken);

    private HubConnection Connection =>
        _connection ?? throw new InvalidOperationException("尚未登入伺服器。");

    public async ValueTask DisposeAsync()
    {
        if (_connection != null) await _connection.DisposeAsync();
        _http.Dispose();
    }
}
