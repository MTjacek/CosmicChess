# CosmicChess — Gameplay Implementation Design

Concrete design for turn logic, piece model, and buff system for the CosmicChess MonoGame prototype. This document is intentionally code-free and targets the next implementation pass.

---

## 1. File/Class Layout

All new gameplay code lives under `CosmicChess/Gameplay/`. Existing animation primitives stay in `CosmicChess/Animation/`.

| File | Purpose |
|------|---------|
| `CosmicChess/Gameplay/PieceType.cs` | Enum identifying a piece's role: `King`, `SpearmanLeft`, `SpearmanMiddle`, `SpearmanRight`. |
| `CosmicChess/Gameplay/Piece.cs` | Existing class extended with `PieceType`, `TerritoryRadius`, `IsSlain`, `MoveState`, and derived stat helpers. |
| `CosmicChess/Gameplay/BuffType.cs` | Enum for the three permanent buffs: `SpearmanMovement`, `TerritoryRadius`, `KingMovement`. |
| `CosmicChess/Gameplay/Player.cs` | Owner id, color, piece list, three buff booleans, helper accessors. |
| `CosmicChess/Gameplay/Board.cs` | Bounds rectangle, clamping helper, board-relative spawn helpers. |
| `CosmicChess/Gameplay/TurnPhase.cs` | Enum for the global turn state machine phases. |
| `CosmicChess/Gameplay/TurnController.cs` | Drives the turn state machine, handles input routing, resolves subjugation/slaying/win. |
| `CosmicChess/Gameplay/GameConstants.cs` | Static constants for radii, durations, colors. |

`Game1` remains the rendering/input root but delegates gameplay state to `TurnController`. `MoveState.cs` is preserved for per-piece animation/selection state only.

---

## 2. Public API Surface

### `PieceType`

```csharp
public enum PieceType
{
    King,
    SpearmanLeft,
    SpearmanMiddle,
    SpearmanRight
}
```

### `MoveState` (existing, redefined)

```csharp
public enum MoveState
{
    Idle,       // piece is stationary
    Aiming,     // piece selected, aim cursor active
    Moving      // committed move is animating
}
```

### `Piece`

```csharp
public class Piece
{
    public Vector2 Position { get; set; }
    public Color OwnerColor { get; set; }
    public float PieceRadius { get; set; } = 12f;
    public bool Selected { get; set; }
    public bool Subjugated { get; set; }

    // new
    public PieceType Type { get; set; }
    public Player Owner { get; set; }           // back-reference
    public bool IsSlain { get; set; }
    public MoveState MoveState { get; set; } = MoveState.Idle;

    // derived stat readers; use constants + owner buffs
    public float BaseMovementRadius { get; }
    public float ExtensionRadius { get; }
    public float EffectiveMovementRadius { get; }
    public float TerritoryRadius { get; }

    public bool IsSpearman => Type != PieceType.King;
    public bool IsKing => Type == PieceType.King;
    public bool CanMove => !IsSlain && !Subjugated;

    public Piece(Player owner, PieceType type, Vector2 position);
}
```

**Breaking changes relative to `Game1`:**

- `MovementRadius` is replaced by `EffectiveMovementRadius` (and `BaseMovementRadius` for tooltips/debug).
- `TerritoryRadius` is new; render code must draw it.
- `Subjugated` is now set/reset only by `TurnController` during resolution.
- `OwnerColor` is still used by `Game1`, but `Owner.Color` is the authoritative source.

### `BuffType`

```csharp
public enum BuffType
{
    SpearmanMovement,   // granted when a SpearmanLeft is slain
    TerritoryRadius,    // granted when a SpearmanMiddle is slain
    KingMovement        // granted when a SpearmanRight is slain
}
```

### `Player`

