namespace CosmicChess.Network.Messages;

public class SelectPieceCommand
{
    public int PieceId;
}

public class SetAimCommand
{
    public Vector2Data Target;
}

public class CommitAimCommand
{
}

public class CancelCommand
{
}

public class RequestRematchCommand
{
}

public class PingCommand
{
}

public class PongMessage
{
}
