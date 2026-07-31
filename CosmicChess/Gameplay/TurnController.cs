using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace CosmicChess.Gameplay;

public class TurnController
{
    private readonly List<Player> _players = new();
    private int _activePlayerIndex;

    public Player ActivePlayer { get; private set; }
    public Piece SelectedPiece { get; private set; }
    public TurnPhase Phase { get; private set; }
    public IReadOnlyList<Player> Players => _players;
    public Board Board { get; private set; }
    public Player Winner { get; private set; }

    public event Action<TurnPhase> PhaseChanged;
    public event Action<Piece> PieceSelected;
    public event Action<Piece, Vector2> PieceMoved;
    public event Action<Piece> PieceSlain;
    public event Action<Player, BuffType> BuffGained;
    public event Action<Player> PlayerDefeated;
    public event Action<Player> TurnStarted;

    public Vector2 AimBaseTarget => _baseTarget;
    public Vector2 AimExtensionTarget => _committedPosition;

    private Vector2 _aimRawTarget;
    private Vector2 _baseTarget;
    private Vector2 _committedPosition;

    public void StartGame(Player[] players, Board board)
    {
        _players.Clear();
        _players.AddRange(players);
        Board = board;
        _activePlayerIndex = 0;
        ActivePlayer = _players.Count > 0 ? _players[0] : null;
        SelectedPiece = null;
        Winner = null;
        SetPhase(TurnPhase.Idle);
    }

    public bool TrySelectPiece(Piece piece)
    {
        if (Phase == TurnPhase.GameOver)
            return false;

        if (piece == null || piece.IsSlain || piece.Subjugated)
            return false;

        if (piece.Owner != ActivePlayer && piece.OwnerId != ActivePlayer?.Id)
            return false;

        SelectedPiece = piece;
        SelectedPiece.Selected = true;
        PieceSelected?.Invoke(piece);
        SetPhase(TurnPhase.AimBase);
        return true;
    }

    public void SetAim(Vector2 target)
    {
        _aimRawTarget = target;
    }

    public void CommitAim()
    {
        if (SelectedPiece == null || Phase == TurnPhase.GameOver)
            return;

        if (Phase == TurnPhase.AimBase)
        {
            var origin = SelectedPiece.Position;
            var direction = _aimRawTarget - origin;
            float radius = SelectedPiece.EffectiveMovementRadius(ActivePlayer);
            if (direction.LengthSquared() > radius * radius)
            {
                direction.Normalize();
                _baseTarget = origin + direction * radius;
            }
            else
            {
                _baseTarget = _aimRawTarget;
            }

            _baseTarget = Board.ClampInside(_baseTarget, SelectedPiece.PieceRadius);
            _committedPosition = _baseTarget;

            bool hasExtension = SelectedPiece.IsKing
                ? ActivePlayer.HasKingMovementBuff
                : SelectedPiece.IsSpearman && ActivePlayer.HasSpearmanMovementBuff;

            if (hasExtension)
            {
                SetPhase(TurnPhase.AimExtension);
            }
            else
            {
                ApplyMove(_committedPosition);
                SetPhase(TurnPhase.CommitBase);
            }
        }
        else if (Phase == TurnPhase.AimExtension)
        {
            var direction = _aimRawTarget - _baseTarget;
            float extensionRadius = Piece.ExtensionRadius;
            if (direction.LengthSquared() > extensionRadius * extensionRadius)
            {
                direction.Normalize();
                _committedPosition = _baseTarget + direction * extensionRadius;
            }
            else
            {
                _committedPosition = _aimRawTarget;
            }

            _committedPosition = Board.ClampInside(_committedPosition, SelectedPiece.PieceRadius);
            ApplyMove(_committedPosition);
            SetPhase(TurnPhase.CommitExtension);
        }
    }

    public void Cancel()
    {
        if (Phase == TurnPhase.AimBase)
        {
            if (SelectedPiece != null)
                SelectedPiece.Selected = false;
            SelectedPiece = null;
            SetPhase(TurnPhase.Idle);
        }
        else if (Phase == TurnPhase.AimExtension)
        {
            _committedPosition = _baseTarget;
            ApplyMove(_committedPosition);
            SetPhase(TurnPhase.CommitBase);
        }
    }

