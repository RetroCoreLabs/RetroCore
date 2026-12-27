//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net;
using System.Reflection.Metadata;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;
using RetroCore.Buses.NDBus.IO;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static System.Reflection.Metadata.BlobBuilder;

namespace RetroCore.CPU.ND100.Sintran
{

    /// <summary>
    /// A Sintran Emulator layer implemented ref "ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983_ocr"
    /// </summary>
    public partial class SintranLayer
    {

        /// <summary>
        /// ABSTR
        /// Code 131
        /// </summary>
        /// <returns></returns>
        internal bool MON_131_ABSTR()
        {

            // TODO: Implement 
            return true;
        }


        /// <summary>Decode of the most recent ABSTR, captured so a caller can record it even when
        /// Device-level logging is switched off. Set by <see cref="MON_131_ABSTR_TRACE"/>.</summary>
        internal string LastAbstrDecode = "";

        internal bool MON_131_ABSTR_TRACE()
        {
            uint abstr_params = _regs.generalRegisters[_regs.PIL].A; // Address to params
            uint logical_device = _regs.generalRegisters[_regs.PIL].T;

            // MEASURED 2026-09-10 (CONVERT-DOM debug): the param block is not always reachable
            // through the STANDARD page table (a process running on the ALTERNATIVE table threw a
            // CPUException here and the whole decode was lost). Read through whichever table
            // resolves - standard first, alternative as fallback - so the trace survives.
            uint RE(uint a)
            {
                try { return (uint)_ndcpu.ReadVirtualMemory(a, CpuND100.PageTable.StandardPageTable); }
                catch { return (uint)_ndcpu.ReadVirtualMemory(a, CpuND100.PageTable.AlternativePageTable); }
            }

            // THE PARAMETER LIST IS FOUR POINTERS, NOT SIX - CORRECTED 2026-09-25.
            // Layout from the resident symbol listing `s3vs-4.symb` 106351-106372,
            // "5SWAP ABSTRANS PARAMETERS" (A points at ABSLI; RP-P2-N500.NPL 126544):
            //
            //   ABSLI, XABSF ; XSWME ; XABLO ; XABLN     <- the list: FOUR pointers
            //   XSDUN  logical unit   - NOT in the list, it travels in T (126537)
            //   XABSF  function       - ONE word
            //   XSWME  memory address - ONE DOUBLE word
            //   XABLO  disc address   - ONE DOUBLE word
            //   XABLN  sector count   - ONE word
            //
            // WHAT WAS WRONG AND HOW IT LOOKED: this read the 32-bit memory address as TWO
            // pointer slots, so from index 2 on it was one slot off - what it printed as "iBLOCK"
            // was the SECOND word of the memory address and "nBLOCK" was the FIRST word of the
            // disc address. The tell was that only the field read BEFORE the bad slot survived:
            // across 403 calls in one run the function codes were sane while the other three
            // fields took just 7 distinct values, with nBLOCK=0x3400 (a disc-address word) and
            // DMEM1=0x04 (a bank/high word) standing in for a block count and a buffer address.
            uint funcPtr = RE(abstr_params + 0);
            uint memPtr = RE(abstr_params + 1);
            uint discPtr = RE(abstr_params + 2);
            uint countPtr = RE(abstr_params + 3);

            // Function word: bits 0-5 FUNC, bits 6-8 UNIT, 9-15 unused.
            uint ifunc = RE(funcPtr);

            // Physical address of the data buffer, which must be fixed in memory. A double word,
            // high half first - the half that used to print as DMEM1 was the bank/high word.
            uint dmem1 = RE(memPtr);
            uint dmem2 = RE(memPtr + 1);

            // Disc address: where the transfer starts, also a double word, high half first.
            // Counted in blocks of 1024 bytes; the driver converts to the device's block size.
            uint iblockHi = RE(discPtr);
            uint iblock = RE(discPtr + 1);

            // Number of sectors. ABSTR returns the actual count in this same cell afterwards, so
            // read at ENTRY this is what was ASKED for, not what was transferred.
            uint nblock = RE(countPtr);

            // FUNC is bits 0-5, so UNIT starts at bit 6 - as the comment above states and as
            // ND-860228 p.130 says ("All call formats contain logical unit number (0-3) in
            // function code bits 6-8"). This read `>> 5`, which straddles the top FUNC bit and
            // reported the wrong unit whenever func >= 0o40. Diagnostic-only, but a trace that
            // misnames the unit is worse than no trace.
            uint unit = (ifunc >> 6) & 0b111;
            uint func = ifunc & 0b111111;


            InitializeData();

            string funcName = "unknown";

            if (stringDictionary.ContainsKey(func))
            {
                funcName = stringDictionary[func];
            }

            // Both double words are printed as the joined 32-bit value AND as their halves, so a
            // wrong half-order shows up as an implausible address rather than hiding inside one
            // number. Device comes from T, not from the list.
            uint memAddr = (dmem1 << 16) | dmem2;
            uint discAddr = (iblockHi << 16) | iblock;
            string decoded = $"Device={Numeric.Num2Str(logical_device)} Unit={unit} "
                + $"iFunc='{funcName}' ({Numeric.Num2Str(func)}) "
                + $"MEM=0x{memAddr:X8}(hi=0x{dmem1:X4} lo=0x{dmem2:X4}) "
                + $"DISC=0x{discAddr:X8}(hi=0x{iblockHi:X4} lo=0x{iblock:X4}) "
                + $"nSECT=0x{nblock:X4}";

            // Keep the decode where the MONALL ring can reach it. The Logger line below is at
            // Device level, which the boot harness discards via SetLogLevel(Error) - so without
            // this field the decode runs on every call and is thrown away.
            LastAbstrDecode = decoded;

            Logger.Log("ABSTR - " + decoded, Logger.LogLevel.Device);

            return true;
        }


