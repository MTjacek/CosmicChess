using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using CosmicChess.Animation;
using CosmicChess.Gameplay;
using CosmicChess.Network;
using CosmicChess.Network.Messages;
using CosmicChess.UI;
using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace CosmicChess;

public class Game1 : Game
{
    private GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch;
    private Texture2D _pixel;
    private FontSystemManager _fontSystemManager;
    private SpriteFontBase _uiFont;

    // Network mode
    private readonly NetworkMode _networkMode;
    private readonly string _hostOrPort;
    private readonly int _port;
    private NetworkServer _server;
    private NetworkClient _client;

    // Game model
    private Board _board;
    private TurnController _turn;
    private Player[] _players;

    // Move animation
    private readonly AnimChannel _moveAnim = new();
    private Vector2 _moveStart;
    private Vector2 _moveTarget;
    private Piece _movePiece;
    private readonly List<Vector2> _trail = new();
    private const int MaxTrailLength = 16;

    // Transient feedback
    private float _bannerTimer;
    private string _bannerText = "";
    private Color _bannerColor = Color.White;
    private readonly Dictionary<Piece, float> _slayTimers = new();
    private readonly Random _rand = new();

    // Rematch state
    private int _rematchCount;

    // Snapshot queue for host (marshalled to main thread)
    private readonly ConcurrentQueue<GameSnapshot> _hostSnapshots = new();

    // Client-side prediction
    private Vector2 _lastSentAim;
    private float _aimSendAccumulator;
    private const float AimSendInterval = 0.05f;
    private const float AimSendThreshold = 2f;
    private int _lastClientActivePlayerId = -1;

    // Host state broadcast batching. Set by local input or command processing;
    // flushed once at the end of Update to avoid multiple snapshots per frame.
    private bool _hostStateDirty;

    // Last snapshot tick applied on the client; out-of-order snapshots are dropped.
    private int _lastClientSnapshotTick = -1;

    // Input
    private MouseState _previousMouse;
    private KeyboardState _previousKeyboard;
    private float _keyboardAimAngle;

    public Game1(NetworkMode mode, string hostOrPort = null, int port = 55444)
    {
        _networkMode = mode;
        _hostOrPort = hostOrPort;
        _port = port;

        _graphics = new GraphicsDeviceManager(this);
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.AllowUserResizing = false;
    }

    protected override void Initialize()
    {
        _graphics.PreferredBackBufferWidth = 1024;
        _graphics.PreferredBackBufferHeight = 768;
        _graphics.ApplyChanges();

        _fontSystemManager = new FontSystemManager();
        _fontSystemManager.Initialize(GraphicsDevice);

        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);

        _pixel = new Texture2D(GraphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        _uiFont = _fontSystemManager.GetFont(24);

        int margin = (int)(Piece.DefaultPieceRadius * 2);
        _board = new Board(
            GraphicsDevice.Viewport.Width,
            GraphicsDevice.Viewport.Height,
            margin);

        if (_networkMode == NetworkMode.Client)
        {
            SetupEmptyGame();
            StartClient();
        }
        else
        {
            SetupLocalGame();
            if (_networkMode == NetworkMode.Host)
            {
                StartHost();
            }
        }

        _turn.PieceSelected += OnPieceSelected;
        _turn.PieceMoved += OnPieceMoved;
        _turn.PieceSlain += OnPieceSlain;
        _turn.BuffGained += OnBuffGained;
        _turn.PlayerDefeated += OnPlayerDefeated;
        _turn.TurnStarted += OnTurnStarted;

        if (_networkMode != NetworkMode.Client)
        {
            ShowBanner($"{_turn.ActivePlayer.Name} — Select", _turn.ActivePlayer.Color);
        }
    }

    private void SetupEmptyGame()
    {
        _players = Array.Empty<Player>();
        _turn = new TurnController();
        _turn.StartGame(_players, _board, 0);
    }

    private void SetupLocalGame()
    {
        var player0 = new Player(0, new Color(0, 220, 255), "Player 1");
        var player1 = new Player(1, new Color(255, 100, 30), "Player 2");

        CreatePiecesForPlayer(player0, 0);
        CreatePiecesForPlayer(player1, 1);

        _players = [player0, player1];

        _turn = new TurnController();
        _turn.StartGame(_players, _board, 0);
    }

