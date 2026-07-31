using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace CosmicChess.Animation;

public static class Effects
{
    private const int CircleSegments = 64;

    public static void DrawCircle(SpriteBatch spriteBatch, Texture2D pixel, Vector2 center, float radius, Color color, float thickness)
    {
        DrawRingInternal(spriteBatch, pixel, center, radius, color, thickness, 0f, dashed: false);
    }

    public static void DrawDashedRing(SpriteBatch spriteBatch, Texture2D pixel, Vector2 center, float radius, Color color, float thickness, float dashCount, float rotationOffset)
    {
        float anglePerDash = MathF.Tau / dashCount;
        float gapAngle = anglePerDash * 0.35f;
        for (int i = 0; i < dashCount; i++)
        {
            float startAngle = rotationOffset + i * anglePerDash;
            DrawRingInternal(spriteBatch, pixel, center, radius, color, thickness, startAngle, dashed: true, segmentAngle: anglePerDash - gapAngle);
        }
    }

    public static void DrawLine(SpriteBatch spriteBatch, Texture2D pixel, Vector2 from, Vector2 to, Color color, float thickness)
    {
        Vector2 delta = to - from;
        float length = delta.Length();
        if (length <= 0f) return;

        float rotation = MathF.Atan2(delta.Y, delta.X);
        spriteBatch.Draw(
            pixel,
            from,
            null,
            color,
            rotation,
            Vector2.Zero,
            new Vector2(length, thickness),
            SpriteEffects.None,
            0f);
    }

    public static void DrawFilledCircle(SpriteBatch spriteBatch, Texture2D pixel, Vector2 center, float radius, Color color)
    {
        float step = MathF.Max(1f, radius / 32f);
        int rings = (int)MathF.Ceiling(radius / step);
        for (int i = rings; i >= 0; i--)
        {
            float r = i * step;
            float alpha = i == 0 ? 1f : 0.15f;
            DrawCircle(spriteBatch, pixel, center, r, color * alpha, step);
        }
    }

    public static void DrawTrail(SpriteBatch spriteBatch, Texture2D pixel, IReadOnlyList<Vector2> positions, Color color, float baseSize)
    {
        int count = positions.Count;
        if (count < 2) return;

        for (int i = 0; i < count; i++)
        {
            float alpha = i / (count - 1f);
            float size = baseSize * alpha;
            if (size <= 0.5f) continue;
            DrawFilledCircle(spriteBatch, pixel, positions[i], size, color * alpha);
        }
    }

    private static void DrawRingInternal(SpriteBatch spriteBatch, Texture2D pixel, Vector2 center, float radius, Color color, float thickness, float startAngle, bool dashed, float segmentAngle = 0f)
    {
        float totalAngle = dashed ? MathHelper.Clamp(segmentAngle, 0f, MathF.Tau) : MathF.Tau;
        float endAngle = startAngle + totalAngle;
        int segments = Math.Max(2, (int)(CircleSegments * (totalAngle / MathF.Tau)));
        float angleStep = totalAngle / segments;

        for (int i = 0; i < segments; i++)
        {
            float a0 = startAngle + i * angleStep;
            float a1 = startAngle + (i + 1) * angleStep;
            Vector2 p0 = center + new Vector2(MathF.Cos(a0), MathF.Sin(a0)) * radius;
            Vector2 p1 = center + new Vector2(MathF.Cos(a1), MathF.Sin(a1)) * radius;
            DrawLine(spriteBatch, pixel, p0, p1, color, thickness);
        }
    }
}
