//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using System.Collections.Generic;

namespace RetroCore.CPU.ND500.Servicer
{
    // The messages that read and write registers, one method for each.
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>Writes a run of registers into the register block of a process.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <returns>False when the message is refused.</returns>
        private bool WriteRegisters(uint msgBase)
        {
            // SINTRAN loading process 0's initial register context (incl. P =
            // the swapper entry point) after placing the image - the
            // LOAD-SWAPPER blocker (catalog 7c/7d; Micro Program Guide 13.13).
            // ND500-only: MSG_ILLEG in both 5800 listings (B30 @015245,
            // A30 @014261) -> the ND-5000 answers 5ERANSWER like the hardware.
            if (Generation != Nd500Generation.ND500)
            {
                return false;
            }

            ushort firstReg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));    // word 7
            ushort regCount = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)); // 10B
            ushort srcHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));       // 11B
            ushort srcLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));       // 12B
            uint srcByte = (((uint)srcHi << 16) | srcLo) << 1; // ND-100 word addr -> byte
#if DEBUG_DETAIL
            // The live-run ask (catalog 7c): log offsets 10B-12B to pin the
            // register count and source address on a real 21B.
            host.ServicerLog($"MAILBOX 21B RegisterWrite(3WREG): firstReg={firstReg} count={regCount} "
                + $"src ND100 word 0x{((uint)srcHi << 16) | srcLo:X6}; image[0..7]={DumpWords(srcByte, 8)}");
#endif
            // Sanity cap: the ND-500 register file is small - a corrupt count
            // must not copy megabytes into the stash. 64 registers is far
            // above any real register-file window.
            if (regCount > 64)
            {
                return false;
            }

            // Capture RAW: 2 ND-100 words per register, high halfword first,
            // is INFERRED (not byte-proven) - so the stash keeps the exact
            // word stream and R1's CpuND500 wiring interprets it as the
            // process-0 startup context. Rare-path allocation (once per load).
            var image = new ushort[regCount * 2];
            for (int i = 0; i < image.Length; i++)
            {
                image[i] = host.ReadNd100Word(srcByte + (uint)(i * 2));
            }
            ProcessZeroFirstRegister = firstReg;
            ProcessZeroRegisterImage = image;

            // ...AND WRITE IT INTO THE PROCESS'S OWN REGISTER BLOCK, which is what the
            // microcode does (2026-08-24, measured).
            //
            // The two fields above are a SINGLE global slot, so every 3WREG overwrites the
            // last one and a later start reads whichever image happened to arrive most
            // recently - regardless of which process is starting. The microcode has no
            // such slot: 011527/011542 compute `DP = AM#23 + AM#25`, where AM#23 is the
            // base from control-store cell 007773B PLUS the process number shifted in, so
            // each image lands in ITS OWN block. Measured on the microword lane, a 3WREG
            // for X5CPU=1 wrote:
            //
            //   Wr D la=00025200 ph=00025200 w=4 val=08000004 [paging-off] CS=11544
            //   Wr D la=00025204 w=4 val=00000000
            //   Wr D la=00025208 w=4 val=00000000
            //
            // - the P slot of block 1 (0x25000 + 0x100 + 0x100*1), stepping 4 bytes per
            // 32-bit register, written by 011544B the register-block write helper. So the
            // block is not something SINTRAN fills by other means and not something only
            // a context SAVE produces: 3WREG fills it, and 3START then loads it back.
            // Doing the same here is what lets StartProcessFromContextBlock work for
            // every process instead of one global image serving them all.
            uint blockAreaBase = ContextBlockAreaBase;
            if (blockAreaBase == 0 && host.TryGetContextBlockAreaBase(out uint patchedBlockBase))
            {
                blockAreaBase = patchedBlockBase;
            }
            if (blockAreaBase != 0)
            {
                ushort wregX5Cpu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2));
                uint blockBase = blockAreaBase + 0x100u + 0x100u * (uint)wregX5Cpu;
                for (int r = 0; r < regCount; r++)
                {
                    // Same packing the stash uses: 2 ND-100 words per register, HIGH
                    // halfword first - proven by ST1 and PS matching the microword lane's
                    // block exactly (0x00000002 and 0x48480003).
                    uint value = ((uint)image[r * 2] << 16) | image[r * 2 + 1];
                    _registerBlocks.TryWriteProcessRegister(wregX5Cpu, firstReg + r, value);
                }
                LastRegisterBlockWriteReport =
                    $"3WREG -> block 0x{blockBase:X8} X5CPU={wregX5Cpu} firstReg={firstReg} count={regCount}";

                // EVERY 3WREG, not just the last (2026-08-24). The macro lane writes
                // P=4 into the block while the microword lane writes 0x08000004, and
                // the two candidate explanations - SINTRAN sends a different image per
                // lane, or it sends SEVERAL and we apply the wrong one - are told apart
                // only by seeing them all. P is register 0, so its halfword pair is
                // image[0]/image[1] whenever firstReg is 0.
                if (RegisterWriteLog.Count < 256)
                {
                    uint pValue = (firstReg == 0 && image.Length >= 2)
                        ? (((uint)image[0] << 16) | image[1])
                        : 0u;
                    // THE SOURCE WINDOW, two words either side (2026-08-24).
                    // The microword lane's 3WREG writes P=0x08000004 into the block;
                    // ours writes 0x00000004 from the same message. The difference is
                    // exactly the HIGH halfword - we see [0x0000, 0x0004] where the
                    // machine gets [0x0800, 0x0004] - which is the signature of reading
                    // the halfword stream ONE WORD OFF, not of a different image.
                    // Printing the neighbourhood says which direction, instead of me
                    // guessing and adding an off-by-one that happens to fit.
                    var win = new System.Text.StringBuilder();
                    for (int k = -2; k <= 5; k++)
                    {
                        if (k == 0) win.Append("| ");
                        win.Append(host.ReadNd100Word((uint)((long)srcByte + k * 2)).ToString("X4"));
                        win.Append(' ');
                    }
                    RegisterWriteLog.Add(
                        $"3WREG X5CPU={wregX5Cpu} firstReg={firstReg} count={regCount} "
                        + $"src=0x{((uint)srcHi << 16) | srcLo:X6} srcByte=0x{srcByte:X8} "
                        + $"-> block 0x{blockBase:X8}"
                        + (firstReg == 0 ? $" P=0x{pValue:X8}" : " (P not in image)")
                        + $" | words[-2..+5]: {win}"
                        + TrapEnableRegs(firstReg, regCount, image));
                }
            }
            else
            {
                LastRegisterBlockWriteReport =
                    "3WREG -> NO register block (no context-block area base available)";
            }
            return true;
        }

        /// <summary>Reads a run of registers of the ND-500 into SINTRAN's buffer.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <returns>False when the message is refused.</returns>
        private bool ReadRegisters(uint msgBase)
        {
            // The read twin of 21B (S0 review F2); layout INFERRED as the
            // mirror: firstReg@7, count@10B, 32-bit ND-100 DEST addr@11B-12B.
            // ND500-only (MSG_ILLEG in both 5800 listings, B30 @015244).
            // R1 (Task #14): when a real CpuND500 is attached (ProcessHost set
            // by AttachRealCpu) read each register LIVE from the register file;
            // otherwise fall back to the stashed 21B image (pre-CPU behaviour):
            // serve it where the ranges overlap, zeros elsewhere.
            if (Generation != Nd500Generation.ND500)
            {
                return false;
            }

            ushort firstReg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));    // word 7
            ushort regCount = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)); // 10B
            ushort destHi = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));      // 11B
            ushort destLo = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2));      // 12B
            uint destByte = (((uint)destHi << 16) | destLo) << 1; // ND-100 word addr -> byte
            // The live register file belongs to ONE process. Read it only when the message
            // names that process; otherwise fall to the stash rather than answer process
            // 1's examine with process 2's registers. NEVER switch processes here: a 3RREG
            // for the NEW process arrives before its 3START, while the swapper is parked,
            // and switching then (measured 2026-09-22, link run 9) loaded the new process's
            // block early, and its first page fault at the domain entry was refused
            // (took=False) - the CPU stopped CRASHED at 0xB0013B41.
            bool liveRead = ProcessHost != null
                && ProcessHost.IsLoadedProcess(host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2)));
