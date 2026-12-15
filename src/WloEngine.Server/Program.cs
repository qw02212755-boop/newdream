using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Infrastructure;
using WloEngine.Protocol;
using WloEngine.Server;

var builder = WebApplication.CreateBuilder(args);
// HTTP 查詢可能含舊測試 Hub 的工作階段參數，不記錄完整要求網址。
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

// 遊戲伺服器與管理後台分離：此主機承載權威遊戲工作階段，Admin 只做內容維護。
builder.Services.AddGameplayPersistence(
    builder.Configuration.GetConnectionString("Game") ?? "Data Source=wlo.db");
builder.Services.AddAuthentication(GameSessionAuthHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, GameSessionAuthHandler>(
        GameSessionAuthHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 64 * 1024;
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

if (builder.Configuration.GetValue<bool>("SyntheticLogin:Enabled"))
    builder.Services.AddHostedService<SyntheticListener>();

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => Results.Ok(new
{
    Name = "WloEngine.Server",
    ProtocolVersion = ProtocolInfo.Version,
    HubPath = ProtocolInfo.HubPath,
    Status = "SignalR 自訂測試服務，原版 PC 協定未確認"
}));
app.MapGet("/health", () => Results.Ok(new { Status = "ok", Time = DateTimeOffset.UtcNow }));

app.MapPost("/auth/register", async (AuthRequest request, AuthService auth) =>
{
    try
    {
        var account = await auth.RegisterAsync(request.Username, request.Password);
        return Results.Created($"/accounts/{account.Id}", account);
    }
    catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
    {
        return Results.BadRequest(new { Error = ex.Message });
    }
});

app.MapPost("/auth/login", async (AuthRequest request, AuthService auth) =>
{
    try
    {
        var session = await auth.LoginAsync(request.Username, request.Password);
        return Results.Ok(session);
    }
    catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException)
    {
        return Results.Unauthorized();
    }
});

app.MapPost("/auth/logout", async (HttpContext context, AuthService auth) =>
{
    var header = context.Request.Headers.Authorization.ToString();
    if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        await auth.LogoutAsync(header["Bearer ".Length..].Trim());
    return Results.NoContent();
}).RequireAuthorization();

app.MapGet("/auth/me", (HttpContext context) => Results.Ok(new
{
    AccountId = context.User.AccountId(),
    Username = context.User.Identity?.Name,
    Role = context.User.FindFirst(System.Security.Claims.ClaimTypes.Role)?.Value
})).RequireAuthorization();

app.MapPost("/characters", async (CreateCharacterRequest request, HttpContext context,
    ICharacterProfileStore characters, IInventoryStore inventories) =>
{
    try
    {
        var profile = await characters.CreateAsync(context.User.AccountId(), request.Name);
        await inventories.SaveAsync(new Inventory(profile.Id, capacity: 40),
            expectedVersion: 0, Guid.NewGuid());
        return Results.Created($"/characters/{profile.Id}", profile);
    }
    catch (InvalidDataException ex)
    {
        return Results.BadRequest(new { Error = ex.Message });
    }
}).RequireAuthorization();

app.MapGet("/characters", async (HttpContext context, ICharacterProfileStore characters) =>
    Results.Ok(await characters.ListByAccountAsync(context.User.AccountId())))
    .RequireAuthorization();

app.MapGet("/characters/{characterId:guid}/inventory", async (Guid characterId,
    HttpContext context, ICharacterProfileStore characters, IInventoryStore inventories) =>
{
    var profile = await characters.FindAsync(characterId);
    if (profile == null || profile.AccountId != context.User.AccountId())
        return Results.NotFound();
    var inventory = await inventories.LoadAsync(characterId);
    if (inventory == null) return Results.NotFound();
    var snapshot = inventory.Snapshot();
    return Results.Ok(new InventorySnapshotMessage(snapshot.CharacterId, snapshot.Capacity,
        snapshot.Version,
        snapshot.Stacks.Select(s => new InventoryStackMessage(s.ItemId, s.Quantity, s.MaxStack))
            .ToArray(),
        snapshot.Equipment));
}).RequireAuthorization();

app.MapPost("/battles", async (CreateBattleRequest request, HttpContext context,
    IBattleSessionStore battles) =>
{
    try
    {
        var session = new BattleSession(Guid.NewGuid(), request.Seed,
            request.Units.Select(u => new BattleUnitSnapshot(u.Id, u.Name,
                Enum.Parse<BattleSide>(u.Side, ignoreCase: true), u.Level, u.MaxHp, u.Hp,
                u.Attack, u.Defense, u.Speed, u.ElementId)));
        await battles.SaveAsync(session, expectedVersion: 0, context.User.AccountId());
        return Results.Created($"/battles/{session.Id}", new
        {
            BattleId = session.Id,
            session.Round,
            session.Version,
            SnapshotHash = session.SnapshotHash()
        });
    }
    catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
    {
        return Results.BadRequest(new { Error = ex.Message });
    }
}).RequireAuthorization();

app.MapHub<GameHub>(ProtocolInfo.HubPath).RequireAuthorization();

await using (var scope = app.Services.CreateAsyncScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<GameDbContext>>();
    await using var db = await factory.CreateDbContextAsync();
    await db.Database.MigrateAsync();
}

app.Run();

record AuthRequest(string Username, string Password);
record CreateCharacterRequest(string Name);
record CreateBattleRequest(int Seed, BattleUnitRequest[] Units);
record BattleUnitRequest(string Id, string Name, string Side, int Level, int MaxHp, int Hp,
    int Attack, int Defense, int Speed, string ElementId);
