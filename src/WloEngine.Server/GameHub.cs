using Microsoft.AspNetCore.SignalR;
using WloEngine.Protocol;

namespace WloEngine.Server;

/// <summary>
/// 權威遊戲 Hub 骨架。客戶端送出意圖，伺服器驗證協定與請求後才套用 Domain 規則。
/// 帳號驗證、角色所有權、戰鬥與背包持久化將在 Application / Infrastructure 層接上；
/// 在此之前，本 Hub 不接受任何會改變正式資料的操作。
/// </summary>
public sealed class GameHub : Hub
{
    public ServerWelcome Hello(ClientHello hello)
    {
        ArgumentNullException.ThrowIfNull(hello);
        if (hello.ProtocolVersion != ProtocolInfo.Version)
            throw new HubException($"協定版本不相容：伺服器需要 {ProtocolInfo.Version}，請更新客戶端。");
        if (hello.RequestId == Guid.Empty)
            throw new HubException("缺少請求識別碼。");
        return new ServerWelcome(
            ProtocolInfo.Version,
            "0.1.0-dev",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);
    }

    /// <summary>移動意圖驗證骨架。正式版由地圖房間以固定 tick 驗證速度、碰撞與興趣範圍。</summary>
    public PlayerPosition Move(MoveIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        if (intent.ProtocolVersion != ProtocolInfo.Version)
            throw new HubException("協定版本不相容，請更新客戶端。");
        if (intent.RequestId == Guid.Empty || intent.CharacterId == Guid.Empty ||
            string.IsNullOrWhiteSpace(intent.MapId))
            throw new HubException("移動請求缺少必要識別碼。");
        var length = MathF.Sqrt(intent.DirectionX * intent.DirectionX +
                                 intent.DirectionY * intent.DirectionY);
        if (length > 1.001f || float.IsNaN(length) || float.IsInfinity(length))
            throw new HubException("移動方向無效。");
        // 骨架階段只回傳序號確認，不保存位置；避免未驗證身分時寫入世界狀態。
        return new PlayerPosition(intent.CharacterId, intent.MapId, 0, 0,
            intent.ExpectedSequence + 1);
    }

    /// <summary>戰鬥指令入口骨架。正式版載入 BattleSession、檢查角色所有權後送入 Domain 結算。</summary>
    public GameError SubmitBattleCommand(BattleCommandMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.ProtocolVersion != ProtocolInfo.Version)
            return new GameError(GameErrorCode.ProtocolMismatch, "協定版本不相容，請更新客戶端。",
                command.RequestId);
        if (command.RequestId == Guid.Empty || command.BattleId == Guid.Empty ||
            string.IsNullOrWhiteSpace(command.UnitId) || string.IsNullOrWhiteSpace(command.Kind))
            return new GameError(GameErrorCode.InvalidCommand, "戰鬥指令缺少必要欄位。",
                command.RequestId);
        return new GameError(GameErrorCode.Unauthorized,
            "戰鬥工作階段尚未接上帳號驗證與持久化，指令未套用。", command.RequestId);
    }
}