    private void StartHost()
    {
        int port = _port;
        if (!string.IsNullOrEmpty(_hostOrPort) && int.TryParse(_hostOrPort, out var parsedPort))
            port = parsedPort;

        _server = new NetworkServer(port);
        _server.SnapshotReady += snapshot => _hostSnapshots.Enqueue(snapshot);
        _server.BuildSnapshotCallback = () => _turn.BuildSnapshot(_server.NextTick());
        _server.Start();
    }

    private void StartClient()
    {
        string host = string.IsNullOrEmpty(_hostOrPort) ? "127.0.0.1" : _hostOrPort;
        int port = _port;
        _client = new NetworkClient(host, port);
        _client.Disconnected += () => { };
        _client.Connect();
    }

    private void CreatePiecesForPlayer(Player player, int side)
    {
        // side 0 starts at the bottom, side 1 starts at the top.
        float yKing = side == 0 ? 0.85f : 0.15f;
        float ySpear = side == 0 ? 0.65f : 0.35f;

        int idBase = side * 4;
        var king = new Piece(player, PieceType.King, _board.RelativePosition(0.5f, yKing), idBase + 0);
        var left = new Piece(player, PieceType.SpearmanLeft, _board.RelativePosition(0.3f, ySpear), idBase + 1);
        var middle = new Piece(player, PieceType.SpearmanMiddle, _board.RelativePosition(0.5f, ySpear), idBase + 2);
        var right = new Piece(player, PieceType.SpearmanRight, _board.RelativePosition(0.7f, ySpear), idBase + 3);

        player.AddPiece(king);
        player.AddPiece(left);
        player.AddPiece(middle);
        player.AddPiece(right);
    }

    private void OnPieceSelected(Piece piece)
    {
        _slayTimers.Clear();
        _keyboardAimAngle = 0f;
    }

    private void OnPieceMoved(Piece piece, Vector2 from)
    {
        // If this piece is already animating to the same target, don't restart
        // the animation. This prevents the client from snapping a piece back to
        // the start of its move when a host snapshot arrives mid-animation.
        if (_movePiece == piece && _moveTarget == piece.Position)
            return;

        _movePiece = piece;
        _moveStart = from;
        _moveTarget = piece.Position;
        _moveAnim.Start(0.5f, Easing.EaseOutQuad);
        _trail.Clear();
    }

    private void OnPieceSlain(Piece piece)
    {
        _slayTimers[piece] = 0.35f;
    }

    private void OnBuffGained(Player player, BuffType buff)
    {
        string label = buff switch
        {
            BuffType.SpearmanMovement => "Spear+",
            BuffType.TerritoryRadius => "Territory+",
            BuffType.KingMovement => "King+",
            _ => "Buff+"
        };
        ShowBanner($"{player.Name} gained {label}!", player.Color);
    }

    private void OnPlayerDefeated(Player player)
    {
        var winner = Array.Find(_players, p => p != player);
        ShowBanner(winner != null ? $"{winner.Name} Wins!" : "Draw!", Color.Gold);
    }

    private void OnTurnStarted(Player player)
    {
        ShowBanner($"{player.Name} — Select", player.Color);
    }

    private void ShowBanner(string text, Color color)
    {
        _bannerText = text;
        _bannerColor = color;
        _bannerTimer = 1.5f;
    }

