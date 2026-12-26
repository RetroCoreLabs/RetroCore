//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Opt-in capability interface for machines whose screen can be read back as text: what the
    /// machine shows, row by row, so a script, a test or MCP (the <c>machine.screen.text</c>
    /// command) can read a guest program's output without a picture.
    /// </summary>
    /// <remarks>
    /// <para>This is a debug read. It must not change the machine: no register read with a side
    /// effect, no bus cycle the guest could see.</para>
    /// <para>Each machine reads its own display the way its video hardware does (for example the
    /// VIC-II's video matrix on a C64, the ULA's bitmap matched against the ROM's character set on
    /// a ZX Spectrum). A cell that is not a character the machine can name reads as
    /// <c>'?'</c>.</para>
    /// <para>Threads: call on the machine's thread, or with the machine stopped.</para>
    /// </remarks>
    public interface IScreenTextMachine
    {
        /// <summary>
        /// Reads the text on the screen now.
        /// </summary>
        /// <returns>
        /// One string per text row, top first, each as wide as the screen (trailing spaces kept);
        /// an empty array when the screen shows no text now.
        /// </returns>
        string[] ReadScreenText();
    }
}
