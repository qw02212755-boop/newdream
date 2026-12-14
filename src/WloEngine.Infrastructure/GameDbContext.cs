using Microsoft.EntityFrameworkCore;

namespace WloEngine.Infrastructure;

public sealed class GameDbContext(DbContextOptions<GameDbContext> options) : DbContext(options);