    protected override void Update(GameTime gameTime)
    {
        float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;

        MouseState mouse = Mouse.GetState();
        Vector2 mousePosition = new(mouse.X, mouse.Y);
        KeyboardState keyboard = Keyboard.GetState();

        bool leftPressed = mouse.LeftButton == ButtonState.Pressed && _previousMouse.LeftButton == ButtonState.Released;
        bool leftReleased = mouse.LeftButton == ButtonState.Released && _previousMouse.LeftButton == ButtonState.Pressed;
        bool rightPressed = mouse.RightButton == ButtonState.Pressed && _previousMouse.RightButton == ButtonState.Released;
        bool escapePressed = keyboard.IsKeyDown(Keys.Escape) && _previousKeyboard.IsKeyUp(Keys.Escape);

        // Global quit / reset shortcuts.
        if (keyboard.IsKeyDown(Keys.Escape) && _turn.Phase == TurnPhase.GameOver)
        {
            Exit();
        }

        _client?.Update(dt);

        if (_networkMode == NetworkMode.Client)
        {
            _aimSendAccumulator += dt;

            while (_client?.TryDequeueSnapshot(out var snapshotJson) == true)
            {
                try
                {
                    var envelope = JsonSerializer.Deserialize<Envelope>(snapshotJson, NetJson.Options);
                    if (envelope?.Type == "snapshot")
                    {
                        var snapshot = envelope.Payload.Deserialize<GameSnapshot>(NetJson.Options);
                        if (snapshot != null)
                        {
                            // TCP preserves order, but the receive loop may deliver data
                            // across frames and optimistic client state can advance ahead
                            // of stale command responses. Ignore older snapshots.
                            if (snapshot.Tick <= _lastClientSnapshotTick)
                            {
                                Debug.WriteLine($"[Game1] dropping out-of-order snapshot tick {snapshot.Tick} (latest {_lastClientSnapshotTick})");
                                continue;
                            }

                            _lastClientSnapshotTick = snapshot.Tick;
                            ReconcileSnapshot(snapshot);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Game1] failed to apply client snapshot: {ex}");
                }
            }
        }
        else if (_networkMode == NetworkMode.Host)
        {
            while (_hostSnapshots.TryDequeue(out var snapshot))
            {
                _turn.ApplySnapshot(snapshot);
                _server.BroadcastSnapshot(snapshot);
            }

            while (_server?.TryDequeueCommand(out var commandJson) == true)
            {
                var envelope = JsonSerializer.Deserialize<Envelope>(commandJson, NetJson.Options);
                if (envelope?.Type == null)
                    continue;

                switch (envelope.Type)
                {
                    case "select":
                    {
                        var cmd = envelope.Payload.Deserialize<SelectPieceCommand>(NetJson.Options);
                        if (cmd != null)
                        {
                            var piece = _players.SelectMany(p => p.Pieces).FirstOrDefault(p => p.Id == cmd.PieceId);
                            if (piece != null)
                                _hostStateDirty |= _turn.TrySelectPiece(piece);
                        }
                        break;
                    }
                    case "aim":
                    {
                        var cmd = envelope.Payload.Deserialize<SetAimCommand>(NetJson.Options);
                        if (cmd != null)
                        {
                            _turn.SetAim(cmd.Target);
                            _hostStateDirty = true;
                        }
                        break;
                    }
                    case "commit":
                        _turn.CommitAim();
                        _hostStateDirty = true;
                        break;
                    case "cancel":
                        _turn.Cancel();
                        _hostStateDirty = true;
                        break;
                    case "rematch":
                        ResetGame();
                        _hostStateDirty = true;
                        break;
                }
            }

            // Local host input methods (SelectPiece/SetAim/etc.) also set _hostStateDirty.
            // Turn-end resolution is handled in the animation completion block below.
        }

        if (_turn.Phase == TurnPhase.GameOver)
        {
            if (keyboard.IsKeyDown(Keys.R) && _previousKeyboard.IsKeyUp(Keys.R) && CanLocalPlayerAct())
            {
                SendOrRequestRematch();
            }
        }
        else
        {
            bool inputBlocked = _turn.Phase is TurnPhase.Resolving
                                or TurnPhase.CommitBase or TurnPhase.CommitExtension;

            if (!inputBlocked)
            {
                if ((escapePressed || rightPressed) && CanLocalPlayerAct())
                {
                    CancelAim();
                }

                if (_turn.Phase == TurnPhase.Idle && leftPressed && CanLocalPlayerAct())
                {
                    Piece piece = HitTest(mousePosition);
                    if (piece != null)
                    {
                        SelectPiece(piece);
                    }
                }

                if (_turn.Phase is TurnPhase.AimBase or TurnPhase.AimExtension && CanLocalPlayerAct())
                {
                    UpdateAim(mousePosition, keyboard);

                    if (leftReleased)
                    {
                        CommitAim();
                    }
                }
            }
        }

        // Always update animation channel so it finishes even during blocked phases.
        _moveAnim.Update(gameTime);
        if (_movePiece != null)
        {
            _movePiece.Position = Vector2.Lerp(_moveStart, _moveTarget, _moveAnim.Value);

            Vector2 previous = _trail.Count > 0 ? _trail[^1] : _moveStart;
            if (Vector2.Distance(_movePiece.Position, previous) > 2f)
            {
                _trail.Add(_movePiece.Position);
                if (_trail.Count > MaxTrailLength)
                    _trail.RemoveAt(0);
            }

            if (_moveAnim.IsDone)
            {
                _movePiece.Position = _moveTarget;
                _movePiece = null;
                _trail.Clear();
                if (_networkMode != NetworkMode.Client)
                {
                    _turn.EndResolve();
                    _hostStateDirty = true;
                }
            }
        }

        // Update slain shrink timers.
        List<Piece> expired = new();
        foreach (var kvp in _slayTimers)
        {
            _slayTimers[kvp.Key] = kvp.Value - dt;
            if (_slayTimers[kvp.Key] <= 0f)
                expired.Add(kvp.Key);
        }
        foreach (var piece in expired)
            _slayTimers.Remove(piece);

        if (_bannerTimer > 0f)
            _bannerTimer -= dt;

        if (_networkMode != NetworkMode.Client)
        {
            _turn.Update(gameTime);
        }

        // Flush one authoritative snapshot per frame on the host if anything changed.
        if (_networkMode == NetworkMode.Host && _hostStateDirty)
        {
            _hostStateDirty = false;
            BroadcastSnapshot();
        }

        _previousMouse = mouse;
        _previousKeyboard = keyboard;

        base.Update(gameTime);
    }

    private bool CanLocalPlayerAct()
    {
        return _networkMode switch
        {
            NetworkMode.Local => true,
            NetworkMode.Host => _turn.ActivePlayer?.Id == 0,
            NetworkMode.Client => _turn.ActivePlayer?.Id == _client?.LocalPlayerId,
            _ => false
        };
    }

    private int GetLocalPlayerId()
    {
        return _networkMode switch
        {
            NetworkMode.Host => 0,
            NetworkMode.Client => _client?.LocalPlayerId ?? -1,
            _ => -1
        };
    }

    private void SelectPiece(Piece piece)
    {
        if (_networkMode == NetworkMode.Client)
        {
            // Apply optimistically for responsive visuals, then confirm with host.
            if (_turn.TrySelectPiece(piece))
            {
                _client?.SendSelectPiece(piece.Id);
            }
            return;
        }

        if (!_turn.TrySelectPiece(piece))
            return;

        if (_networkMode == NetworkMode.Host)
        {
            _hostStateDirty = true;
        }
    }

    private void ReconcileSnapshot(GameSnapshot snapshot)
    {
        // Drain pending commands that the host has now confirmed.
        DrainConfirmedPendingCommands(snapshot);

        // Apply the authoritative snapshot. If our prediction diverged,
        // ApplySnapshot will move pieces back and raise PieceMoved/etc.
        _turn.ApplySnapshot(snapshot);

        if (_players.Length == 0)
        {
            _players = _turn.Players.ToArray();
        }

        _lastClientActivePlayerId = snapshot.ActivePlayerId;
    }

    private void DrainConfirmedPendingCommands(GameSnapshot snapshot)
    {
        if (_client == null)
            return;

        // A commit/cancel has definitely been processed if the active player
        // changed or the turn reset to Idle after a resolving/commit phase.
        bool turnAdvanced = _turn.ActivePlayer?.Id != snapshot.ActivePlayerId;
        bool turnResetToIdle = snapshot.Phase == TurnPhase.Idle
            && (_turn.Phase == TurnPhase.CommitBase
                || _turn.Phase == TurnPhase.CommitExtension
                || _turn.Phase == TurnPhase.Resolving);

        if (turnAdvanced || turnResetToIdle)
        {
            _client.DrainPendingCommands();
            return;
        }

        // For aim/select/cancel in the same turn, drain commands that are
        // older than half the current round-trip time.
        long now = _client.PingTimerElapsedMs;
        long confirmThresholdMs = _client.PingMs >= 0 ? _client.PingMs / 2 : 100;

        while (_client.TryDequeuePendingCommand(out var cmd))
        {
            long age = now - (cmd.SentAtMs ?? 0);
            if (age < confirmThresholdMs)
            {
                // Not confirmed yet; put it back at the front of the queue.
                _client.EnqueuePendingCommand(cmd);
                break;
            }
        }
    }

    private void UpdateAim(Vector2 mousePosition, KeyboardState keyboard)
    {
        if (_turn.SelectedPiece == null || !_turn.IsAiming)
            return;

        Vector2 origin = _turn.Phase == TurnPhase.AimExtension
            ? _turn.AimBaseTarget
            : _turn.SelectedPiece.Position;

        Vector2 delta = mousePosition - origin;

        // Keyboard nudge overrides the mouse angle when held.
        bool usingKeyboard = false;
        float aimDelta = 2f * (1f / 60f);
        if (keyboard.IsKeyDown(Keys.Left) || keyboard.IsKeyDown(Keys.A))
        {
            _keyboardAimAngle -= aimDelta;
            usingKeyboard = true;
        }
        else if (keyboard.IsKeyDown(Keys.Right) || keyboard.IsKeyDown(Keys.D))
        {
            _keyboardAimAngle += aimDelta;
            usingKeyboard = true;
        }

        if (usingKeyboard)
        {
            float radius = _turn.Phase == TurnPhase.AimExtension
                ? Piece.ExtensionRadius
                : _turn.SelectedPiece.EffectiveMovementRadius(_turn.ActivePlayer);
            mousePosition = origin + new Vector2(MathF.Cos(_keyboardAimAngle), MathF.Sin(_keyboardAimAngle)) * radius;
        }
        else if (delta != Vector2.Zero)
        {
            _keyboardAimAngle = MathF.Atan2(delta.Y, delta.X);
        }

        SetAim(mousePosition);
    }

    private void SetAim(Vector2 target)
    {
        if (_networkMode == NetworkMode.Client)
        {
            // Apply optimistically so the indicator follows the mouse immediately.
            _turn.SetAim(target);

            bool shouldSend = _aimSendAccumulator >= AimSendInterval
                || Vector2.Distance(target, _lastSentAim) > AimSendThreshold;

            if (shouldSend)
            {
                _lastSentAim = target;
                _aimSendAccumulator = 0f;
                _client?.SendSetAim(target);
            }
            return;
        }

        _turn.SetAim(target);

        if (_networkMode == NetworkMode.Host)
        {
            _hostStateDirty = true;
        }
    }

    private void CommitAim()
    {
        if (_networkMode == NetworkMode.Client)
        {
            // Predict the commit locally so the piece starts moving immediately.
            // The simulation snaps the piece to its target; we rewind it to the
            // start position and drive the visual with the normal animation loop.
            var piece = _turn.SelectedPiece;
            if (piece != null)
            {
                var from = piece.Position;
                _turn.CommitAim();
                var to = piece.Position;

                piece.Position = from;
                _movePiece = piece;
                _moveStart = from;
                _moveTarget = to;
                _moveAnim.Start(0.5f, Easing.EaseOutQuad);
                _trail.Clear();

                _client?.SendCommitAim();
            }
            else
            {
                _client?.SendCommitAim();
            }
            return;
        }

        _turn.CommitAim();

        if (_networkMode == NetworkMode.Host)
        {
            // Don't broadcast immediately: the move enters CommitBase/CommitExtension,
            // and broadcasting now would send a snapshot with a stale SelectedPieceId
            // and the old ActivePlayerId. Wait for EndResolve/FinishTurn in Update.
            _hostStateDirty = true;
        }
    }

    private void CancelAim()
    {
        if (_networkMode == NetworkMode.Client)
        {
            _turn.Cancel();
            _client?.SendCancel();
            return;
        }

        _turn.Cancel();

        if (_networkMode == NetworkMode.Host)
        {
            _hostStateDirty = true;
        }
    }

    private void SendOrRequestRematch()
    {
        if (_networkMode == NetworkMode.Client)
        {
            _client?.SendRequestRematch();
            return;
        }

        ResetGame();

        if (_networkMode == NetworkMode.Host)
        {
            _hostStateDirty = true;
        }
    }


    private void BroadcastSnapshot()
    {
        if (_server == null)
            return;

        var snapshot = _turn.BuildSnapshot(_server.NextTick());
        _server.BroadcastSnapshot(snapshot);
    }

    private void ResetGame()
    {
        foreach (var player in _players)
        {
            player.ClearBuffs();

            foreach (var piece in player.Pieces)
            {
                piece.Position = piece.StartPosition;
                piece.IsSlain = false;
                piece.Subjugated = false;
                piece.SubjugatedBy = null;
                piece.Selected = false;
                piece.MoveState = MoveState.Idle;
            }
        }

        _rematchCount++;
        int startingIndex = _rematchCount % _players.Length;

        _slayTimers.Clear();
        _trail.Clear();
        _movePiece = null;
        _turn.StartGame(_players, _board, startingIndex);
        ShowBanner($"{_turn.ActivePlayer.Name} — Select", _turn.ActivePlayer.Color);
    }

    private Piece HitTest(Vector2 point)
    {
        Piece best = null;
        float bestDistance = float.MaxValue;

        foreach (var player in _players)
        {
            foreach (var piece in player.LivingPieces)
            {
                float distance = Vector2.Distance(point, piece.Position);
                if (distance <= piece.PieceRadius * 1.5f && distance < bestDistance)
                {
                    best = piece;
                    bestDistance = distance;
                }
            }
        }

        return best;
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(14, 18, 28));

        _spriteBatch.Begin(blendState: BlendState.AlphaBlend, samplerState: SamplerState.PointClamp);

        DrawBoardBackground();

        if (_board != null)
        {
            DrawTerritories();
            DrawSelectionGuides(gameTime);
            DrawTrail();
            DrawPieces(gameTime);
            DrawBuffPanel();
            DrawBanner();
            DrawGameOverOverlay();
            DrawNetworkStatus();
        }

        _spriteBatch.End();

        base.Draw(gameTime);
    }

