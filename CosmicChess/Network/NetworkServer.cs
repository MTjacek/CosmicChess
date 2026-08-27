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

    private readonly ConcurrentQueue<string> _incomingCommands = new();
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
                    if (envelope?.Type == "ping")
                    {
                        await SendPongAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        _incomingCommands.Enqueue(json);
                    }
                }
                catch
                {
                    _incomingCommands.Enqueue(json);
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

    private async Task SendPongAsync()
    {
        if (_clientConnection == null || !_clientConnection.IsConnected)
            return;

        try
        {
            await _clientConnection.SendAsync("pong", new PongMessage(), _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NetworkServer] pong error: {ex}");
        }
    }

    public void BroadcastSnapshot(GameSnapshot snapshot)
    {
        if (_clientConnection == null || !_clientConnection.IsConnected)
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                await _clientConnection.SendAsync(snapshot, _cts?.Token ?? default).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[NetworkServer] broadcast error: {ex}");
            }
        });
    }

    public bool TryDequeueCommand(out string json)
    {
        return _incomingCommands.TryDequeue(out json);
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
