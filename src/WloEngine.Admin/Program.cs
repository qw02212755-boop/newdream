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
builder.Services.AddDbContextFactory<GameDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Game") ?? "Data Source=wlo.db"));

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
app.UseAntiforgery();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
app.MapGet("/growth-data/{kind}.json", async (string kind, ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportGrowthAsync(kind)),
        "application/json", "growth-data.json"));
app.MapGet("/formulas.json", async (ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportFormulasAsync()),
        "application/json", "formulas.json"));
app.MapGet("/stats.json", async (ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportStatsAsync()),
        "application/json", "stats.json"));
app.MapGet("/elements.json", async (ContentCatalog catalog) =>
    Results.File(System.Text.Encoding.UTF8.GetBytes(await catalog.ExportAsync(ContentCatalog.Element)),
        "application/json", "elements.json"));

app.MapPost("/save", ([FromForm] ElementForm form, ContentCatalog catalog) =>
    SubmitAsync(() => catalog.SaveElementAsync(new ContentDefinition
    {
        Id = form.Id.Trim(), Kind = ContentCatalog.Element, Code = form.Code.Trim(),
        Name = form.Name.Trim(), Description = form.Description.Trim(),
        Enabled = form.Enabled, Version = 1
    }, form.Version == 0 ? null : form.Version)));

app.MapPost("/import", (IFormFile file, ContentCatalog catalog) => SubmitAsync(async () =>
{
    using var reader = new StreamReader(file.OpenReadStream());
    await catalog.ImportAsync(await reader.ReadToEndAsync(), ContentCatalog.Element);
}));

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
    await db.Database.MigrateAsync();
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
