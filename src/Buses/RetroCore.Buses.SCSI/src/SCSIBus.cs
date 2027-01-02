//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// The SCSI bus: eighteen wired-OR lines and the devices on them.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.
//
// The bus knows nothing of phases. The standard gives every rule of a phase to the devices
// (S1 5.1, p.31 and following), and a bus is only the lines between them.

using System.Numerics;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Common;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// A SCSI bus.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The lines. Nine control lines and nine data lines, eight data bits and one parity bit
    /// (S1 4.6, p.27; S2 5.6, p.32). Every device on the bus has its own set of all eighteen and
    /// drives a line by setting its own bit. The bus shows, for each line, the OR of all devices:
    /// a line is true when at least one device drives it, and nobody drives a line false
    /// (S1 4.6.1 and 4.6.2, p.28).
    /// </para>
    /// <para>
    /// Telling of a change. This part is not in the standard; it is how this program stands in for
    /// the wires. When a device changes its own control lines and the OR changes with them, the bus
    /// tells, in this order: the <see cref="OnBusActivity"/> event, the one attached monitor, and
    /// then every device but the one that made the change, in the order the devices were attached,
    /// and of those only the ones that watch a line that changed. A device may change a line while
    /// it is being told; that change is worked through in full before the first round goes on. A
    /// change of the data lines tells nobody: data is read at a control edge.
    /// </para>
    /// <para>
    /// Clocks. <see cref="Clock"/> gives every device one clock, in the order of attachment.
    /// <see cref="Run"/> gives a number of clocks and steps over those in which no device has
    /// anything to do.
    /// </para>
    /// </remarks>
    public class SCSIBus : IBusTraceProvider
    {
        /// <summary>
        /// The number of places on a bus. The standard has eight devices on a bus (S1 4.6, p.27); the
        /// places here are more, so that a board can keep a line host or a second chip beside eight
        /// devices.
        /// </summary>
        /// <remarks>
        /// The number is this program's own.
        /// </remarks>
        private const int MaxDevices = 16;

        /// <summary>
        /// Bit 8 of a device's data value is its parity line, DB(P).
        /// </summary>
        private const ushort ParityLine = 0x100;

        /// <summary>
        /// The names of the eight values of the three phase signals.
        /// </summary>
        public readonly string[] ScsiPhaseDescription = SCSIDevice.PhaseNames;

        // One entry for each place. A free place has no device and drives nothing.
        private readonly SCSIDevice?[] _devices = new SCSIDevice?[MaxDevices];
        private readonly uint[] _drivenControl = new uint[MaxDevices];
        private readonly ushort[] _drivenData = new ushort[MaxDevices];
        private readonly uint[] _watched = new uint[MaxDevices];

        // The places in use, in the order their devices were attached.
        private readonly int[] _order = new int[MaxDevices];
        private int _count;

        // What the lines show: the OR of all places.
        private uint _control;
        private ushort _data;

        private IScsiBusMonitor? _monitor;
        private ScsiBusActivitySource? _trace;
        private SCSIDevice.LogMask _logFilter = SCSIDevice.LogMask.None;

        /// <summary>
        /// A listener to every change of the control lines.
        /// </summary>
        /// <param name="previous">
        /// The control lines before the change.
        /// </param>
        /// <param name="current">
        /// The control lines after the change.
        /// </param>
        /// <param name="data">
        /// The data lines at the moment of the change.
        /// </param>
        public delegate void SCSIBusActivity(SCSIControl previous, SCSIControl current, byte data);

        /// <summary>
        /// Raised on every change of the OR of the control lines, before any device is told.
        /// </summary>
        public event SCSIBusActivity? OnBusActivity;

        /// <summary>
        /// Makes a bus with no devices: every line is false.
        /// </summary>
        public SCSIBus()
        {
        }

        /// <summary>
        /// Gets or sets a value indicating whether the devices of this bus wait no time at all.
        /// </summary>
        /// <value>
        /// The value of <see cref="ScsiBusTimes.ZeroWaits"/> at the moment the bus was made. False:
        /// the devices wait the times of the standard.
        /// </value>
        public bool ZeroWaits { get; set; } = ScsiBusTimes.ZeroWaits;

        /// <summary>
        /// Gets the bus's one trace, building it on the first call.
        /// </summary>
        /// <param name="name">
        /// The name the machine gave the bus.
        /// </param>
        /// <param name="clock">
        /// What stamps each record with a time; null stamps 0.
        /// </param>
        /// <returns>
        /// The trace. The name and clock of the first call stay.
        /// </returns>
        public IBusTraceSource GetBusTrace(string name, BusTraceClock? clock)
        {
            _trace ??= new ScsiBusActivitySource(name, this) { Clock = clock };
            return _trace;
        }

        /// <summary>
        /// One bus clock: every device gets one clock, in the order of attachment.
        /// </summary>
        public void Clock()
        {
            // The count is read again on every turn: a device may attach or take off another
            // inside its clock.
            for (int i = 0; i < _count; i++)
            {
                _devices[_order[i]]!.Clock();
            }
        }

        /// <summary>
        /// Says how many bus clocks can pass before a device does something by itself.
        /// </summary>
        /// <returns>
        /// The number of clocks that can be skipped: the soonest step of any device, less the
        /// clock that does it. <see cref="long.MaxValue"/> when no device ever steps until a line
        /// wakes it.
        /// </returns>
        public long ClocksUntilWork()
        {
            long soonest = SoonestStep();
            return soonest == long.MaxValue ? long.MaxValue : soonest - 1;
        }

        /// <summary>
        /// Gives the bus a number of clocks. The result is the same as that many calls of
        /// <see cref="Clock"/>.
        /// </summary>
        /// <param name="clocks">
        /// The number of clocks.
        /// </param>
        public void Run(long clocks)
        {
            while (clocks > 0)
            {
                long soonest = SoonestStep();
                if (soonest == long.MaxValue)
                {
                    // No device counts anything down, so the clocks change nothing.
                    return;
                }

                long idle = soonest - 1;
                if (idle >= clocks)
                {
                    SkipAll(clocks);
                    return;
                }

                if (idle > 0)
                {
                    SkipAll(idle);
                    clocks -= idle;
                }

                // The clock in which a device steps is a real one for all of them: the device that
                // steps may change a line, and what the others then do in the same clock depends
                // on their place in the order.
                Clock();
                clocks--;
            }
        }

        /// <summary>
        /// Attaches a monitor, which is told of every change of the control lines after the
        /// <see cref="OnBusActivity"/> event and before the devices.
        /// </summary>
        /// <param name="monitor">
        /// The monitor, or null to take the present one off. A bus has one monitor at a time.
        /// </param>
        public void AttachMonitor(IScsiBusMonitor? monitor)
        {
            _monitor = monitor;
        }

        /// <summary>
        /// Puts a device on the bus.
        /// </summary>
        /// <param name="dev">
        /// The device.
        /// </param>
        /// <returns>
        /// The place of the device, 0 to 15, or -1 when every place is taken. A place whose device
        /// was taken off is given out again.
        /// </returns>
        public int AddDevice(SCSIDevice dev)
        {
            for (int place = 0; place < MaxDevices; place++)
            {
                if (_devices[place] == null)
                {
                    _devices[place] = dev;
                    _drivenControl[place] = 0;
                    _drivenData[place] = 0;
                    _watched[place] = 0;
                    _order[_count++] = place;
                    return place;
                }
            }

            return -1;
        }

        /// <summary>
        /// Writes a log line of the bus.
        /// </summary>
        /// <param name="message">
        /// The text.
        /// </param>
        public void Log(string message)
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
            {
                Logger.Log("SCSI bus: " + message, Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Writes a log line when its kind is switched on.
        /// </summary>
        /// <param name="mask">
        /// The kind of the message.
        /// </param>
        /// <param name="message">
        /// The text.
        /// </param>
        public void LogMasked(SCSIDevice.LogMask mask, string message)
        {
            if (Logs(mask))
            {
                Log(message);
            }
        }

        /// <summary>
        /// Writes a log line when its kind is switched on. The text is put together only then.
        /// </summary>
        /// <param name="mask">
        /// The kind of the message.
        /// </param>
        /// <param name="message">
        /// The text, as an interpolated string.
        /// </param>
        public void LogMasked(SCSIDevice.LogMask mask, [InterpolatedStringHandlerArgument("", nameof(mask))] ref ScsiLogText message)
        {
            if (Logs(mask))
            {
                Log(message.Take());
            }
        }

        /// <summary>
        /// Works out the parity line for a data byte.
        /// </summary>
        /// <param name="data">
        /// The eight data bits.
        /// </param>
        /// <returns>
        /// True when the parity line must be driven so that the number of true lines among the
        /// nine is odd: data parity is odd (S1 4.6, p.27; S2 5.6, p.32).
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool OddParity(byte data)
        {
            return (BitOperations.PopCount(data) & 1) == 0;
        }

        /// <summary>
        /// Takes a device off the bus. Its lines are let go, as when a device is unplugged, and
        /// its place is free for the next device.
        /// </summary>
        /// <param name="dev">
        /// The device. Nothing happens when it is not on this bus.
        /// </param>
        internal void RemoveDevice(SCSIDevice dev)
        {
            int place = dev.BusSlot;
            if (place < 0 || place >= MaxDevices || !ReferenceEquals(_devices[place], dev))
            {
                return;
            }

            // First out of the list, so that the device is told of nothing any more; then its
            // lines go, and the others see that.
            int at = Array.IndexOf(_order, place, 0, _count);
            Array.Copy(_order, at + 1, _order, at, _count - at - 1);
            _count--;
            _devices[place] = null;
            _watched[place] = 0;
            dev.BusSlot = -1;

            _drivenData[place] = 0;
            RegenerateData();
            uint had = _drivenControl[place];
            _drivenControl[place] = 0;
            if (had != 0)
            {
                RegenerateControl(place);
            }
        }

        /// <summary>
        /// Reads the control lines.
        /// </summary>
        /// <returns>
        /// The OR of what all devices drive, as bits of <see cref="SCSIControl"/>.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal uint ControlRead()
        {
            return _control;
        }

        /// <summary>
        /// Says which control lines a device wants to be told about.
        /// </summary>
        /// <param name="busSlot">
        /// The place of the device.
        /// </param>
        /// <param name="lines">
        /// The new choice for the lines in <paramref name="mask"/>: a set bit means "tell me".
        /// </param>
        /// <param name="mask">
        /// The lines whose choice changes. Nobody is told at this moment.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ControlWait(int busSlot, SCSIControl lines, SCSIControl mask)
        {
            _watched[busSlot] = (_watched[busSlot] & ~(uint)mask) | ((uint)lines & (uint)mask);
        }

        /// <summary>
        /// Changes control lines of one device. When the OR of all devices changes with it, the
        /// listeners and the other devices are told before this call returns.
        /// </summary>
        /// <param name="busSlot">
        /// The place of the device.
        /// </param>
        /// <param name="lines">
        /// The new values of the lines in <paramref name="mask"/>: a set bit drives the line.
        /// </param>
        /// <param name="mask">
        /// The lines that change. The device's other lines stay as they are.
        /// </param>
        internal void ControlWrite(int busSlot, SCSIControl lines, SCSIControl mask)
        {
            uint before = _drivenControl[busSlot];
            uint after = (before & ~(uint)mask) | ((uint)lines & (uint)mask);
            if (after == before)
            {
                return;
            }

            _drivenControl[busSlot] = after;
            RegenerateControl(busSlot);
        }

        /// <summary>
        /// Reads the eight data lines.
        /// </summary>
        /// <returns>
        /// The OR of what all devices drive.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte DataRead()
        {
            return (byte)_data;
        }

        /// <summary>
        /// Reads the parity line, DB(P).
        /// </summary>
        /// <returns>
        /// True when at least one device drives it.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool ParityRead()
        {
            return (_data & ParityLine) != 0;
        }

        /// <summary>
        /// Sets the eight data lines of one device and lets go of its parity line: the way of a
        /// device that makes no parity.
        /// </summary>
        /// <param name="busSlot">
        /// The place of the device.
        /// </param>
        /// <param name="data">
        /// The data lines the device drives. Nobody is told.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void DataWrite(int busSlot, byte data)
        {
            _drivenData[busSlot] = data;
            RegenerateData();
        }

        /// <summary>
        /// Sets the eight data lines and the parity line of one device.
        /// </summary>
        /// <param name="busSlot">
        /// The place of the device.
        /// </param>
        /// <param name="data">
        /// The data lines the device drives.
        /// </param>
        /// <param name="parity">
        /// True to drive the parity line. <see cref="OddParity"/> gives the value the standard
        /// asks for.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void DataWriteWithParity(int busSlot, byte data, bool parity)
        {
            _drivenData[busSlot] = parity ? (ushort)(data | ParityLine) : data;
            RegenerateData();
        }

        /// <summary>
        /// Sets the parity line of one device and leaves its data lines as they are.
        /// </summary>
        /// <param name="busSlot">
        /// The place of the device.
        /// </param>
        /// <param name="parity">
        /// True to drive the parity line, false to let go of it.
        /// </param>
        internal void ParityWrite(int busSlot, bool parity)
        {
            ushort data = (ushort)(_drivenData[busSlot] & ~ParityLine);
            _drivenData[busSlot] = parity ? (ushort)(data | ParityLine) : data;
            RegenerateData();
        }

        /// <summary>
        /// Says whether the data lines and the parity line together show good parity.
        /// </summary>
        /// <returns>
        /// True when the number of true lines among the nine is odd (S1 4.6, p.27).
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool ParityIsGood()
        {
            return (System.Numerics.BitOperations.PopCount(_data) & 1) != 0;
        }

        /// <summary>
        /// Chooses the kinds of message the bus logs.
        /// </summary>
        /// <param name="mask">
        /// The kinds.
        /// </param>
        internal void SetLogFilter(SCSIDevice.LogMask mask)
        {
            _logFilter = mask;
        }

        /// <summary>
        /// Says whether a kind of message is logged now.
        /// </summary>
        /// <param name="mask">
        /// The kind.
        /// </param>
        /// <returns>
        /// True when the kind is switched on for the bus and device log lines are taken.
        /// </returns>
        internal bool Logs(SCSIDevice.LogMask mask)
        {
            return (_logFilter & mask) != 0 && Logger.IsLogEnabled(Logger.LogLevel.Device);
        }

        // The soonest step of any device, in clocks, counting the clock that does it.
        private long SoonestStep()
        {
            long soonest = long.MaxValue;
            for (int i = 0; i < _count; i++)
            {
                long step = _devices[_order[i]]!.ClocksUntilStep();
                if (step < soonest)
                {
                    soonest = step;
                }
            }

            return soonest;
        }

        // Moves every device over clocks in which none of them steps.
        private void SkipAll(long clocks)
        {
            for (int i = 0; i < _count; i++)
            {
                _devices[_order[i]]!.SkipClocks(clocks);
            }
        }

        // Works out the OR of the data lines after one device changed its own.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void RegenerateData()
        {
            ushort data = 0;
            for (int i = 0; i < _count; i++)
            {
                data |= _drivenData[_order[i]];
            }

            _data = data;
        }

        // Works out the OR of the control lines after the device in one place changed its own,
        // and tells of the change when the OR is another one now.
        private void RegenerateControl(int changedPlace)
        {
            uint control = 0;
            for (int i = 0; i < _count; i++)
            {
                control |= _drivenControl[_order[i]];
            }

            uint previous = _control;
            if (control == previous)
            {
                return;
            }

            _control = control;

            // Listeners first. A target answers ACK inside the call that tells it, so a listener
            // told after the devices would find REQ gone and see no byte.
            OnBusActivity?.Invoke((SCSIControl)previous, (SCSIControl)control, (byte)_data);
            _monitor?.OnBusEdge((SCSIControl)previous, (SCSIControl)control, (byte)_data);

            // Then the devices. One of them may change a line inside its call: that runs through
            // this method again, to its end, before the loop here goes on, so a device later in
            // the order sees the newest lines when its turn comes.
            uint changed = previous ^ control;
            for (int i = 0; i < _count; i++)
            {
                int place = _order[i];
                if (place != changedPlace && (_watched[place] & changed) != 0)
                {
                    _devices[place]!.ControlLinesChanged();
                }
            }
        }
    }
}
