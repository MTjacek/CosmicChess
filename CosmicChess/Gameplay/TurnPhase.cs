namespace CosmicChess.Gameplay;

public enum TurnPhase
{
    Idle,
    Selecting,
    AimBase,
    CommitBase,
    AimExtension,
    CommitExtension,
    Resolving,
    KingExecuting,
    GameOver
}
