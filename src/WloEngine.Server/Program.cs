using WloEngine.Protocol;
using WloEngine.Server;

var builder = WebApplication.CreateBuilder(args);

// 遊戲伺服器與管理後台分離：此主機承載權威遊戲工作階段，Admin 只做內容維護。
// 正式對外前須補上 ASP.NET Core Identity、角色權限、速率限制與稽核；目前僅供本機開發。
builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 64 * 1024;
    options.EnableDetailedErrors = builder.Environment.IsDevelopment();
});

var app = builder.Build();

app.MapGet("/", () => Results.Ok(new
{
    Name = "WloEngine.Server",
    ProtocolVersion = ProtocolInfo.Version,
    HubPath = ProtocolInfo.HubPath,
    Status = "本機開發骨架，尚未開放正式連線"
}));
app.MapGet("/health", () => Results.Ok(new { Status = "ok", Time = DateTimeOffset.UtcNow }));
app.MapHub<GameHub>(ProtocolInfo.HubPath);

app.Run();
