using Microsoft.EntityFrameworkCore;
using WloEngine.Admin;
using WloEngine.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorComponents();
builder.Services.AddDbContextFactory<GameDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Game") ?? "Data Source=wlo.db"));

var app = builder.Build();
app.UseAntiforgery();
app.MapRazorComponents<App>();
app.Run();
