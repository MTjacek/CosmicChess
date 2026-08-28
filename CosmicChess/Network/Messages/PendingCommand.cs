using Microsoft.Xna.Framework;

namespace CosmicChess.Network.Messages;

public class PendingCommand
{
    public int Sequence;
    public string Type = "";
    public int? PieceId;
    public Vector2Data? Target;
    public long? SentAtMs;
}
