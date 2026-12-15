using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WloEngine.Application;
using WloEngine.Infrastructure;
using WloEngine.Server;
using Xunit;

namespace WloEngine.Tests;

// 全部為 Synthetic/WT1。十六進位常數獨立於編碼器，不含實機擷取資料。
public class PcLoginTests
{
    private sealed class Chunks(byte[] bytes, int size) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, size)], ct);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(128)]
    public async Task SyntheticSplitAndJoined(int size)
    {
        var codec = new SyntheticCodec();
        using var input = new Chunks(Convert.FromHexString("575401000257540100FF"), size);
        Assert.Equal(new byte[] { 2 }, await codec.Read(input, default));
        Assert.Equal(new byte[] { 255 }, await codec.Read(input, default));
        Assert.Null(await codec.Read(input, default));
    }

    [Theory]
    [InlineData("57540000")]
    [InlineData("57540110")]
    [InlineData("5754FFFF")]
    [InlineData("0000010002")]
    public async Task SyntheticRejectHeader(string hex)
    {
        using var input = new MemoryStream(Convert.FromHexString(hex));
        await Assert.ThrowsAsync<InvalidDataException>(() => new SyntheticCodec().Read(input, default).AsTask());
    }

    [Theory]
    [InlineData("57")]
    [InlineData("575401")]
    [InlineData("5754020001")]
    public async Task SyntheticRejectTruncation(string hex)
    {
        using var input = new MemoryStream(Convert.FromHexString(hex));
        await Assert.ThrowsAsync<EndOfStreamException>(() => new SyntheticCodec().Read(input, default).AsTask());
    }

    [Fact]
    public async Task SyntheticLoopbackWithPersistedRoster()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var collection = new ServiceCollection();
            collection.AddGameplayPersistence($"Data Source={dir.FullName}/test.db;Pooling=False");
            using var provider = collection.BuildServiceProvider();
            using var db = provider.GetRequiredService<IDbContextFactory<GameDbContext>>().CreateDbContext();
            await db.Database.MigrateAsync();
            var auth = provider.GetRequiredService<AuthService>();
            var profiles = provider.GetRequiredService<ICharacterProfileStore>();
            var password = Guid.NewGuid().ToString("N");
            var account = await auth.RegisterAsync("wt_sample", password);
            var other = await auth.RegisterAsync("wt_other", password);
            var own = await profiles.CreateAsync(account.Id, "測試角色");
            var foreign = await profiles.CreateAsync(other.Id, "其他角色");
            var codec = new SyntheticCodec();
            var login = new PcLogin(auth, profiles);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ct = timeout.Token;
            Assert.Equal(LoginResult.LoginFailed, (await login.SignIn("wt_sample", password + "x", ct)).Result);
            Assert.Equal(LoginStage.Connected, login.Stage);
            Assert.Equal(LoginResult.Unknown, (await codec.Dispatch([255], login, ct)).Result);
            await Assert.ThrowsAsync<InvalidDataException>(() => codec.Dispatch([1, 32, 65, 66], login, ct));
            await Assert.ThrowsAsync<DecoderFallbackException>(() => codec.Dispatch([1, 1, 255, 66], login, ct));

            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            using var client = new TcpClient();
            await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, ct);
            using var server = await listener.AcceptTcpClientAsync(ct);
            var serve = PcGateway.Serve(server.GetStream(), codec, login, ct);
            var stream = client.GetStream();
            byte[] select = [87, 84, 17, 0, 3, ..own.Id.ToByteArray(bigEndian: true)];
            byte[] request = [87, 84, 1, 0, 2, 87, 84, 43, 0, 1, 9, ..Encoding.UTF8.GetBytes("wt_sample" + password),
                ..select, 87, 84, 1, 0, 2, 87, 84, 17, 0, 3, ..foreign.Id.ToByteArray(bigEndian: true), ..select];
            await stream.WriteAsync(request, ct);
            foreach (var expected in new[] { "LoginRequired", "SignedIn", "InvalidOrder", "Characters", "NotOwned", "MapUnsupported" })
            {
                var bytes = await codec.Read(stream, ct);
                Assert.NotNull(bytes);
                var json = Encoding.UTF8.GetString(bytes);
                Assert.DoesNotContain(password, json);
                Assert.DoesNotContain("wt_sample", json);
                Assert.DoesNotContain("Token", json);
                var reply = JsonSerializer.Deserialize<JsonElement>(json);
                Assert.Equal(expected, reply.GetProperty("Result").GetString());
                if (expected == "Characters")
                {
                    var entry = Assert.Single(reply.GetProperty("Characters").EnumerateArray());
                    Assert.Equal(own.Id, entry.GetProperty("Id").GetGuid());
                    Assert.Equal(own.Name, entry.GetProperty("Name").GetString());
                }
            }
            await serve;
            Assert.Equal(LoginStage.Closed, login.Stage);
            Assert.Null(login.Selected);
            Assert.Equal(LoginResult.LoginRequired, (await login.List(ct)).Result);
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM Sessions").SingleAsync(ct));

            // 已登入後即使遇到截斷，仍須清理工作階段。
            var broken = new PcLogin(auth, profiles);
            Assert.Equal(LoginResult.SignedIn, (await broken.SignIn("wt_sample", password, ct)).Result);
            using var partial = new MemoryStream(Convert.FromHexString("5754020003"));
            await Assert.ThrowsAsync<EndOfStreamException>(() => PcGateway.Serve(partial, codec, broken, ct));
            Assert.Equal(LoginStage.Closed, broken.Stage);
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM Sessions").SingleAsync(ct));

            await using var revoked = new PcLogin(auth, profiles);
            await revoked.SignIn("wt_sample", password, ct);
            Assert.Equal(LoginResult.Characters, (await revoked.List(ct)).Result);
            await db.Database.ExecuteSqlRawAsync("DELETE FROM Sessions", ct);
            Assert.Equal(LoginResult.LoginRequired, (await revoked.Select(own.Id, ct)).Result);
            Assert.Null(revoked.Selected);
        }
        finally { dir.Delete(true); }
    }
}
