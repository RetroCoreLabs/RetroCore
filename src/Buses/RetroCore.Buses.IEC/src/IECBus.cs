//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.IEC
{
    /// <summary>Raised when the wired-OR bus state changes (any line edge).</summary>
    /// <param name="busState">The new bus state (the OR of every device's pulled-low lines).</param>
    public delegate void IECBusChanged(IECLine busState);

    /// <summary>
    /// Low-level bus-activity hook: raised on every settled line change with BOTH the previous and
    /// the new wired-OR state, so a debugger / UI / unit test can see exactly which line(s) edged
    /// (<c>previous ^ current</c>) and in which direction. This is the IEC analogue of the SystemBus
    /// <c>MemoryAccessed</c> low-level event — a named delegate with direct parameters, no EventArgs.
    /// </summary>
    /// <param name="previous">The wired-OR bus state before this change.</param>
    /// <param name="current">The wired-OR bus state after this change.</param>
    public delegate void IECBusActivity(IECLine previous, IECLine current);

    /// <summary>
    /// The passive, signal-level Commodore IEC serial bus. Every attached device
    /// (the controller and the peripherals) contributes a set of lines it is
    /// pulling low; the bus state is the wired-OR of all contributions, and every
    /// device is notified on each edge.
    /// </summary>
    /// <remarks>
    /// Mirrors the wired-OR model of <c>SCSIBus</c>. Because peripherals respond to
    /// an edge by driving their own lines (the CLK/DATA handshake), the update is
    /// run to a fixed point — a device that changes a line during notification
    /// triggers another recompute — with a safety cap to bound pathological cases.
    /// </remarks>
    public sealed class IECBus : ISchedulableDevice, IBusTraceProvider
    {
        // The bus's one trace for bus.* / the MCP / the window; built on first ask, joins
        // OnBusActivity only while it records or a window watches.
        private IecBusActivitySource? _trace;

        private const int MaxSettleIterations = 64;

        private readonly List<IECDevice> _devices = new List<IECDevice>();
        private bool _updating;
        private bool _dirty;

        // Optional high-level protocol sniffer (commands/data bytes). Null until attached; the bus
        // is the right owner because a passive sniffer reconstructs the byte stream from the wire,
        // so it works for HLE devices AND genuine-ROM LLE drives alike.
        private IIecBusMonitor? _monitor;

        /// <summary>The current wired-OR bus state.</summary>
        public IECLine BusState { get; private set; }

        /// <summary>Raised after the bus settles to a new state.</summary>
        public event IECBusChanged? OnBusChanged;

        /// <summary>
        /// Low-level diagnostic hook raised after the bus settles, carrying BOTH the previous and the
        /// new state so a debugger / UI / unit test sees the exact edge. Opt-in (null until attached);
        /// zero overhead when no subscriber, like the SystemBus <c>MemoryAccessed</c> event.
        /// </summary>
        public event IECBusActivity? OnBusActivity;

        /// <summary>
        /// Gets the bus's one trace for the bus.* commands, the MCP tools and the bus activity
        /// window, building it on the first call. It costs nothing until it records or a window
        /// watches it.
        /// </summary>
        /// <param name="name">The bus's registered name, normally "IEC".</param>
        /// <param name="clock">What stamps each record; null stamps 0.</param>
        /// <returns>The trace.</returns>
        public IBusTraceSource GetBusTrace(string name, BusTraceClock? clock)
        {
            if (_trace == null)
            {
                _trace = new IecBusActivitySource(name, this) { Clock = clock };
            }
            return _trace;
        }

        /// <summary>
        /// A machine moved a file without the bus (a fast load straight from the drive into
        /// memory): the trace, while it records, keeps one record saying so in plain words, since
        /// the bus itself saw nothing. Costs one null check and one flag check otherwise.
        /// </summary>
        /// <param name="device">The device number, e.g. 8.</param>
        /// <param name="fileName">The file name as the program asked for it.</param>
        /// <param name="bytes">The bytes put into memory.</param>
        public void NoteBusSkipped(int device, string fileName, int bytes)
        {
            _trace?.RecordBusSkipped(device, fileName, bytes);
        }

        /// <summary>
        /// Attach a high-level protocol monitor (sniffer). The bus feeds it every settled edge; the
        /// monitor decodes ATN commands and data bytes and raises its own high-level events. Passing
        /// <c>null</c> detaches. Only one monitor at a time (chain via a fan-out monitor if needed).
        /// </summary>
        /// <param name="monitor">The monitor to attach, or <c>null</c> to detach.</param>
        public void AttachMonitor(IIecBusMonitor? monitor)
        {
            _monitor = monitor;
        }

        /// <summary>Attach a device (controller or peripheral) to the bus.</summary>
        /// <param name="device">The device to attach.</param>
        public void AddDevice(IECDevice device)
        {
            _devices.Add(device);
            device.AttachBus(this);
            RequestUpdate();
        }

        /// <summary>
        /// Detach a previously attached device from the bus. The device releases all
        /// its lines (it no longer contributes to the wired-OR) and the bus is
        /// re-settled. Used to swap a peripheral seat — e.g. replace an HLE drive on
        /// a device number with the LLE drive serving the same number, so only one
        /// device answers that address. A no-op when the device was never attached.
        /// </summary>
        /// <param name="device">The device to detach.</param>
        /// <returns>True when the device was attached and is now removed.</returns>
        public bool RemoveDevice(IECDevice device)
        {
            if (!_devices.Remove(device))
            {
                return false;
            }
            // The detached device no longer pulls any line; re-settle the wired-OR so
            // the lines it had been holding float back high (unless another device holds them).
            RequestUpdate();
            return true;
        }

        /// <summary>True when the given line (or any line in the mask) is asserted on the bus.</summary>
        /// <param name="line">Line(s) to test.</param>
        /// <returns>Whether the line is pulled low.</returns>
        public bool IsAsserted(IECLine line) => (BusState & line) != 0;

        /// <summary>
        /// <see cref="ISchedulableDevice"/> entry point — advance the bus one machine cycle.
        /// </summary>
        /// <remarks>
        /// The bus is registered with the machine's DeviceScheduler at the CPU clock rather
        /// than being clocked by hand from the run loop, which is what the C64, C128 and
        /// Commodore LCD used to do. That keeps the drive handshake timing (EOI window, bit
        /// pacing) on the same tick wheel as every other chip instead of a second, parallel
        /// one that could drift from it.
        /// </remarks>
        /// <param name="tick">
        /// Scheduler timing payload; unused — one tick is one machine cycle.
        /// </param>
        public void Clock(in SchedulerTick tick) => Clock();

        /// <summary>
        /// Advance every attached device by one machine clock tick. A machine that
        /// hosts a true LLE drive (6502 + ROM) registers the bus with its scheduler
        /// and calls this each cycle; the LLE device steps its CPU in
        /// <see cref="IECDevice.Tick"/> and drives the bus lines from its own ROM.
        /// HLE devices are no-ops, so this is cheap when only HLE peripherals are
        /// present.
        /// </summary>
        public void Clock()
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                if (_devices[i].NeedsClock)
                {
                    _devices[i].Tick();
                }
            }
        }

        /// <summary>True when any attached device needs machine-clock ticks (an LLE drive is present).</summary>
        public bool HasClockedDevices
        {
            get
            {
                for (int i = 0; i < _devices.Count; i++)
                {
                    if (_devices[i].NeedsClock)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>Reset every attached device and the bus state.</summary>
        public void Reset()
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                _devices[i].Reset();
            }
            RequestUpdate();
        }

        /// <summary>
        /// Recompute the wired-OR state and notify devices, iterating until the bus
        /// settles (handshakes converge in a few passes).
        /// </summary>
        internal void RequestUpdate()
        {
            if (_updating)
            {
                _dirty = true;
                return;
            }

            _updating = true;
            int iterations = 0;
            do
            {
                _dirty = false;

                IECLine state = IECLine.None;
                for (int i = 0; i < _devices.Count; i++)
                {
                    state |= _devices[i].OutputLines;
                }

                if (state != BusState)
                {
                    IECLine previous = BusState;
                    BusState = state;
                    for (int i = 0; i < _devices.Count; i++)
                    {
                        // A device may assert/release lines here, setting _dirty.
                        _devices[i].NotifyBusChanged(state);
                    }
                    OnBusChanged?.Invoke(state);
                    OnBusActivity?.Invoke(previous, state);
                    // Feed the optional high-level protocol sniffer (commands/data bytes).
                    _monitor?.OnBusEdge(previous, state);
                }
            }
            while (_dirty && ++iterations < MaxSettleIterations);

            _updating = false;
        }
    }
}
