using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace CosmicChess.Gameplay;

public class TurnController
{
    private readonly List<Player> _players = new();
    private int _activePlayerIndex;
    private Piece _mover;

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
    private Vector2 _lastAimDirection = Vector2.UnitX;

    public void StartGame(Player[] players, Board board, int startingPlayerIndex = 0)
    {
        _players.Clear();
        _players.AddRange(players);
        Board = board;
        _activePlayerIndex = startingPlayerIndex < 0 || startingPlayerIndex >= _players.Count
            ? 0
            : startingPlayerIndex;
        ActivePlayer = _players.Count > 0 ? _players[_activePlayerIndex] : null;
        SelectedPiece = null;
        _mover = null;
        Winner = null;
        _lastAimDirection = Vector2.UnitX;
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

        // Seed a default aim direction toward the opponent so the piece always has a valid step.
        _lastAimDirection = ActivePlayer?.Id == 1 ? Vector2.UnitY : -Vector2.UnitY;
        ComputeAimTargets();
        return true;
    }

    public void SetAim(Vector2 target)
    {
        _aimRawTarget = target;
        ComputeAimTargets();
    }

    private void ComputeAimTargets()
    {
        if (SelectedPiece == null)
            return;

        if (Phase == TurnPhase.AimBase)
        {
            var origin = SelectedPiece.Position;
            var direction = _aimRawTarget - origin;
            if (direction.LengthSquared() > 0f)
            {
                _lastAimDirection = Vector2.Normalize(direction);
            }

            float radius = SelectedPiece.EffectiveMovementRadius(ActivePlayer);
            _baseTarget = origin + _lastAimDirection * radius;
            _baseTarget = Board.ClampInside(_baseTarget, SelectedPiece.PieceRadius);
            _committedPosition = _baseTarget;
        }
        else if (Phase == TurnPhase.AimExtension)
        {
            var direction = _aimRawTarget - _baseTarget;
            if (direction.LengthSquared() > 0f)
            {
                _lastAimDirection = Vector2.Normalize(direction);
            }

            float extensionRadius = Piece.ExtensionRadius;
            _committedPosition = _baseTarget + _lastAimDirection * extensionRadius;
            _committedPosition = Board.ClampInside(_committedPosition, SelectedPiece.PieceRadius);
        }
    }

    public void CommitAim()
    {
        if (SelectedPiece == null || Phase == TurnPhase.GameOver)
            return;

        ComputeAimTargets();

        if (Phase == TurnPhase.AimBase)
        {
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
        _mover = SelectedPiece;
        SelectedPiece.Position = target;
        SelectedPiece.Selected = false;
        PieceMoved?.Invoke(SelectedPiece, from);
    }

    private void ResolveSubjugation()
    {
        var living = AllLivingPieces().ToList();

        // Validate existing subjugations: keep only while the victim stays within
        // its specific subjugator's territory and that subjugator is still alive.
        foreach (var p in living)
        {
            var subjugator = p.SubjugatedBy;
            if (subjugator == null)
                continue;

            if (subjugator.IsSlain || !living.Contains(subjugator))
            {
                p.Subjugated = false;
                p.SubjugatedBy = null;
                continue;
            }

            float radius = subjugator.EffectiveTerritoryRadius(subjugator.Owner);
            if (Vector2.Distance(p.Position, subjugator.Position) > radius)
            {
                p.Subjugated = false;
                p.SubjugatedBy = null;
            }
        }

        // New subjugation is one-way and driven only by the piece that moved this turn.
        if (_mover == null || _mover.IsSlain || !living.Contains(_mover))
            return;

        float moverRadius = _mover.EffectiveTerritoryRadius(_mover.Owner);
        foreach (var enemy in living)
        {
            if (enemy == _mover)
                continue;
            if (enemy.OwnerId == _mover.OwnerId)
                continue;
            if (enemy.IsSlain)
                continue;

            float distance = Vector2.Distance(_mover.Position, enemy.Position);
            if (distance <= moverRadius)
            {
                // If the enemy was subjugating other pieces, those pieces are freed
                // because their controller has now been subjugated itself.
                foreach (var victim in living)
                {
                    if (victim.SubjugatedBy == enemy)
                    {
                        victim.Subjugated = false;
                        victim.SubjugatedBy = null;
                    }
                }

                enemy.Subjugated = true;
                enemy.SubjugatedBy = _mover;
            }
        }
    }

    private void ExecuteKingSlaying()
    {
        if (SelectedPiece == null || !SelectedPiece.IsKing)
            return;

        var targets = AllLivingPieces().Where(p => p.Subjugated).ToList();

        foreach (var target in targets)
        {
            target.IsSlain = true;
            target.Subjugated = false;
            target.SubjugatedBy = null;
            PieceSlain?.Invoke(target);

            if (target.IsSpearman)
            {
                var buff = BuffFromSpearmanType(target.Type);
                var beneficiary = GetOpposingPlayer(target.Owner);
                if (beneficiary != null && buff != BuffType.None)
                {
                    beneficiary.AddBuff(buff);
                    BuffGained?.Invoke(beneficiary, buff);
                }
            }
        }
    }

    private Player GetOpposingPlayer(Player victim)
    {
        if (victim == null)
            return null;

        return _players.FirstOrDefault(p => p != victim);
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
        _mover = null;
        _activePlayerIndex = (_activePlayerIndex + 1) % _players.Count;
        ActivePlayer = _players[_activePlayerIndex];
        TurnStarted?.Invoke(ActivePlayer);

        if (ActivePlayer != null && !ActivePlayer.HasMovablePieces)
        {
            var winner = _players.FirstOrDefault(p => p != ActivePlayer);
            Winner = winner;
            PlayerDefeated?.Invoke(ActivePlayer);
            SetPhase(TurnPhase.GameOver);
            return;
        }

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
