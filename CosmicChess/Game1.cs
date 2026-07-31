using System;
using System.Collections.Generic;
using System.Diagnostics;
using CosmicChess.Animation;
using CosmicChess.Gameplay;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace CosmicChess;

public class Game1 : Game
{
    private GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch;
    private Texture2D _pixel;

    private Piece _piece;
    private MoveState _moveState = MoveState.Idle;
    private AnimChannel _moveChannel = new();
    private Vector2 _moveStart;
    private Vector2 _moveTarget;
    private Vector2 _aimTarget;
    private readonly List<Vector2> _trail = new();
    private const int MaxTrailLength = 16;

    private MouseState _previousMouse;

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

        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);

        _pixel = new Texture2D(GraphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });

        Vector2 center = new(GraphicsDevice.Viewport.Width / 2f, GraphicsDevice.Viewport.Height / 2f);
        _piece = new Piece(center, new Color(80, 180, 255));
        _moveStart = center;
        _moveTarget = center;
    }

    protected override void Update(GameTime gameTime)
    {
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || Keyboard.GetState().IsKeyDown(Keys.Escape))
            Exit();

        MouseState mouse = Mouse.GetState();
        Vector2 mousePosition = new(mouse.X, mouse.Y);

        switch (_moveState)
        {
            case MoveState.Idle:
                HandleIdle(mouse, mousePosition);
                break;
            case MoveState.Aiming:
                HandleAiming(mouse, mousePosition, gameTime);
                break;
            case MoveState.Moving:
                HandleMoving(gameTime);
                break;
        }

        _previousMouse = mouse;
        base.Update(gameTime);
    }

    private void HandleIdle(MouseState mouse, Vector2 mousePosition)
    {
        bool hovered = Vector2.Distance(mousePosition, _piece.Position) <= _piece.PieceRadius * 1.5f;

        if (hovered && mouse.LeftButton == ButtonState.Pressed && _previousMouse.LeftButton == ButtonState.Released)
        {
            _piece.Selected = true;
            _moveState = MoveState.Aiming;
            _moveChannel.Reset();
        }
    }

    private void HandleAiming(MouseState mouse, Vector2 mousePosition, GameTime gameTime)
    {
        Vector2 direction = mousePosition - _piece.Position;
        float distance = Math.Min(direction.Length(), _piece.MovementRadius);

        if (direction != Vector2.Zero)
        {
            direction.Normalize();
            _aimTarget = _piece.Position + direction * distance;
        }
        else
        {
            _aimTarget = _piece.Position;
        }

        if (mouse.LeftButton == ButtonState.Released && _previousMouse.LeftButton == ButtonState.Pressed)
        {
            CommitMove();
        }
    }

    private void CommitMove()
    {
        Vector2 direction = _aimTarget - _piece.Position;
        float distance = Math.Min(direction.Length(), _piece.MovementRadius);
        if (direction != Vector2.Zero)
            direction.Normalize();
        else
            direction = Vector2.UnitX;

        _moveStart = _piece.Position;
        _moveTarget = _moveStart + direction * distance;

        _moveTarget = ClampToBoard(_moveTarget);
        _moveState = MoveState.Moving;
        _moveChannel.Start(0.5f, Easing.EaseOutQuad);

        Debug.WriteLine($"Move committed: from {_moveStart}, to {_moveTarget}, distance {distance:F1}");

        _trail.Clear();
    }

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        Vector2 ap = point - a;
        float t = Vector2.Dot(ap, ab) / Vector2.Dot(ab, ab);
        t = MathHelper.Clamp(t, 0f, 1f);
        Vector2 closest = Vector2.Lerp(a, b, t);
        return Vector2.Distance(point, closest);
    }

    private void HandleMoving(GameTime gameTime)
    {
        _moveChannel.Update(gameTime);

        Vector2 previousPosition = _piece.Position;
        _piece.Position = Vector2.Lerp(_moveStart, _moveTarget, _moveChannel.Value);

        if (_piece.Position != previousPosition)
        {
            _trail.Add(_piece.Position);
            if (_trail.Count > MaxTrailLength)
                _trail.RemoveAt(0);
        }

        if (_moveChannel.IsDone)
        {
            _piece.Position = _moveTarget;
            _piece.Selected = false;
            _moveState = MoveState.Idle;
            _trail.Clear();
            Debug.WriteLine($"Move completed at {_piece.Position}");
        }
    }

    private Vector2 ClampToBoard(Vector2 position)
    {
        float x = MathHelper.Clamp(position.X, _piece.PieceRadius, GraphicsDevice.Viewport.Width - _piece.PieceRadius);
        float y = MathHelper.Clamp(position.Y, _piece.PieceRadius, GraphicsDevice.Viewport.Height - _piece.PieceRadius);
        return new Vector2(x, y);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(14, 18, 28));

        _spriteBatch.Begin(blendState: BlendState.AlphaBlend);

        DrawBoardBackground();

        if (_piece.Selected)
        {
            float breathing = AnimHelpers.Pulse((float)gameTime.TotalGameTime.TotalSeconds, 2.5f, _piece.MovementRadius - 6f, _piece.MovementRadius + 6f);
            Color ringColor = _piece.OwnerColor * 0.7f;
            Effects.DrawDashedRing(_spriteBatch, _pixel, _piece.Position, breathing, ringColor, 2f, 16f, (float)gameTime.TotalGameTime.TotalSeconds * 0.5f);

            if (_moveState == MoveState.Aiming)
            {
                Vector2 lineStart = _piece.Position;
                Vector2 lineEnd = _aimTarget;
                float lineLength = Vector2.Distance(lineStart, lineEnd);
                float alpha = lineLength > 0f ? MathHelper.Clamp(lineLength / _piece.MovementRadius, 0.2f, 1f) : 0.2f;

                Effects.DrawLine(_spriteBatch, _pixel, lineStart, lineEnd, _piece.OwnerColor * (alpha * 0.8f), 2f);
                Effects.DrawFilledCircle(_spriteBatch, _pixel, lineEnd, 5f, _piece.OwnerColor * (alpha * 0.6f));
            }
        }

        if (_moveState == MoveState.Moving && _trail.Count > 0)
        {
            Effects.DrawTrail(_spriteBatch, _pixel, _trail, _piece.OwnerColor * 0.7f, _piece.PieceRadius);
        }

        Color pieceColor = _piece.Subjugated ? AnimHelpers.LerpColor(_piece.OwnerColor, Color.Gray, 0.55f) : _piece.OwnerColor;
        Effects.DrawFilledCircle(_spriteBatch, _pixel, _piece.Position, _piece.PieceRadius, pieceColor);

        if (_piece.Selected)
        {
            Effects.DrawCircle(_spriteBatch, _pixel, _piece.Position, _piece.PieceRadius + 3f, Color.White * 0.8f, 2f);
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
    }
}
