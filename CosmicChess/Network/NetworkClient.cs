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

    private readonly ConcurrentQueue<string> _incomingSnapshots = new();
    private readonly ConcurrentQueue<PendingCommand> _pendingCommands = new();

    private long _lastPingSent;
    private long _lastPongReceived;
    private int _currentPingMs = -1;
    private readonly Stopwatch _pingTimer = new();
    private const float PingIntervalSeconds = 1f;
    private float _pingAccumulator;

    private int _nextCommandSequence;

    public int LocalPlayerId { get; private set; } = -1;
    public bool IsConnected => _connection?.IsConnected == true;
    public bool ConnectionFailed { get; private set; }
    public string FailureReason { get; private set; }
    public int PingMs => _currentPingMs;
    public long PingTimerElapsedMs => _pingTimer.ElapsedMilliseconds;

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
            _pingTimer.Restart();

            var welcomeJson = await _connection.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            if (welcomeJson != null)
            {
                var envelope = JsonSerializer.Deserialize<Envelope>(welcomeJson, NetJson.Options);
                if (envelope?.Type == "welcome")
                {
                    var welcome = envelope.Payload.Deserialize<WelcomeMessage>(NetJson.Options);
                    if (welcome != null)
                        LocalPlayerId = welcome.YourPlayerId;
                }
            }

            _ = Task.Run(() => ReceiveLoopAsync(cancellationToken));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NetworkClient] connect error: {ex}");
            ConnectionFailed = true;
            FailureReason = $"Connection failed: {ex.Message}";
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
                    if (envelope?.Type == "pong")
                    {
                        RecordPong();
                    }
                    else
                    {
                        _incomingSnapshots.Enqueue(json);
                    }
                }
                catch
                {
                    _incomingSnapshots.Enqueue(json);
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

    public bool TryDequeueSnapshot(out string json)
    {
        return _incomingSnapshots.TryDequeue(out json);
    }

    public void EnqueuePendingCommand(PendingCommand command)
    {
        _pendingCommands.Enqueue(command);
    }

    public bool TryDequeuePendingCommand(out PendingCommand command)
    {
        return _pendingCommands.TryDequeue(out command);
    }

    public void DrainPendingCommands()
    {
        while (_pendingCommands.TryDequeue(out _)) { }
    }

    public void Update(float deltaSeconds)
    {
        if (!IsConnected)
            return;

        _pingAccumulator += deltaSeconds;
        if (_pingAccumulator >= PingIntervalSeconds)
        {
            _pingAccumulator -= PingIntervalSeconds;
            _ = SendPingAsync();
        }
    }

    private async Task SendPingAsync()
    {
        if (_connection == null || !_connection.IsConnected)
            return;

        _lastPingSent = _pingTimer.ElapsedMilliseconds;
        try
        {
            await _connection.SendAsync("ping", new PingCommand(), _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NetworkClient] ping error: {ex}");
        }
    }

    private void RecordPong()
    {
        _lastPongReceived = _pingTimer.ElapsedMilliseconds;
        long delta = _lastPongReceived - _lastPingSent;
        if (delta < 0)
            delta = 0;
        _currentPingMs = (int)delta;
    }

    private async Task SendAsync<T>(string type, T payload)
    {
        if (_connection == null || !_connection.IsConnected)
            return;

        try
        {
            await _connection.SendAsync(type, payload, _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[NetworkClient] send error: {ex}");
        }
    }

    public void SendSelectPiece(int pieceId)
    {
        var sequence = Interlocked.Increment(ref _nextCommandSequence);
        EnqueuePendingCommand(new PendingCommand { Sequence = sequence, Type = "select", PieceId = pieceId, SentAtMs = _pingTimer.ElapsedMilliseconds });
        _ = SendAsync("select", new SelectPieceCommand { PieceId = pieceId });
    }

    public void SendSetAim(Vector2 target)
    {
        var sequence = Interlocked.Increment(ref _nextCommandSequence);
        EnqueuePendingCommand(new PendingCommand { Sequence = sequence, Type = "aim", Target = target, SentAtMs = _pingTimer.ElapsedMilliseconds });
        _ = SendAsync("aim", new SetAimCommand { Target = target });
    }

    public void SendCommitAim()
    {
        var sequence = Interlocked.Increment(ref _nextCommandSequence);
        EnqueuePendingCommand(new PendingCommand { Sequence = sequence, Type = "commit", SentAtMs = _pingTimer.ElapsedMilliseconds });
        _ = SendAsync("commit", new CommitAimCommand());
    }

    public void SendCancel()
    {
        var sequence = Interlocked.Increment(ref _nextCommandSequence);
        EnqueuePendingCommand(new PendingCommand { Sequence = sequence, Type = "cancel", SentAtMs = _pingTimer.ElapsedMilliseconds });
        _ = SendAsync("cancel", new CancelCommand());
    }

    public void SendRequestRematch()
    {
        var sequence = Interlocked.Increment(ref _nextCommandSequence);
        EnqueuePendingCommand(new PendingCommand { Sequence = sequence, Type = "rematch", SentAtMs = _pingTimer.ElapsedMilliseconds });
        _ = SendAsync("rematch", new RequestRematchCommand());
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _connection?.Dispose();
        try { _connectTask?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts?.Dispose();
        _pingTimer.Stop();
    }
}
