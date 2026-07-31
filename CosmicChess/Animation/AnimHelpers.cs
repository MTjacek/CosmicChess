using System;
using Microsoft.Xna.Framework;

namespace CosmicChess.Animation;

public static class AnimHelpers
{
    public static float Pulse(float time, float frequency, float min, float max)
    {
        float normalized = (float)Math.Sin(time * frequency) * 0.5f + 0.5f;
        return min + (max - min) * normalized;
    }

    public static Color LerpColor(Color from, Color to, float t)
    {
        t = MathHelper.Clamp(t, 0f, 1f);
        return new Color(
            (int)MathHelper.Lerp(from.R, to.R, t),
            (int)MathHelper.Lerp(from.G, to.G, t),
            (int)MathHelper.Lerp(from.B, to.B, t),
            (int)MathHelper.Lerp(from.A, to.A, t));
    }
}