    private void DrawBoardBackground()
    {
        Color dark = new Color(24, 28, 42);
        Color light = new Color(32, 36, 54);
        int cellSize = 64;
        int cols = (GraphicsDevice.Viewport.Width / cellSize) + 1;
        int rows = (GraphicsDevice.Viewport.Height / cellSize) + 1;

        for (int x = 0; x < cols; x++)
        {
            for (int y = 0; y < rows; y++)
            {
                Color cellColor = (x + y) % 2 == 0 ? dark : light;
                _spriteBatch.Draw(_pixel, new Rectangle(x * cellSize, y * cellSize, cellSize, cellSize), cellColor);
            }
        }

        if (_board != null)
        {
            Effects.DrawCircle(_spriteBatch, _pixel, _board.Bounds.Center.ToVector2(), _board.Bounds.Width / 2f, Color.White * 0.08f, 2f);
        }
    }

    private void DrawTerritories()
    {
        foreach (var player in _players)
        {
            foreach (var piece in player.LivingPieces)
            {
                bool isSelected = _turn.SelectedPiece == piece;
                float radius = piece.EffectiveTerritoryRadius(piece.Owner);
                Color color = piece.Owner.Color;
                float alpha = isSelected ? 0.22f : 0.12f;
                Effects.DrawFilledCircle(_spriteBatch, _pixel, piece.Position, radius, color * alpha);
            }
        }
    }

