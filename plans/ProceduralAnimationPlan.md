# Procedural Animation Plan — CosmicChess MonoGame Prototype

Scope: clean, geometric, lightweight SpriteBatch-only animations for the local hotseat prototype described in [`Idea.md`](../Idea.md) and [`plans/MonoGamePrototypePlan.md`](MonoGamePrototypePlan.md).

---

## 1. Why Procedural?

The prototype has no artist-produced sprites beyond the existing icon. Every visual can be generated at runtime from primitives, keeping the Content pipeline empty and iteration fast. The techniques below rely only on:

- `SpriteBatch` + 1x1 white texture.
- `Texture2D.GetData`/`SetData` only if a small generated circle texture is desired.
- Math: sine easing, linear interpolation, polar coordinates, and simple noise.

No custom shaders, no particles system, no third-party libraries.

---

## 2. Animation Moments by Game Phase

| Phase | Moment | Animation Goal |
|-------|--------|----------------|
| **Menu** | Screen transition | Cross-fade plus slight scale pop on buttons. |
| **Turn start** | Active player banner | Slide in from top, pulse gently while active. |
| **Selection** | Piece selected | Small "breathing" scale ring; deselected pieces dim. |
| **Aim** | Movement circle shown | Dashed ring rotates slowly to indicate aiming mode. |
| **Aim** | Aim line | Line stretches from piece to cursor; opacity ramps with distance. |
| **Commit move** | Piece travels | Smooth ease-out interpolation from start to target. |
| **Commit move** | Trail behind piece | Fading dot history (10-16 positions) during travel. |
| **Subjugation** | Enemy caught in territory | Ripple ring expands outward from subjugating piece. |
| **Subjugation** | Subjugated piece | Piece scale pulses down/up and color desaturates. |
| **King execution** | Slaying flash | Bright radial flash from King; all subjugated pieces shrink to nothing. |
| **Buff granted** | Buff icon appears | Icon scales up with an elastic overshoot, then settles. |
| **Win/Game over** | Winner banner | Text types on/scale in; losing pieces crumble into dots. |

---

## 3. Core Reusable Animation Helpers

A single static helper class keeps animations self-contained and testable.

### 3.1 Easing Functions

```csharp
public static float EaseOutQuad(float t)   => 1 - (1 - t) * (1 - t);
public static float EaseInQuad(float t)    => t * t;
public static float EaseInOutSine(float t) => -(MathF.Cos(MathF.PI * t) - 1) / 2;
public static float ElasticOut(float t)    // overshoot for buff pop
{
    const float c4 = 2f * MathF.PI / 3f;
    return t == 0 ? 0 : t == 1 ? 1 : MathF.Pow(2, -10 * t) * MathF.Sin((t * 10 - 0.75f) * c4) + 1;
}
```

### 3.2 Tween Record

```csharp
public readonly record struct Tween(float From, float To, float Duration, Func<float, float> Ease);
```

### 3.3 Animation Channel

A small object that advances a `0..1` value each frame and applies easing.

```csharp
public sealed class AnimChannel
{
    public float Value { get; private set; }
    public bool IsDone { get; private set; }
    public void Start(float duration, Func<float, float> ease);
    public void Update(GameTime gt);
    public void Reset();
}
```

Useful for every one-shot effect: movement, ripple, flash, buff pop.

### 3.4 Pulsing/Breathing

```csharp
public static float Pulse(float time, float frequency, float min, float max)
    => min + (max - min) * (MathF.Sin(time * frequency) * 0.5f + 0.5f);
```

Drives selected-piece ring, territory ring, subjugated piece shimmer.

---

## 4. Visual Effects Recipes

### 4.1 Dashed Rotating Movement Ring

Draw 12-16 short line segments around the movement radius. Add a time-based rotation offset:

```csharp
float angleOffset = gameTime.TotalGameTime.TotalSeconds * 0.5f;
```

Color: player tint at 70% opacity. Thickness: 2 px.

### 4.2 Aim Line

From selected piece center toward mouse/cursor:

- Clamp length to movement radius `R` (or `R + ΔR` in extension phase).
- Opacity fades toward the tip to feel like a "ghost" trajectory.
- Endpoint marker: small circle at the legal target.

### 4.3 Movement Trail

Keep a ring buffer of the last 12 piece positions during movement. Render each with:

```csharp
float alpha = i / (count - 1f);   // newest = opaque
float size  = baseSize * alpha;
```

Color matches the piece owner. Trail empties when movement ends.

### 4.4 Subjugation Ripple

On subjugation, spawn a ripple with:

- Start radius = 0
- End radius = territory radius `r`
- Duration = 0.35 s
- Ease = EaseOutQuad
- Draw thin ring; alpha fades as radius grows.

Multiple ripples can stack if several enemies are subjugated at once.

### 4.5 Subjugated Piece State

Render subjugated pieces with:

- Desaturated color (e.g., `Color.Lerp(ownerColor, Color.Gray, 0.55f)`).
- Scale pulse: 0.85..1.0 at 3 Hz.
- Small "lock" icon or cross drawn over the piece (optional).

### 4.6 King Execution Flash

When the King moves:

1. Resolve subjugation.
2. Trigger a full-screen radial gradient flash (draw a large centered quad with radial alpha falloff) for ~0.15 s.
3. Simultaneously shrink every subjugated piece to zero over 0.3 s using `EaseInQuad`.
4. Remove pieces once scale reaches zero.

### 4.7 Buff Icon Pop

When a Spearman is slain, the opponent gains a permanent buff. The corresponding buff icon:

- Scales 0 → 1.2 → 1.0 over 0.45 s using `ElasticOut`.
- Briefly glows (color + opacity spike) on gain.

---

## 5. Proposed Code Structure

```text
CosmicChess/
  Animation/
    Easing.cs          -> static easing functions
    AnimChannel.cs     -> tween channel object
    AnimHelpers.cs     -> pulse, lerp color helpers
    Effects.cs         -> procedural drawing: ring, dashed ring, line, trail, flash
  UI/
    TurnBanner.cs      -> slide/pulse animation
    BuffPanel.cs       -> icon pop/glow
  Gameplay/
    PieceAnimator.cs   -> piece-specific state (trail, subjugation pulse, etc.)
    BoardRenderer.cs   -> draws board, rings, aim line
    GameplayScreen.cs  -> owns all visual state, updates animators
```

---

## 6. Open Questions

1. Should the piece movement be purely visual interpolation, or should the game simulation wait for the animation to finish before allowing the next input?
2. Do you want the territory rings to animate only on state changes, or pulse continuously?
3. Should the King execution flash be full-screen or localized to the King?

Resolving these will let us move straight into code in `CosmicChess/Animation/`.
