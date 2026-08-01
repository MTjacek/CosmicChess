using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace CosmicChess.Gameplay;

public class Player
{
    private readonly List<Piece> _pieces = new();

    public int Id { get; }
    public Color Color { get; }
    public string Name { get; set; }
    public IReadOnlyList<Piece> Pieces => _pieces;

    public bool HasSpearmanMovementBuff { get; set; }
    public bool HasTerritoryRadiusBuff { get; set; }
    public bool HasKingMovementBuff { get; set; }

    public Player(int id, Color color, string name)
    {
        Id = id;
        Color = color;
        Name = name;
    }

    public bool HasBuff(BuffType type) => type switch
    {
        BuffType.SpearmanMovement => HasSpearmanMovementBuff,
        BuffType.TerritoryRadius => HasTerritoryRadiusBuff,
        BuffType.KingMovement => HasKingMovementBuff,
        _ => false
    };

    public void AddBuff(BuffType type)
    {
        switch (type)
        {
            case BuffType.SpearmanMovement:
                HasSpearmanMovementBuff = true;
                break;
            case BuffType.TerritoryRadius:
                HasTerritoryRadiusBuff = true;
                break;
            case BuffType.KingMovement:
                HasKingMovementBuff = true;
                break;
        }
    }

    public void ClearBuffs()
    {
        HasSpearmanMovementBuff = false;
        HasTerritoryRadiusBuff = false;
        HasKingMovementBuff = false;
    }

    public Piece King => _pieces.FirstOrDefault(p => p.Type == PieceType.King && !p.IsSlain)
                         ?? _pieces.First(p => p.Type == PieceType.King);

    public IEnumerable<Piece> LivingPieces => _pieces.Where(p => !p.IsSlain);
    public IEnumerable<Piece> LivingSpearmen => LivingPieces.Where(p => p.Type != PieceType.King);

    public bool IsDefeated => King.IsSlain;

    public bool HasMovablePieces => LivingPieces.Any(p => p.CanMove);

    public void AddPiece(Piece piece)
    {
        if (!_pieces.Contains(piece))
            _pieces.Add(piece);
    }

    public void RemovePiece(Piece piece)
    {
        _pieces.Remove(piece);
    }
}
