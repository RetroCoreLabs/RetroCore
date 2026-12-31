//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Layer-4 renderer — turns the byte stream from an
    /// <see cref="IMachineConsole"/> into a visible surface. The renderer
    /// exposes an <see cref="IDisplayChip"/> framebuffer so console
    /// machines plug into the same host display pipeline as graphics
    /// machines (retrocore-cli, Avalonia host) without any special-case
    /// code on the host side.
    /// </summary>
    /// <remarks>
    /// <para><b>Catalogue of renderers planned for Phase 1+.</b></para>
    /// <list type="bullet">
    ///   <item><description><c>Vt100Renderer</c> — full DEC VT100 / VT102 ANSI emulator. Package: <c>RetroCore.Chips.Terminal</c> (already exists; needs <see cref="IConsoleRenderer"/> wrapping).</description></item>
    ///   <item><description><c>Vt52Renderer</c> — smaller VT52 subset for older guests (HP, early DEC). Same package.</description></item>
    ///   <item><description><c>RawTextRenderer</c> — fixed-grid character buffer with no escape-sequence interpretation. For Apple I / ASR-33 teletype emulation.</description></item>
    /// </list>
    ///
    /// <para><b>Why a renderer is not a transport.</b> A transport moves
    /// bytes; a renderer interprets them. Both attach to a console port
    /// but for different purposes — and a port can have both attached
    /// simultaneously (transport piping bytes to a TCP client AND
    /// renderer drawing them to the host window). The renderer
    /// subscribes to <c>OnByteOutput</c> and never writes back; user
    /// input from the renderer's host window flows through a separate
    /// path (the Cli host translates host keystrokes into
    /// <c>IMachineConsole.TryWriteByte</c> calls).</para>
    ///
    /// <para><b>Surface contract.</b> The renderer's <see cref="Surface"/>
    /// is a regular <see cref="IDisplayChip"/> — it advertises capabilities
    /// (width, height, refresh rate), updates a framebuffer, fires
    /// <c>HasNewFrame</c> on changes. The Sdl3 / Avalonia host doesn't
    /// know it's looking at a console renderer rather than an emulated
    /// video chip; that's the point.</para>
    /// </remarks>
    public interface IConsoleRenderer
    {
        /// <summary>Stable name — e.g. <c>"VT100 (80×24)"</c>, <c>"Raw text (40×24)"</c>. Surfaced in <c>console.list</c>.</summary>
        string Name { get; }

        /// <summary>The display surface this renderer paints to. Plug into any host that knows how to render an <see cref="IDisplayChip"/>.</summary>
        IDisplayChip Surface { get; }

        /// <summary>Attach to a console port and start consuming its output. Idempotent — calling Attach with the same port twice is a no-op.</summary>
        /// <param name="console">The port to render.</param>
        void Attach(IMachineConsole console);

        /// <summary>Detach from the current port. Renderer keeps its surface (cleared) so the host window can still close gracefully.</summary>
        void Detach();
    }
}
