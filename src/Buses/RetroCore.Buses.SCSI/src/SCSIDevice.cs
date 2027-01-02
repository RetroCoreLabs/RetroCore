//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Anything that sits on a SCSI bus: a target, a controller chip, a board without a chip.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.

using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// A device on a SCSI bus.
    /// </summary>
    /// <remarks>
    /// A device has a place on the bus, drives its own set of lines there, and is told when a
    /// line it watches changes (<see cref="ControlLinesChanged"/>). What it does on the bus is up to
    /// the type built on this one: the standard puts all phase logic into the devices
    /// (S1 5.1, p.31), and so does this program.
    /// </remarks>
    public abstract class SCSIDevice
    {
        /// <summary>
        /// The names of the eight values of the three phase signals, by value: I/O is 1, C/D is 2,
        /// MSG is 4 (S1 Table 5-1, p.35). The two reserved values show as a star.
        /// </summary>
        internal static readonly string[] PhaseNames =
        {
            "DATA OUT", "DATA IN", "COMMAND", "STATUS", "*", "*", "MESSAGE OUT", "MESSAGE IN",
        };

        // A field and not a property: every target asks for it at every step on the bus.

        /// <summary>
        /// One switch for all devices: when false, a target makes no log lines of its steps on the
        /// bus.
        /// </summary>
        public static bool ScsiTrace = true;

        // Fields and not properties from here on: they are read at every line change and on every clock.

        /// <summary>
        /// The bus the device is on, or null before it is connected.
        /// </summary>
        internal SCSIBus Bus = null!;

        /// <summary>
        /// The SCSI ID of the device, 0 to 7.
        /// </summary>
        internal int ScsiId;

        /// <summary>
        /// The place of the device on its bus, or -1 when it has none.
        /// </summary>
        internal int BusSlot = -1;

        /// <summary>
        /// The names of the eight values of the three phase signals.
        /// </summary>
        public readonly string[] ScsiPhaseDescription = PhaseNames;

        private LogMask _logFilter = LogMask.None;
        private int _clockHz;

        /// <summary>
        /// Makes a device that is on no bus yet. <see cref="ConnectToBus"/> puts it on one.
        /// </summary>
        protected SCSIDevice()
        {
        }

        /// <summary>
        /// Makes a device and puts it on a bus.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="id">
        /// The SCSI ID of the device, 0 to 7.
        /// </param>
        /// <param name="clockSpeed">
        /// The speed of the bus clock in clocks a second, or 0 when it is not known.
        /// </param>
        public SCSIDevice(SCSIBus bus, byte id, int clockSpeed = 0)
        {
            _clockHz = clockSpeed;
            ConnectToBus(bus, bus.AddDevice(this), id);
        }

        /// <summary>
        /// The name the device shows in log lines.
        /// </summary>
        public string DeviceName { get; set; } = "SCSI device";

        /// <summary>
        /// Called once by the maker of the device, after it is made.
        /// </summary>
        public abstract void DeviceStart();

        /// <summary>
        /// Sets the device back to its state at power-on.
        /// </summary>
        public abstract void DeviceReset();

        /// <summary>
        /// Called by the bus when another device has changed a control line this device watches.
        /// The device reads the lines itself.
        /// </summary>
        public abstract void ControlLinesChanged();

        /// <summary>
        /// Tells the device which bus it is on and which place it has there.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="busSlot">
        /// The place, as <see cref="SCSIBus.AddDevice"/> gave it.
        /// </param>
        /// <param name="scsiId">
        /// The SCSI ID of the device, 0 to 7.
        /// </param>
        public void ConnectToBus(SCSIBus bus, int busSlot, int scsiId)
        {
            Bus = bus;
            BusSlot = busSlot;
            ScsiId = scsiId;
        }

        /// <summary>
        /// Writes a log line with the name of the device in front.
        /// </summary>
        /// <param name="message">
        /// The text.
        /// </param>
        public void Log(string message)
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.Device))
            {
                Logger.Log(DeviceName + ": " + message, Logger.LogLevel.Device);
            }
        }

        /// <summary>
        /// Writes a log line of the data kind.
        /// </summary>
        /// <param name="message">
        /// The text.
        /// </param>
        public void LogRW(string message)
        {
            LogMasked(LogMask.Data, message);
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
        public void LogMasked(LogMask mask, string message)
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
        public void LogMasked(LogMask mask, [InterpolatedStringHandlerArgument("", nameof(mask))] ref ScsiLogText message)
        {
            if (Logs(mask))
            {
                Log(message.Take());
            }
        }

        /// <summary>
        /// Sets the speed of the bus clock.
        /// </summary>
        /// <param name="speed">
        /// Clocks a second.
        /// </param>
        public void SetClockSpeed(int speed)
        {
            _clockHz = speed;
        }

        /// <summary>
        /// Turns a time into bus clocks at the clock speed of this device.
        /// </summary>
        /// <param name="time">
        /// The time.
        /// </param>
        /// <param name="scale">
        /// The unit of the time.
        /// </param>
        /// <returns>
        /// The clocks at the clock speed of this device; 0 when the device has no clock speed, and
        /// while its bus has zero waits (<see cref="SCSIBus.ZeroWaits"/>).
        /// </returns>
        public int CalcTimeToTicks(int time, TimeScale scale)
        {
            long nanoseconds = scale switch
            {
                TimeScale.NanoSecond => time,
                TimeScale.MicroSecond => time * 1_000L,
                TimeScale.MilliSecond => time * 1_000_000L,
                _ => time * 1_000_000_000L,
            };

            long clocks = ClocksOf(nanoseconds);
            return clocks > int.MaxValue ? int.MaxValue : (int)clocks;
        }

        /// <summary>
        /// Chooses the kinds of message this device logs.
        /// </summary>
        /// <param name="mask">
        /// The kinds.
        /// </param>
        internal void SetLogFilter(LogMask mask)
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
        /// True when the kind is switched on for this device and device log lines are taken.
        /// </returns>
        internal bool Logs(LogMask mask)
        {
            return (_logFilter & mask) != 0 && Logger.IsLogEnabled(Logger.LogLevel.Device);
        }

        /// <summary>
        /// Gives the character to show for a data byte in a log line.
        /// </summary>
        /// <param name="data">
        /// The byte.
        /// </param>
        /// <returns>
        /// The ASCII character of a printable byte (20h to 7Eh), else a dot.
        /// </returns>
        internal char PrintableCharacter(byte data)
        {
            return data >= 0x20 && data <= 0x7E ? (char)data : '.';
        }

        /// <summary>
        /// One bus clock. A device that waits counts its wait down here and acts when it is over.
        /// </summary>
        internal virtual void Clock()
        {
        }

        /// <summary>
        /// Says how many clocks it is until the device does something by itself.
        /// </summary>
        /// <returns>
        /// The number of <see cref="Clock"/> calls, counting the one that does the work: 1 means
        /// the very next clock. <see cref="long.MaxValue"/> means never, until a line wakes the
        /// device. A device that does not say steps on every clock.
        /// </returns>
        internal virtual long ClocksUntilStep()
        {
            return 1;
        }

        /// <summary>
        /// Moves the device over clocks in which it does nothing.
        /// </summary>
        /// <param name="clocks">
        /// The number of clocks, always less than <see cref="ClocksUntilStep"/> answered. The
        /// device must end in the state that many <see cref="Clock"/> calls would have left it in.
        /// </param>
        internal virtual void SkipClocks(long clocks)
        {
        }

        /// <summary>
        /// Turns a time in nanoseconds into bus clocks at the clock speed of this device.
        /// </summary>
        /// <param name="nanoseconds">
        /// The time.
        /// </param>
        /// <returns>
        /// The clocks; 0 when the device has no clock speed, and while its bus has zero waits.
        /// </returns>
        internal long ClocksOf(long nanoseconds)
        {
            SCSIBus bus = Bus;
            return bus == null || bus.ZeroWaits ? 0 : ScsiBusTimes.ToClocks(nanoseconds, _clockHz);
        }

        /// <summary>
        /// The kinds of log message a device or a bus can be asked for.
        /// </summary>
        [Flags]
        public enum LogMask
        {
            /// <summary>
            /// No kind.
            /// </summary>
            None = 0,

            /// <summary>
            /// Commands.
            /// </summary>
            Command = 2,

            /// <summary>
            /// Data bytes.
            /// </summary>
            Data = 4,

            /// <summary>
            /// What is not supported.
            /// </summary>
            Unsupported = 8,

            /// <summary>
            /// Control lines and steps on the bus.
            /// </summary>
            Control = 16,

            /// <summary>
            /// Registers of a controller chip.
            /// </summary>
            Register = 32,

            /// <summary>
            /// Interrupts of a controller chip.
            /// </summary>
            Interrupt = 64,

            /// <summary>
            /// Every kind.
            /// </summary>
            All = 255,
        }

        /// <summary>
        /// The units a time can be given in.
        /// </summary>
        public enum TimeScale
        {
            /// <summary>
            /// Nanoseconds.
            /// </summary>
            NanoSecond,

            /// <summary>
            /// Microseconds.
            /// </summary>
            MicroSecond,

            /// <summary>
            /// Milliseconds.
            /// </summary>
            MilliSecond,

            /// <summary>
            /// Seconds.
            /// </summary>
            Second,
        }
    }
}
