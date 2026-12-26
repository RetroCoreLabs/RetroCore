//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Implemented by every machine that exposes one or more byte-oriented
    /// console ports. Parallel to <c>IGraphicsMachine</c>: a machine can
    /// implement both (graphics console + a serial line), only one, or
    /// neither.
    /// </summary>
    /// <remarks>
    /// <para><b>Why a separate interface from <c>IGraphicsMachine</c>.</b>
    /// Graphics machines render through an <c>IDisplayChip</c> framebuffer;
    /// console machines emit a byte stream that is later rendered by an
    /// <see cref="IConsoleRenderer"/> (VT100, ANSI, raw text). The two
    /// surfaces are independent — Sun-3 has both (CG4 framebuffer +
    /// onboard serial console), CP/M has only the second, Apple I has
    /// only the first.</para>
    ///
    /// <para><b>Multiple ports.</b> Machines with several serial lines
    /// (ND-100 console + HDLC, Tiki-100 SerA + SerB, Mac SE/30 modem +
    /// printer) expose all of them through <see cref="Consoles"/>.
    /// <see cref="PrimaryConsole"/> is the "default" one — what the user
    /// sees when they type <c>console.show</c> with no arguments. Hosts
    /// should let the user pick a different one via the Cli
    /// <c>console.list</c> / <c>console.attach</c> commands.</para>
    ///
    /// </remarks>
    public interface IConsoleHost
    {
        /// <summary>
        /// The machine's default / primary console port — used by hosts
        /// when the user hasn't picked one explicitly. Must be the same
        /// instance as the first entry in <see cref="Consoles"/>; never
        /// returns null on a machine that implements this interface.
        /// </summary>
        IMachineConsole PrimaryConsole { get; }

        /// <summary>
        /// All console ports the machine exposes — in the order the user
        /// should see them in <c>console.list</c>. Empty list is illegal
        /// on a machine that implements this interface (return at least
        /// the primary).
        /// </summary>
        IReadOnlyList<IMachineConsole> Consoles { get; }

        /// <summary>
        /// Opt the machine into interactive blocking-read semantics on its
        /// primary console: when a guest program reads from the console and
        /// the port's RX ring is empty, the read spin-yields
        /// (<c>Thread.Sleep(1)</c>) until a byte arrives via
        /// <see cref="IMachineConsole.TryWriteByte"/>. Without this opt-in
        /// (the default), empty reads return 0 immediately — the test-safe
        /// semantic that prevents unit tests from deadlocking. Interactive
        /// runners (<c>Cpm80Runner</c>, <c>MachineRunner</c>) call this
        /// after attaching so the BDOS / monitor / kernel sees the same
        /// blocking behaviour the original silicon presented to the guest.
        /// Default no-op for machines whose guest already polls a chip
        /// status register and doesn't need framework-level blocking
        /// (Sun-3, Sun-4m, Mac IIci — the SCC / VIA / ADB drives their own
        /// pacing).
        /// </summary>
        void EnableBlockingConsoleInput() { }

        /// <summary>
        /// Break any active blocking-read spin loop so the host can detach
        /// the machine without hanging. Once requested, blocking reads
        /// short-circuit to 0x04 (EOT) so the running guest program sees
        /// end-of-input and unwinds. Default no-op.
        /// </summary>
        void ShutdownConsole() { }
    }
}
