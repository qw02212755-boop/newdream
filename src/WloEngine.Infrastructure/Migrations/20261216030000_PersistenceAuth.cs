using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace WloEngine.Infrastructure.Migrations;

[DbContext(typeof(GameDbContext))]
[Migration("20261216030000_PersistenceAuth")]
public sealed class PersistenceAuth : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE Accounts (
                Id TEXT NOT NULL PRIMARY KEY,
                Username TEXT NOT NULL UNIQUE,
                PasswordHash TEXT NOT NULL,
                Role TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );
            CREATE TABLE Sessions (
                TokenHash TEXT NOT NULL PRIMARY KEY,
                AccountId TEXT NOT NULL,
                ExpiresAt TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IX_Sessions_AccountId ON Sessions (AccountId);
            CREATE TABLE CharacterProfiles (
                Id TEXT NOT NULL PRIMARY KEY,
                AccountId TEXT NOT NULL,
                Name TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );
            CREATE INDEX IX_CharacterProfiles_AccountId ON CharacterProfiles (AccountId);
            CREATE TABLE Inventories (
                CharacterId TEXT NOT NULL PRIMARY KEY,
                Version INTEGER NOT NULL,
                Json TEXT NOT NULL
            );
            CREATE TABLE Quests (
                CharacterId TEXT NOT NULL,
                QuestId TEXT NOT NULL,
                State TEXT NOT NULL,
                Progress INTEGER NOT NULL,
                Version INTEGER NOT NULL,
                PRIMARY KEY (CharacterId, QuestId)
            );
            CREATE TABLE Battles (
                Id TEXT NOT NULL PRIMARY KEY,
                OwnerAccountId TEXT NULL,
                Version INTEGER NOT NULL,
                Json TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );
            CREATE TABLE IdempotencyRecords (
                RequestId TEXT NOT NULL PRIMARY KEY,
                Operation TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TABLE IdempotencyRecords;
            DROP TABLE Battles;
            DROP TABLE Quests;
            DROP TABLE Inventories;
            DROP TABLE CharacterProfiles;
            DROP TABLE Sessions;
            DROP TABLE Accounts;
            """);
    }
}
