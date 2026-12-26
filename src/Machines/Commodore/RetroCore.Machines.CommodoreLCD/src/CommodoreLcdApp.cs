//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.CommodoreLCD
{
    /// <summary>
    /// A built-in Commodore LCD application, identified by its enumeration index in the KERNAL's
    /// cross-ROM application directory.
    /// </summary>
    /// <remarks>
    /// The value is the application's index in the KERNAL's cross-ROM application enumeration
    /// (<c>L840F</c>) — the index <see cref="CommodoreLcdMachine.BootToApp"/> passes to the KERNAL's
    /// own launch routines to fresh-start the app (init event, which prints its banner and enters its
    /// input loop). Verified empirically by launching each index and reading the resulting banner.
    /// </remarks>
    public enum CommodoreLcdApp
    {
        /// <summary>The built-in machine-language MONITOR.</summary>
        Monitor = 1,

        /// <summary>TSHELL — the command shell (needs the V1541 RAM disk).</summary>
        TShell = 2,

        /// <summary>COMMAND — the application MENU (lists every built-in app: BASIC, WordProc, Terminal, MemoPad, Calc, …).</summary>
        Menu = 3,

        /// <summary>Commodore LCD BASIC V3.6.</summary>
        Basic = 4,

        /// <summary>The word processor.</summary>
        WordProcessor = 5,

        /// <summary>The terminal application.</summary>
        Terminal = 6,

        /// <summary>MEMOPAD — the memo / note pad ("LCD MEMO PAD").</summary>
        MemoPad = 7,

        /// <summary>CALC — the calculator (shows a "MEMORY : 0" register).</summary>
        Calc = 8,

        /// <summary>CALCSHEET — the spreadsheet ("R:001 C:01 … FREE").</summary>
        CalcSheet = 9,
    }
}
