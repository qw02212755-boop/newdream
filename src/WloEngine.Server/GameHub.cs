using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Protocol;

namespace WloEngine.Server;

/// <summary>
/// 權威遊戲 Hub。連線須先登入；客戶端送出意圖，伺服器驗證帳號、角色所有權與協定後
/// 才套用 Domain 規則並持久化。戰鬥指令結算後回傳事件序列，客戶端只播放結果。
/// </summary>
[Authorize]
public sealed class GameHub(
    ICharacterProfileStore characters,
    IBattleSessionStore battles) : Hub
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
            "0.2.0-dev",
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);
    }

    /// <summary>移動意圖驗證。正式版由地圖房間以固定 tick 驗證速度、碰撞與興趣範圍。</summary>
    public async Task<PlayerPosition> Move(MoveIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        if (intent.ProtocolVersion != ProtocolInfo.Version)
            throw new HubException("協定版本不相容，請更新客戶端。");
        if (intent.RequestId == Guid.Empty || intent.CharacterId == Guid.Empty ||
            string.IsNullOrWhiteSpace(intent.MapId))
            throw new HubException("移動請求缺少必要識別碼。");
        var profile = await characters.FindAsync(intent.CharacterId, Context.ConnectionAborted);
        if (profile == null || profile.AccountId != Context.User!.AccountId())
            throw new HubException("角色不存在或不屬於此帳號。");
        var length = MathF.Sqrt(intent.DirectionX * intent.DirectionX +
                                 intent.DirectionY * intent.DirectionY);
        if (length > 1.001f || float.IsNaN(length) || float.IsInfinity(length))
            throw new HubException("移動方向無效。");
        return new PlayerPosition(intent.CharacterId, intent.MapId, 0, 0,
            intent.ExpectedSequence + 1);
    }

    /// <summary>
    /// 戰鬥指令：載入持久化戰鬥、驗證所有權、送入 Domain 結算一回合並保存。
    /// 重送相同 RequestId 不重複結算；版本衝突回傳可重新同步的錯誤。
    /// </summary>
    public async Task<BattleEventMessage[]> SubmitBattleCommand(BattleCommandMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (command.ProtocolVersion != ProtocolInfo.Version)
            throw new HubException("協定版本不相容，請更新客戶端。");
        if (command.RequestId == Guid.Empty || command.BattleId == Guid.Empty ||
            string.IsNullOrWhiteSpace(command.UnitId) ||
            !Enum.TryParse<BattleCommandKind>(command.Kind, ignoreCase: true, out var kind))
            throw new HubException("戰鬥指令缺少必要欄位或種類無效。");

        var owner = await battles.GetOwnerAsync(command.BattleId, Context.ConnectionAborted);
        if (owner == null || owner != Context.User!.AccountId())
            throw new HubException("戰鬥不存在或不屬於此帳號。");
        var session = await battles.LoadAsync(command.BattleId, Context.ConnectionAborted)
            ?? throw new HubException("戰鬥不存在。");
        var expectedVersion = session.Version;
        try
        {
            if (!session.Submit(new BattleCommand(command.UnitId, kind, command.TargetId,
                    command.RequestId, command.SkillPowerPercent, command.ItemId)))
                return []; // 冪等重送：不重複結算。
            var events = session.ResolveRound();
            await battles.SaveAsync(session, expectedVersion, owner, Context.ConnectionAborted);
            var hash = session.SnapshotHash();
            return events.Select(e => new BattleEventMessage(session.Id, e.Sequence, e.Round,
                e.Kind, e.ActorId, e.TargetId, e.Amount, e.Message, hash)).ToArray();
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new HubException("戰鬥版本衝突，請重新同步後再試。");
        }
        catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }
}
