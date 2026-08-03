using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CosmicChess.Gameplay;
using CosmicChess.Network.Messages;

namespace CosmicChess.Network;

public sealed class NetworkServer : IDisposable
{
    private readonly TcpListener _listener;
    private MessageConnection _clientConnection;
    private CancellationTokenSource _cts;
    private Task _listenTask;
    private int _tick;

    private readonly ConcurrentQueue<object> _incomingCommands = new();
    private readonly ConcurrentQueue<GameSnapshot> _incomingSnapshots = new();

    public int Port { get; }
    public bool IsConnected => _clientConnection?.IsConnected == true;

    public event Action<GameSnapshot> SnapshotReady;
#pragma warning disable CS0067
    public event Action ClientConnected;
    public event Action ClientDisconnected;
#pragma warning restore CS0067

    public Func<GameSnapshot> BuildSnapshotCallback { get; set; }

    public NetworkServer(int port = 55444)
    {
        Port = port;
        _listener = new TcpListener(IPAddress.Any, port);
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _listener.Start();
        _listenTask = AcceptLoopAsync(_cts.Token);
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            var client = await _listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
            _clientConnection = new MessageConnection(client);
            _ = Task.Run(() => ReceiveLoopAsync(_cts.Token));

            await _clientConnection.SendAsync(new WelcomeMessage { YourPlayerId = 1 }, cancellationToken).ConfigureAwait(false);
            ClientConnected?.Invoke();
            var snapshot = BuildSnapshotCallback?.Invoke();
            if (snapshot != null)
            {
                SnapshotReady?.Invoke(snapshot);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NetworkServer] accept error: {ex}");
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken cancellationToken)
    {
        if (_clientConnection == null)
            return;

        await _clientConnection.ReceiveLoopAsync(
            async json =>
            {
                await Task.Yield();
                try
                {
                    var envelope = JsonSerializer.Deserialize<Envelope>(json, NetJson.Options);
                    if (envelope?.Type == null)
                        return;

                    object command = envelope.Type switch
                    {
                        "select" => JsonSerializer.Deserialize<SelectPieceCommand>(envelope.Payload, NetJson.Options),
                        "aim" => JsonSerializer.Deserialize<SetAimCommand>(envelope.Payload, NetJson.Options),
                        "commit" => new CommitAimCommand(),
                        "cancel" => new CancelCommand(),
                        "rematch" => new RequestRematchCommand(),
                        _ => null
                    };

                    if (command != null)
                        _incomingCommands.Enqueue(command);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[NetworkServer] command parse error: {ex}");
                }
            },
            async ex =>
            {
                await Task.Yield();
                Debug.WriteLine($"[NetworkServer] client receive error: {ex}");
                ClientDisconnected?.Invoke();
            },
            cancellationToken).ConfigureAwait(false);
    }

    public void BroadcastSnapshot(GameSnapshot snapshot)
    {
        if (_clientConnection == null || !_clientConnection.IsConnected)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                var envelope = new Envelope
                {
                    Type = "snapshot",
                    Payload = JsonSerializer.Serialize(snapshot, NetJson.Options)
                };
                await _clientConnection.SendAsync(envelope, _cts?.Token ?? default).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[NetworkServer] broadcast error: {ex}");
            }
        });
    }

    public void EnqueueLocalSnapshot(GameSnapshot snapshot)
    {
        _incomingSnapshots.Enqueue(snapshot);
    }

    public bool TryDequeueCommand(out object command)
    {
        return _incomingCommands.TryDequeue(out command);
    }

    public bool TryDequeueSnapshot(out GameSnapshot snapshot)
    {
        return _incomingSnapshots.TryDequeue(out snapshot);
    }

    public int NextTick() => Interlocked.Increment(ref _tick);

    public void Dispose()
    {
        _cts?.Cancel();
        _clientConnection?.Dispose();
        try { _listener?.Stop(); } catch { }
        try { _listenTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts?.Dispose();
    }
}
