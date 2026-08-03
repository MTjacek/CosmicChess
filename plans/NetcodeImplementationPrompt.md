# Implementation Prompt — CosmicChess Basic Netcode

You are implementing the first networked multiplayer pass for CosmicChess. The tabletop game is complete and working in local hotseat mode. Add C# TCP socket networking so two executables on different networks can share the same game state, with one executable acting as the server authority.

## Context Files

Read these before writing code:

- `CosmicChess/Gameplay/Piece.cs` — piece model.
- `CosmicChess/Gameplay/Player.cs` — player model.
- `CosmicChess/Gameplay/TurnController.cs` — authoritative turn simulation.
- `CosmicChess/Gameplay/TurnPhase.cs` — turn phase enum.
- `CosmicChess/Gameplay/Board.cs` — board bounds and helpers.
- `CosmicChess/Game1.cs` — rendering, input, and local game setup.
- `CosmicChess/Program.cs` — entry point.
- `CosmicChess/CosmicChess.csproj` — project file.
- `plans/NetcodeImplementationPlan.md` — this work is based on that plan.

## Requirements

### 1. Stable piece IDs

- Add an `int Id` property to `Piece`.
- In `Game1.CreatePiecesForPlayer`, assign deterministic IDs:
  - Player 0 pieces: IDs 0–3.
  - Player 1 pieces: IDs 4–7.
- `Piece` constructor must accept an optional `int id` parameter; if omitted, generate a static incrementing counter for local mode backward compatibility.

### 2. Serialization DTOs

Create folder `CosmicChess/Network/Messages/` and add the following plain C# classes/records. Use `System.Text.Json` attributes only if needed. Keep MonoGame types out of DTOs by using the helper structs below.

- `Vector2Data { float X; float Y; }` with implicit conversions to/from `Microsoft.Xna.Framework.Vector2`.
- `ColorData { byte R; byte G; byte B; }` with implicit conversions to/from `Microsoft.Xna.Framework.Color`.
- `PieceSnapshot { int Id; int OwnerId; PieceType Type; Vector2Data Position; bool IsSlain; bool Subjugated; int? SubjugatedByPieceId; }`
- `PlayerSnapshot { int Id; ColorData Color; string Name; bool HasSpearmanMovementBuff; bool HasTerritoryRadiusBuff; bool HasKingMovementBuff; }`
- `GameSnapshot { int Tick; TurnPhase Phase; int ActivePlayerId; List<PieceSnapshot> Pieces; List<PlayerSnapshot> Players; int? WinnerPlayerId; }`
- `NetMessage { string Type; object Payload; }` — optional envelope; you may also serialize typed messages directly and read `Type` from a discriminator property.

Add a `CommandMessages.cs` file with command DTOs:

- `SelectPieceCommand { int PieceId; }`
- `SetAimCommand { Vector2Data Target; }`
- `CommitAimCommand { }`
- `CancelCommand { }`
- `RequestRematchCommand { }`

### 3. Message framing layer

Create `CosmicChess/Network/MessageConnection.cs`.

- Wrap a `System.Net.Sockets.TcpClient`.
- Implement `SendAsync<T>(T message, CancellationToken)` using this wire format:
  - Serialize the message to UTF-8 JSON.
  - Prefix the payload with a 4-byte little-endian length.
  - Write the length then the payload to the network stream.
- Implement an async receive loop `ReceiveLoopAsync(Func<string, Task> onMessage, Func<Exception, Task> onError, CancellationToken)` that:
  - Reads 4 bytes for length.
  - Reads exactly that many bytes for the JSON payload.
  - Invokes `onMessage` with the JSON string.
- Add `Disconnect()` and `IsConnected` helpers.

### 4. Server (host)

Create `CosmicChess/Network/NetworkServer.cs`.

- Start a `TcpListener` on a configurable port (default `55444`).
- Accept exactly one client. The host is `PlayerId = 0`; the connected client is `PlayerId = 1`.
- Expose an event `Action<GameSnapshot> SnapshotReady` that `Game1` can subscribe to so the host renders the same state it sends out.
- Expose `void BroadcastSnapshot(GameSnapshot snapshot)`.
- On client connect, send the current `GameSnapshot` immediately.
- Handle incoming command messages from the client:
  - Deserialize by inspecting a `Type` property or use a small typed dispatch.
  - Validate that the command sender is the active player and that the command is legal for the current phase.
  - Apply the command through a callback interface `INetworkCommandHandler` (or expose events `Action<...>` on `NetworkServer`) so `Game1`/`TurnController` performs the mutation.
- Ignore invalid commands silently; optionally log to `Debug.WriteLine`.

### 5. Client

Create `CosmicChess/Network/NetworkClient.cs`.

- Connect to a configurable host IP and port.
- Expose `int LocalPlayerId { get; }` (set to `1` after handshake; the server tells the client its ID in the first snapshot).
- Expose an event `Action<GameSnapshot> SnapshotReceived`.
- Expose an event `Action Disconnected`.
- Provide typed send methods:
  - `SendSelectPiece(int pieceId)`
  - `SendSetAim(Vector2 target)`
  - `SendCommitAim()`
  - `SendCancel()`
  - `SendRequestRematch()`
