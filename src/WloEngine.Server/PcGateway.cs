using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WloEngine.Application;

namespace WloEngine.Server;

// 每一條連線獨立持有解析狀態。未取得版本證據前不註冊任何原版編解碼器。
public interface IPcCodec
{
    string Evidence { get; }
    ValueTask<byte[]?> Read(Stream stream, CancellationToken ct);
    Task<LoginReply> Dispatch(byte[] payload, PcLogin login, CancellationToken ct);
    Task Write(Stream stream, LoginReply reply, CancellationToken ct);
}

public static class PcGateway
{
    public static async Task Serve(Stream stream, IPcCodec codec, PcLogin login, CancellationToken ct)
    {
        await using var owned = login;
        while (login.Stage is not (LoginStage.Closed or LoginStage.MapPending))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            var frame = await codec.Read(stream, timeout.Token);
            if (frame == null) return;
            LoginReply reply;
            try { reply = await codec.Dispatch(frame, login, timeout.Token); }
            finally { CryptographicOperations.ZeroMemory(frame); }
            await codec.Write(stream, reply, timeout.Token);
            if (reply.Result is LoginResult.Unknown or LoginResult.LoginFailed) return;
        }
    }
}

/// <summary>只供回環測試的自訂 WT 格式，與任何原版或第三方實作無相容性主張。</summary>
public sealed class SyntheticCodec : IPcCodec
{
    public string Evidence => "Synthetic/WT1";
    private static readonly UTF8Encoding Text = new(false, true);
    public const int Limit = 4096;

    public async ValueTask<byte[]?> Read(Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[4];
        if (await stream.ReadAsync(header.AsMemory(0, 1), ct) == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1), ct);
        if (header[0] != 'W' || header[1] != 'T') throw new InvalidDataException("未知格式。");
        var length = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(2));
        if (length is 0 or > Limit) throw new InvalidDataException("測試封包長度越界。");
        byte[] body = new byte[length];
        try { await stream.ReadExactlyAsync(body, ct); return body; }
        catch { CryptographicOperations.ZeroMemory(body); throw; }
    }

    public Task<LoginReply> Dispatch(byte[] payload, PcLogin login, CancellationToken ct)
    {
        switch (payload[0])
        {
            case 1 when payload.Length >= 4 && payload[1] is > 0 and <= 32 && payload.Length > 2 + payload[1]:
                var name = Text.GetString(payload, 2, payload[1]);
                var password = Text.GetString(payload, 2 + payload[1], payload.Length - 2 - payload[1]);
                return login.SignIn(name, password, ct);
            case 2 when payload.Length == 1: return login.List(ct);
            case 3 when payload.Length == 17: return login.Select(new Guid(payload.AsSpan(1), bigEndian: true), ct);
            case 1 or 2 or 3: throw new InvalidDataException("測試欄位長度不符。");
            default: return Task.FromResult(new LoginReply(LoginResult.Unknown));
        }
    }

    public async Task Write(Stream stream, LoginReply reply, CancellationToken ct)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(new { Result = reply.Result.ToString(), reply.Characters });
        if (json.Length > Limit) throw new InvalidDataException("測試回應過長。");
        byte[] header = [(byte)'W', (byte)'T', 0, 0];
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(2), (ushort)json.Length);
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(json, ct);
    }
}

internal sealed class SyntheticListener(AuthService auth, ICharacterProfileStore characters,
    IConfiguration config, ILogger<SyntheticListener> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var port = config.GetValue<int>("SyntheticLogin:Port");
        if (port is < 1024 or > 65535) throw new InvalidOperationException("請指定有效的本機測試連接埠。");
        using var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start(4);
        log.LogInformation("Synthetic/WT1 僅限本機測試，連接埠 {Port}", port);
        while (!stoppingToken.IsCancellationRequested)
        {
            using var peer = await listener.AcceptTcpClientAsync(stoppingToken);
            try
            {
                await PcGateway.Serve(peer.GetStream(), new SyntheticCodec(), new PcLogin(auth, characters), stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Synthetic/WT1 已中止連線，例外類型 {Kind}", e.GetType().Name);
            }
        }
    }
}
