using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using OpenTee.Input.Protocols;

namespace OpenTee.Input;

/// <summary>One connected client of a TCP JSON listener. Sends are serialised.</summary>
public sealed class JsonClient : IDisposable
{
    private readonly TcpClient _tcp;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    public string Remote { get; }
    public object? State { get; set; }

    internal JsonClient(TcpClient tcp)
    {
        _tcp = tcp;
        _tcp.NoDelay = true;
        _stream = tcp.GetStream();
        Remote = tcp.Client.RemoteEndPoint?.ToString() ?? "?";
    }

    internal NetworkStream Stream => _stream;

    public async Task SendAsync(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await _sendLock.WaitAsync().ConfigureAwait(false);
        try { await _stream.WriteAsync(bytes).ConfigureAwait(false); }
        catch (Exception) { /* client went away; the read loop will clean up */ }
        finally { _sendLock.Release(); }
    }

    public void Dispose()
    {
        try { _tcp.Close(); } catch { }
        _sendLock.Dispose();
    }
}

/// <summary>A TCP listener whose clients send JSON objects with no framing.</summary>
public abstract class TcpJsonListener : IDisposable
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    protected readonly ConcurrentDictionary<JsonClient, byte> Clients = new();

    public int Port { get; private set; }
    public bool BindAllInterfaces { get; }
    public string? Error { get; private set; }
    public bool IsListening => _listener is not null && Error is null;
    public int ClientCount => Clients.Count;
    public abstract string Name { get; }

    protected TcpJsonListener(int port, bool bindAllInterfaces)
    {
        Port = port;
        BindAllInterfaces = bindAllInterfaces;
    }

    public event Action<string>? Log;
    protected void Info(string message) => Log?.Invoke($"[{Name}] {message}");

    public void Start()
    {
        _cts = new CancellationTokenSource();
        try
        {
            _listener = new TcpListener(BindAllInterfaces ? IPAddress.Any : IPAddress.Loopback, Port);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            Error = null;
            Info($"listening on {(BindAllInterfaces ? "all interfaces" : "127.0.0.1")}:{Port}");
            _ = AcceptLoop(_cts.Token);
        }
        catch (SocketException ex)
        {
            Error = ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? $"port {Port} is already in use (is GSPro or another sim running?)"
                : ex.Message;
            Info("could not start: " + Error);
            _listener = null;
        }
    }

    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener is not null)
        {
            TcpClient tcp;
            try { tcp = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (Exception) { break; }
            var client = new JsonClient(tcp);
            Clients[client] = 0;
            Info($"client connected from {client.Remote}");
            _ = ReadLoop(client, ct);
        }
    }

    private async Task ReadLoop(JsonClient client, CancellationToken ct)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var splitter = new JsonStreamSplitter();
        var bytes = new byte[8192];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        try
        {
            await OnConnectedAsync(client).ConfigureAwait(false);
            while (!ct.IsCancellationRequested)
            {
                int n = await client.Stream.ReadAsync(bytes, ct).ConfigureAwait(false);
                if (n == 0) break;
                int c = decoder.GetChars(bytes, 0, n, chars, 0);
                foreach (var json in splitter.Push(new string(chars, 0, c)))
                {
                    try { await OnMessageAsync(client, json).ConfigureAwait(false); }
                    catch (Exception ex) { Info("error handling message: " + ex.Message); }
                }
            }
        }
        catch (Exception) { /* connection dropped */ }
        finally
        {
            Clients.TryRemove(client, out _);
            OnDisconnected(client);
            client.Dispose();
            Info($"client {client.Remote} disconnected");
        }
    }

    protected virtual Task OnConnectedAsync(JsonClient client) => Task.CompletedTask;
    protected abstract Task OnMessageAsync(JsonClient client, string json);
    protected virtual void OnDisconnected(JsonClient client) { }

    public async Task BroadcastAsync(string json)
    {
        foreach (var c in Clients.Keys) await c.SendAsync(json).ConfigureAwait(false);
    }

    public virtual void Dispose()
    {
        _cts?.Cancel();
        try { _listener?.Stop(); } catch { }
        foreach (var c in Clients.Keys) c.Dispose();
        Clients.Clear();
        _listener = null;
    }
}

public sealed class OpenConnectListener : TcpJsonListener
{
    private readonly InputHub _hub;
    public override string Name => "Open Connect";

    public OpenConnectListener(InputHub hub, int port, bool bindAll) : base(port, bindAll) => _hub = hub;

    protected override async Task OnConnectedAsync(JsonClient client)
    {
        // Tell the new device who is playing and with what club (devices switch to putting mode on "PT").
        await client.SendAsync(OpenConnect.PlayerInfo(_hub.RightHanded, _hub.ClubCode)).ConfigureAwait(false);
    }

    protected override async Task OnMessageAsync(JsonClient client, string json)
    {
        switch (OpenConnect.Parse(json, _hub.ClubCode == "PT"))
        {
            case OpenConnect.Shot s:
                if (_hub.Submit(s.Data, out string reason))
                    await client.SendAsync(OpenConnect.ShotReceivedResponse()).ConfigureAwait(false);
                else
                    await client.SendAsync(OpenConnect.ErrorResponse(reason)).ConfigureAwait(false);
                break;
            case OpenConnect.Status st:
                client.State = st.DeviceId;
                _hub.ReportStatus(new DeviceStatus(InputSource.OpenConnect, st.DeviceId, true, st.Ready, st.BallDetected));
                if (st.IsHeartbeat) await client.SendAsync(OpenConnect.ShotReceivedResponse()).ConfigureAwait(false);
                break;
            case OpenConnect.Invalid inv:
                Info("ignored message: " + inv.Reason);
                await client.SendAsync(OpenConnect.ErrorResponse(inv.Reason)).ConfigureAwait(false);
                break;
        }
    }

