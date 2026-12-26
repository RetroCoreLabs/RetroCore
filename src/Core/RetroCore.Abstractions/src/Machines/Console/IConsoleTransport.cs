//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Layer-3 transport — moves bytes between an
    /// <see cref="IMachineConsole"/> port and the outside world. Concrete
    /// implementations live in transport-specific NuGet packages so the
    /// abstraction set stays free of <c>System.Net</c> /
    /// <c>System.IO.Pipes</c> dependencies.
    /// </summary>
    /// <remarks>
    /// <para><b>Catalogue of transports planned for Phase 1+.</b></para>
    /// <list type="bullet">
    ///   <item><description><c>NullTransport</c> — discards machine output, never delivers input. For headless tests.</description></item>
    ///   <item><description><c>StdInOutTransport</c> — wires the host's stdin/stdout. For the Cli overlay's <c>console.show</c> mode.</description></item>
    ///   <item><description><c>TcpListenTransport</c> — binds a TCP port, accepts one telnet client at a time. Tiki-100 + ND-100 server pattern. Package: <c>RetroCore.Transports.Tcp</c>.</description></item>
    ///   <item><description><c>TcpConnectTransport</c> — dials out to host:port, reconnects on disconnect with exponential backoff. Tiki-100 client pattern. Same package as above.</description></item>
    ///   <item><description><c>HayesModemTransport</c> — Hayes AT command emulator on top of an inner <see cref="IConsoleTransport"/>. Lets the guest dial out / answer / set baud via standard modem commands. Package: <c>RetroCore.Transports.Modem</c>.</description></item>
    /// </list>
    ///
    /// <para><b>Wiring.</b> A transport attaches to ONE port. Multiple
    /// transports on the same port are out of scope for Phase 1 — if
    /// the user wants to tee output to file AND TCP, that's a future
    /// "splitter" transport.</para>
    ///
    /// <para><b>Threading.</b> Concrete transports may run their own
    /// worker thread (TCP listen / connect always do). They must use
    /// the port's thread-safe <c>TryWriteByte</c> / <c>TryWriteBytes</c>
    /// for input and subscribe to <c>OnByteOutput</c> for output —
    /// there is no other contract.</para>
    /// </remarks>
    public interface IConsoleTransport
    {
        /// <summary>Stable name — e.g. <c>"tcp-listen:2323"</c>, <c>"tcp-connect:host.example:9000"</c>, <c>"hayes-modem"</c>. Surfaced in <c>console.list</c>.</summary>
        string Name { get; }

        /// <summary>Current lifecycle state. Updates fire <see cref="OnStateChanged"/>.</summary>
        ConsoleTransportState State { get; }

        /// <summary>Raised on every state change. Hosts subscribe to surface "Connected to port 2323", "Connection failed: …" in their UI.</summary>
        event ConsoleTransportStateChanged? OnStateChanged;

        /// <summary>
        /// Attach this transport to a console port and start moving bytes.
        /// Idempotent — calling Attach with the same port a second time is
        /// a no-op; calling with a different port detaches the previous
        /// one first.
        /// </summary>
        /// <param name="console">The port to attach to.</param>
        void Attach(IMachineConsole console);

        /// <summary>Detach from the current port. Closes any underlying socket / file handle / worker thread. Safe to call when not attached.</summary>
        void Detach();
    }
}
