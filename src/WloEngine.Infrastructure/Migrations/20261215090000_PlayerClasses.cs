using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WloEngine.Infrastructure.Migrations;

[DbContext(typeof(GameDbContext))]
[Migration("20261215090000_PlayerClasses")]
public sealed class PlayerClasses : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE PlayerClassCatalog (Id INTEGER PRIMARY KEY CHECK(Id=1), Version INTEGER NOT NULL, Data TEXT NOT NULL);
            CREATE TABLE PlayerClassHistory (
                Player TEXT PRIMARY KEY REFERENCES Characters(Id),
                Request TEXT NOT NULL UNIQUE,
                BeforeJson TEXT NOT NULL,
                AfterJson TEXT NOT NULL
            );
            """);
    }
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE PlayerClassHistory; DROP TABLE PlayerClassCatalog;");
    }
}