```csharp
public class Player
{
    public int Id { get; }
    public Color Color { get; }
    public IReadOnlyList<Piece> Pieces => _pieces;
    public Piece King => _pieces.First(p => p.IsKing);

    // buff flags are permanent once set
    public bool HasSpearmanMovementBuff { get; set; }
    public bool HasTerritoryRadiusBuff { get; set; }
    public bool HasKingMovementBuff { get; set; }

    public bool HasBuff(BuffType type);
    public void SetBuff(BuffType type);

    public bool IsAlive => !King.IsSlain;
    public IEnumerable<Piece> LivingPieces => _pieces.Where(p => !p.IsSlain);
    public IEnumerable<Piece> LivingSpearmen => LivingPieces.Where(p => p.IsSpearman);

    public Player(int id, Color color);
    public void AddPiece(Piece piece);
}
```

### `Board`

```csharp
public class Board
{
    public Rectangle Bounds { get; }

    public Board(Rectangle bounds);

    // clamps a position so the piece stays fully inside Bounds
    public Vector2 ClampPosition(Vector2 position, float pieceRadius);

    // helper for initial setup
    public Vector2 RelativePosition(float xFraction, float yFraction);
}
```

### `TurnPhase`

```csharp
public enum TurnPhase
{
    Select,
    AimBase,
    CommitBase,
    AimExtension,
    CommitExtension,
    ResolveSubjugation,
    KingExecution,
    WinCheck,
    SwapPlayer
}
```

### `TurnController`

```csharp
public class TurnController
{
    public Player ActivePlayer { get; private set; }
    public Player Opponent { get; }
    public TurnPhase CurrentPhase { get; private set; }
    public Piece SelectedPiece { get; private set; }
    public Piece MovingPiece { get; private set; }
    public Player Winner { get; private set; }

    // input helpers
    public Vector2 AimBaseTarget { get; }
    public Vector2 AimExtensionTarget { get; }
    public bool IsAiming => CurrentPhase is TurnPhase.AimBase or TurnPhase.AimExtension;

    // animation hooks
    public event Action<Piece, Vector2, Vector2> PieceMoveStarted;
    public event Action<Piece> PieceSubjugated;
    public event Action<Piece> PieceFreed;
    public event Action<Piece> PieceSlain;
    public event Action<Player> KingExecuted;
    public event Action<Player> PlayerWon;
    public event Action<Player> TurnStarted;

    public TurnController(Player p1, Player p2, Board board);

    public void Update(GameTime gameTime, MouseState current, MouseState previous);

    public bool TrySelectPiece(Piece piece);
    public void Cancel();
    public void ResetGame();

    // internal phase handlers; public so Game1 can query state if needed
    public bool IsValidSelection(Piece piece);
    public float GetMovementRadiusForCurrentStep();
}
```

### `GameConstants`

```csharp
public static class GameConstants
{
    public const float KingBaseMovementRadius = 120f;
    public const float SpearmanBaseMovementRadius = 140f;
    public const float MovementExtensionRadius = 80f;

    public const float KingTerritoryRadius = 90f;
    public const float SpearmanTerritoryRadius = 70f;
    public const float TerritoryBuffMultiplier = 1.4f;

    public const float PieceRadius = 12f;

    public const float MoveAnimationDuration = 0.5f;
    public const float SlayAnimationDuration = 0.35f;
    public const float SubjugationFlashDuration = 0.25f;
}
```

---

## 3. Turn State Machine

```mermaid
stateDiagram-v2
    [*] --> Select : game start / turn begin
    Select --> AimBase : valid piece selected
    AimBase --> CommitBase : mouse released
    CommitBase --> AimExtension : piece has movement buff
    CommitBase --> ResolveSubjugation : no movement buff
    AimExtension --> CommitExtension : mouse released
    CommitExtension --> ResolveSubjugation
    ResolveSubjugation --> KingExecution : moved piece is King
    ResolveSubjugation --> WinCheck : moved piece is not King
    KingExecution --> WinCheck
    WinCheck --> SwapPlayer : no winner
    WinCheck --> [*] : winner declared
    SwapPlayer --> Select
```

### Phase descriptions and input handling

