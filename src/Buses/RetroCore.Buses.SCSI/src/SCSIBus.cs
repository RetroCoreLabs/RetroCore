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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Common;
using static RetroCore.Buses.SCSI.SCSIDevice;


// port of
// https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.cpp
// https://github.com/mamedev/mame/blob/master/src/devices/machine/nscsi_bus.h

namespace RetroCore.Buses.SCSI
{

    internal class deviceData
    {
        // The attached device. Nullable because a slot in the bus's device
        // array may be empty before AddDevice populates it, but in practice
        // it is assigned immediately after the deviceData is constructed.
        internal SCSIDevice? dev;
        internal SCSIControl ctrl;
        internal SCSIControl wait_ctrl;
        internal byte data;
    };



    /// <summary>
    /// Emulated SCSI bus. Models the wired-OR data and control lines, tracks
    /// the attached devices and propagates control-signal changes between them.
    /// </summary>
    public class SCSIBus : IBusTraceProvider
    {
        const int MAX_DEVICES = 16;

        // The bus's one trace for bus.* / the MCP / the window; built on first ask, joins
        // OnBusActivity only while it records or a window watches.
        ScsiBusActivitySource? _trace;
        int devCnt = 0;

        deviceData?[] devices = new deviceData[MAX_DEVICES];
        byte data;
        SCSIControl ctrl;

        // Optional high-level protocol sniffer (phases + CDB/data/status bytes). Null until attached.
        IScsiBusMonitor? _monitor;

        /// <summary>
        /// Low-level bus-activity hook: raised on every control-signal edge with the previous and new
        /// control state plus the current data byte, so a debugger / UI / unit test sees exactly which
        /// signal(s) toggled (REQ/ACK handshake, phase change, BSY/SEL, RST…). The IEC/SystemBus
        /// analogue — a named delegate, no EventArgs; opt-in, zero overhead when no subscriber.
        /// </summary>
        /// <param name="previous">The wired-OR control state before this change.</param>
        /// <param name="current">The wired-OR control state after this change.</param>
        /// <param name="data">The data byte currently on the bus.</param>
        public delegate void SCSIBusActivity(SCSIControl previous, SCSIControl current, byte data);

        /// <summary>Raised on every control-signal edge. See <see cref="SCSIBusActivity"/>.</summary>
        public event SCSIBusActivity? OnBusActivity;

        /// <summary>
        /// Gets the bus's one trace for the bus.* commands, the MCP tools and the bus activity
        /// window, building it on the first call. It costs nothing until it records or a window
        /// watches it.
        /// </summary>
        /// <param name="name">The bus's registered name, e.g. "SCSI".</param>
        /// <param name="clock">What stamps each record; null stamps 0.</param>
        /// <returns>The trace.</returns>
        public IBusTraceSource GetBusTrace(string name, BusTraceClock? clock)
        {
            if (_trace == null)
            {
                _trace = new ScsiBusActivitySource(name, this) { Clock = clock };
            }
            return _trace;
        }

        /// <summary>
        /// Lookup table mapping the three SCSI phase bits to a readable phase
        /// name (DATA OUT, DATA IN, COMMAND, STATUS, MESSAGE OUT, MESSAGE IN).
        /// </summary>
        public readonly string[] ScsiPhaseDescription = { "DATA OUT", "DATA IN", "COMMAND", "STATUS", "*", "*", "MESSAGE OUT", "MESSAGE IN" };

        /// <summary>
        /// Tick the clock in all devices
        /// </summary>
        public void Clock()
        {
            for (int i = 0; i < devCnt; i++)
            {
                // A slot may be null after RemoveDevice (devCnt is not
                // decremented), so guard the deviceData itself as well.
                deviceData? entry = devices[i];
                SCSIDevice? dev = entry?.dev;
                if (dev != null) { dev.Clock(); }
            }
        }

        /// <summary>
        /// How many bus clocks from now do nothing on any device but count down a timer.
        /// </summary>
        /// <returns>
        /// The clocks before the first one on which a device steps; 0 when that is the next
        /// clock; <see cref="long.MaxValue"/> when no device has a timer running.
        /// </returns>
        public long ClocksUntilWork()
        {
            long soonest = SoonestStep();
            return soonest == long.MaxValue ? long.MaxValue : soonest - 1;
        }