    private void DrawSelectionGuides(GameTime gameTime)
    {
        Piece selected = _turn.SelectedPiece;
        if (selected == null || selected.IsSlain)
            return;

        float time = (float)gameTime.TotalGameTime.TotalSeconds;
        float radius = selected.EffectiveMovementRadius(_turn.ActivePlayer);
        Color ringColor = selected.Owner.Color * 0.8f;

        Effects.DrawDashedRing(_spriteBatch, _pixel, selected.Position, radius, ringColor, 2f, 24f, time * 0.5f);

        if (_turn.IsAiming)
        {
            Vector2 aimOrigin = selected.Position;
            Vector2 aimTarget = _turn.AimBaseTarget;
            radius = selected.EffectiveMovementRadius(_turn.ActivePlayer);

            if (_turn.Phase == TurnPhase.AimExtension)
            {
                aimOrigin = _turn.AimBaseTarget;
                aimTarget = _turn.AimExtensionTarget;
                radius = Piece.ExtensionRadius;

                Effects.DrawDashedRing(_spriteBatch, _pixel, aimOrigin, radius, Color.Yellow * 0.7f, 2f, 24f, -time * 0.5f);
            }

            Vector2 lineStart = aimOrigin;
            Vector2 lineEnd = aimTarget;
            float lineLength = Vector2.Distance(lineStart, lineEnd);
            float alpha = lineLength > 0f ? MathHelper.Clamp(lineLength / radius, 0.25f, 1f) : 0.25f;

            Effects.DrawLine(_spriteBatch, _pixel, lineStart, lineEnd, selected.Owner.Color * (alpha * 0.8f), 2f);
            Effects.DrawFilledCircle(_spriteBatch, _pixel, lineEnd, 5f, selected.Owner.Color * (alpha * 0.6f));
        }

        Effects.DrawCircle(_spriteBatch, _pixel, selected.Position, selected.PieceRadius + 3f, Color.White * 0.85f, 2f);
    }

