using Microsoft.Xna.Framework;

namespace CosmicChess.Network.Messages;

public struct ColorData
{
    public byte R;
    public byte G;
    public byte B;

    public ColorData(byte r, byte g, byte b)
    {
        R = r;
        G = g;
        B = b;
    }

    public static implicit operator Color(ColorData c) => new Color(c.R, c.G, c.B);
    public static implicit operator ColorData(Color c) => new ColorData(c.R, c.G, c.B);
}