        /// <summary>
        /// Run <paramref name="clocks"/> bus clocks: the same as calling <see cref="Clock"/> that
        /// many times.
        /// </summary>
        /// <remarks>
        /// A clock before the soonest step of any device only counts every device's timer down,
        /// so a run of such clocks is taken off every timer at once. The clock with a step is
        /// a real <see cref="Clock"/>: the devices run in their usual order, and a timer one
        /// device starts for a device after it in the list counts on that same clock, as it does
        /// one clock at a time.
        /// </remarks>
        /// <param name="clocks">
        /// The bus clocks to run.
        /// </param>
        public void Run(long clocks)
        {
            while (clocks > 0)
            {
                long soonest = SoonestStep();
                if (soonest > clocks)
                {
                    if (soonest != long.MaxValue) SkipAll(clocks);
                    return;
                }
                if (soonest > 1) SkipAll(soonest - 1);
                Clock();
                clocks -= soonest;
            }
        }

        // The soonest ClocksUntilStep of all devices.
        private long SoonestStep()
        {
            long soonest = long.MaxValue;
            for (int i = 0; i < devCnt; i++)
            {
                SCSIDevice? dev = devices[i]?.dev;
                if (dev == null) continue;
                long step = dev.ClocksUntilStep();
                if (step < soonest) soonest = step;
            }
            return soonest;
        }

        // Count every device down by clocks on which none of them steps.
        private void SkipAll(long clocks)
        {
            for (int i = 0; i < devCnt; i++)
            {
                SCSIDevice? dev = devices[i]?.dev;
                if (dev != null) dev.SkipClocks(clocks);
            }
        }

        /// <summary>
        /// Add data signals together with OR
        /// </summary>
        internal void regen_data()
        {

            data = 0;
            for (int i = 0; i < devCnt; i++)
            {
                // Skip empty slots (a removed device leaves a null entry).
                deviceData? entry = devices[i];
                if (entry != null)
                    data |= entry.data;
            }
        }


        // for debugging



