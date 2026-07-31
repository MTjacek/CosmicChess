using System;
using Microsoft.Xna.Framework;

namespace CosmicChess.Animation;

public sealed class AnimChannel
{
    public float Value { get; private set; }
    public bool IsDone { get; private set; }

    private float _duration;
    private float _elapsed;
    private Func<float, float> _ease = static t => t;

    public void Start(float duration, Func<float, float> ease)
    {
        _duration = Math.Max(duration, 0f);
        _elapsed = 0f;
        _ease = ease ?? (static t => t);
        Value = 0f;
        IsDone = _duration <= 0f;
    }

    public void Update(GameTime gameTime)
    {
        if (IsDone) return;

        _elapsed += (float)gameTime.ElapsedGameTime.TotalSeconds;
        float t = _duration > 0f ? Math.Clamp(_elapsed / _duration, 0f, 1f) : 1f;
        Value = _ease(t);
        IsDone = t >= 1f;
    }

    public void Reset()
    {
        Value = 0f;
        IsDone = false;
        _elapsed = 0f;
        _duration = 0f;
    }
}
