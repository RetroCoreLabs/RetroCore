//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;

namespace RetroCore.CPU.ND500.Servicer
{
    // Reading and writing the memory of the process on the CPU.
    public sealed partial class Nd500CpuProcessBridge
    {
        /// <summary>
        /// Resolves a physical segment number and offset through the attached CPU's physical
        /// segment table. See <see cref="INd500ProcessHost.TryResolvePhysicalSegment"/>.
        /// </summary>
        /// <param name="physicalSegment">Physical segment number from the message MSWMC field.</param>
        /// <param name="offsetInSegment">Byte offset inside that segment.</param>
        /// <param name="nd500PhysicalByteAddress">Resolved ND-500 physical byte address.</param>
        /// <returns>False when no CPU is attached or the table cannot answer.</returns>
        public bool TryResolvePhysicalSegment(uint physicalSegment, uint offsetInSegment,
            out uint nd500PhysicalByteAddress)
        {
            nd500PhysicalByteAddress = 0;
            var c = cpu;
            if (c == null)
                return false;
            return c.TryResolvePhysicalSegment(physicalSegment, offsetInSegment,
                out nd500PhysicalByteAddress);
        }

        public bool TryReadDataBytes(uint logicalAddress, byte[] destination, int count)
        {
            if (destination == null || count <= 0 || count > destination.Length) return false;
            for (int i = 0; i < count; i++)
            {
                uint va = logicalAddress + (uint)i;
                if (!cpu.TryTranslateDataForInspection(va & ~3u, out uint physical)) return false;
                uint word = cpu.ReadPhysicalWord32ForInspection(physical);
                int shift = 24 - (int)((va & 3u) * 8);
                destination[i] = (byte)((word >> shift) & 0xFF);
            }
            return true;
        }

        /// <summary>
        /// Write ND-500 DATA memory a byte at a time through the MMU - the mirror of
        /// TryReadDataBytes, for ND500 DMEMWR.
        /// </summary>
        /// <remarks>
        /// Translated PER BYTE for the same reason as the read: a buffer is an arbitrary byte
        /// range that may straddle a page, and translating once for the range works until the
        /// first buffer that crosses one.
        ///
        /// READ-MODIFY-WRITE per word, because the target range need not be word aligned and the
        /// bytes either side of it belong to the program. Writing whole words would silently
        /// destroy them.
        ///
        /// TryTranslateDataForInspection never traps and never throws, so an untranslatable byte
        /// returns false. NOTE the partial-write caveat: bytes already placed before the failing
        /// one stay written. The servicer answers 5ERANSWER on false, so SINTRAN sees the failure
        /// rather than a silent short write.
        ///
        /// ND-500 is BIG ENDIAN, so byte 0 of a word is the most significant.
        /// </remarks>
        public bool TryWriteDataBytes(uint logicalAddress, byte[] source, int count)
        {
            if (source == null || count <= 0 || count > source.Length) return false;
            for (int i = 0; i < count; i++)
            {
                uint va = logicalAddress + (uint)i;
                if (!cpu.TryTranslateDataForInspection(va & ~3u, out uint physical)) return false;
                uint word = cpu.ReadPhysicalWord32ForInspection(physical);
                int shift = 24 - (int)((va & 3u) * 8);
                word = (word & ~(0xFFu << shift)) | ((uint)source[i] << shift);
                cpu.WritePhysicalWord32ForInspection(physical, word);
            }
            return true;
        }

        /// <summary>
        /// The page fault of a DMEMRD (10B) or DMEMWR (11B) whose bytes did not all translate -
        /// see <see cref="INd500ProcessHost.TryFindDataFault"/>.
        /// </summary>
        /// <remarks>
        /// The two transfers above use the non-faulting inspection translate, which only says
        /// "no". To tell SINTRAN which page to bring in, the bytes are walked again with the
        /// walk every data access uses (CpuND500.TryFindDataPageFault runs
        /// TranslateVirtualAddress), and the fault context it records is composed into the MMS
        /// status word exactly as the trap sink above composes it for a trap stop (STATE bits
        /// 31-29 = 100 read / 101 write, low byte the MMWHERE code; no MMWHERE code = mms 0,
        /// psn 0, "not collected"). Port of nd100x db2b11b mfbus_find_nd500_data_fault.
        ///
        /// THE PROCESS STAYS AS IT WAS PARKED: the walk never raises a trap and never writes
        /// the trap latch, so P1 and the trap state are not touched. Only a page fault (46B) is
        /// reported; a protect violation or any other refusal returns false.
        /// </remarks>
        public bool TryFindDataFault(uint logicalAddress, int count, bool isWrite, out Nd500DataFault fault)
        {
            fault = default;
            if (count <= 0)
                return false;
            if (!cpu.TryFindDataPageFault(logicalAddress, count, isWrite,
                    out uint faultAddress, out uint where, out bool faultIsWrite, out ushort walkPsn))
                return false;

            uint mms = 0;
            ushort psn = 0;
            if (where != 0)
            {
                mms = (faultIsWrite ? 0xA0000000u : 0x80000000u) | where;
                psn = walkPsn;
            }
            fault = new Nd500DataFault(faultAddress, mms, psn);
            NoteMonCall($"  {(isWrite ? "DMEMWR" : "DMEMRD")} of {count} byte(s) at logical 0x{logicalAddress:X8}: "
                + $"page fault at 0x{faultAddress:X8} mms=0x{mms:X8} psn={psn} - reported to SINTRAN");
            return true;
        }
    }
}
