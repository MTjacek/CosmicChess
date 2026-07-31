using Microsoft.Xna.Framework;

namespace CosmicChess.Gameplay;

public class Board
{
    public Rectangle Bounds { get; }

    public Board(Rectangle bounds)
    {
        Bounds = bounds;
    }

    public Board(int width, int height, int margin)
    {
        Bounds = new Rectangle(margin, margin, width - margin * 2, height - margin * 2);
    }

    public Vector2 ClampInside(Vector2 position, float radius)
    {
        float minX = Bounds.Left + radius;
        float maxX = Bounds.Right - radius;
        float minY = Bounds.Top + radius;
        float maxY = Bounds.Bottom - radius;

        return new Vector2(
            MathHelper.Clamp(position.X, minX, maxX),
            MathHelper.Clamp(position.Y, minY, maxY));
    }

    public Vector2 RelativePosition(float xFraction, float yFraction)
    {
        return new Vector2(
            Bounds.Left + xFraction * Bounds.Width,
            Bounds.Top + yFraction * Bounds.Height);
    }
}