    protected override void OnDisconnected(JsonClient client) =>
        _hub.ReportStatus(new DeviceStatus(InputSource.OpenConnect, client.State as string ?? client.Remote, false, null, null));
}

public sealed class E6Listener : TcpJsonListener
{
    private readonly InputHub _hub;
    private readonly ConcurrentDictionary<JsonClient, Timer> _pingTimers = new();
    public override string Name => "Garmin (E6 route)";
    /// <summary>Pause between the after-shot messages; the Garmin app needs a moment between them.</summary>
    public TimeSpan AfterShotPause { get; init; } = TimeSpan.FromMilliseconds(500);

    public E6Listener(InputHub hub, int port) : base(port, bindAllInterfaces: true) => _hub = hub;

    protected override Task OnConnectedAsync(JsonClient client)
    {
        var session = new E6Session();
        client.State = session;
        _hub.ReportStatus(new DeviceStatus(InputSource.E6, "Garmin (E6 route)", true, null, null));
        _pingTimers[client] = new Timer(_ =>
        {
            if (session.PongReceived) _ = client.SendAsync(session.Ping());
        }, null, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
        return Task.CompletedTask;
    }

    protected override async Task OnMessageAsync(JsonClient client, string json)
    {
        if (client.State is not E6Session session) return;
        var r = session.Handle(json);
        foreach (var reply in r.Replies) await client.SendAsync(reply).ConfigureAwait(false);
        if (r.Shot is not null)
        {
            _hub.Submit(r.Shot, out _);
            foreach (var m in session.AfterShotMessages())
            {
                await Task.Delay(AfterShotPause).ConfigureAwait(false);
                await client.SendAsync(m).ConfigureAwait(false);
            }
        }
        if (r.Disconnect) client.Dispose();
    }

    protected override void OnDisconnected(JsonClient client)
    {
        if (_pingTimers.TryRemove(client, out var t)) t.Dispose();
        _hub.ReportStatus(new DeviceStatus(InputSource.E6, "Garmin (E6 route)", false, null, null));
    }
}

public sealed class OpenGolfSimListener : TcpJsonListener
{
    private readonly InputHub _hub;
    public override string Name => "OpenGolfSim API";
    public OpenGolfSimListener(InputHub hub, int port) : base(port, bindAllInterfaces: false) => _hub = hub;

    protected override Task OnMessageAsync(JsonClient client, string json)
    {
        switch (OpenGolfSim.Parse(json))
        {
            case OpenGolfSim.Shot s: _hub.Submit(s.Data, out _); break;
            case OpenGolfSim.Status st: _hub.ReportStatus(new DeviceStatus(InputSource.OpenGolfSim, "OpenGolfSim client", true, st.Ready, null)); break;
        }
        return Task.CompletedTask;
    }
}

/// <summary>Connects to a Flight Relay hub or launch monitor and keeps reconnecting.</summary>
public sealed class FrpClient : IDisposable
{
    private readonly InputHub _hub;
    private readonly Uri _url;
    private readonly string _actorId;
    private readonly FrpAccumulator _acc = new();
    private CancellationTokenSource? _cts;
    public bool Connected { get; private set; }
    public event Action<string>? Log;

    public FrpClient(InputHub hub, string url)
    {
        _hub = hub;
        _url = new Uri(url);
        _actorId = Convert.ToHexString(Guid.NewGuid().ToByteArray(), 0, 8).ToLowerInvariant();
    }

    public void Start()
    {
        _cts = new CancellationTokenSource();
        _ = Run(_cts.Token);
    }

    private async Task Run(CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        while (!ct.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            try
            {
                await ws.ConnectAsync(_url, ct).ConfigureAwait(false);
                Connected = true;
                Log?.Invoke($"[Flight Relay] connected to {_url}");
                await Send(ws, FrpAccumulator.ActorMessage(_actorId), ct);
                await Send(ws, FrpAccumulator.SyncMessage(_actorId), ct);
                var heartbeat = Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
                        await Send(ws, FrpAccumulator.ActorMessage(_actorId), ct);
                        if (_acc.Poll() is { } late) _hub.Submit(late, out _);
                    }
                }, ct);

                var sb = new StringBuilder();
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var res = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    sb.Append(Encoding.UTF8.GetString(buffer, 0, res.Count));
                    if (!res.EndOfMessage) continue;
                    var r = _acc.Handle(sb.ToString());
                    sb.Clear();
                    if (r.Status is not null) _hub.ReportStatus(r.Status);
                    if (r.Shot is not null) _hub.Submit(r.Shot, out _);
                }
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            catch (Exception) { break; }
            if (Connected) Log?.Invoke("[Flight Relay] disconnected");
            Connected = false;
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false); } catch { break; }
        }
    }

    private static async Task Send(ClientWebSocket ws, string json, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open) return;
        try { await ws.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, true, ct).ConfigureAwait(false); }
        catch (Exception) { }
    }

    public void Dispose() => _cts?.Cancel();
}
