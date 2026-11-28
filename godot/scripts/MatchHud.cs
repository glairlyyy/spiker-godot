using Godot;
using Spiker.Core.Match;
using Spiker.Core.Players;

namespace Spiker.Godot;

/// <summary>
/// VoiceBox-styled HUD layer (black / white / single red accent, 0 radius, 2px borders).
/// Pure view component emitting user intent events back to MatchController.
/// </summary>
public partial class MatchHud : CanvasLayer
{
    public event Action? ServeRequested;
    public event Action? BlockDrillRequested;
    public event Action? ServeOrderCycled;
    public event Action? SpikeOrderCycled;
    public event Action? BlockOrderCycled;
    public event Action? SpeedCycled;
    public event Action? CameraCycled;
    public event Action? HitboxToggled;
    public event Action? ArcToggled;
    public event Action? AiSightToggled;
    public event Action? RematchRequested;

    private Label _scoreboardLabel = null!;
    private Button _serveOrderBtn = null!;
    private Button _spikeOrderBtn = null!;
    private Button _blockOrderBtn = null!;
    private Button _speedBtn = null!;
    private Button _cameraBtn = null!;
    private Button _aiSightBtn = null!;
    private Button _rematchBtn = null!;

    public override void _Ready()
    {
        Name = "HudLayer";
        BuildLayout();
    }

    private void BuildLayout()
    {
        // Top-left VoiceBox scoreboard + status + box score strip
        var topPanel = MakeVoiceBoxPanel(new Vector2(16, 16), 800);
        _scoreboardLabel = new Label();
        _scoreboardLabel.AddThemeColorOverride("font_color", Colors.White);
        topPanel.AddChild(_scoreboardLabel);
        AddChild(topPanel);

        // Bottom-left VoiceBox Tactical Role Orders Bar
        var barPanel = MakeVoiceBoxPanel(new Vector2(16, 646), 0);
        var hbox = new HBoxContainer();
        hbox.AddThemeConstantOverride("separation", 8);

        var serveNowBtn = MakeVoiceBoxButton("SERVE [Space]", accent: true);
        serveNowBtn.Pressed += () => ServeRequested?.Invoke();
        hbox.AddChild(serveNowBtn);

        var blockDrillBtn = MakeVoiceBoxButton("BLOCK DRILL [4]");
        blockDrillBtn.Pressed += () => BlockDrillRequested?.Invoke();
        hbox.AddChild(blockDrillBtn);

        _serveOrderBtn = MakeVoiceBoxButton("Serve: Auto");
        _serveOrderBtn.Pressed += () => ServeOrderCycled?.Invoke();
        hbox.AddChild(_serveOrderBtn);

        _spikeOrderBtn = MakeVoiceBoxButton("Spike: Auto");
        _spikeOrderBtn.Pressed += () => SpikeOrderCycled?.Invoke();
        hbox.AddChild(_spikeOrderBtn);

        _blockOrderBtn = MakeVoiceBoxButton("MB Block: Read");
        _blockOrderBtn.Pressed += () => BlockOrderCycled?.Invoke();
        hbox.AddChild(_blockOrderBtn);

        _speedBtn = MakeVoiceBoxButton("Speed: 1x");
        _speedBtn.Pressed += () => SpeedCycled?.Invoke();
        hbox.AddChild(_speedBtn);

        _cameraBtn = MakeVoiceBoxButton("Cam [V]: Broadcast");
        _cameraBtn.Pressed += () => CameraCycled?.Invoke();
        hbox.AddChild(_cameraBtn);

        var hitboxBtn = MakeVoiceBoxButton("Hitbox [H]");
        hitboxBtn.Pressed += () => HitboxToggled?.Invoke();
        hbox.AddChild(hitboxBtn);

        var arcBtn = MakeVoiceBoxButton("Arc [T]");
        arcBtn.Pressed += () => ArcToggled?.Invoke();
        hbox.AddChild(arcBtn);

        _aiSightBtn = MakeVoiceBoxButton("Sight [G]: ON");
        _aiSightBtn.Pressed += () => AiSightToggled?.Invoke();
        hbox.AddChild(_aiSightBtn);

        _rematchBtn = MakeVoiceBoxButton("REMATCH", accent: true);
        _rematchBtn.Visible = false;
        _rematchBtn.Pressed += () => RematchRequested?.Invoke();
        hbox.AddChild(_rematchBtn);

        barPanel.AddChild(hbox);
        AddChild(barPanel);
    }

