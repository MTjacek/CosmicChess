using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CosmicChess.Network.Messages;
using Microsoft.Xna.Framework;

namespace CosmicChess.Network;

public sealed class NetworkClient : IDisposable
{
    private readonly string _host;
    private readonly int _port;
    private MessageConnection _connection;
    private CancellationTokenSource _cts;
    private Task _connectTask;

    private readonly ConcurrentQueue<GameSnapshot> _incomingSnapshots = new();

    public int LocalPlayerId { get; private set; } = -1;
    public bool IsConnected => _connection?.IsConnected == true;
    public bool ConnectionFailed { get; private set; }
    public string FailureReason { get; private set; }

#pragma warning disable CS0067
    public event Action Disconnected;
#pragma warning restore CS0067

    public NetworkClient(string host, int port = 55444)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _port = port;
    }

    public void Connect()
    {
        _cts = new CancellationTokenSource();
        _connectTask = ConnectAsync(_cts.Token);
    }

    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            var client = new TcpClient { NoDelay = true };
            await client.ConnectAsync(_host, _port, cancellationToken).ConfigureAwait(false);
            _connection = new MessageConnection(client);
            _ = Task.Run(() => ReceiveLoopAsync(cancellationToken));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NetworkClient] connect error: {ex}");
            ConnectionFailed = true;
            FailureReason = "Connection failed — check host IP/port";
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        if (_connection == null)
            return;

        await _connection.ReceiveLoopAsync(
            async json =>
            {
                await Task.Yield();
                try
                {
                    var envelope = JsonSerializer.Deserialize<Envelope>(json, NetJson.Options);
                    if (envelope?.Type == null)
                        return;

                    if (envelope.Type == "welcome")
                    {
                        var welcome = JsonSerializer.Deserialize<WelcomeMessage>(envelope.Payload, NetJson.Options);
                        if (welcome != null)
                            LocalPlayerId = welcome.YourPlayerId;
                        return;
                    }

                    if (envelope.Type == "snapshot")
                    {
                        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(envelope.Payload, NetJson.Options);
                        if (snapshot != null)
                            _incomingSnapshots.Enqueue(snapshot);
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[NetworkClient] receive parse error: {ex}");
                }
            },
            async ex =>
            {
                await Task.Yield();
                Debug.WriteLine($"[NetworkClient] receive error: {ex}");
                Disconnected?.Invoke();
            },
            cancellationToken).ConfigureAwait(false);
    }

    public bool TryDequeueSnapshot(out GameSnapshot snapshot)
    {
        return _incomingSnapshots.TryDequeue(out snapshot);
    }

    private async Task SendAsync(string type, object payload)
    {
        if (_connection == null || !_connection.IsConnected)
            return;

        var envelope = new Envelope
        {
            Type = type,
            Payload = payload == null ? "{}" : JsonSerializer.Serialize(payload, payload.GetType(), NetJson.Options)
        };

        try
        {
            await _connection.SendAsync(envelope, _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NetworkClient] send error: {ex}");
        }
    }

    public void SendSelectPiece(int pieceId) => _ = SendAsync("select", new SelectPieceCommand { PieceId = pieceId });
    public void SendSetAim(Vector2 target) => _ = SendAsync("aim", new SetAimCommand { Target = target });
    public void SendCommitAim() => _ = SendAsync("commit", new CommitAimCommand());
    public void SendCancel() => _ = SendAsync("cancel", new CancelCommand());
    public void SendRequestRematch() => _ = SendAsync("rematch", new RequestRematchCommand());

    public void Dispose()
    {
        _cts?.Cancel();
        _connection?.Dispose();
        try { _connectTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts?.Dispose();
    }
}
