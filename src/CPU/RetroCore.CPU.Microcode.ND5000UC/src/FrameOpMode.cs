//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Microcode.ND5000UC
{
    /// <summary>
    /// Selects how <see cref="CpuND5000UC"/> executes the ENTER/RETURN stack-frame family (ENTS, RET,
    /// and the ENTM/ENTF/RETK/... siblings as they are added). Configurable because the octobus/
    /// mailbox integration sometimes needs the real microcode running the frame ops, and sometimes
    /// needs the faster architectural stand-in - but BOTH must produce identical results: the macro
    /// stand-in exists to MODEL the microcode, never to diverge from it.
    /// </summary>
    public enum FrameOpMode
    {
        /// <summary>
        /// Run the functional stand-in (<c>CpuND5000UC.TryHandleFrameOp</c>) which reproduces the real
        /// microcode's frame build/teardown at the architectural level (newB = SP-field [oldB+8],
        /// write PREVB/RETA/SP/AUX/N, advance B; RET restores PREVB/RETA). This is the path validated
        /// by the ~24k-vector <c>Sweep_NoRegressionsAgainstBaseline</c> and is the default.
        /// </summary>
        Macro = 0,

        /// <summary>
        /// Skip the stand-in and let the real B30 ENTS/RET microcode run through the normal microword
        /// dispatch. NOTE: the real path still requires the DAC-descriptor indirection (the SP-field
        /// dereference at 0o663 and the B-advance) to be modeled before it matches the oracle - see
        /// docs\CARVER-REQUEST-CALL-RET-FRAME-2026-07-23.md.
        /// </summary>
        Microcode = 1,
    }
}
