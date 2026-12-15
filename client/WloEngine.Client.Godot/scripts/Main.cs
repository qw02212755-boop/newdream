using Godot;

namespace WloEngine.Client.Godot;

/// <summary>
/// 可玩垂直切片入口：登入 → 選角進入測試地圖 → WASD 權威移動 →
/// E 遇敵 → 空白鍵攻擊至戰鬥結束領獎。只負責呈現與輸入，結果以伺服器為準。
/// </summary>
public partial class Main : Node2D
{
    private const string ServerUrl = "http://127.0.0.1:5081";
    private const float PixelsPerUnit = 8f;

    private readonly GameClient _client = new();
    private Label _status = null!;
    private LineEdit _username = null!;
    private LineEdit _password = null!;
    private Button _loginButton = null!;
    private ColorRect _player = null!;

    private Guid _characterId;
    private string _mapId = "test-map";
    private Guid? _battleId;
    private long _sequence;
    private double _moveCooldown;
    private bool _busy;

    public override void _Ready()
    {
        _status = GetNode<Label>("Status");
        _status.Text = "WloEngine：請登入（先以 REST 註冊帳號，或使用既有帳號）";

        _username = MakeLineEdit(new Vector2(24, 90), "帳號");
        _password = MakeLineEdit(new Vector2(24, 130), "密碼");
        _password.Secret = true;
        _loginButton = new Button { Text = "登入並進入世界", Position = new Vector2(24, 170) };
        _loginButton.Pressed += () => _ = LoginAndEnterAsync();
        AddChild(_loginButton);

        _player = new ColorRect
        {
            Color = new Color(0.3f, 0.8f, 1f),
            Size = new Vector2(24, 24),
            Position = new Vector2(628, 348),
            Visible = false
        };
        AddChild(_player);
    }

    private LineEdit MakeLineEdit(Vector2 position, string placeholder)
    {
        var edit = new LineEdit
        {
            Position = position,
            Size = new Vector2(240, 32),
            PlaceholderText = placeholder
        };
        AddChild(edit);
        return edit;
    }

    private async Task LoginAndEnterAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            _status.Text = "登入中…";
            await _client.LoginAsync(ServerUrl, _username.Text.Trim(), _password.Text);
            var characters = await _client.ListCharactersAsync(ServerUrl);
            var character = characters.FirstOrDefault()
                ?? await _client.CreateCharacterAsync(ServerUrl, "主角");
            _characterId = character.Id;
            var world = await _client.EnterWorldAsync(_characterId);
            _mapId = world.MapId;
            _battleId = world.ActiveBattleId;
            _player.Visible = true;
            PlacePlayer(world.X, world.Y);
            _username.Visible = _password.Visible = _loginButton.Visible = false;
            _status.Text = _battleId == null
                ? $"{world.CharacterName} Lv.{world.Level} 經驗 {world.Experience} 貨幣 {world.Currency}\nWASD 移動，E 遇敵"
                : "已恢復進行中戰鬥，按空白鍵攻擊";
        }
        catch (Exception ex)
        {
            _status.Text = $"登入失敗：{ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    public override void _Process(double delta)
    {
        if (_characterId == Guid.Empty || _battleId != null || _busy) return;
        _moveCooldown -= delta;
        var direction = Vector2.Zero;
        if (Input.IsKeyPressed(Key.A)) direction.X -= 1;
        if (Input.IsKeyPressed(Key.D)) direction.X += 1;
        if (Input.IsKeyPressed(Key.W)) direction.Y -= 1;
        if (Input.IsKeyPressed(Key.S)) direction.Y += 1;
        if (direction == Vector2.Zero || _moveCooldown > 0) return;
        _moveCooldown = 0.15;
        direction = direction.Normalized();
        _ = MoveAsync(direction);
    }

    private async Task MoveAsync(Vector2 direction)
    {
        try
        {
            var position = await _client.MoveAsync(_characterId, _mapId,
                direction.X, direction.Y, _sequence);
            _sequence = position.Sequence;
            PlacePlayer(position.X, position.Y);
        }
        catch (Exception ex)
        {
            _status.Text = $"移動失敗：{ex.Message}";
        }
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true } key) return;
        if (key.Keycode == Key.Escape) GetTree().Quit();
        if (_characterId == Guid.Empty || _busy) return;
        if (key.Keycode == Key.E && _battleId == null) _ = EncounterAsync();
        if (key.Keycode == Key.Space && _battleId != null) _ = AttackAsync();
    }

    private async Task EncounterAsync()
    {
        _busy = true;
        try
        {
            var battle = await _client.StartEncounterAsync(_characterId);
            _battleId = battle.BattleId;
            _status.Text = $"遇敵：{battle.EnemyName} HP {battle.EnemyHp}，主角 HP {battle.HeroHp}\n按空白鍵攻擊";
        }
        catch (Exception ex)
        {
            _status.Text = $"遇敵失敗：{ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task AttackAsync()
    {
        if (_battleId is not { } battleId) return;
        _busy = true;
        try
        {
            var result = await _client.AttackAsync(battleId);
            var log = string.Join("\n", result.Events.Select(e => e.Message));
            if (result.IsFinished)
            {
                _battleId = null;
                _status.Text = result.Winner == "Ally"
                    ? $"{log}\n勝利！經驗 +{result.ExperienceGained} 貨幣 +{result.CurrencyGained} 物品 {result.ItemId} x{result.ItemQuantity}\nWASD 移動，E 再遇敵"
                    : $"{log}\n戰鬥結束（{result.Winner}）。WASD 移動，E 再遇敵";
            }
            else
            {
                _status.Text = $"{log}\n按空白鍵繼續攻擊";
            }
        }
        catch (Exception ex)
        {
            _status.Text = $"攻擊失敗：{ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    private void PlacePlayer(float x, float y) =>
        _player.Position = new Vector2(628 + x * PixelsPerUnit, 348 + y * PixelsPerUnit);

    public override void _ExitTree() => _ = _client.DisposeAsync();
}