    public void EndResolve()
    {
        if (Phase == TurnPhase.CommitBase || Phase == TurnPhase.CommitExtension)
        {
            SetPhase(TurnPhase.Resolving);
        }
    }

    public void Update(GameTime gameTime)
    {
        if (Phase == TurnPhase.Resolving)
        {
            ResolveSubjugation();
            if (SelectedPiece != null && SelectedPiece.IsKing)
            {
                SetPhase(TurnPhase.KingExecuting);
            }
            else
            {
                FinishTurn();
            }
        }
        else if (Phase == TurnPhase.KingExecuting)
        {
            ExecuteKingSlaying();
            CheckWinCondition();
            if (Phase != TurnPhase.GameOver)
                FinishTurn();
        }
    }

    public IEnumerable<Piece> AllLivingPieces()
    {
        foreach (var player in _players)
        {
            foreach (var piece in player.LivingPieces)
            {
                yield return piece;
            }
        }
    }

    private void ApplyMove(Vector2 target)
    {
        if (SelectedPiece == null)
            return;

        var from = SelectedPiece.Position;
        SelectedPiece.Position = target;
        SelectedPiece.Selected = false;
        PieceMoved?.Invoke(SelectedPiece, from);
    }

    private void ResolveSubjugation()
    {
        foreach (var piece in AllLivingPieces())
        {
            piece.Subjugated = false;
            piece.SubjugatedBy = null;
        }

        var living = AllLivingPieces().ToList();
        foreach (var a in living)
        {
            foreach (var b in living)
            {
                if (a == b)
                    continue;
                if (a.OwnerId == b.OwnerId)
                    continue;
                if (b.IsSlain)
                    continue;

                float territoryA = a.EffectiveTerritoryRadius(a.Owner);
                float distance = Vector2.Distance(a.Position, b.Position);
                if (distance <= territoryA)
                {
                    b.Subjugated = true;
                    b.SubjugatedBy = a;
                }
            }
        }

        bool changed;
        do
        {
            changed = false;
            foreach (var subjugator in living.Where(p => p.SubjugatedBy != null && p.SubjugatedBy.Subjugated))
            {
                if (subjugator.SubjugatedBy != null && subjugator.SubjugatedBy.Subjugated)
                {
                    subjugator.Subjugated = false;
                    subjugator.SubjugatedBy = null;
                    changed = true;
                }
            }
        } while (changed);
    }

    private void ExecuteKingSlaying()
    {
        if (SelectedPiece == null || !SelectedPiece.IsKing)
            return;

        var opponents = _players.Where(p => p != ActivePlayer).ToList();
        var targets = opponents.SelectMany(p => p.LivingPieces).Where(p => p.Subjugated).ToList();

        foreach (var target in targets)
        {
            target.IsSlain = true;
            target.Subjugated = false;
            target.SubjugatedBy = null;
            PieceSlain?.Invoke(target);

            if (target.IsSpearman)
            {
                var buff = BuffFromSpearmanType(target.Type);
                ActivePlayer.AddBuff(buff);
                BuffGained?.Invoke(ActivePlayer, buff);
            }
        }
    }

    private void CheckWinCondition()
    {
        foreach (var player in _players)
        {
            if (player.IsDefeated)
            {
                var winner = _players.FirstOrDefault(p => p != player);
                Winner = winner;
                PlayerDefeated?.Invoke(player);
                SetPhase(TurnPhase.GameOver);
                return;
            }
        }
    }

    private void FinishTurn()
    {
        SelectedPiece = null;
        _activePlayerIndex = (_activePlayerIndex + 1) % _players.Count;
        ActivePlayer = _players[_activePlayerIndex];
        TurnStarted?.Invoke(ActivePlayer);
        SetPhase(TurnPhase.Idle);
    }

    private void SetPhase(TurnPhase phase)
    {
        Phase = phase;
        PhaseChanged?.Invoke(phase);
    }

    private static BuffType BuffFromSpearmanType(PieceType type) => type switch
    {
        PieceType.SpearmanLeft => BuffType.SpearmanMovement,
        PieceType.SpearmanMiddle => BuffType.TerritoryRadius,
        PieceType.SpearmanRight => BuffType.KingMovement,
        _ => BuffType.None
    };
}
