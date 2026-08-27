using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using CosmicChess.Network.Messages;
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
        _aimRawTarget = piece.Position + _lastAimDirection * piece.EffectiveMovementRadius(ActivePlayer);
        ComputeAimTargets();
        return true;
    }

    public void SetAim(Vector2 target)
    {
        _aimRawTarget = target;
        ComputeAimTargets();
    }

    public bool IsAiming => Phase is TurnPhase.AimBase or TurnPhase.AimExtension;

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
                // Seed a default extension direction continuing from the base aim
                // so the indicator points somewhere useful until the mouse moves.
                _aimRawTarget = _baseTarget + _lastAimDirection * Piece.ExtensionRadius;
                ComputeAimTargets();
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
        if (Phase == TurnPhase.AimBase || Phase == TurnPhase.AimExtension)
        {
            if (SelectedPiece != null)
                SelectedPiece.Selected = false;
            SelectedPiece = null;
            _committedPosition = Vector2.Zero;
            _baseTarget = Vector2.Zero;
            _aimRawTarget = Vector2.Zero;
            SetPhase(TurnPhase.Idle);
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

        _mover = SelectedPiece;

        // Kings execute slaying at the beginning of their movement, before
        // changing position. This means a piece subjugated by this move is
        // not killed until the king moves again on a later turn.
        if (_mover.IsKing)
        {
            ExecuteKingSlaying();
        }

        var from = SelectedPiece.Position;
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
        if (_mover == null || !_mover.IsKing)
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

    public GameSnapshot BuildSnapshot(int tick)
    {
        var snapshot = new GameSnapshot
        {
            Tick = tick,
            Phase = Phase,
            ActivePlayerId = ActivePlayer?.Id ?? 0,
            SelectedPieceId = SelectedPiece?.Id,
            WinnerPlayerId = Winner?.Id
        };

        foreach (var player in _players)
        {
            snapshot.Players.Add(new PlayerSnapshot
            {
                Id = player.Id,
                Color = player.Color,
                Name = player.Name,
                HasSpearmanMovementBuff = player.HasSpearmanMovementBuff,
                HasTerritoryRadiusBuff = player.HasTerritoryRadiusBuff,
                HasKingMovementBuff = player.HasKingMovementBuff
            });
        }

        foreach (var player in _players)
        {
            foreach (var piece in player.Pieces)
            {
                snapshot.Pieces.Add(new PieceSnapshot
                {
                    Id = piece.Id,
                    OwnerId = piece.OwnerId,
                    Type = piece.Type,
                    Position = piece.Position,
                    IsSlain = piece.IsSlain,
                    Subjugated = piece.Subjugated,
                    SubjugatedByPieceId = piece.SubjugatedBy?.Id
                });
            }
        }

        if (IsAiming)
        {
            snapshot.AimRawTarget = _aimRawTarget;
            snapshot.AimBaseTarget = _baseTarget;
            snapshot.AimExtensionTarget = _committedPosition;
        }

        return snapshot;
    }

    public void ApplySnapshot(GameSnapshot snapshot)
    {
        const float epsilon = 0.5f;

        // Ensure players exist.
        foreach (var ps in snapshot.Players)
        {
            if (!_players.Any(p => p.Id == ps.Id))
            {
                var player = new Player(ps.Id, ps.Color, ps.Name ?? $"Player {ps.Id + 1}");
                _players.Add(player);
            }
        }

        foreach (var ps in snapshot.Players)
        {
            var player = _players.First(p => p.Id == ps.Id);
            if (player.Name != ps.Name && !string.IsNullOrEmpty(ps.Name))
                player.Name = ps.Name;

            if (player.HasSpearmanMovementBuff != ps.HasSpearmanMovementBuff)
            {
                player.HasSpearmanMovementBuff = ps.HasSpearmanMovementBuff;
                if (ps.HasSpearmanMovementBuff)
                    BuffGained?.Invoke(player, BuffType.SpearmanMovement);
            }

            if (player.HasTerritoryRadiusBuff != ps.HasTerritoryRadiusBuff)
            {
                player.HasTerritoryRadiusBuff = ps.HasTerritoryRadiusBuff;
                if (ps.HasTerritoryRadiusBuff)
                    BuffGained?.Invoke(player, BuffType.TerritoryRadius);
            }

            if (player.HasKingMovementBuff != ps.HasKingMovementBuff)
            {
                player.HasKingMovementBuff = ps.HasKingMovementBuff;
                if (ps.HasKingMovementBuff)
                    BuffGained?.Invoke(player, BuffType.KingMovement);
            }
        }

        // Ensure pieces exist and update state.
        var oldActiveId = ActivePlayer?.Id ?? -1;
        var pieceMap = _players.SelectMany(p => p.Pieces).ToDictionary(p => p.Id);

        foreach (var ps in snapshot.Pieces)
        {
            if (!pieceMap.TryGetValue(ps.Id, out var piece))
            {
                var owner = _players.FirstOrDefault(p => p.Id == ps.OwnerId);
                piece = new Piece(owner, ps.Type, ps.Position, ps.Id)
                {
                    OwnerColor = owner?.Color ?? Color.White,
                    IsSlain = ps.IsSlain,
                    Subjugated = ps.Subjugated,
                    StartPosition = ps.Position
                };
                owner?.AddPiece(piece);
                pieceMap[ps.Id] = piece;
            }

            piece.OwnerId = ps.OwnerId;
            if (piece.Owner == null || piece.Owner.Id != ps.OwnerId)
            {
                piece.Owner = _players.FirstOrDefault(p => p.Id == ps.OwnerId);
            }

            piece.Type = ps.Type;

            var oldPosition = piece.Position;
            if (Vector2.Distance(piece.Position, ps.Position) > epsilon)
            {
                piece.Position = ps.Position;
                if (!ps.IsSlain)
                    PieceMoved?.Invoke(piece, oldPosition);
            }

            if (piece.IsSlain != ps.IsSlain)
            {
                piece.IsSlain = ps.IsSlain;
                if (ps.IsSlain)
                    PieceSlain?.Invoke(piece);
            }

            piece.Subjugated = ps.Subjugated;
        }

        // Resolve SubjugatedBy references after all pieces exist.
        foreach (var ps in snapshot.Pieces)
        {
            if (pieceMap.TryGetValue(ps.Id, out var piece))
            {
                piece.SubjugatedBy = ps.SubjugatedByPieceId.HasValue && pieceMap.TryGetValue(ps.SubjugatedByPieceId.Value, out var subjugator)
                    ? subjugator
                    : null;
            }
        }

        // Update selected piece. The snapshot is authoritative; never preserve a
        // local selection that contradicts it. Also reject a selection whose owner
        // is not the active player, which guards against stale commit/resolving
        // snapshots that still reference the piece that just moved.
        if (snapshot.SelectedPieceId.HasValue)
        {
            var selectedId = snapshot.SelectedPieceId.Value;
            var piece = pieceMap.TryGetValue(selectedId, out var p) ? p : null;
            if (piece != null && piece.OwnerId == snapshot.ActivePlayerId)
            {
                if (SelectedPiece == null || SelectedPiece.Id != piece.Id)
                {
                    foreach (var existing in pieceMap.Values)
                        existing.Selected = false;
                    SelectedPiece = piece;
                    SelectedPiece.Selected = true;
                    PieceSelected?.Invoke(SelectedPiece);
                }
            }
            else
            {
                if (piece != null && piece.OwnerId != snapshot.ActivePlayerId)
                {
                    Debug.WriteLine($"[TurnController] snapshot selected piece {piece.Id} owned by {piece.OwnerId} but active player is {snapshot.ActivePlayerId}; clearing selection");
                }
                ClearSelectedPiece(pieceMap);
            }
        }
        else
        {
            ClearSelectedPiece(pieceMap);
        }

        // Update active player and phase.
        if (ActivePlayer == null || ActivePlayer.Id != snapshot.ActivePlayerId)
        {
            ActivePlayer = _players.FirstOrDefault(p => p.Id == snapshot.ActivePlayerId);
            TurnStarted?.Invoke(ActivePlayer);
        }

        if (Phase != snapshot.Phase)
        {
            Phase = snapshot.Phase;
            PhaseChanged?.Invoke(Phase);
        }

        var winner = snapshot.WinnerPlayerId.HasValue
            ? _players.FirstOrDefault(p => p.Id == snapshot.WinnerPlayerId.Value)
            : null;
        if (Winner != winner)
        {
            Winner = winner;
            if (winner != null && Phase != TurnPhase.GameOver)
            {
                var defeated = _players.FirstOrDefault(p => p != winner);
                if (defeated != null)
                    PlayerDefeated?.Invoke(defeated);
            }
        }

        // Update internal aim state from selected piece position when applicable.
        // Prefer explicit server aim targets so the client indicator matches the host.
        if (SelectedPiece != null && IsAiming)
        {
            bool hasServerAim = snapshot.AimRawTarget.HasValue
                && snapshot.AimBaseTarget.HasValue
                && snapshot.AimExtensionTarget.HasValue;

            if (hasServerAim)
            {
                _aimRawTarget = snapshot.AimRawTarget.Value;
                _baseTarget = snapshot.AimBaseTarget.Value;
                _committedPosition = snapshot.AimExtensionTarget.Value;
            }
            else
            {
                ComputeAimTargets();
            }
        }
    }

    private void ClearSelectedPiece(Dictionary<int, Piece> pieceMap)
    {
        if (SelectedPiece != null)
        {
            SelectedPiece.Selected = false;
            SelectedPiece = null;
            if (pieceMap != null)
            {
                foreach (var p in pieceMap.Values)
                    p.Selected = false;
            }
        }
    }
}
