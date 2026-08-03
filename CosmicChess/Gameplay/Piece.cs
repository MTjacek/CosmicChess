using System;
using Microsoft.Xna.Framework;

namespace CosmicChess.Gameplay;

public class Piece
{
    private static int _nextId;

    public const float KingBaseMovementRadius = 120f;
    public const float SpearmanBaseMovementRadius = 140f;
    public const float ExtensionRadius = 80f;

    public const float KingTerritoryRadius = 90f;
    public const float SpearmanTerritoryRadius = 70f;

    public const float ExtensionMultiplier = 1.5f;
    public const float TerritoryMultiplier = 1.4f;

    public int Id { get; set; } = -1;
    public Vector2 Position { get; set; }
    public Vector2 StartPosition { get; set; }
    public Color OwnerColor { get; set; }
    public float MovementRadius { get; set; }
    public float PieceRadius { get; set; } = 12f;
    public const float DefaultPieceRadius = 12f;
    public bool Selected { get; set; }
    public bool Subjugated { get; set; }

    public int OwnerId { get; set; }
    public PieceType Type { get; set; }
    public float TerritoryRadius { get; set; }
    public Piece SubjugatedBy { get; set; }
    public bool IsSlain { get; set; }
    public MoveState MoveState { get; set; } = MoveState.Idle;

    public bool IsKing => Type == PieceType.King;
    public bool IsSpearman => Type != PieceType.King && Type != PieceType.None;
    public bool CanMove => !IsSlain && !Subjugated;

    public float BaseMovementRadius => IsKing ? KingBaseMovementRadius : SpearmanBaseMovementRadius;
    public float BaseTerritoryRadius => IsKing ? KingTerritoryRadius : SpearmanTerritoryRadius;

    public Piece(Vector2 position, Color ownerColor, int id = -1)
    {
        Id = id < 0 ? _nextId++ : id;
        Position = position;
        OwnerColor = ownerColor;
        MovementRadius = SpearmanBaseMovementRadius;
        TerritoryRadius = SpearmanTerritoryRadius;
    }

    public Piece(Player owner, PieceType type, Vector2 position, int id = -1)
    {
        Id = id < 0 ? _nextId++ : id;
        Owner = owner;
        OwnerId = owner?.Id ?? 0;
        OwnerColor = owner?.Color ?? Color.White;
        Type = type;
        Position = position;
        StartPosition = position;

        MovementRadius = IsKing ? KingBaseMovementRadius : SpearmanBaseMovementRadius;
        TerritoryRadius = IsKing ? KingTerritoryRadius : SpearmanTerritoryRadius;
    }

    public Player Owner { get; set; }

    public float EffectiveMovementRadius(Player owner)
    {
        if (owner == null)
            return BaseMovementRadius;

        float radius = BaseMovementRadius;
        if (IsKing && owner.HasKingMovementBuff)
            radius += ExtensionRadius;
        else if (IsSpearman && owner.HasSpearmanMovementBuff)
            radius += ExtensionRadius;
        return radius;
    }

    public float EffectiveTerritoryRadius(Player owner)
    {
        if (owner == null)
            return BaseTerritoryRadius;

        return owner.HasTerritoryRadiusBuff
            ? BaseTerritoryRadius * TerritoryMultiplier
            : BaseTerritoryRadius;
    }
}
