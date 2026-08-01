using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using CosmicChess.Animation;
using CosmicChess.Gameplay;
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

    // Input
    private MouseState _previousMouse;
    private KeyboardState _previousKeyboard;
    private float _keyboardAimAngle;

    public Game1()
    {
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

        var player0 = new Player(0, new Color(0, 220, 255), "Player 1");
        var player1 = new Player(1, new Color(255, 100, 30), "Player 2");

        CreatePiecesForPlayer(player0, 0);
        CreatePiecesForPlayer(player1, 1);

        _players = [player0, player1];

        _turn = new TurnController();
        _turn.StartGame(_players, _board, 0);

        _turn.PieceSelected += OnPieceSelected;
        _turn.PieceMoved += OnPieceMoved;
        _turn.PieceSlain += OnPieceSlain;
        _turn.BuffGained += OnBuffGained;
        _turn.PlayerDefeated += OnPlayerDefeated;
        _turn.TurnStarted += OnTurnStarted;

        ShowBanner($"{_turn.ActivePlayer.Name} — Select", _turn.ActivePlayer.Color);
    }

    private void CreatePiecesForPlayer(Player player, int side)
    {
        // side 0 starts at the bottom, side 1 starts at the top.
        float yKing = side == 0 ? 0.85f : 0.15f;
        float ySpear = side == 0 ? 0.65f : 0.35f;

        var king = new Piece(player, PieceType.King, _board.RelativePosition(0.5f, yKing));
        var left = new Piece(player, PieceType.SpearmanLeft, _board.RelativePosition(0.3f, ySpear));
        var middle = new Piece(player, PieceType.SpearmanMiddle, _board.RelativePosition(0.5f, ySpear));
        var right = new Piece(player, PieceType.SpearmanRight, _board.RelativePosition(0.7f, ySpear));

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

        if (_turn.Phase == TurnPhase.GameOver)
        {
            if (keyboard.IsKeyDown(Keys.R) && _previousKeyboard.IsKeyUp(Keys.R))
            {
                ResetGame();
            }
        }
        else
        {
            bool inputBlocked = _turn.Phase is TurnPhase.Resolving or TurnPhase.KingExecuting
                                or TurnPhase.CommitBase or TurnPhase.CommitExtension;

            if (!inputBlocked)
            {
                if (escapePressed || rightPressed)
                {
                    _turn.Cancel();
                }

                if (_turn.Phase == TurnPhase.Idle && leftPressed)
                {
                    Piece piece = HitTest(mousePosition);
                    if (piece != null)
                    {
                        _turn.TrySelectPiece(piece);
                    }
                }

                if (_turn.Phase is TurnPhase.AimBase or TurnPhase.AimExtension)
                {
                    UpdateAim(mousePosition, keyboard);

                    if (leftReleased)
                    {
                        _turn.CommitAim();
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
                _turn.EndResolve();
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

        _turn.Update(gameTime);

        _previousMouse = mouse;
        _previousKeyboard = keyboard;

        base.Update(gameTime);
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

    private void UpdateAim(Vector2 mousePosition, KeyboardState keyboard)
    {
        if (_turn.SelectedPiece == null)
            return;

        Vector2 origin = _turn.Phase == TurnPhase.AimExtension
            ? _board.ClampInside(_turn.SelectedPiece.Position + Vector2.UnitX * 0.001f, _turn.SelectedPiece.PieceRadius)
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

        _turn.SetAim(mousePosition);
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
        float breathing = AnimHelpers.Pulse(time, 2.5f, selected.EffectiveMovementRadius(_turn.ActivePlayer) - 6f, selected.EffectiveMovementRadius(_turn.ActivePlayer) + 6f);
        Color ringColor = selected.Owner.Color * 0.8f;

        Effects.DrawDashedRing(_spriteBatch, _pixel, selected.Position, breathing, ringColor, 2f, 24f, time * 0.5f);

        if (_turn.Phase is TurnPhase.AimBase or TurnPhase.AimExtension)
        {
            Vector2 aimOrigin = selected.Position;
            Vector2 aimTarget = _turn.AimBaseTarget;
            float radius = selected.EffectiveMovementRadius(_turn.ActivePlayer);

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

    protected override void UnloadContent()
    {
        _fontSystemManager?.Dispose();
        base.UnloadContent();
    }
}
