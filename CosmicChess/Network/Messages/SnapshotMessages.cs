using System.Collections.Generic;
using CosmicChess.Gameplay;

namespace CosmicChess.Network.Messages;

public class PieceSnapshot
{
    public int Id;
    public int OwnerId;
    public PieceType Type;
    public Vector2Data Position;
    public bool IsSlain;
    public bool Subjugated;
    public int? SubjugatedByPieceId;
}

public class PlayerSnapshot
{
    public int Id;
    public ColorData Color;
    public string Name;
    public bool HasSpearmanMovementBuff;
    public bool HasTerritoryRadiusBuff;
    public bool HasKingMovementBuff;
}

public class GameSnapshot
{
    public int Tick;
    public TurnPhase Phase;
    public int ActivePlayerId;
    public int? SelectedPieceId;
    public List<PieceSnapshot> Pieces = new();
    public List<PlayerSnapshot> Players = new();
    public int? WinnerPlayerId;
    public Vector2Data? AimRawTarget;
    public Vector2Data? AimBaseTarget;
    public Vector2Data? AimExtensionTarget;
}
