using Microsoft.AspNetCore.SignalR.Client;
using WloEngine.Protocol;

namespace WloEngine.Client.Godot;

/// <summary>
/// 與 ASP.NET Core 權威伺服器的 SignalR 連線。
/// 不使用 Godot 高階多人 RPC 連接非 Godot 伺服器；所有請求帶協定版本與冪等鍵。
/// </summary>
public sealed class GameClient : IAsyncDisposable
{
    private HubConnection? _connection;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;

    public async Task<ServerWelcome> ConnectAsync(string serverUrl, CancellationToken cancellationToken = default)
    {
        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(serverUrl), ProtocolInfo.HubPath))
            .WithAutomaticReconnect()
            .Build();
        await _connection.StartAsync(cancellationToken);
        return await _connection.InvokeAsync<ServerWelcome>(
            "Hello",
            new ClientHello(ProtocolInfo.Version, "0.1.0-dev", Guid.NewGuid()),
            cancellationToken);
    }

    public async Task<PlayerPosition> MoveAsync(MoveIntent intent,
        CancellationToken cancellationToken = default)
    {
        if (_connection == null) throw new InvalidOperationException("尚未連接伺服器。");
        return await _connection.InvokeAsync<PlayerPosition>("Move", intent, cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection != null) await _connection.DisposeAsync();
    }
}
