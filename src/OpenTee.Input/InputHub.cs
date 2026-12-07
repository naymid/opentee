using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace OpenTee.Input;

public sealed record InputSettings
{
    public bool OpenConnectEnabled { get; init; } = true;
    public int OpenConnectPort { get; init; } = Protocols.OpenConnect.DefaultPort;
    /// <summary>Listen on the network too (for a connector running on another PC). Off = this PC only.</summary>
    public bool OpenConnectAllowNetwork { get; init; }

    /// <summary>Garmin Golf app route. Off by default; it imitates another vendor's software.</summary>
    public bool E6Enabled { get; init; }
    public int E6Port { get; init; } = Protocols.E6Session.DefaultPort;

    public bool FlightRelayEnabled { get; init; } = true;
    public string FlightRelayUrl { get; init; } = Protocols.FrpAccumulator.DefaultUrl;

    public bool OpenGolfSimEnabled { get; init; } = true;
    public int OpenGolfSimPort { get; init; } = Protocols.OpenGolfSim.DefaultPort;
}

public abstract record InputEvent;
public sealed record ShotEvent(ShotData Shot) : InputEvent;
public sealed record StatusEvent(DeviceStatus Status) : InputEvent;
public sealed record LogEvent(string Message) : InputEvent;

/// <summary>
/// Owns every shot listener. Network threads put events on a queue; the game drains it on its main thread
/// with <see cref="TryDequeue"/>. Shots that look like sensor glitches are rejected and logged.
/// </summary>
public sealed class InputHub : IDisposable
{
    private readonly ConcurrentQueue<InputEvent> _events = new();
    private readonly List<IDisposable> _parts = new();
    private readonly List<TcpJsonListener> _listeners = new();
    private OpenConnectListener? _openConnect;
    private FrpClient? _frp;

    public InputSettings Settings { get; }
    public bool RightHanded { get; private set; } = true;
    public string ClubCode { get; private set; } = "DR";
    public IReadOnlyList<TcpJsonListener> Listeners => _listeners;
    public bool FlightRelayConnected => _frp?.Connected ?? false;

    public InputHub(InputSettings? settings = null) => Settings = settings ?? new InputSettings();

    public void Start()
    {
        if (Settings.OpenConnectEnabled)
            Add(_openConnect = new OpenConnectListener(this, Settings.OpenConnectPort, Settings.OpenConnectAllowNetwork));
        if (Settings.E6Enabled)
            Add(new E6Listener(this, Settings.E6Port));
        if (Settings.OpenGolfSimEnabled)
            Add(new OpenGolfSimListener(this, Settings.OpenGolfSimPort));
        if (Settings.FlightRelayEnabled)
        {
            _frp = new FrpClient(this, Settings.FlightRelayUrl);
            _frp.Log += m => _events.Enqueue(new LogEvent(m));
            _frp.Start();
            _parts.Add(_frp);
        }
    }

    private void Add(TcpJsonListener l)
    {
        l.Log += m => _events.Enqueue(new LogEvent(m));
        l.Start();
        _listeners.Add(l);
        _parts.Add(l);
    }

    /// <summary>Accepts a shot from any source (also the on-screen shot simulator). Returns false if rejected.</summary>
    public bool Submit(ShotData shot, out string reason)
    {
        if (!shot.IsPlausible(out reason))
        {
            _events.Enqueue(new LogEvent($"Rejected shot from {shot.DeviceId}: {reason}"));
            return false;
        }
        _events.Enqueue(new ShotEvent(shot));
        return true;
    }

    public void ReportStatus(DeviceStatus status) => _events.Enqueue(new StatusEvent(status));

    public bool TryDequeue(out InputEvent? e) => _events.TryDequeue(out e);

    /// <summary>Tell connected devices the player and club (Open Connect 201). "PT" puts devices in putting mode.</summary>
    public void SetPlayer(bool rightHanded, string clubCode)
    {
        bool changed = rightHanded != RightHanded || clubCode != ClubCode;
        RightHanded = rightHanded;
        ClubCode = clubCode;
        if (changed && _openConnect is not null)
            _ = _openConnect.BroadcastAsync(Protocols.OpenConnect.PlayerInfo(rightHanded, clubCode));
    }

    public void Dispose()
    {
        foreach (var p in _parts) p.Dispose();
        _parts.Clear();
        _listeners.Clear();
    }
}
