using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WloEngine.Infrastructure.Migrations;

[DbContext(typeof(GameDbContext))]
[Migration("20261216040000_WorldState")]
public sealed class WorldState : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE CharacterProfiles ADD COLUMN MapId TEXT NOT NULL DEFAULT 'test-map';
            ALTER TABLE CharacterProfiles ADD COLUMN X REAL NOT NULL DEFAULT 0;
            ALTER TABLE CharacterProfiles ADD COLUMN Y REAL NOT NULL DEFAULT 0;
            ALTER TABLE CharacterProfiles ADD COLUMN Level INTEGER NOT NULL DEFAULT 1;
            ALTER TABLE CharacterProfiles ADD COLUMN Experience INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE CharacterProfiles ADD COLUMN Currency INTEGER NOT NULL DEFAULT 0;
            ALTER TABLE CharacterProfiles ADD COLUMN ActiveBattleId TEXT NULL;
            ALTER TABLE Battles ADD COLUMN CharacterId TEXT NULL;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            ALTER TABLE Battles DROP COLUMN CharacterId;
            ALTER TABLE CharacterProfiles DROP COLUMN ActiveBattleId;
            ALTER TABLE CharacterProfiles DROP COLUMN Currency;
            ALTER TABLE CharacterProfiles DROP COLUMN Experience;
            ALTER TABLE CharacterProfiles DROP COLUMN Level;
            ALTER TABLE CharacterProfiles DROP COLUMN Y;
            ALTER TABLE CharacterProfiles DROP COLUMN X;
            ALTER TABLE CharacterProfiles DROP COLUMN MapId;
            """);
    }
}
