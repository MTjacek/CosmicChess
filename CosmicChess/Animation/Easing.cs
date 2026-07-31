using System;

namespace CosmicChess.Animation;

public static class Easing
{
    public static float EaseOutQuad(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return 1f - (1f - t) * (1f - t);
    }

    public static float EaseInQuad(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t;
    }

    public static float EaseInOutSine(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return -(MathF.Cos(MathF.PI * t) - 1f) / 2f;
    }

    public static float ElasticOut(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        if (t == 0f) return 0f;
        if (t == 1f) return 1f;
        const float c4 = 2f * MathF.PI / 3f;
        return MathF.Pow(2f, -10f * t) * MathF.Sin((t * 10f - 0.75f) * c4) + 1f;
    }
}
