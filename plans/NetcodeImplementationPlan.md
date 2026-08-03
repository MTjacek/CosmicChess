# CosmicChess — Basic Netcode Implementation Plan

Plan for adding LAN/WAN multiplayer to the existing MonoGame tabletop build.

## 1. Goal

Two `CosmicChess.exe` instances, running on different machines and networks, share the same game state over TCP using C# sockets. One instance is the **host + server authority**, the other is the **client**. The server owns the simulation; the client sends player commands and renders the world the server sends back.

## 2. High-Level Architecture

```mermaid
flowchart LR
    subgraph ClientA[Client Instance — Player 0]
        A1[Game1 View]
        A2[NetworkClient]
    end
    subgraph Internet[Network — TCP]
        S0[Length-prefixed JSON messages]
    end
    subgraph Host[Host Instance — Server Authority]
        S1[NetworkServer]
        S2[TurnController simulation]
        S3[Game1 View — Player 0]
    end
    ClientA -->|Commands| Internet
    Internet -->|Snapshots| ClientA
    Host S1 <--> S2
    Host S3 <--> S2
```

- Server-authoritative: only the host evaluates moves, subjugation, slaying, and win conditions.
- Client-predicts visually: client sends `Select`, `Aim`, `Commit`, `Cancel`, `Rematch` commands. The server validates, advances the simulation, and broadcasts snapshots.
- Snapshot-driven rendering: clients re-create or sync world state from each snapshot, then replay local animations.
- Deterministic IDs: every piece gets a stable, network-wide ID so snapshots can be applied without reference equality.

## 3. Data Model Changes

### 3.1 Stable piece IDs

Add a unique integer ID to every `Piece`.

- Server assigns IDs 0–7 during setup (0–3 = player 0, 4–7 = player 1, or by player/slot).
- Client receives IDs from the server handshake and recreates pieces with those IDs.
- `Game1` hit tests and selection use `piece.Id` instead of object reference when networking.

### 3.2 Serialization DTOs

Create `CosmicChess/Network/Messages/` with plain data contracts:

| Type | Fields | Purpose |
|------|--------|---------|
| `GameSnapshot` | `int Tick`, `TurnPhase Phase`, `int ActivePlayerId`, `List<PieceSnapshot> Pieces`, `List<PlayerSnapshot> Players`, `int? WinnerPlayerId` | Full world state broadcast after every change. |
| `PieceSnapshot` | `int Id`, `int OwnerId`, `PieceType Type`, `Vector2Data Position`, `bool IsSlain`, `bool Subjugated`, `int? SubjugatedByPieceId` | Per-piece serializable state. |
| `PlayerSnapshot` | `int Id`, `ColorData Color`, `string Name`, `bool SpearBuff`, `bool TerritoryBuff`, `bool KingBuff` | Per-player serializable state. |
| `Vector2Data` | `float X`, `float Y` | JSON-friendly `Vector2`. |
| `ColorData` | `byte R`, `byte G`, `byte B` | JSON-friendly `Color`. |

Keep DTOs separate from simulation classes. `TurnController` and `Game1` stay mostly untouched except for a factory method that builds a snapshot and an apply method that rebuilds state from a snapshot.

## 4. Network Layer

### 4.1 Message framing

Use `System.Net.Sockets.TcpClient` / `TcpListener`. Each message is length-prefixed JSON:

```
| 4-byte little-endian length | UTF-8 JSON payload |
```

Create a `MessageConnection` class wrapping a `TcpClient` with:

- `SendAsync<T>(T message, CancellationToken)` — serializes to JSON, writes length prefix, writes payload.
- `ReceiveLoop<TMessageBase>(Func<JObject, TMessageBase> dispatch, CancellationToken)` — reads length, reads payload, dispatches.
- Automatic reconnect is **out of scope** for the first pass; just show a disconnected banner and allow `Esc` to quit.

### 4.2 Shared message envelope

```csharp
public class NetMessage
{
    public string Type { get; set; }
    public JObject Payload { get; set; }
}
```

Server and client each map `Type` to a handler. Use `System.Text.Json` or `Newtonsoft.Json`. MonoGame DesktopGL projects can reference `System.Text.Json` (included in .NET 9) without extra NuGet packages.

## 5. Server (Host)

### 5.1 Lifecycle

- `NetworkServer` starts a `TcpListener` on a configured port (default `55444`).
- Accepts **one** client connection for 1v1 play.
- On connect: assigns the client `PlayerId = 1` and sends an initial `GameSnapshot`.
- The host player is always `PlayerId = 0`.
- Runs the same `TurnController` used in local mode.

### 5.2 Command handling

Server accepts only these command messages from the client:

| Message | Fields | Server action |
|---------|--------|---------------|
| `SelectPiece` | `int PieceId` | Calls `TurnController.TrySelectPiece` for the active player if valid. |
| `SetAim` | `Vector2Data Target` | Calls `TurnController.SetAim`. |
| `CommitAim` | — | Calls `TurnController.CommitAim`. |
| `Cancel` | — | Calls `TurnController.Cancel`. |
| `RequestRematch` | — | Calls `ResetGame` on the simulation and sends fresh snapshot. |

Server validates:

- The sender is the `ActivePlayer`.
- The selected piece belongs to the sender.
- The phase allows the command.

If invalid, server ignores the command and may send a `CommandRejected` message (optional).

### 5.3 Snapshot broadcast

After every command that changes simulation state, the server:

