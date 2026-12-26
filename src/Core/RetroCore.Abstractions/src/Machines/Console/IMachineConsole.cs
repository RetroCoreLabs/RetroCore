//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// One byte-oriented console port on an emulated machine — the
    /// canonical "TTY / serial line / printer port" abstraction. The
    /// port sits between the emulated chip (UART, DART, ACIA, BDOS
    /// trap, HDLC controller…) and an attached host-side renderer
    /// / transport.
    /// </summary>
    /// <remarks>
    /// <para><b>Data flow.</b></para>
    /// <list type="bullet">
    ///   <item><description><b>Machine → host:</b> the chip raises <see cref="OnByteOutput"/> once per emitted byte. Multi-byte burst chips may also raise <see cref="OnBytesOutput"/>.</description></item>
    ///   <item><description><b>Host → machine:</b> the host calls <see cref="TryWriteByte"/> / <see cref="TryWriteBytes"/>. The port queues into the chip's RX FIFO; returns <c>false</c> when the queue is full (back-pressure).</description></item>
    /// </list>
    ///
    /// <para><b>Threading.</b> Concrete implementations MUST be safe for
    /// one producer and one consumer per direction without external
    /// locking. The producer of one direction is the consumer of the
    /// other — chip emits = host receives, host writes = chip consumes.
    /// Concurrent producers on the same direction are out of scope (the
    /// renderer + transport that share a port co-ordinate at a higher
    /// layer, typically via a multiplexer).</para>
    ///
    /// <para><b>Layering.</b> The port is the <b>Layer 2</b> abstraction
    /// in the console stack (see
    /// <c>src/Core/RetroCore.Abstractions/docs/console-architecture.md</c>).
    /// Chips sit below (Layer 1) and EXPOSE one or more ports through
    /// the <see cref="IConsoleHost"/> machine-side surface. Renderers
    /// and transports sit above (Layers 3/4) and ATTACH to a port via
    /// <see cref="IConsoleRenderer.Attach"/> /
    /// <see cref="IConsoleTransport.Attach"/>.</para>
    /// </remarks>
    public interface IMachineConsole
    {
        /// <summary>Stable human-readable name — used in <c>console.list</c> and as the key for <c>console.attach NAME TRANSPORT</c>.</summary>
        string Name { get; }

        /// <summary>Coarse classification — drives default renderer + transport choices.</summary>
        ConsoleKind Kind { get; }

        /// <summary>Nominal baud rate. Null when the port has no concept of baud (BDOS trap, parallel printer).</summary>
        int? BaudRate { get; }

        /// <summary>Character encoding the bytes on this port use. Renderers honour this when converting to display glyphs.</summary>
        Encoding Encoding { get; }

        /// <summary>
        /// <c>true</c> when the port can accept at least one byte via
        /// <see cref="TryWriteByte"/> without dropping. Renderers and
        /// transports query this to apply flow control without polling
        /// the queue depth.
        /// </summary>
        bool CanAcceptInput { get; }

        /// <summary>Count of bytes currently buffered for chip-side consumption (host → machine direction). Diagnostic; not part of the data path.</summary>
        int PendingInputCount { get; }

        /// <summary>Count of bytes the chip has emitted but no subscriber has yet observed (machine → host direction). Diagnostic; not part of the data path.</summary>
        int PendingOutputCount { get; }

        /// <summary>Raised once per byte the emulated chip emits on this port.</summary>
        event ConsoleByteOutput? OnByteOutput;

        /// <summary>Optional multi-byte burst — raised by chips that emit several bytes per scheduling tick. Subscribers that handle bulk data should prefer this for efficiency.</summary>
        event ConsoleBytesOutput? OnBytesOutput;

        /// <summary>Queue one byte for the emulated chip to consume on its next read of the RX register. Returns <c>false</c> when the input queue is full.</summary>
        /// <param name="b">Byte to deliver to the machine.</param>
        bool TryWriteByte(byte b);

        /// <summary>Queue a span of bytes for the chip. Returns <c>false</c> immediately if any byte would not fit — partial writes are not performed.</summary>
        /// <param name="data">Bytes to deliver to the machine. The span is copied; the caller may free / reuse its buffer immediately.</param>
        bool TryWriteBytes(ReadOnlySpan<byte> data);
    }

    /// <summary>
    /// Optional extension of <see cref="IMachineConsole"/> for ports that
    /// model RS-232 modem-control signals. Implemented by serial-UART
    /// chips (MC6850 ACIA, Z80 DART, 8250 UART…) — NOT implemented by
    /// software-trap ports (BDOS) or parallel printer ports.
    /// </summary>
    public interface ISerialPort : IMachineConsole
    {
        /// <summary>Raised when DTR / RTS / DCD / DSR / CTS / RI changes state on either side.</summary>
        event ConsoleSignalChanged? OnSignalChanged;

        /// <summary>Read the current asserted state of one modem-control signal.</summary>
        /// <param name="signal">Which signal to query.</param>
        /// <returns><c>true</c> when the signal is asserted (active-low pin pulled low on real silicon).</returns>
        bool GetSignal(ConsoleSignal signal);

        /// <summary>Set the asserted state of one modem-control signal from the host side. The chip observes the transition and updates its register bits accordingly.</summary>
        /// <param name="signal">Which signal to drive.</param>
        /// <param name="asserted"><c>true</c> to assert, <c>false</c> to release.</param>
        void SetSignal(ConsoleSignal signal, bool asserted);
    }
}