- Run a background receive loop that parses incoming JSON into `GameSnapshot` and raises `SnapshotReceived`.

### 6. Snapshot factory on TurnController

Add to `TurnController`:

```csharp
public GameSnapshot BuildSnapshot(int tick)
```

Build the snapshot from current players, pieces, active player ID, phase, and winner. Use the deterministic piece IDs.

Add:

```csharp
public void ApplySnapshot(GameSnapshot snapshot)
```

This method must:

- Ensure players and pieces exist matching the snapshot IDs (create if missing).
- Update piece `Position`, `IsSlain`, `Subjugated`, `SubjugatedBy`, `Selected`, and `MoveState` from the snapshot.
- Update player buff flags from the snapshot.
- Set `ActivePlayer`, `Phase`, and `Winner`.
- Raise the existing events (`PieceMoved`, `PieceSlain`, `BuffGained`, `PlayerDefeated`, `TurnStarted`) only when the snapshot indicates a change compared to the current state, so `Game1` still animates moves and shows banners.

### 7. Game1 refactor

Introduce `NetworkMode { Local, Host, Client }` in a new file `CosmicChess/Network/NetworkMode.cs`.

Change `Game1` constructor to `public Game1(NetworkMode mode, string hostOrPort = null, int port = 55444)`.

In `LoadContent`:

- For `Local` mode: keep existing setup (`CreatePiecesForPlayer`, `StartGame`).
- For `Host` mode:
  - Run local setup first.
  - Start `NetworkServer`.
  - Subscribe `NetworkServer.SnapshotReady` to apply the snapshot locally and broadcast it.
- For `Client` mode:
  - Create an empty `Board`, `Player[]`, and `TurnController`.
  - Start `NetworkClient` and subscribe to `SnapshotReceived` to call `_turn.ApplySnapshot`.

In `Update`:

- When `NetworkMode.Client`, do not run local simulation. Only apply snapshots from `NetworkClient`.
- When `NetworkMode.Host`, the host is the authority. Route input through the same methods, but before mutating `_turn`, send a snapshot broadcast after the mutation.
- Gate input by active player ownership:
  - Host: allow input only when `ActivePlayer.Id == 0`.
  - Client: allow input only when `ActivePlayer.Id == LocalPlayerId`.
  - Local: always allow input.
- Replace direct `_turn.TrySelectPiece`, `_turn.SetAim`, `_turn.CommitAim`, `_turn.Cancel` calls with helper methods that, in networked modes, send the corresponding command to the server. On the host, you may call the local `TurnController` directly and then broadcast; on the client, send the command and wait for the snapshot.

Keep local animations working:

- When a snapshot changes a piece’s position, call `OnPieceMoved(piece, oldPosition)` so the existing `AnimChannel` movement animation plays.
- When a snapshot marks a piece slain, call `OnPieceSlain(piece)`.
- When a snapshot changes active player, call `OnTurnStarted(activePlayer)`.

### 8. Program.cs launch modes

Parse command-line arguments:

| Args | Mode |
|------|------|
| none | `NetworkMode.Local` |
| `host [port]` | `NetworkMode.Host` |
| `client <ip> [port]` | `NetworkMode.Client` |

Example usage:

```powershell
.\CosmicChess.exe host 55444
.\CosmicChess.exe client 127.0.0.1 55444
```

### 9. Connection status UI

Add a small overlay in `Game1.Draw` showing:

- Current mode (Local / Host / Client).
- Network status text (`Listening...`, `Connected`, `Disconnected`).
- Local player name and color.
- Active player name.

Place it in the top-right or bottom-left corner so it does not hide the banner.

### 10. Error handling

- If the client cannot connect, show `Connection failed — check host IP/port` in the UI and allow `Esc` to quit.
- If the connection drops during play, show `Disconnected — Esc to quit`.
- Do not crash on socket errors; log to `Debug.WriteLine`.

## Constraints

- Do not change the core rules in `TurnController`. Only add snapshot build/apply and events as needed.
- Keep the existing local hotseat mode fully functional.
- Use only `System.Net.Sockets` and `System.Text.Json` for networking; no external NuGet packages.
- Do not introduce threading inside MonoGame’s main loop beyond the background receive loop in `MessageConnection`/`NetworkClient`/`NetworkServer`.
- All snapshot application must happen on the main thread (use a concurrent queue or `ConcurrentBag` to move messages from the receive thread to `Game1.Update`).

## Acceptance Criteria

- [ ] `CosmicChess.exe host 55444` starts a host.
- [ ] `CosmicChess.exe client 127.0.0.1 55444` connects and mirrors the game state.
- [ ] Host and client each control one player and cannot act during the opponent’s turn.
- [ ] Moves, subjugation, slaying, buffs, win condition, and rematch stay synchronized.
- [ ] Local mode (`CosmicChess.exe` with no args) still works as before.
- [ ] Disconnect shows a clear UI message.

## Notes

- `Piece.SubjugatedBy` is a `Piece` reference; when applying a snapshot, resolve it by looking up the piece with `SubjugatedByPieceId`.
- `TurnController` events currently fire during normal mutation. In `ApplySnapshot`, only fire events when state actually changes to avoid re-triggering finished animations.
- For the first pass, do not implement prediction or rollback. Accept a small latency between input and response on the client.