        /// <summary>
        /// Add control signals together with OR
        /// Inform devices waiting for signal change about change
        /// </summary>
        /// <param name="refid">The reference id of the sending device</param>
        internal void regen_ctrl(int refid)
        {

            SCSIControl octrl = ctrl;
            ctrl = 0;
            for (int i = 0; i < devCnt; i++)
            {
                // Skip empty slots left behind by RemoveDevice.
                deviceData? entry = devices[i];
                if (entry != null)
                    ctrl |= entry.ctrl;
            }

            //if (VERBOSE & LOG_CONTROL)
            // Verbose per-device control logging, disabled by default. The
            // flag is kept as a runtime-toggleable local so the diagnostic
            // block stays compiled and reachable (no dead-code warning).
            bool logControl = false;
            if (logControl)
            {
                LogMasked(LogMask.LOG_CONTROL, "ctrl " +
                    $"{(ctrl.HasFlag(SCSIControl.S_RST) ? 'R' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_ATN) ? 'A' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_ACK) ? 'K' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_REQ) ? 'Q' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_SEL) ? 'S' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_BSY) ? 'B' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_MSG) ? 'M' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_CTL) ? 'C' : '.')}" +
                    $"{(ctrl.HasFlag(SCSIControl.S_INP) ? 'I' : '.')}" +
                    $" Phase[{ScsiPhaseDescription[(byte)ctrl & 7]}] Data[0x{data:X4}]"); // [Data] field is the current DATA on the bus. Added as extra info to the control signals

                for (int i = 0; i < devCnt; i++)
                {
                    deviceData? entry = devices[i];
                    if (entry != null)
                    {
                        if (entry.ctrl != 0)
                        {
                            //LOGMASKED(LOG_CONTROL, "%d=%s%s%s%s%s%s%s%s%s\n", i,
                            LogMasked(LogMask.LOG_CONTROL, $"device {i} = " +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_RST) ? 'R' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_ATN) ? 'A' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_ACK) ? 'K' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_REQ) ? 'Q' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_SEL) ? 'S' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_BSY) ? 'B' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_MSG) ? 'M' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_CTL) ? 'C' : '.')}" +
                                        $"{(entry.ctrl.HasFlag(SCSIControl.S_INP) ? 'I' : '.')}");
                        }
                    }
                }
            }

            uint signal_bits_changed = (uint)octrl ^ (uint)ctrl;
            if (signal_bits_changed != 0)
            {
                // Debug hooks first: report this control-signal edge to the low-level event and the
                // high-level protocol sniffer (which samples the data byte on the REQ/ACK handshake)
                // BEFORE the devices hear of it. A device answers inside its scsi_ctrl_changed (a
                // target drops REQ the moment ACK rises), which runs regen_ctrl again and changes
                // ctrl; reporting after the devices put their answer ahead of the edge that caused
                // it, and showed this edge with ctrl as it was after the answer, so the trace, the
                // window and the sniffer never saw ACK rise while REQ was held and lost every byte
                // of such a handshake. Measured 2026-11-21 with an NCR 5380 reading a disk block
                // (NCR5380ScsiTraceTests): 0 of 520 bytes seen before, all of them after.
                OnBusActivity?.Invoke(octrl, ctrl, data);
                _monitor?.OnBusEdge(octrl, ctrl, data);

                for (int i = 0; i < devCnt; i++)
                {
                    // Notify each (non-sender) device whose wait mask overlaps
                    // the changed control bits. Skip empty/removed slots.
                    deviceData? entry = devices[i];
                    if (i != refid && entry != null &&
                        ((uint)entry.wait_ctrl & signal_bits_changed) != 0)
                        entry.dev?.scsi_ctrl_changed();
                }

            }
        }

        /// <summary>
        /// Attach a high-level protocol monitor (sniffer). The bus feeds it every control-signal edge;
        /// the monitor decodes phases and CDB/data/status bytes and raises its own high-level events.
        /// Passing <c>null</c> detaches. Only one monitor at a time.
        /// </summary>
        /// <param name="monitor">The monitor to attach, or <c>null</c> to detach.</param>
        public void AttachMonitor(IScsiBusMonitor? monitor)
        {
            _monitor = monitor;
        }


        /// <summary>
        /// Add a device to the bus.
        /// </summary>
        /// <param name="dev"></param>
        /// <returns>reference id, or -1 if it fails</returns>
        public int AddDevice(SCSIDevice dev)
        {
            if (devCnt < MAX_DEVICES)
            {
                int id = devCnt;
                deviceData dd = new deviceData();
                dd.dev = dev;
                dd.ctrl = 0;
                dd.data = 0;

                devices[devCnt] = dd;
                devCnt++;

                return id;
            }

            return -1;
        }


        /// <summary>
        /// Hot plugging and removing a device from the bus
        /// </summary>
        /// <param name="dev"></param>
        internal void RemoveDevice(SCSIDevice dev)
        {
            if (dev.scsi_refid >= 0)
            {
                devices[dev.scsi_refid] = null;
                dev.scsi_refid = -1;
            }
        }


        /// <summary>
        /// Read the control signals from the bus
        /// </summary>
        /// <returns></returns>
        internal uint ControlRead()
        {
            return (uint)ctrl;
        }


        /// <summary>
        /// Signal the bus what control lines it want to have reported
        /// </summary>
        /// <param name="scsi_refid"></param>
        /// <param name="lines"></param>
        /// <param name="mask"></param>
        internal void ControlWait(int scsi_refid, SCSIControl lines, SCSIControl mask)
        {
            if ((scsi_refid >= 0) && (scsi_refid < MAX_DEVICES))
            {
                deviceData? d = devices[scsi_refid];

                if (d != null)
                {
                    SCSIControl w = d.wait_ctrl;
                    d.wait_ctrl = (w & ~mask) | (lines & mask);
                }
            }
        }

        /// <summary>
        /// Write control signals to bus
        /// </summary>
        /// <param name="scsi_refid"></param>
        /// <param name="lines"></param>
        /// <param name="mask"></param>
        internal void ControlWrite(int scsi_refid, SCSIControl lines, SCSIControl mask)
        {
            if ((scsi_refid >= 0) && (scsi_refid < MAX_DEVICES))
            {
                deviceData? d = devices[scsi_refid];
                if (d != null)
                {
                    SCSIControl ctrl = d.ctrl;
                    d.ctrl = (ctrl & ~mask) | (lines & mask);
                }

                regen_ctrl(scsi_refid);
            }

        }

        /// <summary>
        /// Read DATA from the bus
        /// (it may be an OR of all the data signals from all devices)
        /// </summary>
        /// <returns></returns>
        internal byte DataRead()
        {
            return data;
        }

        /// <summary>
        /// Write data to the bus
        /// </summary>
        /// <param name="scsi_refid"></param>
        /// <param name="data"></param>
        internal void DataWrite(int scsi_refid, byte data)
        {
            if ((scsi_refid >= 0) && (scsi_refid < MAX_DEVICES))
            {
                deviceData? d = devices[scsi_refid];
                if (d != null)
                {
                    d.data = data;
                    regen_data();
                }
            }
        }


        /// <summary>
        /// Write debug log
        /// </summary>
        /// <param name="message"></param>
        public void Log(string message)
        {
            Logger.Log($"scsi_bus: {message}", Logger.LogLevel.Device);
        }


        LogMask log_filter = (LogMask)00;
        internal void SetLogFilter(LogMask mask)
        {
            log_filter = mask;
        }

        /// <summary>
        /// Writes a bus diagnostic message only if the given
        /// <paramref name="mask"/> matches the bus's active log filter.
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

            Logger.Log($"{mask} => scsi_bus: {message}", Logger.LogLevel.Device);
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
    }
}

