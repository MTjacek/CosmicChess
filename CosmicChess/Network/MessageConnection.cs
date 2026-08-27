using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace CosmicChess.Network;

public sealed class MessageConnection : IDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private bool _disposed;

    public const int MaxMessageLength = 1024 * 1024; // 1 MiB

    public MessageConnection(TcpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _client.NoDelay = true;
        _stream = _client.GetStream();
    }

    public bool IsConnected => !_disposed && _client.Connected && _client.Client?.Connected == true;

    public async Task SendAsync<T>(T message, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        JsonElement payloadElement = JsonSerializer.SerializeToElement(message, NetJson.Options);
        var envelope = new Messages.Envelope
        {
            Type = typeof(T).Name switch
            {
                nameof(Messages.WelcomeMessage) => "welcome",
                nameof(Messages.GameSnapshot) => "snapshot",
                nameof(Messages.SelectPieceCommand) => "select",
                nameof(Messages.SetAimCommand) => "aim",
                nameof(Messages.CommitAimCommand) => "commit",
                nameof(Messages.CancelCommand) => "cancel",
                nameof(Messages.RequestRematchCommand) => "rematch",
                nameof(Messages.PingCommand) => "ping",
                nameof(Messages.PongMessage) => "pong",
                _ => typeof(T).Name
            },
            Payload = payloadElement
        };

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(envelope, NetJson.Options);
        if (payload.Length > MaxMessageLength)
            throw new InvalidOperationException($"Message too large: {payload.Length} bytes");

        byte[] frame = new byte[4 + payload.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payload.Length);
        payload.CopyTo(frame, 4);

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task SendAsync<TPayload>(string type, TPayload payload, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        JsonElement payloadElement = JsonSerializer.SerializeToElement(payload, NetJson.Options);

        var envelope = new Messages.Envelope
        {
            Type = type,
            Payload = payloadElement
        };

        byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, NetJson.Options);
        if (payloadBytes.Length > MaxMessageLength)
            throw new InvalidOperationException($"Message too large: {payloadBytes.Length} bytes");

        byte[] frame = new byte[4 + payloadBytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, payloadBytes.Length);
        payloadBytes.CopyTo(frame, 4);

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _stream.WriteAsync(frame, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task<string> ReceiveAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] lengthBytes = new byte[4];
        await ReadExactlyAsync(lengthBytes, 4, cancellationToken).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(lengthBytes);

        if (length < 0 || length > MaxMessageLength)
            throw new InvalidOperationException($"Invalid message length: {length}");

        byte[] payloadBytes = new byte[length];
        await ReadExactlyAsync(payloadBytes, length, cancellationToken).ConfigureAwait(false);

        return Encoding.UTF8.GetString(payloadBytes);
    }

    public async Task ReceiveLoopAsync(Func<string, Task> onMessage, Func<Exception, Task> onError, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            while (IsConnected && !cancellationToken.IsCancellationRequested)
            {
                string json = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
                await onMessage(json).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[MessageConnection] receive error: {ex}");
            try { await onError(ex).ConfigureAwait(false); } catch { }
        }
    }

    private async Task ReadExactlyAsync(byte[] buffer, int count, CancellationToken cancellationToken)
    {
        int read = 0;
        while (read < count)
        {
            int n = await _stream.ReadAsync(buffer.AsMemory(read, count - read), cancellationToken).ConfigureAwait(false);
            if (n == 0)
                throw new IOException("Connection closed");
            read += n;
        }
    }

    public void Disconnect()
    {
        if (_disposed)
            return;

        try { _stream?.Close(); } catch { }
        try { _client?.Close(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        Disconnect();
        _sendLock.Dispose();
    }
}