        bool isInitialized = false;
        Dictionary<uint, string> stringDictionary = new Dictionary<uint, string>();

        void Add2Dict(string str_key, string value)
        {
            int key = Convert.ToInt16(str_key, 8);
            stringDictionary.Add((uint)key, value);
        }

        void InitializeData()
        {
            if (isInitialized) return;


            // ND-12058-1-EN Page 53-54

            Add2Dict("0", "Read");
            Add2Dict("1", "Write");
            Add2Dict("2", "Read parity");
            Add2Dict("3", "Compare");
            Add2Dict("4", "Seek");
            Add2Dict("6", "Priority select (dummy)");
            Add2Dict("7", "Erase tape");
            Add2Dict("10", "Advance through EOF");
            Add2Dict("11", "Reverse through EOF");
            Add2Dict("12", "Write EOF");
            Add2Dict("13", "Rewind");
            Add2Dict("14", "Write skip");
            Add2Dict("15", "Reverse specified number of records");
            Add2Dict("16", "Advance specified number of records");
            Add2Dict("17", "Unload");
            Add2Dict("20", "Read status");
            Add2Dict("21", "Clear device");
            Add2Dict("22", "Clear device with error exit");
            Add2Dict("23", "Select density");
            Add2Dict("24", "Read last status");
            Add2Dict("30", "Load tape");
            Add2Dict("31", "Clear device");
            Add2Dict("33", "Clear selected unit");
            Add2Dict("34", "Reserve unit");
            Add2Dict("35", "Release unit");
            Add2Dict("36", "Read disk layout record");
            Add2Dict("37", "Read extended status");
            Add2Dict("41", "Format");
            Add2Dict("42", "Inquiry and read capacity");
            Add2Dict("43", "Read in control area");
            Add2Dict("44", "Write in control area");
            Add2Dict("46", "Return interface type");
            Add2Dict("50", "Read multiple records");
            Add2Dict("51", "Write multiple records");
            Add2Dict("54", "Copy");
            Add2Dict("60", "Read using 32-bit device address");
            Add2Dict("61", "Write using 32-bit device address");
            Add2Dict("62", "Read parity using 32-bit device address");
            Add2Dict("63", "Compare using 32-bit device address");
            Add2Dict("66", "Read using double amount, don’t clear cache");
            Add2Dict("70", "Retension");
            Add2Dict("71", "Write and verify");
            Add2Dict("73", "Test unit ready");
            Add2Dict("74", "Execute user specified SCSI command");
            Add2Dict("75", "Inquiry");
            Add2Dict("76", "Advance to end of recorded area");
            isInitialized = true;
        }



    }
}