    private void DrawTrail()
    {
        if (_movePiece == null || _trail.Count < 2)
            return;

        Effects.DrawTrail(_spriteBatch, _pixel, _trail, _movePiece.Owner.Color * 0.7f, _movePiece.PieceRadius);
    }

    private void DrawPieces(GameTime gameTime)
    {
        float time = (float)gameTime.TotalGameTime.TotalSeconds;

        foreach (var player in _players)
        {
            foreach (var piece in player.LivingPieces)
            {
                Color baseColor = piece.Subjugated
                    ? AnimHelpers.LerpColor(piece.Owner.Color, Color.Gray, 0.55f)
                    : piece.Owner.Color;

                float radius = piece.PieceRadius;
                if (_slayTimers.TryGetValue(piece, out float remaining))
                {
                    float t = 1f - MathHelper.Clamp(remaining / 0.35f, 0f, 1f);
                    radius = MathHelper.Lerp(piece.PieceRadius, 0f, t);
                    baseColor = AnimHelpers.LerpColor(baseColor, Color.DarkGray, t);
                }

                Effects.DrawFilledCircle(_spriteBatch, _pixel, piece.Position, radius, baseColor);

                if (piece.Type == PieceType.King)
                {
                    Effects.DrawCircle(_spriteBatch, _pixel, piece.Position, radius * 0.55f, Color.White * 0.5f, 2f);
                }

                if (piece.Subjugated)
                {
                    Effects.DrawLine(_spriteBatch, _pixel, piece.Position - Vector2.One * radius, piece.Position + Vector2.One * radius, Color.Gray * 0.8f, 2f);
                    Effects.DrawLine(_spriteBatch, _pixel, piece.Position + new Vector2(radius, -radius), piece.Position + new Vector2(-radius, radius), Color.Gray * 0.8f, 2f);
                }
            }
        }
    }