#if DEBUG_DETAIL
            host.ServicerLog($"MAILBOX 20B RegisterRead(3RREG): firstReg={firstReg} count={regCount} "
                + $"dest ND100 word 0x{((uint)destHi << 16) | destLo:X6} src={(liveRead ? "live CPU" : "21B stash")}");
#endif
            if (regCount > 64)
            {
                return false;
            }

            // One register per iteration = 2 ND-100 words (4 bytes), HIGH halfword first
            // (mirrors the 21B stash width). Compose a 32-bit value from the live CPU or the
            // stash, then split it - so the wire layout is identical either way.
            for (int r = 0; r < regCount; r++)
            {
                int regNum = firstReg + r;
                uint value = 0;

                // Prefer the live register file when a CPU is attached; ProcessHost is null
                // (or OnExamineRegister returns false) when it is not, and we fall through to
                // the stash overlay below.
                if (!(liveRead && ProcessHost.OnExamineRegister(regNum, out value)))
                {
                    value = 0;
                    if (ProcessZeroRegisterImage != null && ProcessZeroFirstRegister.HasValue)
                    {
                        int baseIdx = (regNum - ProcessZeroFirstRegister.Value) * 2;
                        if (baseIdx >= 0 && baseIdx + 1 < ProcessZeroRegisterImage.Length)
                            value = ((uint)ProcessZeroRegisterImage[baseIdx] << 16)
                                  | ProcessZeroRegisterImage[baseIdx + 1];
                    }
                }

                host.WriteNd100Word(destByte + (uint)(r * 4), (ushort)(value >> 16));       // high halfword
                host.WriteNd100Word(destByte + (uint)(r * 4 + 2), (ushort)(value & 0xFFFF)); // low halfword
            }
            return true;
        }

        /// <summary>Writes or reads one register of a process.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="micfu">The kind of message.</param>
        /// <returns>False when the message is refused.</returns>
        private bool DepositOrExamineRegister(uint msgBase, ushort micfu)
        {
            // Register examine/deposit FAMILY member (single register), twin pair.
            // CARVE 2026-07-19 (ND500-MAILBOX-MESSAGE-CATALOG.md 7c/7c-bis): SINTRAN's
            // N5XXC dispatch treats these as QUEUE-ONLY (no ND-100 post-processing,
            // MICFU not rewritten); the answer needs only ANSWER(3) vs 5ERANSWER(4),
            // with NO data read-back required on the DEPOSIT path (same rule as the
            // 21B 3WREG block-write twin). ND500-500 family: MSG_ILLEG on the 5800
            // B30 image (direct B30 proof exists for the 21B twin; 16B/17B are the
            // same register family and absent from the B30 dispatch table), so match
            // that generational split - answer 5ERANSWER on the ND-5000, ANSWER on
            // ND500. This closes the D4 post-CS-load blocker: 17B was previously
            // falling to the default case -> 5ERANSWER -> SINTRAN's ND-500 bring-up
            // could not advance and re-sent the whole cache/21B/17B/watchdog cycle.
            if (Generation != Nd500Generation.ND500)
            {
                return false;
            }

            // FIELD LAYOUT, pinned from a live SINTRAN III L trace 2026-07-27:
            //   word 7      = 0-based ND-500 register-block index
            //   words 8/9   = 32-bit value, HIGH halfword first
            // The three deposits SINTRAN sends immediately before the 21B image and
            // the 23B swapper start decode as
            //   reg  0 (P)    := 0x08000004   <- exactly SwapperEntry
            //   reg 16 (ST1)  := 0x00000002
            //   reg 33 (MTE1) := 0x08000000
            // Register 0 landing precisely on the swapper entry point is what
            // corroborates the placement. This previously ACKed and DISCARDED the
            // payload, so ST1 and MTE1 reached nothing.
            ushort depReg = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A * 2));
            uint depValue =
                ((uint)host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.N500A_LO * 2)) << 16)
                | host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2));

            if (micfu == (ushort)N5MicroFunction.DepositRegister)
            {
                // No host = no register file to write; the message is still answered
                // (SINTRAN's gate is the answer, not the effect), but say so rather
                // than pretending it landed.
                // LIVE ONLY WHEN THE MESSAGE NAMES THE LOADED PROCESS. SINTRAN deposits P, ST1
                // and MTE1 for a NEW process before its 3START; with another user's process
                // loaded and parked, writing those into the live file put the new process's
                // entry P into the parked one, which then resumed from it. The register
                // block write below is what the start reads, and it honours the name.
                bool applied = ProcessHost != null
                    && ProcessHost.IsLoadedProcess(host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2)))
                    && ProcessHost.OnDepositRegister(depReg, depValue);

                // ...AND INTO THE PROCESS'S REGISTER BLOCK, which is what the microcode
                // does (2026-08-24, measured). 3DEPR at 011533B goes through the SAME
                // 011542 write helper as 3WREG, so a deposit lands in memory - visible on
                // the microword lane as the second write to the swapper's P slot:
                //     Wr D la=00025100 w=4 val=08000004 CS=11544 t=164501
                // which is precisely what its 3START then reads back at t=165024.
                //
                // Depositing ONLY into the live registers (OnDepositRegister above) is
                // useless before a start: 3START loads the whole context block over the
                // top of them, so the deposited value is discarded. Measured on the macro
                // lane, SINTRAN sends 3WREG(P=4), 3RREG, then THREE 3DEPRs for registers
                // 4, 2 and 0 - register 0 being P - and only then 3START. Without this
                // the start ran from P=4 instead of the deposited 0x08000004.
                ushort depX5Cpu = host.ReadNd100Word(msgBase + (uint)(N5MessageOffsets.X5CPU * 2));
                bool stored = _registerBlocks.TryWriteProcessRegister(depX5Cpu, depReg, depValue);
                if (RegisterWriteLog.Count < 256)
                {
                    RegisterWriteLog.Add(
                        $"3DEPR X5CPU={depX5Cpu} reg={depReg} value=0x{depValue:X8} "
                        + (stored ? "-> block" : "-> NO BLOCK (no area base)")
                        + (applied ? " + live" : " (no host)"));
                }
                LastDepositRegister = depReg;
                LastDepositValue = depValue;
                LastDepositApplied = applied;
                host.ServicerLog($"MAILBOX 17B DEPRG: reg {depReg} (0x{depReg:X2}) := 0x{depValue:X8}"
                    + (applied ? " - applied" : " - NO HOST, value not delivered"));
            }
            return true;
        }
    }
}
