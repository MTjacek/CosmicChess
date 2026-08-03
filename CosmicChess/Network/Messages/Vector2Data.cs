using Microsoft.Xna.Framework;

namespace CosmicChess.Network.Messages;

public struct Vector2Data
{
    public float X;
    public float Y;

    public Vector2Data(float x, float y)
    {
        X = x;
        Y = y;
    }

    public static implicit operator Vector2(Vector2Data v) => new Vector2(v.X, v.Y);
    public static implicit operator Vector2Data(Vector2 v) => new Vector2Data(v.X, v.Y);
}