    public void SetRematchVisible(bool visible) => _rematchBtn.Visible = visible;

    public void Refresh(
        TeamDef teamA,
        TeamDef teamB,
        MatchState match,
        TeamComp teamAComp,
        TeamOrders ordersA,
        float speedScale,
        CameraMode cameraMode,
        string statusLine,
        string detailLine,
        string? boxScoreLine = null,
        bool aiSightOn = true)
    {
        _serveOrderBtn.Text = $"Serve: {ordersA.Serve}";
        _spikeOrderBtn.Text = $"Spike: {ordersA.SpikeAim}";
        _blockOrderBtn.Text = $"MB Block: {ordersA.MiddleBlock}";
        _speedBtn.Text = $"Speed: {speedScale:0.##}x";
        _cameraBtn.Text = $"Cam [V]: {cameraMode}";
        _aiSightBtn.Text = aiSightOn ? "Sight [G]: ON" : "Sight [G]: OFF";

        string extra = string.IsNullOrEmpty(boxScoreLine) ? "" : $"\n{boxScoreLine}";
        _scoreboardLabel.Text =
            $"KILL LINE   [1] Med/Med  [2] High/High  [3] Med/High  [C] Flex ({teamAComp})  [V] Camera  [G] AI Sight\n" +
            $"{teamA.Name} (ROT {match.RotationA + 1}/4)   {match.ScoreA}  —  {match.ScoreB}   {teamB.Name} (ROT {match.RotationB + 1}/4)\n" +
            $"{statusLine}\n" +
            $"{detailLine}{extra}";
    }

    private static PanelContainer MakeVoiceBoxPanel(Vector2 pos, float minWidth)
    {
        var panel = new PanelContainer
        {
            Position = pos,
            CustomMinimumSize = new Vector2(minWidth, 0)
        };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.05f, 0.06f, 0.92f),
            BorderColor = Colors.White,
            BorderWidthBottom = 2,
            BorderWidthTop = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 8,
            ContentMarginBottom = 8
        });
        return panel;
    }

    private static Button MakeVoiceBoxButton(string text, bool accent = false)
    {
        var btn = new Button { Text = text, FocusMode = Control.FocusModeEnum.None };
        var bg = accent ? new Color(0.86f, 0.16f, 0.14f) : new Color(0.10f, 0.10f, 0.12f);
        var hover = accent ? new Color(0.95f, 0.24f, 0.20f) : new Color(0.20f, 0.20f, 0.24f);

        btn.AddThemeStyleboxOverride("normal", MakeBtnBox(bg, Colors.White));
        btn.AddThemeStyleboxOverride("hover", MakeBtnBox(hover, Colors.White));
        btn.AddThemeStyleboxOverride("pressed", MakeBtnBox(Colors.White, Colors.Black));
        btn.AddThemeColorOverride("font_color", Colors.White);
        btn.AddThemeColorOverride("font_pressed_color", Colors.Black);
        return btn;
    }

    private static StyleBoxFlat MakeBtnBox(Color bg, Color border) => new()
    {
        BgColor = bg,
        BorderColor = border,
        BorderWidthBottom = 2,
        BorderWidthTop = 2,
        BorderWidthLeft = 2,
        BorderWidthRight = 2,
        ContentMarginLeft = 10,
        ContentMarginRight = 10,
        ContentMarginTop = 6,
        ContentMarginBottom = 6
    };
}