| Phase | Responsibility | Input |
|-------|---------------|-------|
| `Select` | Let the active player pick one of their own, living, unsubjugated pieces. | Left-click on a selectable piece advances to `AimBase`. Clicking empty space or an invalid piece does nothing. Esc cancels nothing (no selection). |
| `AimBase` | Rotate a directional indicator. The piece will land exactly its base movement radius away, unless clamped by the board edge. | Mouse position relative to the piece defines the angle. Left-button release commits. Esc returns to `Select` and clears selection. |
| `CommitBase` | Start the movement animation to the clamped base target. | Non-interactive animation phase. Auto-advances when animation completes. |
| `AimExtension` | If the selected piece has a movement buff, choose an additional angle and distance (up to extension radius). | Same as `AimBase`. Left release commits extension. Esc cancels the extension and advances directly to `ResolveSubjugation` from the base target. |
| `CommitExtension` | Animate the extension move. | Non-interactive. Auto-advances. |
| `ResolveSubjugation` | Recalculate all subjugation relationships based on new positions. | Non-interactive. May trigger lock/free animations. Auto-advances. |
| `KingExecution` | If the moved piece is a King, slay every currently subjugated piece. | Non-interactive. May trigger slay animations. Auto-advances. |
| `WinCheck` | If any King is slain, declare the opposing player the winner. | Non-interactive. If winner, game ends. Else advances. |
| `SwapPlayer` | Toggle active player, reset selection, start next turn. | Non-interactive. Emits `TurnStarted`. |

### Per-phase input handling pseudocode

```csharp
Update(gameTime, currentMouse, previousMouse)
{
    _animationController.Update(gameTime);

    switch (CurrentPhase)
    {
        case Select:
            if (LeftPressed(currentMouse, previousMouse))
            {
                Piece clicked = HitTestLiving(mousePosition);
                if (clicked != null && IsValidSelection(clicked))
                    TransitionTo(AimBase, clicked);
            }
            break;

        case AimBase:
            UpdateAim(SelectedPiece, GetBaseRadius(SelectedPiece));
            if (LeftReleased(currentMouse, previousMouse))
                TransitionTo(CommitBase);
            if (EscPressed(...))
                TransitionTo(Select);
            break;

        case CommitBase:
            if (MoveAnimationDone)
            {
                if (ShouldUseExtension(SelectedPiece))
                    TransitionTo(AimExtension);
                else
                    TransitionTo(ResolveSubjugation);
            }
            break;

        case AimExtension:
            UpdateAim(SelectedPiece, GetExtensionRadius(SelectedPiece));
            if (LeftReleased(currentMouse, previousMouse))
                TransitionTo(CommitExtension);
            if (EscPressed(...))
                TransitionTo(ResolveSubjugation);
            break;

        case CommitExtension:
            if (MoveAnimationDone)
                TransitionTo(ResolveSubjugation);
            break;

        case ResolveSubjugation:
            ResolveSubjugation();
            if (MovingPiece.IsKing)
                TransitionTo(KingExecution);
            else
                TransitionTo(WinCheck);
            break;

        case KingExecution:
            ExecuteKingSlaying();
            TransitionTo(WinCheck);
            break;

        case WinCheck:
            Winner = CheckWinCondition();
            if (Winner != null)
                OnPlayerWon(Winner);
            else
                TransitionTo(SwapPlayer);
            break;

        case SwapPlayer:
            ActivePlayer = OpponentOf(ActivePlayer);
            ClearSelection();
            OnTurnStarted(ActivePlayer);
            CurrentPhase = Select;
            break;
    }
}
```

---

## 4. Piece Model

### `PieceType` semantics

- `King` — 1 per player. Triggers execution after moving. Does **not** gain the Spearman movement buff.
- `SpearmanLeft` — slaying grants `SpearmanMovement` buff to the **opponent**.
- `SpearmanMiddle` — slaying grants `TerritoryRadius` buff to the **opponent**.
- `SpearmanRight` — slaying grants `KingMovement` buff to the **opponent**.

