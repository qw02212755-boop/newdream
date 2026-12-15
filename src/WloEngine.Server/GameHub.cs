using System.Collections.Concurrent;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using WloEngine.Application;
using WloEngine.Domain;
using WloEngine.Protocol;

namespace WloEngine.Server;

/// <summary>
/// 權威遊戲 Hub。連線須先登入；客戶端送出意圖，伺服器驗證帳號、角色所有權與協定後
/// 才套用 Domain 規則並持久化。移動以伺服器速度上限結算座標，戰鬥獎勵只發放一次。
/// </summary>
[Authorize]
public sealed class GameHub(
    ICharacterProfileStore characters,
    IBattleSessionStore battles,
    IInventoryStore inventories,
    IIdempotencyStore idempotency) : Hub
{
    private const float MoveSpeed = 5f; // 每秒單位數，伺服器權威上限
    private const float MapBound = 50f;

    private sealed record Presence(Guid CharacterId, string MapId, DateTimeOffset LastMoveAt,
        long Sequence);

    private static readonly ConcurrentDictionary<string, Presence> Presences = new();

    public ServerWelcome Hello(ClientHello hello)
    {
        ArgumentNullException.ThrowIfNull(hello);
        if (hello.ProtocolVersion != ProtocolInfo.Version)
            throw new HubException($"協定版本不相容：伺服器需要 {ProtocolInfo.Version}，請更新客戶端。");
        if (hello.RequestId == Guid.Empty)
            throw new HubException("缺少請求識別碼。");
        return new ServerWelcome(ProtocolInfo.Version, "0.3.0-dev", Guid.NewGuid(),
            DateTimeOffset.UtcNow);
    }

    /// <summary>選角進入世界。回傳權威座標與進行中戰鬥，斷線重連據此恢復。</summary>
    public async Task<WorldSnapshot> EnterWorld(EnterWorldRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckProtocol(request.ProtocolVersion);
        var profile = await RequireOwnedCharacterAsync(request.CharacterId);
        Presences[Context.ConnectionId] = new Presence(profile.Id, profile.MapId,
            DateTimeOffset.UtcNow, 0);
        await Groups.AddToGroupAsync(Context.ConnectionId, MapGroup(profile.MapId));
        return ToSnapshot(profile);
    }

    /// <summary>
    /// 權威移動：客戶端只給方向，伺服器依經過時間與速度上限推進座標並持久化，
    /// 同地圖其他玩家收到 PlayerMoved。客戶端座標永遠不被信任。
    /// </summary>
    public async Task<PlayerPosition> Move(MoveIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        CheckProtocol(intent.ProtocolVersion);
        if (intent.RequestId == Guid.Empty || intent.CharacterId == Guid.Empty)
            throw new HubException("移動請求缺少必要識別碼。");
        var profile = await RequireOwnedCharacterAsync(intent.CharacterId);
        var length = MathF.Sqrt(intent.DirectionX * intent.DirectionX +
                                 intent.DirectionY * intent.DirectionY);
        if (float.IsNaN(length) || float.IsInfinity(length) || length > 1.001f)
            throw new HubException("移動方向無效。");

        var now = DateTimeOffset.UtcNow;
        var presence = Presences.GetOrAdd(Context.ConnectionId,
            _ => new Presence(profile.Id, profile.MapId, now, 0));
        var elapsed = Math.Clamp((float)(now - presence.LastMoveAt).TotalSeconds, 0f, 0.5f);
        var step = length == 0 ? 0 : MoveSpeed * elapsed;
        var x = Math.Clamp(profile.X + intent.DirectionX * step, -MapBound, MapBound);
        var y = Math.Clamp(profile.Y + intent.DirectionY * step, -MapBound, MapBound);
        var sequence = presence.Sequence + 1;
        Presences[Context.ConnectionId] = presence with { LastMoveAt = now, Sequence = sequence };

        await characters.SaveStateAsync(profile with { X = x, Y = y },
            Context.ConnectionAborted);
        var position = new PlayerPosition(profile.Id, profile.MapId, x, y, sequence);
        await Clients.OthersInGroup(MapGroup(profile.MapId))
            .SendAsync("PlayerMoved", position, Context.ConnectionAborted);
        return position;
    }

    /// <summary>
    /// 遇敵：建立主角對測試史萊姆的回合戰鬥。若已有進行中戰鬥（例如斷線重連），
    /// 回傳原戰鬥而不建立新的，避免重複遇敵與獎勵。
    /// </summary>
    public async Task<BattleStartedMessage> StartEncounter(EncounterRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        CheckProtocol(request.ProtocolVersion);
        var profile = await RequireOwnedCharacterAsync(request.CharacterId);

        if (profile.ActiveBattleId is { } activeId)
        {
            var active = await battles.LoadAsync(activeId, Context.ConnectionAborted);
            if (active is { IsFinished: false })
                return ToStarted(active, profile.Id, resumed: true);
        }

        var heroHp = 80 + profile.Level * 20;
        var session = new BattleSession(Guid.NewGuid(), Random.Shared.Next(), new[]
        {
            new BattleUnitSnapshot("hero", profile.Name, BattleSide.Ally, profile.Level,
                heroHp, heroHp, 20 + profile.Level * 5, 8 + profile.Level * 2,
                15 + profile.Level, "fire"),
            new BattleUnitSnapshot("slime", "測試史萊姆", BattleSide.Enemy, profile.Level,
                60 + profile.Level * 10, 60 + profile.Level * 10, 12 + profile.Level * 2,
                4 + profile.Level, 10, "water")
        });
        await battles.SaveAsync(session, expectedVersion: 0, Context.User!.AccountId(),
            profile.Id, Context.ConnectionAborted);
        await characters.SaveStateAsync(profile with { ActiveBattleId = session.Id },
            Context.ConnectionAborted);
        return ToStarted(session, profile.Id, resumed: false);
    }

    /// <summary>
    /// 戰鬥指令：結算一回合並保存。獲勝時獎勵（經驗、貨幣、藥水）只發放一次，
    /// 以戰鬥識別碼做冪等鍵，斷線重連或重送都不會重複入包。
    /// </summary>
    public async Task<BattleResultMessage> SubmitBattleCommand(BattleCommandMessage command)
    {
        ArgumentNullException.ThrowIfNull(command);
        CheckProtocol(command.ProtocolVersion);
        if (command.RequestId == Guid.Empty || command.BattleId == Guid.Empty ||
            string.IsNullOrWhiteSpace(command.UnitId) ||
            !Enum.TryParse<BattleCommandKind>(command.Kind, ignoreCase: true, out var kind))
            throw new HubException("戰鬥指令缺少必要欄位或種類無效。");

        var owner = await battles.GetOwnerAsync(command.BattleId, Context.ConnectionAborted);
        if (owner == null || owner != Context.User!.AccountId())
            throw new HubException("戰鬥不存在或不屬於此帳號。");
        var session = await battles.LoadAsync(command.BattleId, Context.ConnectionAborted)
            ?? throw new HubException("戰鬥不存在。");
        var characterId = await battles.GetCharacterAsync(command.BattleId,
            Context.ConnectionAborted);
        var expectedVersion = session.Version;

        try
        {
            if (!session.Submit(new BattleCommand(command.UnitId, kind, command.TargetId,
                    command.RequestId, command.SkillPowerPercent, command.ItemId)))
                return ToResult(session, []); // 冪等重送：不重複結算。
            var events = session.ResolveRound();

            long experience = 0, currency = 0;
            string? itemId = null;
            var itemQuantity = 0;
            if (session.IsFinished && characterId is { } charId)
            {
                var profile = await characters.FindAsync(charId, Context.ConnectionAborted);
                if (profile != null)
                {
                    if (session.Winner == BattleSide.Ally && !session.RewardClaimed &&
                        await idempotency.TryRecordAsync(session.Id, "battle.reward",
                            Context.ConnectionAborted))
                    {
                        var reward = new BattleReward(50, 30, "potion", 1);
                        var inventory = await inventories.LoadAsync(charId,
                                Context.ConnectionAborted)
                            ?? new Inventory(charId, capacity: 40);
                        var inventoryVersion = inventory.Version;
                        if (session.ClaimReward(reward, inventory))
                        {
                            await inventories.SaveAsync(inventory, inventoryVersion,
                                Guid.NewGuid(), Context.ConnectionAborted);
                            experience = reward.Experience;
                            currency = reward.Currency;
                            itemId = reward.ItemId;
                            itemQuantity = reward.ItemQuantity;
                            profile = profile with
                            {
                                Experience = profile.Experience + experience,
                                Currency = profile.Currency + currency
                            };
                        }
                    }
                    await characters.SaveStateAsync(
                        profile with { ActiveBattleId = null }, Context.ConnectionAborted);
                }
            }

            await battles.SaveAsync(session, expectedVersion, owner, characterId,
                Context.ConnectionAborted);
            return ToResult(session, events, experience, currency, itemId, itemQuantity);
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

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        Presences.TryRemove(Context.ConnectionId, out _);
        return base.OnDisconnectedAsync(exception);
    }

    private async Task<CharacterProfile> RequireOwnedCharacterAsync(Guid characterId)
    {
        if (characterId == Guid.Empty) throw new HubException("缺少角色識別碼。");
        var profile = await characters.FindAsync(characterId, Context.ConnectionAborted);
        if (profile == null || profile.AccountId != Context.User!.AccountId())
            throw new HubException("角色不存在或不屬於此帳號。");
        return profile;
    }

    private static void CheckProtocol(int version)
    {
        if (version != ProtocolInfo.Version)
            throw new HubException("協定版本不相容，請更新客戶端。");
    }

    private static string MapGroup(string mapId) => $"map:{mapId}";

    private static WorldSnapshot ToSnapshot(CharacterProfile profile) => new(
        profile.Id, profile.Name, profile.MapId, profile.X, profile.Y, profile.Level,
        profile.Experience, profile.Currency, profile.ActiveBattleId);

    private static BattleStartedMessage ToStarted(BattleSession session, Guid characterId,
        bool resumed)
    {
        var hero = session.Units.Single(u => u.Side == BattleSide.Ally);
        var enemy = session.Units.Single(u => u.Side == BattleSide.Enemy);
        return new BattleStartedMessage(session.Id, characterId, enemy.Snapshot.Name,
            enemy.Hp, hero.Hp, resumed);
    }

    private static BattleResultMessage ToResult(BattleSession session,
        IReadOnlyList<BattleEvent> events, long experience = 0, long currency = 0,
        string? itemId = null, int itemQuantity = 0)
    {
        var hash = session.SnapshotHash();
        return new BattleResultMessage(
            events.Select(e => new BattleEventMessage(session.Id, e.Sequence, e.Round,
                e.Kind, e.ActorId, e.TargetId, e.Amount, e.Message, hash)).ToArray(),
            session.IsFinished,
            session.Winner?.ToString(),
            experience, currency, itemId, itemQuantity,
            session.RewardClaimed);
    }
}
