# Continuous Chess — Two-Player MonoGame Prototype Plan

Loose planning outline for turning the continuous-chess design in [Idea.md](../Idea.md) into a two-player MonoGame prototype, scoped to the existing `CosmicChess` solution.

---

## 1. Foundation

The repo already has a stock MonoGame/.NET skeleton:

- [CosmicChess.csproj](../CosmicChess/CosmicChess.csproj)
- [Game1.cs](../CosmicChess/Game1.cs)
- [Program.cs](../CosmicChess/Program.cs)
- Empty [Content/Content.mgcb](../CosmicChess/Content/Content.mgcb)

For a first prototype, target **local hotseat two-player** on one machine. Networked multiplayer can be layered in later without rewriting the core simulation.

---

## 2. Core Data Model

- **Board** — bounded rectangle; legal positions are clamped inside it.
- **Piece** — `Vector2` position, owner, type (King or Spearman Left/Middle/Right), movement radius `R`, territory radius `r`, and a `subjugated` flag.
- **Player** — owner id, color, pieces, three permanent buff flags.
- **GameState** — active player, selected piece, current turn phase, winner.

---

## 3. Turn Flow

A small state machine drives each turn:

1. **Select** — pick one of your own, unsubjugated pieces.
2. **Aim base move** — rotate a directional indicator around the piece's movement circle.
3. **Commit base move** — place the piece at distance `R`, clamped to the board edge.
4. **Aim extension** — if the piece has a movement buff, rotate the extension indicator.
5. **Commit extension** — move an additional `ΔR`, again clamped.
6. **Resolve subjugation** — every enemy point inside a friendly territory radius becomes subjugated; any previously subjugated enemy now outside is freed.
7. **King execution** — if the moved piece is a King, remove every subjugated piece on the board.
8. **Win check** — if a King is gone, its owner loses.

---

## 4. Rendering

Keep it primitive for the prototype:

- Board rectangle with a subtle background.
- Pieces as colored dots; territory as thin circles.
- Movement circle and aim line for the selected piece.
- Dimmed or pulsed visuals for subjugated pieces.
- Turn banner, active-buff panel, and game-over overlay.

---

## 5. Input

Local hotseat with mouse/keyboard:

- **Mouse** — click to select, drag to aim, release to commit.
- **Keyboard** — rotate with arrow keys/A-D, confirm with Space, cancel with Esc.
- The same input device swaps owners automatically at end of turn.

---

## 6. Buff System

Three permanent booleans per player:

- **Spearman Movement Buff** — surviving Spearmen gain base + extension movement.
- **Territory Radius Buff** — all surviving pieces use a larger `r`.
- **King Movement Buff** — King gains base + extension movement.

The buff is granted to the **opponent** of the player whose Spearman was slain. A side panel shows active buffs per player.

---

## 7. Screen Flow

- **MenuScreen** — start two-player game, rules summary, quit.
- **GameplayScreen** — board, pieces, turn UI.
- **GameOverScreen** — winner, rematch, return to menu.

A lightweight screen manager keeps the structure clean.

---

## 8. Resolved Edge Cases

- Subjugation is **one-way**: moving your own piece into an enemy territory does not freeze your piece; only moving your territory onto an enemy piece subjugates it.
- Subjugated pieces **cannot** be selected for actions.
- Movement is **clamped** to the board boundary rather than rejecting angles.
- King execution resolves after subjugation, so a King move that places it inside an enemy territory could be subjugated before its slaying effect fires.

---

## 9. Prototype Milestones

1. Render board and four pieces per side.
2. Select and move pieces with clamped single-step movement.
3. Implement territory/subjugation resolution.
4. Implement King execution and win condition.
5. Add Spearman buffs and two-step movement.
6. Add menu, turn UI, and game-over flow.
7. Polish input feel, visuals, and audio.