### Derived stats

| Stat | Base | Buffed condition | Formula |
|------|------|------------------|---------|
| King movement radius | `GameConstants.KingBaseMovementRadius` | `Owner.HasKingMovementBuff` | base + extension |
| Spearman movement radius | `GameConstants.SpearmanBaseMovementRadius` | `Owner.HasSpearmanMovementBuff` | base + extension |
| Territory radius | `KingTerritoryRadius` or `SpearmanTerritoryRadius` | `Owner.HasTerritoryRadiusBuff` | base * `TerritoryBuffMultiplier` |
| Piece radius | `GameConstants.PieceRadius` | never | constant |

```csharp
public float EffectiveMovementRadius =>
    IsKing
        ? BaseMovementRadius + (Owner.HasKingMovementBuff ? ExtensionRadius : 0f)
        : BaseMovementRadius + (Owner.HasSpearmanMovementBuff ? ExtensionRadius : 0f);
```

### Slain state

- `IsSlain == true` removes the piece from simulation and rendering.
- Slain pieces cannot be selected, subjugated, or counted for subjugation/territory.
- `Piece.CanMove` returns false when slain or subjugated.

---

## 5. Player Model

Each player owns exactly 4 pieces:

```csharp
var king = new Piece(player, PieceType.King, board.RelativePosition(0.5f, 0.15f));
var left = new Piece(player, PieceType.SpearmanLeft, board.RelativePosition(0.2f, 0.05f));
var middle = new Piece(player, PieceType.SpearmanMiddle, board.RelativePosition(0.5f, 0.05f));
var right = new Piece(player, PieceType.SpearmanRight, board.RelativePosition(0.8f, 0.05f));
```

Buff booleans are permanent once set. `HasBuff(BuffType)` maps each `BuffType` to the correct boolean. `SetBuff(BuffType)` sets it.

Helper methods filter slain state:

- `LivingPieces`
- `LivingSpearmen`
- `IsAlive`

---

## 6. Board Model

`Board` owns the playable rectangle. Positions are clamped such that the entire piece disc remains inside bounds:

```csharp
public Vector2 ClampPosition(Vector2 position, float pieceRadius)
{
    float minX = Bounds.Left + pieceRadius;
    float maxX = Bounds.Right - pieceRadius;
    float minY = Bounds.Top + pieceRadius;
    float maxY = Bounds.Bottom - pieceRadius;

    return new Vector2(
        MathHelper.Clamp(position.X, minX, maxX),
        MathHelper.Clamp(position.Y, minY, maxY));
}
```

Initial spawn positions are expressed as fractions of `Bounds.Width/Height` to keep setup resolution-independent.

---

## 7. Buff Model

### Buff enum to source piece

| Buff | Source piece slain | Recipient | Effect |
|------|--------------------|-----------|--------|
| `SpearmanMovement` | `SpearmanLeft` | Opponent of slain piece's owner | All surviving allied Spearmen add extension radius to movement. |
| `TerritoryRadius` | `SpearmanMiddle` | Opponent of slain piece's owner | All surviving allied pieces multiply territory radius. |
| `KingMovement` | `SpearmanRight` | Opponent of slain piece's owner | King adds extension radius to movement. |

### Application/removal rules

- Buffs are **applied at slaying time** by `TurnController.ExecuteKingSlaying()` or any future slaying path.
- Buffs are **never removed**.
- Buff application happens **after** the slain piece is removed from the board.
- The buff recipient is the player who did **not** own the slain piece.

### Helper mapping

```csharp
public static BuffType BuffFromSpearmanType(PieceType type) => type switch
{
    PieceType.SpearmanLeft => BuffType.SpearmanMovement,
    PieceType.SpearmanMiddle => BuffType.TerritoryRadius,
    PieceType.SpearmanRight => BuffType.KingMovement,
    _ => throw new ArgumentException()
};
```

---

## 8. Subjugation / Slaying / King Execution Algorithm