    private void DrawBuffPanel()
    {
        int x = 12;
        int y = GraphicsDevice.Viewport.Height - 90;
        int width = 160;
        int height = 38;

        SpriteFontBase nameFont = _fontSystemManager.GetFont(16);
        SpriteFontBase buffFont = _fontSystemManager.GetFont(14);

        foreach (var player in _players)
        {
            Rectangle bg = new Rectangle(x, y, width, height);
            _spriteBatch.Draw(_pixel, bg, player.Color * 0.25f);
            Effects.DrawCircle(_spriteBatch, _pixel, new Vector2(bg.X + 6, bg.Y + 6), 4f, player.Color, 2f);

            string spear = player.HasSpearmanMovementBuff ? "Spear+" : "Spear";
            string territory = player.HasTerritoryRadiusBuff ? "Terr+" : "Terr";
            string king = player.HasKingMovementBuff ? "King+" : "King";

            Color textColor = player.Color;
            _spriteBatch.DrawString(nameFont, player.Name, new Vector2(bg.X + 16, bg.Y + 2), textColor);
            _spriteBatch.DrawString(buffFont, $"{spear}  {territory}  {king}", new Vector2(bg.X + 16, bg.Y + 20), Color.LightGray);

            y += height + 6;
        }
    }

    private void DrawBanner()
    {
        if (_bannerTimer <= 0f)
            return;

        float alpha = MathHelper.Clamp(_bannerTimer, 0f, 1f);
        int width = 320;
        int height = 40;
        int x = (GraphicsDevice.Viewport.Width - width) / 2;
        int y = 16;

        _spriteBatch.Draw(_pixel, new Rectangle(x, y, width, height), Color.Black * (0.5f * alpha));
        Effects.DrawCircle(_spriteBatch, _pixel, new Vector2(x + 20, y + height / 2f), 8f, _bannerColor * alpha, 2f);

        SpriteFontBase font = _fontSystemManager.GetFont(20);
        Vector2 textSize = font.MeasureString(_bannerText);
        Vector2 textPos = new Vector2(x + 36, y + (height - textSize.Y) / 2f);
        _spriteBatch.DrawString(font, _bannerText, textPos, _bannerColor * alpha);
    }

