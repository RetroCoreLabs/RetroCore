//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Single-byte output emitted by an <see cref="IMachineConsole"/>.
    /// Fired exactly once per byte the emulated chip transmits. Renderers
    /// (VT100, raw text), transports (TCP, modem), and host loggers
    /// subscribe here.
    /// </summary>
    /// <param name="b">The byte the machine just emitted on this port.</param>
    /// <remarks>
    /// Always single-byte — multi-byte bursts go through
    /// <see cref="ConsoleBytesOutput"/> so subscribers that handle bulk
    /// data (file logging, TCP send) can avoid per-byte event overhead.
    /// </remarks>
    public delegate void ConsoleByteOutput(byte b);

    /// <summary>
    /// Single byte delivered INTO an <see cref="IMachineConsole"/> from the host
    /// (host → machine direction). Raised once per byte a transport / renderer writes
    /// via <c>TryWriteByte</c>. Exposed through the optional
    /// <see cref="IConsoleInputActivity"/> interface so activity LEDs can show RX
    /// traffic without polling — it is NOT part of the core data path.
    /// </summary>
    /// <param name="b">The byte just delivered to the machine on this port.</param>
    public delegate void ConsoleByteInput(byte b);

    /// <summary>
    /// Multi-byte burst emitted by an <see cref="IMachineConsole"/> in
    /// one frame / scheduling tick. Optional — chips that don't batch
    /// can leave this event unraised and rely on <see cref="ConsoleByteOutput"/>.
    /// </summary>
    /// <param name="data">Read-only span over the bytes; valid only for the duration of the call.</param>
    public delegate void ConsoleBytesOutput(ReadOnlySpan<byte> data);

    /// <summary>
    /// Modem-control signal transition on a <see cref="ISerialPort"/>.
    /// Raised when DTR / RTS / DCD / DSR / CTS / RI changes state.
    /// </summary>
    /// <param name="signal">The signal whose state changed.</param>
    /// <param name="asserted">New state — <c>true</c> = asserted (active-low pin pulled low on real silicon), <c>false</c> = released.</param>
    public delegate void ConsoleSignalChanged(ConsoleSignal signal, bool asserted);

    /// <summary>
    /// Connection-state transition on an <see cref="IConsoleTransport"/>.
    /// Raised when the transport opens, closes, or fails.
    /// </summary>
    /// <param name="state">New connection state.</param>
    /// <param name="reason">Human-readable reason — empty when nominal (initial connect, clean close), populated when failed.</param>
    public delegate void ConsoleTransportStateChanged(ConsoleTransportState state, string reason);

    /// <summary>
    /// Modem-control signal identifier — maps directly to the RS-232
    /// pin names. Used by <see cref="ISerialPort"/> and the
    /// <see cref="ConsoleSignalChanged"/> event.
    /// </summary>
    public enum ConsoleSignal
    {
        /// <summary>Data Terminal Ready (DTE → DCE). Host asserts when ready to communicate.</summary>
        Dtr = 0,
        /// <summary>Request To Send (DTE → DCE). Host asserts to request bus turnaround.</summary>
        Rts = 1,
        /// <summary>Data Carrier Detect (DCE → DTE). Modem reports a valid carrier on the line.</summary>
        Dcd = 2,
        /// <summary>Data Set Ready (DCE → DTE). Modem reports it is powered on and ready.</summary>
        Dsr = 3,
        /// <summary>Clear To Send (DCE → DTE). Modem confirms bus turnaround is granted.</summary>
        Cts = 4,
        /// <summary>Ring Indicator (DCE → DTE). Modem reports an incoming call.</summary>
        Ri = 5,
    }

    /// <summary>
    /// Lifecycle state of an <see cref="IConsoleTransport"/>.
    /// </summary>
    public enum ConsoleTransportState
    {
        /// <summary>Transport has been created but not started.</summary>
        Idle = 0,
        /// <summary>Transport is in the process of opening (TCP connect in flight, server accepting, modem dialing).</summary>
        Opening = 1,
        /// <summary>Transport is fully open and exchanging bytes.</summary>
        Open = 2,
        /// <summary>Transport closed cleanly.</summary>
        Closed = 3,
        /// <summary>Transport failed — <c>reason</c> in the event payload describes why.</summary>
        Failed = 4,
    }
}