### 8.1 Subjugation resolution

Run after the active piece's movement animation completes (post-extension, if any).

```
ResolveSubjugation(activePlayer, opponent)
{
    // 1. Free any opponent pieces that were subjugated by us but are now outside our territory.
    foreach enemy in opponent.LivingPieces where enemy.Subjugated
    {
        bool stillInsideAnyFriendlyTerritory = activePlayer.LivingPieces
            .Any(friendly => Distance(enemy.Position, friendly.Position) <= friendly.TerritoryRadius);

        if (!stillInsideAnyFriendlyTerritory)
        {
            enemy.Subjugated = false;
            OnPieceFreed(enemy);
        }
    }

    // 2. Lock any opponent pieces inside any friendly territory.
    foreach enemy in opponent.LivingPieces where !enemy.Subjugated
    {
        bool insideAnyFriendlyTerritory = activePlayer.LivingPieces
            .Any(friendly => Distance(enemy.Position, friendly.Position) <= friendly.TerritoryRadius);

        if (insideAnyFriendlyTerritory)
        {
            enemy.Subjugated = true;
            OnPieceSubjugated(enemy);
        }
    }

    // 3. Subjugation chain rule: if a subjugator becomes subjugated, its victims are freed.
    //    In this design subjugation is per-piece and only the active player can newly subjugate,
    //    so we only need to clear victims of newly-subjugated friendly pieces. Since friendly
    //    pieces cannot be subjugated by the opponent during our own resolution, this step is a
    //    no-op for the active player's pieces, but kept explicit for symmetry.
    foreach friendly in activePlayer.LivingPieces where friendly.Subjugated
    {
        foreach victim in opponent.LivingPieces where victim.Subjugated && victim was subjugated by friendly
        {
            victim.Subjugated = false;
            OnPieceFreed(victim);
        }
    }
}
```

**Subjugation relationship tracking:** To support "victim freed if subjugator becomes subjugated", `Piece` stores an optional `SubjugatedBy` reference. When a piece is locked, set `SubjugatedBy = lockingPiece`. When freed, set it to `null`.

### 8.2 King execution

Run only if `MovingPiece.IsKing` after subjugation resolution.

```
ExecuteKingSlaying(activePlayer, opponent)
{
    List<Piece> targets = opponent.LivingPieces.Where(p => p.Subjugated).ToList();

    foreach target in targets
    {
        target.IsSlain = true;
        target.Subjugated = false;
        target.SubjugatedBy = null;
        OnPieceSlain(target);

        if (target.IsSpearman)
        {
            BuffType buff = BuffFromSpearmanType(target.Type);
            activePlayer.SetBuff(buff);
        }
    }
}
```

A King can move into enemy territory and be subjugated before execution resolves; this is acceptable per the design reference.

### 8.3 Win check

```
Player CheckWinCondition(p1, p2)
{
    if (!p1.IsAlive) return p2;
    if (!p2.IsAlive) return p1;
    return null;
}
```

Win check runs after every King execution. If no King moved, no slaying occurs and the win check is still valid but will normally return `null`.

---

## 9. Gameplay ↔ Animation Hook Table

`TurnController` raises events. `Game1` listens and starts animations using existing primitives in `CosmicChess/Animation/`.

| Gameplay event | Event args | Suggested animation / effect | Primitives used |
|----------------|-----------|------------------------------|-----------------|
| `PieceMoveStarted` | piece, from, to | Interpolate `piece.Position` from `from` to `to`; draw trail. | `AnimChannel` with `Easing.EaseOutQuad`, `Effects.DrawTrail` |
| `PieceSubjugated` | piece | Brief flash/shrink-lock effect on the piece; pulsing territory ring around subjugator. | `AnimHelpers.LerpColor`, `Effects.DrawCircle`, small `AnimChannel` |
| `PieceFreed` | piece | Brief expand/unlock flash; restore full color. | `Effects.DrawFilledCircle`, `AnimHelpers.LerpColor` |
| `PieceSlain` | piece | Shrink to zero + desaturate; remove from rendering. | `AnimChannel` with `Easing.EaseInQuad`, `Effects.DrawFilledCircle` scaled by channel value |
| `KingExecuted` | king | Radial execution wave from the King across its territory radius; slain pieces trigger `PieceSlain`. | `Effects.DrawCircle` expanding ring, `Easing.EaseOutQuad` |
| `PlayerWon` | winner | Game-over overlay with winner color; pieces freeze. | N/A — UI overlay |
| `TurnStarted` | activePlayer | Turn banner update; subtle pulse on active player's pieces. | `AnimHelpers.Pulse` in `Draw` |

