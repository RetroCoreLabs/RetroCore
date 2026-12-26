// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Text;

namespace RetroCore.CPU.PowerPC;

/// <summary>
/// Debugging helpers for the PowerPC CPU that are not part of the execution
/// hot path or the unified trace ring.
/// </summary>
public partial class PowerPCCpu
{
    /// <summary>
    /// Format a full, multi-line register dump for debugging.
    /// </summary>
    /// <returns>
    /// A human-readable snapshot of the control registers, all 32 GPRs, any
    /// non-zero FPRs, and the key SPRs.
    /// </returns>
    public string DumpRegisters()
    {
        StringBuilder sb = new StringBuilder(512);
        sb.AppendLine("=== PowerPC Register Dump ===");
        sb.AppendLine($"PC={_state.PC:X8}  MSR={_state.MSR:X8}  CR={_state.CR:X8}  LR={_state.LR:X8}  CTR={_state.CTR:X8}");
        sb.Append($"XER: SO={_state.XER_SO} OV={_state.XER_OV} CA={_state.XER_CA} BC={_state.XER_ByteCount}");
        sb.AppendLine($"  FPSCR={_state.FPSCR:X8}");

        // GPRs
        for (int i = 0; i < 32; i += 4)
        {
            sb.Append($"  R{i,-2}={RegisterAccess.ReadGPR(ref _state, i):X8}");
            sb.Append($"  R{i + 1,-2}={RegisterAccess.ReadGPR(ref _state, i + 1):X8}");
            sb.Append($"  R{i + 2,-2}={RegisterAccess.ReadGPR(ref _state, i + 2):X8}");
            sb.AppendLine($"  R{i + 3,-2}={RegisterAccess.ReadGPR(ref _state, i + 3):X8}");
        }

        // FPRs (only non-zero)
        bool anyFP = false;
        for (int i = 0; i < 32; i++)
        {
            ulong bits = RegisterAccess.ReadFPR_Bits(ref _state, i);
            if (bits != 0)
            {
                if (!anyFP) { sb.AppendLine("FPRs:"); anyFP = true; }
                double val = RegisterAccess.ReadFPR(ref _state, i);
                sb.AppendLine($"  F{i,-2}={val:G}  (0x{bits:X16})");
            }
        }

        // SPRs
        sb.AppendLine($"SRR0={_state.SRR0:X8}  SRR1={_state.SRR1:X8}  PVR={_state.PVR:X8}");
        sb.AppendLine($"TBL={_state.TBL:X8}  TBU={_state.TBU:X8}  DEC={_state.DEC:X8}");

        return sb.ToString();
    }
}