    private void DrawGameOverOverlay()
    {
        if (_turn.Phase != TurnPhase.GameOver || _turn.Winner == null)
            return;

        _spriteBatch.Draw(_pixel, new Rectangle(0, 0, GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height), Color.Black * 0.55f);

        SpriteFontBase titleFont = _fontSystemManager.GetFont(28);
        SpriteFontBase hintFont = _fontSystemManager.GetFont(16);

        string message = $"{_turn.Winner.Name} Wins!";
        Vector2 size = titleFont.MeasureString(message);
        Vector2 pos = new Vector2((GraphicsDevice.Viewport.Width - size.X) / 2f, (GraphicsDevice.Viewport.Height - size.Y) / 2f - 20);
        _spriteBatch.DrawString(titleFont, message, pos, _turn.Winner.Color);

        string hint = "R = Rematch   Esc = Quit";
        Vector2 hintSize = hintFont.MeasureString(hint);
        _spriteBatch.DrawString(hintFont, hint, new Vector2((GraphicsDevice.Viewport.Width - hintSize.X) / 2f, pos.Y + size.Y + 12), Color.LightGray);
    }

    private void DrawNetworkStatus()
    {
        SpriteFontBase font = _fontSystemManager.GetFont(14);
        var localPlayer = _players.FirstOrDefault(p => p.Id == GetLocalPlayerId()) ?? _turn.ActivePlayer;

        string modeText = _networkMode.ToString();
        string statusText = GetNetworkStatusText();
        string localText = localPlayer != null ? $"You: {localPlayer.Name}" : "You: —";
        string activeText = _turn.ActivePlayer != null ? $"Turn: {_turn.ActivePlayer.Name}" : "Turn: —";
        string pingText = _networkMode == NetworkMode.Client && _client?.IsConnected == true
            ? $"Ping: {(_client.PingMs >= 0 ? $"{_client.PingMs} ms" : "—")}"
            : null;

        var lines = new List<string>
        {
            $"Mode: {modeText}",
            $"Status: {statusText}",
            localText,
            activeText
        };

        if (pingText != null)
        {
            lines.Add(pingText);
        }

        float maxWidth = 0f;
        foreach (var line in lines)
        {
            Vector2 size = font.MeasureString(line);
            if (size.X > maxWidth)
                maxWidth = size.X;
        }

        int padding = 8;
        int lineHeight = 18;
        int x = GraphicsDevice.Viewport.Width - (int)maxWidth - padding * 2 - 8;
        int lineCount = lines.Count;
        int y = GraphicsDevice.Viewport.Height - (lineCount * lineHeight) - padding * 2 - 8;
        int width = (int)maxWidth + padding * 2;
        int height = lineCount * lineHeight + padding * 2;

        _spriteBatch.Draw(_pixel, new Rectangle(x, y, width, height), Color.Black * 0.55f);

        for (int i = 0; i < lineCount; i++)
        {
            Color color = i == 0 || i == 1 ? Color.White : Color.LightGray;
            _spriteBatch.DrawString(font, lines[i], new Vector2(x + padding, y + padding + i * lineHeight), color);
        }
    }

    private string GetNetworkStatusText()
    {
        return _networkMode switch
        {
            NetworkMode.Local => "Local",
            NetworkMode.Host => _server?.IsConnected == true ? "Connected" : "Listening...",
            NetworkMode.Client => _client?.ConnectionFailed == true ? _client.FailureReason
                : _client?.IsConnected == true ? "Connected" : "Connecting...",
            _ => "Unknown"
        };
    }

    protected override void UnloadContent()
    {
        _fontSystemManager?.Dispose();
        _server?.Dispose();
        _client?.Dispose();
        base.UnloadContent();
    }
}