`Game1` should maintain an `AnimChannel` per piece for movement and a small dictionary/list of transient effects (e.g., slay shrink, lock flash). The existing `_moveChannel` pattern in `Game1` generalizes to a `Dictionary<Piece, AnimChannel>`.

---

## 10. Rendering Notes for Game1

### 10.1 Turn banner

- Draw a top-center banner showing the active player's color and turn phase.
- Example text: `"Player 1 — Select"`, `"Player 1 — Aim Base"`, `"Player 2 — Aim Extension"`.
- Use a safe area that does not overlap pieces at the board edges.

### 10.2 Buff panel

- Draw a side panel listing both players and their active buffs.
- Use small colored icons or text labels: `Spear+`, `Territory+`, `King+`.
- Gray out inactive buffs.

### 10.3 Selected piece visuals

- Draw a dashed movement ring at `EffectiveMovementRadius` (pulsing with `AnimHelpers.Pulse`).
- Draw a thin aim line from the piece to the current aim target with alpha based on normalized distance.
- Draw a filled circle at the aim target.
- Draw a white selection ring around the selected piece.
- When `AimExtension`, draw a second dashed ring at the extension distance from the base target.

### 10.4 Subjugated pieces

- Render piece color desaturated/grayed using `AnimHelpers.LerpColor(OwnerColor, Color.Gray, 0.55f)`.
- Optionally draw a small lock icon or cross over the piece.
- Subjugated pieces still render their territory ring at reduced opacity so players can see why they are locked.

### 10.5 Game-over overlay

- When `TurnController.Winner != null`, dim the board and display `Player N Wins!`.
- Provide on-screen prompts for rematch (`R`) or quit (`Esc`).
- Do not process gameplay input while overlay is active.

### 10.6 Layer order

1. Board background.
2. Territory rings for all living pieces (subdued opacity).
3. Movement/aim guides for selected piece.
4. Trail effects for moving piece.
5. Living piece bodies.
6. Subjugation/lock overlays.
7. UI: banner, buff panel, game-over overlay.

---

## 11. Explicit Non-Goals for This Implementation Pass

The following are intentionally out of scope so the first playable milestone stays focused:

- **Networking / multiplayer** — local hotseat only.
- **AI opponents** — no computer player.
- **Menus and screen management** — keep everything in `Game1`; a separate menu pass can follow.
- **Audio / sound effects** — silence is acceptable.
- **Persistent save/load or replay** — no serialization.
- **Advanced piece types beyond King + 3 Spearmen**.
- **Undo / move history**.
- **Fancy shaders or sprite assets** — continue rendering with primitives (`_pixel`, `Effects`).
- **Touch or gamepad input** — mouse and keyboard only.
- **Rules customization or difficulty settings**.

---

## 12. Open Questions for Implementation

1. Should the King be allowed to execute if it was itself subjugated during its own move? The reference implies yes, because subjugation resolves first and execution follows. Keep this behavior unless play-testing says otherwise.
2. Should movement be blocked by other pieces (collision)? Reference says continuous plane and exact-radius placement; treat pieces as non-colliding for this pass.
3. How should the extension step be visualized — as a second full radius from the base target or as a continuation ring? Recommend drawing a second dashed ring centered at the base target with radius `ExtensionRadius`.
