//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Buses.Econet
{
    /// <summary>
    /// The Econet network as a frame switch: every attached station has a number, and a
    /// transmitted frame is delivered to the station named by the frame's destination byte
    /// (or to all stations for a broadcast). The four-way handshake is carried as a
    /// sequence of individual frames the stations' ROMs exchange — the bus just routes
    /// each one.
    /// </summary>
    /// <remarks>
    /// Mirrors the role of <c>IECBus</c> (device list, low-level activity hook, optional
    /// high-level sniffer), but Econet is frame-routed, not a wired-OR of signal lines.
    /// The bit-level wired-AND CLK/DATA wire is a later LLE addition.
    /// </remarks>
    public sealed class EconetBus : IBusTraceProvider
    {
        private readonly List<EconetDevice> _devices = new List<EconetDevice>();

        // The bus's one trace for bus.* / the MCP / the window; built on first ask, joins
        // OnFrameRouted only while it records or a window watches.
        private EconetBusActivitySource? _trace;

        // The trace while it records or a window watches: told about each frame before
        // OnFrameRouted, so its order is the order frames crossed the bus.
        private EconetBusActivitySource? _observer;
        private IEconetBusMonitor? _monitor;

        /// <summary>
        /// Low-level diagnostic hook raised for every routed frame, carrying the source +
        /// destination station and the bytes. Opt-in (null until subscribed); zero overhead
        /// otherwise, like the IEC <c>OnBusActivity</c> hook.
        /// </summary>
        public event EconetBusActivity? OnFrameRouted;

        /// <summary>
        /// Attach a high-level protocol monitor (sniffer). The bus feeds it every routed
        /// frame; the monitor decodes the Econet header and raises its own events. Passing
        /// <c>null</c> detaches.
        /// </summary>
        /// <param name="monitor">The monitor to attach, or <c>null</c> to detach.</param>
        public void AttachMonitor(IEconetBusMonitor? monitor)
        {
            _monitor = monitor;
        }

        /// <summary>
        /// Gets the bus's one trace for the bus.* commands, the MCP tools and the bus activity
        /// window, building it on the first call. It costs nothing until it records or a window
        /// watches it.
        /// </summary>
        /// <param name="name">The bus's registered name, normally "Econet".</param>
        /// <param name="clock">What stamps each record; null stamps 0.</param>
        /// <returns>The trace.</returns>
        public IBusTraceSource GetBusTrace(string name, BusTraceClock? clock)
        {
            if (_trace == null)
            {
                _trace = new EconetBusActivitySource(name, this) { Clock = clock };
            }
            return _trace;
        }

        /// <summary>Set or clear the trace that sees each frame first. Called by the trace.</summary>
        /// <param name="observer">The trace, or null.</param>
        internal void SetFrameObserver(EconetBusActivitySource? observer)
        {
            _observer = observer;
        }

        /// <summary>Attach a station to the bus.</summary>
        /// <param name="device">The station to attach.</param>
        public void AddDevice(EconetDevice device)
        {
            _devices.Add(device);
            device.AttachBus(this);
        }

        /// <summary>
        /// Detach a station from the bus. A no-op if it was never attached. The station no
        /// longer sends on this bus afterwards (it used to keep a reference and go on routing its
        /// frames here).
        /// </summary>
        /// <param name="device">The station to detach.</param>
        /// <returns>True when the station was attached and is now removed.</returns>
        public bool RemoveDevice(EconetDevice device)
        {
            if (!_devices.Remove(device))
            {
                return false;
            }
            device.DetachBus(this);
            return true;
        }

        /// <summary>Reset every attached station.</summary>
        public void Reset()
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                _devices[i].Reset();
            }
        }

        /// <summary>
        /// Route a frame from <paramref name="sender"/> to the station named by the frame's
        /// destination byte (<c>frame[0]</c>); broadcast (255) delivers to every other
        /// station. The sender never receives its own frame. Frames shorter than one byte,
        /// or addressed to an absent station, are dropped (no listener).
        /// </summary>
        /// <param name="sender">The transmitting station.</param>
        /// <param name="frame">The frame bytes (header + data).</param>
        internal void RouteFrame(EconetDevice sender, ReadOnlySpan<byte> frame)
        {
            if (frame.Length < 1) return;

            int dest = frame[0];
            int src = sender.StationNumber;

            _observer?.ObserveFrame(src, dest, frame);
            OnFrameRouted?.Invoke(src, dest, frame);
            _monitor?.OnFrame(src, dest, frame);

            bool broadcast = dest == EconetStation.Broadcast;
            for (int i = 0; i < _devices.Count; i++)
            {
                EconetDevice device = _devices[i];
                if (device == sender) continue;
                if (broadcast || device.StationNumber == dest)
                {
                    device.DeliverFrame(frame);
                }
            }
        }
    }
}
