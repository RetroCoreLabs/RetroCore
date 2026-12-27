//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// FOPEN
        /// Code 257 (octal) = 175 decimal
        /// </summary>
        ///
        /// Function:
        /// Gets information about an ALREADY-OPEN file. The caller specifies the file name (+
        /// type); the call returns the open file number and the access code. For peripheral files
        /// it returns the logical device number.
        ///
        /// Input Parameters:
        ///   [I] FileName   (STRING descriptor [len:4][ptr:4])
        ///   [I] FileType   (STRING descriptor [len:4][ptr:4])
        ///
        /// Output Parameters:
        ///   [O] FileNo     (INTEGER word) - open file number (64..127) if found
        ///   [O] AccessCode (INTEGER word) - 0=read, 1=write, 2=read+write
        ///   [O] DevNo      (INTEGER word) - LDN for peripheral files, else 0
        ///
        /// <remarks>
        /// <para>
        /// The ND Linker (B01) uses this on the "MON 257B present" code path (SINTRAN L has it:
        /// MCTAB[257B]=0111212B, non-zero, carve-verified in segment 044-S3IDPIT of L-VSX-500) to
        /// find the file number of its already-open error-message file (UE-ERMSG-EN-C:ERR) before
        /// reading a message block from it, instead of re-opening the file on every message.
        /// </para>
        /// <para>
        /// NOTE THE INVERTED K CONVENTION, which is deliberate and comes from how the linker reads
        /// the result: on "file not open" the call returns an error with K CLEAR and a SINTRAN
        /// error code in W1, so the linker's if-not-k branch opens the file itself; on success K is
        /// SET. Ported verbatim from nd500x ndmonlib mon_257B_OpenFileInfo.c.
        /// </para>
        /// </remarks>
        internal MonitorCallResult FOPEN(uint argCount, uint[] argAddresses)
        {
            if (argCount < 3 || argAddresses == null || argAddresses.Length < 3)
            {
                Logger.Log($"MON 257B [FOPEN / OpenFileInfo]: Missing parameters (need >=3, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // --- INPUT PARAMETERS ---
            // Buffer SIZE, not character count - see MON_50_OPEN.cs.
            string wantName = ReadDescriptorString(argAddresses[0], 65);
            string wantType = ReadDescriptorString(argAddresses[1], 16);

            Logger.Log($"MON 257B [FOPEN]: IN: FileName='{wantName}', FileType='{wantType}'", Logger.LogLevel.Debug);

            // Search the open-file table for a matching name (+ type when supplied).
            int foundNo = -1;
            OpenFileEntry found = null;
            for (int fn = DeviceClassification.FileNumberMin; fn <= DeviceClassification.FileNumberMax; fn++)
            {
                OpenFileEntry e = _openFileTable.Get(fn);
                if (e == null || !e.InUse) continue;
                if (!string.Equals(e.ObjectEntry.ObjectName, wantName, System.StringComparison.OrdinalIgnoreCase)) continue;
                if (wantType.Length > 0 &&
                    !string.Equals(e.ObjectEntry.Type, wantType, System.StringComparison.OrdinalIgnoreCase)) continue;
                foundNo = fn;
                found = e;
                break;
            }

            if (foundNo < 0)
            {
                // Not open. Return the SINTRAN "no such file name" error with K CLEAR so the
                // linker's if-not-k branch opens the file itself (fallback path).
                Logger.Log($"MON 257B [FOPEN]: '{wantName}:{(wantType.Length > 0 ? wantType : "(any)")}' is not open -> not found", Logger.LogLevel.Debug);
                // Decimal 46 = "No such file name" (octal 56).
                _regs.I1 = 46;
                return new MonitorCallResult(success: false, kFlag: false);
            }

            // Map the SINTRAN open code to the FOPEN AccessCode {0 read, 1 write, 2 read+write}.
            uint acc;
            switch (found.AccessMode)
            {
                case FileAccessMode.SequentialWrite:
                case FileAccessMode.SequentialWriteAppend:
                    acc = 1;    // write
                    break;
                case FileAccessMode.SequentialRead:
                case FileAccessMode.RandomRead:
                    acc = 0;    // read
                    break;
                default:
                    acc = 2;    // read+write
                    break;
            }

            uint devNo = found.ObjectEntry.DeviceNumber;

            // --- OUTPUT PARAMETERS ---
            WriteMemory32(argAddresses[2], (uint)foundNo);
            if (argCount >= 4 && argAddresses.Length >= 4) WriteMemory32(argAddresses[3], acc);
            if (argCount >= 5 && argAddresses.Length >= 5) WriteMemory32(argAddresses[4], devNo);

            Logger.Log($"MON 257B [FOPEN]: OUT: FileNo={foundNo} ({System.Convert.ToString(foundNo, 8)}B) AccessCode={acc} DevNo={devNo}", Logger.LogLevel.Debug);

            // Found -> success WITH K SET; see the remarks on the inverted convention.
            return new MonitorCallResult(success: true, kFlag: true);
        }
    }
}

#endif
