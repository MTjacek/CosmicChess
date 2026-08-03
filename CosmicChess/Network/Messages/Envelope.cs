using System.Text.Json.Serialization;

namespace CosmicChess.Network.Messages;

public class Envelope
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("payload")]
    public string Payload { get; set; } = "";
}
