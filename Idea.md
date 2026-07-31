# Game Design Document: Continuous Chess Variant
**(Working Title)**

## 1. Core Overview

This game is a turn-based strategy game played on a continuous 2D surface. Unlike traditional chess, there are no discrete tiles or grids. Players take turns selecting and moving one of four pieces, aiming to maneuver around enemy territory zones to subjugate and ultimately slay the opposing King.

## 2. Board & Setup

- **Board**: A bounded 2D rectangular plane.
- **Pieces as Points**: All pieces are mathematically modeled as single 2D points on the plane.
- **Piece Count**: Each player controls 4 pieces (arranged symmetrically at starting positions across the board):
  - 3 Spearmen: Left, Middle, Right
  - 1 King: Positioned at the back line

## 3. Piece Mechanics & Stats

Every piece possesses two primary attributes:

1. **Movement Distance ($R$)**: The exact distance a piece travels during an action.
2. **Territory Radius ($r$)**: A continuous circular area centered on the piece point that represents its zone of influence/control.

```
                  (Movement Circle)
                        .-'""'-.
                     .-'        '-.
                   .'              '.
                  /      Territory   \
                 |       .-----.      |
                 |      /       \     |
                 |     |  Piece  |    |
                 |      \   (*) /     |
                  \      '-----'     /
                   '.              .'
                     '-.        .-'
                        '-....-'
```

### Movement Rules

- **Radial Direction**: To move, a circle of radius $R$ is drawn centered on the piece. The player picks a direction (an angle $0^\circ$ to $360^\circ$), placing the piece at that location.
- **Fixed Distance**: Unless buffed, pieces must move their exact maximum movement distance.
- **Movement Extensions (Buffed Movement)**: If a piece has its corresponding movement buff active, its movement action is split into two sequential sub-movements:
  1. The Base Movement (standard radius $R$).
  2. The Movement Extension (additional radius $\Delta R$).
  
  This allows fine-tuning directional turns during a single action.
- **Boundaries**: Pieces cannot execute moves that place them outside the rectangular board boundary.

## 4. Subjugation & Slaying Mechanics

### Subjugation

- **Trigger**: An enemy piece is instantly subjugated the moment it falls inside an opposing unit's Territory Radius.
- **Effect**: A subjugated piece cannot move or take actions on its owner's turn.
- **Multi-Target**: A single piece can subjugate multiple enemy pieces simultaneously if their points all fall within its Territory Radius.
- **Freedom**: Subjugation is temporary. A piece is freed if:
  - The subjugating unit moves away, leaving the unit outside its territory.
  - The subjugating unit itself becomes subjugated.

### Slaying

- **The King's Execution Rule**: The moment a King executes a move, **ALL** subjugated pieces on the entire board are instantly slain, regardless of which player owns them (or which unit is currently subjugating them).
- **Stationary Rule**: Pieces cannot be dragged. If a unit moves, it leaves subjugated pieces stationary in place.
- **Win Condition**: If a player's King is slain, that player immediately loses the game.

## 5. Universal Spearman Buff System

When a Spearman is slain, it yields a permanent Universal Buff to the opponent.

| Defeated Spearman     | Granted Buff              | Effect                                                                 |
|-----------------------|---------------------------|------------------------------------------------------------------------|
| Left Spearman         | Spearman Movement Buff    | All surviving allied Spearmen gain a secondary movement step (base move + extension step). |
| Middle Spearman       | Territory Radius Buff     | Increases the Territory Radius ($r$) of all surviving allied pieces.   |
| Right Spearman        | King Movement Buff        | Grants the allied King a secondary movement step (base move + extension step). |

**Strategic Note**: Slaying an enemy Spearman reduces their army size, but immediately empowers the remaining enemy pieces. Players must balance aggressive captures against giving their opponent powerful movement and territory advantages.

## 6. Summary of Turn Structure

1. **Select Piece**: Choose 1 unsubjugated piece to move.
2. **Execute Movement**:
   - Rotate the directional indicator around the movement circle radius.
   - If buffed: Perform the Base Move, then adjust angle and perform the Movement Extension.
3. **Resolve Subjugation**: Check all territory radii; update subjugated states instantly.
4. **Resolve King Actions**: If the unit moved was a King, remove all currently subjugated pieces from the board.
5. **Check Win Condition**: If either King is slain, the game ends.
