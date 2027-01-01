//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Buses.IEC
{
    /// <summary>Told which device pulls what, before the bus takes on its new state.</summary>
    /// <param name="devices">The devices on the bus, each with its output lines.</param>
    /// <param name="before">The lines before.</param>
    /// <param name="after">The lines after.</param>
    internal delegate void IecOutputsChanged(IReadOnlyList<IECDevice> devices, IECLine before, IECLine after);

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

    /// <summary>Is told that the clocks the bus's trace asked to wait have passed.</summary>
    internal delegate void IecTraceWaitOver();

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
    public sealed class IECBus : IWakeableDevice, IBusTraceProvider, IIecDriveStates
    {
        // The bus's one trace for bus.* / the MCP / the window; built on first ask, joins
        // OnBusActivity only while it records or a window watches.
        private IecBusActivitySource? _trace;

        private const int MaxSettleIterations = 64;

        private readonly List<IECDevice> _devices = new List<IECDevice>();
        private bool _updating;

        // Brings the devices up to now before a line changes: the scheduler skips the clocks in
        // which they only count.
        private DeviceWake? _wake;
        private bool _dirty;

        // A wait the trace asked for: the clocks left of it, and whom to tell when it is over.
        private long _traceWait;
        private IecTraceWaitOver? _traceWaitOver;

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
        /// Gets or sets who is told, each time the bus works out its lines, which device pulls what.
        /// The bus's own trace, while it records; null otherwise.
        /// </summary>
        internal IecOutputsChanged? LineWatcher { get; set; }

        /// <summary>Gets the devices on the bus, the computer among them.</summary>
        internal IReadOnlyList<IECDevice> Devices => _devices;

        /// <inheritdoc/>
        public IecDriveState? ReadDriveState(int device)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                if (_devices[i].DeviceNumber == device && _devices[i] is IIecDriveStateSource source)
                {
                    return source.ReadDriveState();
                }
            }
            return null;
        }

        /// <inheritdoc/>
        public IIecFrontPanel? FrontPanelOf(int device)
        {
            for (int i = 0; i < _devices.Count; i++)
            {
                if (_devices[i].DeviceNumber == device && _devices[i] is IIecFrontPanel panel)
                {
                    return panel;
                }
            }
            return null;
        }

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
        /// A machine loaded a file without the bus and it went well; the same as
        /// <see cref="NoteShortcut"/> with <see cref="IecShortcut.Load"/> and no error.
        /// </summary>
        /// <param name="device">The device number, e.g. 8.</param>
        /// <param name="fileName">The file name as the program asked for it.</param>
        /// <param name="bytes">The bytes put into memory.</param>
        public void NoteBusSkipped(int device, string fileName, int bytes)
        {
            NoteShortcut(IecShortcut.Load, device, fileName, bytes, string.Empty);
        }

        /// <summary>
        /// A machine moved a file without the bus (straight between the drive and memory), or tried
        /// to: the trace, while it records, keeps one record saying so in plain words, since the bus
        /// itself saw nothing. Costs one null check and one flag check otherwise.
        /// </summary>
        /// <param name="what">Load or save.</param>
        /// <param name="device">The device number, e.g. 8.</param>
        /// <param name="fileName">The file name as the program asked for it.</param>
        /// <param name="bytes">The bytes moved; 0 when it went wrong.</param>
        /// <param name="error">What went wrong, in the words the user sees, e.g. FILE NOT FOUND; empty when nothing did.</param>
        public void NoteShortcut(IecShortcut what, int device, string fileName, int bytes, string error)
        {
            _trace?.RecordShortcut(what, device, fileName, bytes, error);
        }

        /// <summary>
        /// A machine handed a fast serial byte over whole, from the serial register of one chip to the
        /// serial register of the other, so its bits are not on the lines: the trace, while it records,
        /// keeps the byte and marks it so. Costs one null check and one flag check otherwise.
        /// </summary>
        /// <param name="device">The drive that sends or takes the byte.</param>
        /// <param name="value">The byte.</param>
        /// <param name="fromDevice">True when the drive sends it, false when the computer does.</param>
        public void NoteFastByte(int device, byte value, bool fromDevice)
        {
            _trace?.RecordFastByte(device, value, fromDevice);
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
        /// The call; it stands for one machine cycle and those skipped before it.
        /// </param>
        public void Clock(in SchedulerTick tick)
        {
            long clocks = tick.Clocks;
            if (_traceWait > 0)
            {
                _traceWait -= clocks;
                if (_traceWait <= 0)
                {
                    IecTraceWaitOver? over = _traceWaitOver;
                    _traceWait = 0;
                    _traceWaitOver = null;
                    over?.Invoke();
                }
            }
            while (clocks > 0)
            {
                long idle = clocks == 1 ? 0 : Math.Min(DeviceClocksUntilWork(), clocks);
                if (idle > 0)
                {
                    for (int i = 0; i < _devices.Count; i++)
                    {
                        _devices[i].SkipClocks(idle);
                    }
                    clocks -= idle;
                }
                else
                {
                    Clock();
                    clocks--;
                }
            }
        }

        /// <summary>
        /// How many clocks the bus gets in a second of machine time, for a device that has a clock of
        /// its own; 0 when no scheduler clocks the bus and its owner calls <see cref="Clock()"/> itself.
        /// </summary>
        public long ClocksPerSecond { get; private set; }

        /// <inheritdoc/>
        public void AttachWake(DeviceWake wake, double clockHz)
        {
            _wake = wake;
            ClocksPerSecond = (long)Math.Round(clockHz);
        }

        /// <summary>The clocks until the first device on the bus has something to do by itself.</summary>
        /// <returns>The clocks that only count; until woken when every device waits for a line.</returns>
        public long ClocksUntilWork()
        {
            long clocks = DeviceClocksUntilWork();

            // The clock on which a wait of the trace ends is work: the clocks before it only count.
            return _traceWait > 0 ? Math.Min(clocks, _traceWait - 1) : clocks;
        }

        /// <summary>
        /// Has the bus tell the trace when so many of its clocks have passed. One wait at a time: a
        /// new one takes the place of the one before.
        /// </summary>
        /// <param name="clocks">The clocks to wait, at least 1.</param>
        /// <param name="over">Called on the machine's thread when they have passed.</param>
        /// <returns>False when no scheduler clocks the bus, so it cannot count: nothing is waited for.</returns>
        internal bool TellTraceAfter(long clocks, IecTraceWaitOver over)
        {
            if (ClocksPerSecond <= 0)
            {
                return false;
            }
            _traceWait = Math.Max(1, clocks);
            _traceWaitOver = over;
            return true;
        }

        /// <summary>Drops the wait of the trace, if one runs.</summary>
        internal void ForgetTraceWait()
        {
            _traceWait = 0;
            _traceWaitOver = null;
        }

        private long DeviceClocksUntilWork()
        {
            long clocks = IWakeableDevice.NoWorkUntilWoken;
            for (int i = 0; i < _devices.Count && clocks > 0; i++)
            {
                clocks = Math.Min(clocks, _devices[i].ClocksUntilWork());
            }
            return clocks;
        }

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

            _wake?.Invoke();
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

                // Who pulls what, for the trace: also when the line itself stays as it was because
                // somebody else pulls it too. Null unless the trace is on.
                LineWatcher?.Invoke(_devices, BusState, state);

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
