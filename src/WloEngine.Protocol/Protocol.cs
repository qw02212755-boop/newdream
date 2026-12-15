namespace WloEngine.Protocol;

/// <summary>
/// Godot 客戶端與 ASP.NET Core 權威伺服器之間的自訂協定。
/// Godot 高階多人協定不是給非 Godot 伺服器使用的，因此不以 Godot RPC 連接後端。
/// 協定版本與遊戲資料版本分開管理；不相容時伺服器回傳明確錯誤。
/// </summary>
public static class ProtocolInfo
{
    public const int Version = 1;
    public const string HubPath = "/hubs/game";
}

public enum GameErrorCode
{
    None = 0,
    ProtocolMismatch = 1,
    Unauthorized = 2,
    CharacterNotFound = 3,
    VersionConflict = 4,
    InventoryFull = 5,
    InvalidCommand = 6,
    RateLimited = 7,
    BattleFinished = 8,
    RewardAlreadyClaimed = 9
}

/// <summary>每個客戶端請求都帶協定版本與冪等鍵，伺服器以此防重送。</summary>
public sealed record ClientHello(int ProtocolVersion, string ClientVersion, Guid RequestId);

public sealed record ServerWelcome(
    int ProtocolVersion,
    string ServerVersion,
    Guid SessionId,
    DateTimeOffset ServerTime);

public sealed record MoveIntent(
    int ProtocolVersion,
    Guid RequestId,
    Guid CharacterId,
    string MapId,
    float DirectionX,
    float DirectionY,
    long ExpectedSequence);

public sealed record PlayerPosition(
    Guid CharacterId,
    string MapId,
    float X,
    float Y,
    long Sequence);

public sealed record BattleCommandMessage(
    int ProtocolVersion,
    Guid RequestId,
    Guid BattleId,
    string UnitId,
    string Kind,
    string? TargetId,
    int SkillPowerPercent = 100,
    string? ItemId = null);

public sealed record BattleEventMessage(
    Guid BattleId,
    long Sequence,
    int Round,
    string Kind,
    string ActorId,
    string? TargetId,
    int Amount,
    string Message,
    string SnapshotHash);

public sealed record InventoryStackMessage(string ItemId, int Quantity, int MaxStack);

public sealed record InventorySnapshotMessage(
    Guid CharacterId,
    int Capacity,
    long Version,
    InventoryStackMessage[] Stacks,
    Dictionary<string, string> Equipment);

public sealed record QuestProgressMessage(
    string QuestId,
    string State,
    int Progress,
    long Version);

public sealed record GameError(GameErrorCode Code, string Message, Guid? RequestId = null);
