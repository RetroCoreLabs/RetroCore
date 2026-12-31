//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.cpp
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.h
//   license:BSD-3-Clause, copyright-holders:Olivier Galibert
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

#define DEBUG_DETAIL

// Uncomment to disable SCSI timing delays for fast emulation
// This should match the setting in NCR5386SCSI.cs
#define NO_SCSI_DELAY

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// Abstract base for any device that attaches to a <see cref="SCSIBus"/>.
    /// Provides bus connection, clock-speed timing helpers and per-device
    /// logging shared by all SCSI peripherals.
    /// </summary>
    public abstract class SCSIDevice
    {
        internal SCSIBus? scsi_bus;

        internal int scsi_id;
        internal int scsi_refid; // reference id to SCSI bus


        /// <summary>
        /// Human-readable name used to tag this device in log output.
        /// </summary>
        public string device_name = "SCSI";

        // Master toggle for [SCSI-TRACE] mount-transaction logging (off by default).
        // Enable with NDBusDiscControllerSCSI.ScsiTrace = true (which forwards here),
        // or set this field directly. Every trace line is guarded by "if (ScsiTrace)"
        // so tracing is free when disabled.
        // Provenance: NDInsight SINTRAN/Devices/SCSI/SCSI-MOUNT-FIX-PLAN.md
        /// <summary>
        /// Switches the [SCSI-TRACE] lines on or off for every SCSI device. Brought over with the
        /// Norsk Data SCSI disc card, with the start value it had there.
        /// </summary>
        public static bool ScsiTrace = true;

        /// <summary>
        /// Lookup table mapping the three SCSI phase bits to a readable phase
        /// name (DATA OUT, DATA IN, COMMAND, STATUS, MESSAGE OUT, MESSAGE IN).
        /// </summary>
        public readonly string[] ScsiPhaseDescription = { "DATA OUT", "DATA IN", "COMMAND", "STATUS", "*", "*", "MESSAGE OUT", "MESSAGE IN" };

        #region Abstract functions
        /// <summary>
        /// Performs device-specific start-up initialisation.
        /// </summary>
        public abstract void DeviceStart();

        /// <summary>
        /// Resets the device to its power-on state.
        /// </summary>
        public abstract void DeviceReset();

        /// <summary>
        /// Called by the bus when the control signals change so the device can
        /// react to a new bus phase or handshake transition.
        /// </summary>
        public abstract void scsi_ctrl_changed();

        #endregion Abstract functions

        /// <summary>
        /// Parameterless constructor that is intentionally unsupported; a
        /// concrete device must be built with the bus-aware constructor.
        /// </summary>
        /// <exception cref="NotSupportedException">
        /// Always thrown; use <see cref="SCSIDevice(SCSIBus, byte, int)"/>.
        /// </exception>
        protected SCSIDevice()
        {
            throw new NotSupportedException("You need to add initialisers");
        }

        /// <summary>
        /// Initialises the device, attaches it to the given bus and applies the
        /// requested clock speed.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus this device attaches to.
        /// </param>
        /// <param name="id">
        /// The SCSI target id assigned to this device.
        /// </param>
        /// <param name="clockspeed">
        /// The device clock speed in Hz used for timing calculations.
        /// </param>
        public SCSIDevice(SCSIBus bus, byte id, int clockspeed = 0)
        {
            scsi_bus = bus;
            scsi_id = id;

            // Connect controller to SCSI bus
            scsi_refid = bus.AddDevice(this);
            ConnectToBus(bus, scsi_refid, scsi_id);

            // Set clockspeed
            SetClockSpeed(clockspeed);
        }


        /// <summary>
        /// Connects (or re-connects) this device to a bus, recording the bus
        /// reference id and SCSI id supplied by the bus.
        /// </summary>
        /// <param name="bus">
        /// The SCSI bus to attach to.
        /// </param>
        /// <param name="refid">
        /// The bus reference id assigned to this device.
        /// </param>
        /// <param name="default_scsi_id">
        /// The default SCSI target id for this device.
        /// </param>
        public void ConnectToBus(SCSIBus bus, int refid, int default_scsi_id)
        {
            scsi_bus = bus;
            scsi_refid = refid;
            scsi_id = default_scsi_id;
        }

        /// <summary>
        /// Writes a device-tagged diagnostic message to the log (detail build).
        /// </summary>
        /// <remarks>
        /// Calls in a build without DEBUG_DETAIL are left out whole, with the text they would build.
        /// </remarks>
        /// <param name="message">
        /// The message text to log.
        /// </param>
        [Conditional("DEBUG_DETAIL")]
        public void Log(string message)
        {
#if DEBUG_DETAIL
            Logger.Log($"         => {device_name}: {message}", Logger.LogLevel.Device);
#endif
        }

        /// <summary>
        /// Writes a device-tagged read/write diagnostic message to the log.
        /// </summary>
        /// <param name="message">
        /// The message text to log.
        /// </param>
        public void LogRW(string message)
        {
            //#if DEBUG_DETAIL
            Logger.Log($"         => {device_name}: {message}", Logger.LogLevel.Machine);
            //#endif
        }


        /// <summary>
        /// Bit mask selecting which categories of diagnostic logging are
        /// emitted for a device.
        /// </summary>
        public enum LogMask
        {
            /// <summary>
            /// No logging.
            /// </summary>
            LOG_NONE = 0,

            /// <summary>
            /// Log SCSI command processing.
            /// </summary>
            LOG_COMMAND = 1 << 1,

            /// <summary>
            /// Log data transfers.
            /// </summary>
            LOG_DATA = 1 << 2,

            /// <summary>
            /// Log unsupported commands or features.
            /// </summary>
            LOG_UNSUPPORTED = 1 << 3,

            /// <summary>
            /// Log control-signal (bus phase) changes.
            /// </summary>
            LOG_CONTROL = 1 << 4,

            /// <summary>
            /// Log register reads and writes.
            /// </summary>
            LOG_REGISTER = 1 << 5,

            /// <summary>
            /// Log interrupt activity.
            /// </summary>
            LOG_IRQ = 1 << 6,

            /// <summary>
            /// Enable all logging categories.
            /// </summary>
            LOG_ALL = 0xFF
        }

        LogMask log_filter = LogMask.LOG_NONE;
        internal void SetLogFilter(LogMask mask)
        {
            log_filter = mask;
        }

        /// <summary>
        /// Writes a diagnostic message only if the given <paramref name="mask"/>
        /// matches the device's active log filter.
        /// </summary>
        /// <param name="mask">
        /// The logging category of this message.
        /// </param>
        /// <param name="message">
        /// The message text to log.
        /// </param>
        public void LogMasked(LogMask mask, string message)
        {
            if (!Logs(mask)) return;

            Logger.Log($"{mask} => {device_name}: {message}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// True when messages of this mask are logged.
        /// </summary>
        /// <param name="mask">
        /// The logging category.
        /// </param>
        /// <returns>
        /// Whether the mask is switched on.
        /// </returns>
        internal bool Logs(LogMask mask) => (mask & log_filter) != 0;

        /// <summary>
        /// Writes an interpolated message only if its mask is switched on. With the mask off the text
        /// is not put together at all.
        /// </summary>
        /// <param name="mask">
        /// The logging category of this message.
        /// </param>
        /// <param name="message">
        /// The message text to log.
        /// </param>
        public void LogMasked(LogMask mask, [InterpolatedStringHandlerArgument("", "mask")] ref ScsiLogText message)
        {
            if (Logs(mask))
            {
                LogMasked(mask, message.Take());
            }
        }

        /// <summary>
        /// Convert byte to char if the byte represents printable character
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        internal char data2char(byte data)
        {
            return data >= 0x20 && data < 0x7f ? (char)data : ' ';
        }

        internal virtual void Clock()
        {
            // override in device to get clock ticks
        }

        /// <summary>
        /// The number of bus clocks up to and including the one on which this device next does
        /// more than count: 1 when the next clock may do anything.
        /// </summary>
        /// <remarks>
        /// The bus skips the clocks before the soonest such clock of all its devices
        /// (<see cref="SCSIBus.Run"/>). The default, 1, is right for any device whose
        /// <see cref="Clock"/> is not a plain countdown: such a bus is clocked one clock at a time.
        /// </remarks>
        /// <returns>
        /// At least 1; <see cref="long.MaxValue"/> when no clock will do anything until the
        /// device is given work.
        /// </returns>
        internal virtual long ClocksUntilStep() => 1;

        /// <summary>
        /// Count down <paramref name="clocks"/> bus clocks on which this device does nothing but
        /// count. The bus only asks for fewer than <see cref="ClocksUntilStep"/>.
        /// </summary>
        /// <param name="clocks">
        /// The clocks to count, at least 1.
        /// </param>
        internal virtual void SkipClocks(long clocks)
        {
            // Nothing to count: the default device steps on every clock and is never skipped.
        }




        // What clockspeed do we have ? Used to calculate time to clock ticks
        int _ClockSpeed = 0;

        /// <summary>
        /// Sets the device clock speed (in Hz) used to convert time spans into
        /// CPU clock ticks.
        /// </summary>
        /// <param name="speed">
        /// The clock speed in Hz.
        /// </param>
        public void SetClockSpeed(int speed)
        {
            _ClockSpeed = speed;
        }

        /// <summary>
        /// Time scale used for calculating time to ticks
        /// </summary>
        public enum TimeScale
        {
            /// <summary>
            /// Time expressed in nanoseconds.
            /// </summary>
            NanoSecond,

            /// <summary>
            /// Time expressed in microseconds.
            /// </summary>
            MicroSecond,

            /// <summary>
            /// Time expressed in milliseconds.
            /// </summary>
            MilliSecond,

            /// <summary>
            /// Time expressed in seconds.
            /// </summary>
            Second
        }

        /// <summary>
        /// Converts a time span expressed in the given <paramref name="scale"/>
        /// into the equivalent number of CPU clock ticks.
        /// </summary>
        /// <param name="time">
        /// The amount of time to convert, in units of <paramref name="scale"/>.
        /// </param>
        /// <param name="scale">
        /// The time unit that <paramref name="time"/> is expressed in.
        /// </param>
        /// <returns>
        /// The number of CPU ticks corresponding to the requested delay.
        /// </returns>
        public int CalcTimeToTicks(int time, TimeScale scale)
        {
#if NO_SCSI_DELAY
            // Fast mode: all delays return 0 (instant operations)
            return 0;
#else
		// Original code: cycle-accurate timing
		if (_ClockSpeed == 0) return 0;

		double cs = _ClockSpeed * (double)time;

		double ticks = 0;
		switch (scale)
		{
			case TimeScale.NanoSecond:
				// 1 second = 1,000,000,000 nanoseconds
				ticks = cs / 1e9;
				break;

			case TimeScale.MicroSecond:
				// 1 second = 1,000,000 microseconds
				ticks = cs / 1e6;
				break;

			case TimeScale.MilliSecond:
				// 1 second = 1,000 milliseconds
				ticks = cs / 1e3;
				break;

			case TimeScale.Second:
				// Time is already in seconds
				ticks = cs;
				break;

			default:
				return 0;
		}

		// Round to nearest integer to avoid precision loss when converting to int
		// Note: Consider the implications of rounding for your specific use case
		return (int)Math.Round(ticks);
#endif
        }
    }
}