1. Builds a `GameSnapshot` from `TurnController`.
2. Sends it to the connected client.
3. The host’s own `Game1` also consumes the snapshot so the host and client render the same state.

Broadcast points:

- After `SelectPiece`, `Cancel`, `CommitAim` (phase changes).
- During/after `EndResolve` (animation end on server).
- After `ResetGame` (rematch).

The server’s `Game1` drives the move animation locally; the snapshot includes the final committed position. The client also animates from previous to new position on snapshot arrival.

## 6. Client

### 6.1 Lifecycle

- `NetworkClient` connects to a configured host IP and port.
- On receiving the first `GameSnapshot`, the client rebuilds local `Player[]` and `Board` state.
- Reconnection is out of scope; on disconnect, show `Disconnected — Esc to quit`.

### 6.2 Input gating

In `Game1.Update`:

- If `NetworkClient.LocalPlayerId != _turn.ActivePlayer.Id`, ignore local gameplay input (selection, aim, commit, cancel).
- If it is the local player’s turn, route input through the client:
  - `SelectPiece` command is sent when the local player clicks one of their own pieces.
  - `SetAim` is sent every frame while aiming.
  - `CommitAim` is sent on mouse release.
  - `Cancel` is sent on Esc/right-click.
- Animations are still played locally from snapshot deltas, but the simulation only advances from snapshots.

### 6.3 Snapshot application

On each received `GameSnapshot`:

1. Create or update players and pieces to match the snapshot IDs.
2. Set `TurnController.ActivePlayer`, `Phase`, `Winner` from snapshot.
3. For pieces whose position changed, trigger `OnPieceMoved` locally so the client animates the move.
4. For newly slain or subjugated pieces, trigger the existing visual events.

Keep a small `SnapshotInterpolator` helper that detects position changes and raises the existing `PieceMoved` event with the old position.

## 7. Game1 Refactor

### 7.1 Local vs networked mode

`Game1` already supports local hotseat. Add a `NetworkMode` enum:

```csharp
public enum NetworkMode
{
    Local,
    Host,
    Client
}
```

Constructor: `public Game1(NetworkMode mode, string hostAddress = null, int port = 55444)`.

### 7.2 Extract local simulation setup

Move setup code from `LoadContent` into a `BuildLocalGame()` method so both host and client can call it:

- Host calls `BuildLocalGame()` and also starts `NetworkServer`.
- Client calls a `ApplySnapshot(snapshot)` method instead of local setup.

### 7.3 Authority gate

Where `Game1` currently calls `_turn.TrySelectPiece`, `_turn.SetAim`, `_turn.CommitAim`, `_turn.Cancel`, wrap with a helper:

```csharp
private bool IsLocalAuthority => _networkMode == NetworkMode.Local
    || (_networkMode == NetworkMode.Host && _turn.ActivePlayer.Id == 0)
    || (_networkMode == NetworkMode.Client && _turn.ActivePlayer.Id == _client.LocalPlayerId);
```

If `IsLocalAuthority` is true, send the command over the network before/instead of directly mutating `_turn`. The server will mutate and return a snapshot; the client then applies it.

For the host, the flow can be optimized: send the command locally through `TurnController`, then broadcast the snapshot. For the client, send the command and wait for the snapshot.

## 8. Launch Modes

Update `Program.cs` to parse `args`:

```
CosmicChess.exe                → local hotseat
CosmicChess.exe host [port]    → host server on port (default 55444)
CosmicChess.exe client <ip> [port] → connect to host
```

Example:

```powershell
# Host
.\CosmicChess.exe host 55444

# Client on same machine
.\CosmicChess.exe client 127.0.0.1 55444
```

## 9. Connection UI

Add a small panel in `Game1.Draw` showing:

- Mode: Local / Host / Client
- Connection status: Connected / Listening / Disconnected
- Local player name and color
- Active player indicator

Use the existing `_uiFont` and `_pixel` helpers.

## 10. Remote Networks / Port Forwarding

For two different networks, the host must expose TCP port `55444`:

1. Host finds their public IP (e.g., `whatismyipaddress.com`).
2. Host configures their router to forward external port `55444` to the host machine’s LAN IP on port `55444` (TCP).
3. Client launches with the host’s public IP.

If port forwarding is not possible, the plan can later be extended with NAT hole punching or a relay server, but that is **out of scope** for this pass.

## 11. File Layout

```
CosmicChess/
  Network/
    MessageConnection.cs
    NetworkServer.cs
    NetworkClient.cs
    Messages/
      NetMessage.cs
      GameSnapshot.cs
      PieceSnapshot.cs
      PlayerSnapshot.cs
      Vector2Data.cs
      ColorData.cs
      CommandMessages.cs
  Gameplay/
    Piece.cs                 // add Id
    TurnController.cs        // add snapshot factory + apply
  Game1.cs                   // network mode + snapshot-driven view
  Program.cs                 // command-line launch modes
```

## 12. Out of Scope

- Reconnection / graceful disconnect recovery.
- NAT traversal or relay server.
- Lag compensation or rollback; assume LAN-level latency.
- Encryption or authentication.
- Spectators or more than two players.
- Replay recording.

## 13. Testing Checklist

- [ ] Two instances on one machine: host + `127.0.0.1` client.
- [ ] Two machines on same LAN using LAN IP.
- [ ] Two machines across networks with port forwarding.
- [ ] Client cannot move opponent pieces.
- [ ] Client sees host’s moves animate correctly.
- [ ] Rematch works on both sides.
- [ ] Disconnect banner appears if client closes.
