//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#define DEBUG_DETAIL

using System;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.Buses.NDBus
{
    // The codes the two sides give each other through TAG-OUT and TAG-IN.
    public partial class NDBusND500IF
    {
        /// <summary>
        /// Process a TAG-OUT command driven by the ND-500 microcode (5015 -> 3022,
        /// carve section 10.2). The 3-bit code operates on the 3022's own registers.
        /// Codes 6/7 are the microcode's DMA against ND-100 memory (message fetch /
        /// answer write-back) - they do NOT signal completion; completion travels
        /// through the activate/finish protocol (ND500Finished + the level-12 latch).
        /// </summary>
        private void ProcessTagOut(ushort tagValue)
        {
            TagOutCodes code = (TagOutCodes)(tagValue & 0x07);

#if DEBUG_DETAIL
            Log($"TAG-OUT command: {code}");
#endif

            switch (code)
            {
                case TagOutCodes.ReadMemoryAddressRegister:
                    // ND-500 wants to read MAR
                    dataRegister = mar;
                    break;

                case TagOutCodes.WriteMemoryAddressRegister:
                    // ND-500 wants to write MAR
                    mar = dataRegister & 0xFFFFFF; // 24-bit only
                    break;

                case TagOutCodes.ReadStatusRegister:
                    // ND-500 wants to read status
                    dataRegister = (ushort)statusRegister;
                    break;

                case TagOutCodes.WriteStatusRegister:
                    // ND-500 wants to write status
                    WriteStatus((StatusRegisterBits)(dataRegister & 0xFFFF));
                    break;

                case TagOutCodes.ReadControlRegister:
                    // ND-500 wants to read control
                    dataRegister = (uint)controlRegister;
                    break;

                case TagOutCodes.ResetActivate:
                    // TAG 5 = RESET ACTIVATE: drops the activate condition (the
                    // CONTROL activate bit that feeds the CPU's S2 bit 5) so the
                    // IDLE loop stops re-dispatching the same activate. It does
                    // NOT touch the interface lock - carved 2026-08-11 from
                    // CONT-STORE-10611: the microcode issues TAG 5 at 007573,
                    // at activate-handler ENTRY, and the lock demonstrably stays
                    // up through the whole queue walk (the mailbox exit has no
                    // UNLOCK; the lock drops via TERM5/UNLC5 or the UNLOCK
                    // discrete on the terminate/power-fail paths only). The old
                    // model here ("this unlocks the interface") predated the
                    // carve and was wrong.
                    controlRegister &= ~ControlWordBits.ActivateND500Operation;
                    break;

                case TagOutCodes.ReadDataRegister:
                    // ND-500 microcode reads from ND-100 memory at address in MAR
                    // (message-block fetch). Plain DMA - does NOT signal completion;
                    // completion travels through the activate/finish protocol only.
                    dataRegister = ReadND100Memory(mar);
                    break;

                case TagOutCodes.WriteDataRegister:
                    // ND-500 microcode writes to ND-100 memory at address in MAR
                    // (answer write-back). Plain DMA - does NOT signal completion.
                    WriteND100Memory(mar, dataRegister);
                    break;
            }
        }

        /// <summary>
        /// Process a TAG-IN strobe code written by the ND-100 via LTAG5 (IOX offset 11).
        /// Direction per the carve (section 10.1): ND-100 -> 5015. The 4-bit code
        /// (enum TagInCodes) clocks/enables registers ON THE 5015 CARD (DATA-IN/OUT,
        /// WA, BREAK, CSCNT - also the control-store load path).
        /// TAG-IN bit 5 (0x20 / octal 40) = "Return TAG" flag (returns TAG-IN bits 0-4).
        ///
        /// Phase 1 (ND500-BUS-INTERFACE-DESIGN.md): there is no 5015 object yet, so the
        /// 3022 only LATCHES the value; the strobes will be routed over the
        /// ND500InterfaceLink to ND500ControlII in Phase 3. A previous version applied
        /// the strobes to the 3022's OWN registers (WACLK clobbered the 3022 MAR,
        /// DICLK1/2 loaded DATA from the tag word itself, DUNL cleared the 3022 lock) -
        /// all wrong-side effects, removed.
        /// </summary>
        private void ProcessTagIn(ushort tagValue)
        {
            // Check Return TAG flag (bit 5 = octal 40 = 0x20)
            // "bit 5 (octal 040) is used to return TAG-IN bits (0-4)" (carve 10.1)
            bool returnTag = (tagValue & 0x20) != 0;

            if (returnTag)
            {
#if DEBUG_DETAIL
                Log($"TAG-IN return flag (bit 5) set - latching raw value");
#endif
                // Store raw TAG-IN value for read-back via RTAG5
                tagInRegister = tagValue;
                return; // Don't strobe
            }

#if DEBUG_DETAIL
            // Extract operation code (bits 0-3) for the log
            Log($"TAG-IN strobe: {(ND500ControlII.TagInCode)(tagValue & 0x0F)} -> 5015 over the link");
#endif

            // ── Phase 3: route the strobe over the cable to the 5015 ──
            // The full 16-code table (carve 10.1) lives on the card
            // (ND500ControlII.OnTagIn), including the trace-proven control-store
            // engine: the SINTRAN loader VERIFIES the download by reading back
            // words 0-7 (CSCNT read-bit + DUEN + EDUTEN + CLKD5 + test-mode
            // DATA read) and aborts with "Error in loading Control Store" if
            // the data does not match - so the CS parts must actually be
            // stored, on the 5015 where they belong. The DBU pairs carry the
            // 3022's DATAX value the strobed register clocks in.
            link.TagInStrobe(tagValue & 0x0F, csDataX);

            // Store TAG-IN value for reading back via RTAG5
            tagInRegister = tagValue;
        }

        /// <summary>
        /// Source the 3RMICV micro-version reply from the LOADED ND500 control store.
        /// Called at MICRO-START (RETG5 restart) - the moment a freshly loaded store
        /// takes effect. ND500 144-bit convention (byte-verified against the real
        /// CONT-STORE-10611 image, 2026-08-10): the version identifier is word 0
        /// bits 15-0 (= CS0, part index 8) - the field the original N500 assembler
        /// stamped (guide 14.9). The microcode's own read-micro-version routine
        /// (function 1, dispatch 007637 -> 011430) answers with the SAME value as a
        /// LARG constant: 24563B = 10611 decimal for CONT-STORE-10611.DATA - the image
        /// is literally named after it. Mirrors OctobusND5000Station's Task #16
        /// (there: CS word 1 LARG on the 128-bit format). Skips a zero word (store
        /// not loaded) and never overrides an operator-explicit setting.
        /// </summary>
        private void DeriveMicroVersionFromControlStore()
        {
            if (servicer.MicroVersionExplicit)
                return;

            ushort version = controlII.ReadControlStorePart(0, 8);   // word 0, CS0 (bits 15-0)
            if (version != 0)
            {
                servicer.MicroVersion = version;
                Trace3022($"  3RMICV MicroVersion := 0x{version:X4} ({Convert.ToString(version, 8)}B) from ND500 control-store word 0 CS0");
            }
        }
    }
}
