using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using WloEngine.Domain;
using WloEngine.Application;
using Microsoft.EntityFrameworkCore;
using WloEngine.Admin;
using WloEngine.Infrastructure;

if (args.FirstOrDefault() == "--pc-evidence")
{
    try
    {
        bool synthetic = args[^1] == "--synthetic";
        if (synthetic) args = args[..^1];
        if (args.Length is < 5 or > 6) throw new InvalidDataException("參數為研究庫目錄、來源檔、來源代碼、取得來源及選填配置檔。");
        var store = new ResearchStore(args[1]);
        var layout = args.Length == 6 ? System.Text.Json.JsonSerializer.Deserialize<PcLayout>(File.ReadAllText(args[5]))
            ?? throw new InvalidDataException("配置空白。") : null;
        var report = store.InspectFile(args[2], new(Path.GetFileName(args[2]), args[3], args[4], Synthetic: synthetic), layout);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions
        {
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
        }));
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine(ex.Message);
        Environment.ExitCode = 1;
    }
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddGameplayPersistence(
    builder.Configuration.GetConnectionString("Game") ?? "Data Source=wlo.db");
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.Cookie.Name = "WloEngine.Admin";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
    });
builder.Services.AddAuthorization();

builder.Services.AddScoped<IContentStore, SqliteContentStore>();
builder.Services.AddScoped<ContentCatalog>();
builder.Services.AddSingleton(new ResearchStore(builder.Configuration["ResearchDirectory"] ?? builder.Environment.ContentRootPath));
builder.Services.AddScoped<ICharacterStore, CharacterStore>();
builder.Services.AddScoped<IPlayerClasses, CharacterStore>();
builder.Services.AddSingleton(System.Text.Json.JsonSerializer.Deserialize<GrowthDefaults>(
    File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "growth.json")), System.Text.Json.JsonSerializerOptions.Web)!);
builder.Services.AddSingleton(System.Text.Json.JsonSerializer.Deserialize<PcResearch>(
    File.ReadAllText(Path.Combine(builder.Environment.ContentRootPath, "pc-research.json")),
    System.Text.Json.JsonSerializerOptions.Web)!);

var app = builder.Build();
app.Use(async (context, next) =>
{
    if (context.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
    {
        context.Response.StatusCode = 403;
        return;
    }
    await next();
});
app.MapStaticAssets();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();
app.MapGet("/login", (HttpContext context) => Results.Content(
    "<!doctype html><html lang=\"zh-Hant\"><head><meta charset=\"utf-8\"><title>WloEngine 管理後台登入</title></head>" +
    "<body><h1>WloEngine 管理後台</h1>" +
    (context.Request.Query.ContainsKey("error") ? "<p>帳號、密碼錯誤，或此帳號不是管理員。</p>" : "") +
    "<form method=\"post\" action=\"/login\">" +
    "<label>帳號 <input name=\"username\" autocomplete=\"username\" required></label><br>" +
    "<label>密碼 <input name=\"password\" type=\"password\" autocomplete=\"current-password\" required></label><br>" +
    "<button type=\"submit\">登入</button></form></body></html>", "text/html; charset=utf-8"))
    .AllowAnonymous();
app.MapPost("/login", async (HttpContext context, AuthService auth) =>
{
    var form = await context.Request.ReadFormAsync();
    try
    {
        var session = await auth.LoginAsync(form["username"].ToString(), form["password"].ToString());
        if (session.Account.Role != AccountRoles.Admin)
        {
            await auth.LogoutAsync(session.Token);
            return Results.Redirect("/login?error=1");
        }
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, session.Account.Id.ToString()),
            new Claim(ClaimTypes.Name, session.Account.Username),
            new Claim(ClaimTypes.Role, session.Account.Role)
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity));
        return Results.Redirect("/");
    }
    catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException)
    {
        return Results.Redirect("/login?error=1");
    }
}).AllowAnonymous().DisableAntiforgery();
app.MapPost("/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).RequireAuthorization().DisableAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().RequireAuthorization();
app.MapGet("/growth-data/{kind}.json", async (string kind, ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportGrowthAsync(kind)),
        "application/json", "growth-data.json")).RequireAuthorization();
app.MapGet("/formulas.json", async (ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportFormulasAsync()),
        "application/json", "formulas.json")).RequireAuthorization();
app.MapGet("/stats.json", async (ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportStatsAsync()),
        "application/json", "stats.json")).RequireAuthorization();
app.MapGet("/elements.json", async (ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportAsync(ContentCatalog.Element)),
        "application/json", "elements.json")).RequireAuthorization();

app.MapPost("/save", ([FromForm] ElementForm form, ContentCatalog catalog) =>
    SubmitAsync(() => catalog.SaveElementAsync(new ContentDefinition
    {
        Id = form.Id.Trim(), Kind = ContentCatalog.Element, Code = form.Code.Trim(),
        Name = form.Name.Trim(), Description = form.Description.Trim(),
        Enabled = form.Enabled, Version = 1
    }, form.Version == 0 ? null : form.Version))).RequireAuthorization();

app.MapPost("/import", (IFormFile file, ContentCatalog catalog) => SubmitAsync(async () =>
{
    using var reader = new StreamReader(file.OpenReadStream());
    await catalog.ImportAsync(await reader.ReadToEndAsync(), ContentCatalog.Element);
})).RequireAuthorization();

await using (var scope = app.Services.CreateAsyncScope())
{
    var factory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<GameDbContext>>();
    await using var db = await factory.CreateDbContextAsync();
    await db.Database.MigrateAsync();
    // 管理員帳號由環境設定建立，不寫死密碼。例：Admin__Username / Admin__Password。
    var adminUsername = builder.Configuration["Admin:Username"];
    var adminPassword = builder.Configuration["Admin:Password"];
    if (!string.IsNullOrWhiteSpace(adminUsername) && !string.IsNullOrWhiteSpace(adminPassword))
    {
        var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
        try
        {
            await auth.RegisterAsync(adminUsername, adminPassword, AccountRoles.Admin);
        }
        catch (InvalidOperationException)
        {
            // 管理員帳號已存在，保留原密碼與角色。
        }
    }
    var catalog = scope.ServiceProvider.GetRequiredService<ContentCatalog>();
    await catalog.ImportAsync(await File.ReadAllTextAsync(Path.Combine(app.Environment.ContentRootPath,
        "elements.json")), ContentCatalog.Element, seedOnly: true);
    await catalog.ImportStatsAsync(await File.ReadAllTextAsync(Path.Combine(app.Environment.ContentRootPath,
        "stats.json")), seedOnly: true);
    await catalog.ImportGrowthAsync(await File.ReadAllTextAsync(Path.Combine(app.Environment.ContentRootPath,
        "growth-seeds.json")), seed: true);
}

app.Run();

static async Task<IResult> SubmitAsync(Func<Task> submit)
{
    try
    {
        await submit();
        return Results.Redirect("/?message=ok");
    }
    catch (InvalidDataException e)
    {
        return Results.Redirect("/?message=" + Uri.EscapeDataString(e.Message[..Math.Min(e.Message.Length, 180)]));
    }
}

record ElementForm(string Id, string Code, string Name, string Description, bool Enabled, int Version);
