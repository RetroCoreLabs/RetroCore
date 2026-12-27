//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    /// <summary>
    /// Which machine generation's MICFU dispatch semantics the servicer follows
    /// (ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md section 7.3).
    /// </summary>
    /// <remarks>
    /// <para><b>Why this lives on the servicer and not on the bus host</b></para>
    /// The semantics follow the LOADED MICROCODE, not the transport - proven by the live
    /// oracle, which runs an ND-5000 control store behind an ND500 3022. So a 3022-owned
    /// servicer merely DEFAULTS to <see cref="ND500"/> and a station-owned one to
    /// <see cref="ND5000"/>; both are overridable and the default is not a fact about the wire.
    /// <para><b>Known table differences, and what is actually established about each</b></para>
    ///  - ND-5000, MICFU 34B is instruction-memory read and 46B is cache dump-dirty. Both
    ///    byte-derived from the B30 listing.
    ///  - ND-5000, MICFU 05 (3SWMESS) and 27B (3FITRNSF) dispatch to MSG_ILLEG in the B30
    ///    image. THE MICROCODE READING IS SOUND; WHAT SINTRAN SENDS IS NOT SETTLED - see the
    ///    warning below before treating either as a dropped code.
    ///  - ND-500, the SINTRAN sender side is the authority, because no ND500 control-store
    ///    image exists to read.
    /// <para><b>Do not hard-code MICFU 05 as illegal</b></para>
    /// <c>MAILBOX-MICROCODE-PSEUDOCODE.md</c> flags 05 as an unresolved discrepancy and says
    /// verbatim: "Do NOT hard-code 05 to illegal in the emulator until the SINTRAN carve
    /// confirms what SINTRAN actually sends here."
    /// <para>
    /// This file used to justify the dropped-code reading with "SINTRAN never sends them,
    /// carver R4". That was WRONG and is corrected here: R4 is an entry in
    /// <c>CARVER-REQUESTS-FROM-MICROCODE-RE.md</c> - an open QUESTION, not a finding - and its
    /// own text says the opposite outcome is live ("if they ARE sent, we have a version
    /// problem"). No answer to R4 exists in the carve tree. Meanwhile
    /// <c>CARVE-MSWIN-MESSAGE-SENDER-2026-07-21.md</c> grades [V] that S3SM5 - ND-100 code, at
    /// runtime octal 140771..141001 - stamps MICFU := 3SWMESS itself. Being ND-100 code it does
    /// not know which ND-500 is on the far end, so there is no reason to expect an ND-5000 to
    /// be spared it.
    /// </para>
    /// The same document records this exact mistake being made once already: an earlier version
    /// asserted nothing writes MICFU := 3SWMESS, on a grep that covered only the resident
    /// nucleus and therefore could not see S3SM5's stores at all. A scope-limited negative is
    /// not an absence.
    /// </remarks>
    public enum Nd500Generation
    {
        /// <summary>
        /// ND-500 - the ND500 3022/5015-era MICFU dispatch table.
        /// </summary>
        ND500 = 0,

        /// <summary>
        /// ND-5000 - the SAMSON machine, whose semantics come from the B30 control-store listing.
        /// </summary>
        ND5000 = 1
    }
}
