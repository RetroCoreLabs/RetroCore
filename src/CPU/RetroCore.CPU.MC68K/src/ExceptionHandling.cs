// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// 68K exception processing: pushes stack frames and vectors to handler.
    /// Handles: bus error, address error, illegal, divide-by-zero, CHK, TRAPV,
    /// privilege violation, trace, interrupts, TRAP #n.
    ///
    /// Stack frame formats:
    ///   68000:  6 bytes — SR (word), PC (long)
    ///   68010+: 8 bytes — SR (word), PC (long), format/vector word
    ///   Format/vector word: (format shifted left by 12) OR (vector * 4)
    ///     Format 0: normal 4-word frame (group 1/2 exceptions, interrupts)
    ///     Format 2: 6-word frame (instruction address appended)
    ///     Format 8: 29-word bus/address error frame (68010 only)
    ///     Format A: 16-word short bus fault frame (68020, last-write faults)
    ///     Format B: 46-word long bus fault frame (68020, mid-instruction faults — default)
    ///
    /// Function Code (FC) tracking:
    ///   All bus accesses during exception processing use FC = SupervisorDataSpace (5).
    ///   This is set before any stack frame pushes or vector table reads.
    ///   The Sun2 MMU (and other systems) rely on correct FC values for address
    ///   translation and permission checking during exception handling.
    /// </summary>
    /// <remarks>
    /// <para>Bus dispatch policy: stack-frame writes and vector-table reads go
    /// through <see cref="MemoryAccess"/> helpers, NOT directly through
    /// <c>cpu.Bus</c>. This matches the legacy
    /// <c>Emulated.HW/Motorola/CPU/MC68K/Instructionset.Helpers.cs</c>
    /// <c>vectorToAddress</c> path, which calls <c>bus.ReadMemory32</c> on the
    /// machine-supplied bus (which on Sun-3 IS the MMU-translating
    /// <c>MachineSun3Memory</c>). In the NuGet ecosystem the equivalent surface
    /// is the <see cref="CpuState.Translator"/> + <see cref="CpuState.PhysicalBus"/>
    /// plug-in pair, and <see cref="MemoryAccess"/> already honours it. For
    /// flat-bus machines (Atari ST, Mac 128, classic 68000 setups) Translator
    /// is null and MemoryAccess falls through to <c>cpu.Bus.*</c> -- identical
    /// behaviour to the pre-fix path.</para>
    /// </remarks>
    internal static class ExceptionHandling
    {
        /// <summary>
        /// FC value for supervisor data space (stack pushes, vector reads).
        /// Matches Motorola 68K documentation: all exception processing bus cycles
        /// use supervisor data space except instruction fetches after vectoring.
        /// </summary>
        private const int FC_SUPERVISOR_DATA = 5;
        /// <summary>
        /// Read vector address, falling back to UninitializedInterrupt vector (vector 15, offset 0x3C)
        /// if the entry is zero. Matches real 68000 behavior where uninitialized vectors redirect.
        /// Goes through <see cref="MemoryAccess.ReadLong"/> so MMU machines translate the
        /// vector read; flat-bus machines fall through to <c>cpu.Bus.ReadMemory32</c>.
        /// </summary>
        private static uint ReadVectorOrFallback(ref CpuState cpu, uint vectorOffset)
        {
            uint vectorAddr = cpu.Is010Plus != 0 ? cpu.VBR + vectorOffset : vectorOffset;
            uint handlerPC = MemoryAccess.ReadLong(ref cpu, vectorAddr);

            if (handlerPC == 0)
            {
                // Fall back to UninitializedInterrupt vector (vector 15, offset 0x3C)
                uint fallbackOffset = (uint)TrapVector.UninitializedInterrupt * 4;
                uint fallbackAddr = cpu.Is010Plus != 0 ? cpu.VBR + fallbackOffset : fallbackOffset;
                handlerPC = MemoryAccess.ReadLong(ref cpu, fallbackAddr);
            }

            return handlerPC;
        }

        /// <summary>
        /// Process a generic exception (group 1/2). Pushes stack frame and loads vector.
        /// 68000: pushes SR + PC (6 bytes).
        /// 68010+: pushes SR + PC + format/vector word (8 bytes, Format 0).
        /// </summary>
        /// <summary>
        /// Determine if a vector requires Format $2 (6-word frame with instruction address).
        /// Per Motorola spec: vectors 5 (DivByZero), 6 (CHK/CHK2), 7 (TRAPV/TRAPcc), 9 (Trace).
        /// </summary>
        private static bool NeedsFormat2(TrapVector vector)
        {
            return vector == TrapVector.DivideByZero ||
                   vector == TrapVector.ChkInstruction ||
                   vector == TrapVector.TrapVInstruction ||
                   vector == TrapVector.MmuConfiguration ||
                   vector == TrapVector.Trace;
        }

        internal static void ProcessException(ref CpuState cpu, TrapVector vector)
        {
            cpu.CacheUse = Mc68040Caches.NothingNew;
            // Save current SR and PPC (instruction address for Format $2)
            ushort oldSR = SRHelpers.GetSR(ref cpu);
            uint instrAddr = cpu.PPC;

            // A floating point instruction the chip hands to the system: see the frames below.
            int lineFFrame = vector == TrapVector.LineF ? cpu.LineFFrame : 0;
            cpu.LineFFrame = 0;

            // Enter supervisor mode
            if (cpu.SupervisorFlag == 0)
            {
                // Switch USP → SSP/ISP
                cpu.USP = RegisterAccess.ReadA(ref cpu, 7);
                cpu.SupervisorFlag = 1;
                RegisterAccess.WriteA(ref cpu, 7, cpu.SSP);
            }

            // 68020+: clear M bit and switch to ISP if in master mode
            // Push Format $1 throwaway frame on MSP before switching
            if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
            {
                // Push Format $1 throwaway frame on MSP (4 words: SR, PC, format/vector)
                uint msp = RegisterAccess.ReadA(ref cpu, 7);
                msp -= 2;
                ushort throwawayFV = (ushort)(0x1000 | (((byte)vector) * 4)); // Format $1
                MemoryAccess.WriteWord(ref cpu, msp, throwawayFV);
                msp -= 4;
                MemoryAccess.WriteLong(ref cpu, msp, cpu.PC);
                msp -= 2;
                MemoryAccess.WriteWord(ref cpu, msp, oldSR);

                // Save MSP, switch to ISP (SSP)
                cpu.MSP = msp;
                cpu.MasterFlag = 0;
                RegisterAccess.WriteA(ref cpu, 7, cpu.SSP);
            }

            // Clear trace flags
            cpu.TraceFlag = 0;
            cpu.TraceFlagT0 = 0;

            // Set FC to supervisor data space for all exception bus cycles
            cpu.FunctionCode = FC_SUPERVISOR_DATA;

            uint sp = RegisterAccess.ReadA(ref cpu, 7);

            if (cpu.Is010Plus != 0)
            {
                // Per Motorola 68010/020/030/040 spec: exception frames ALWAYS include
                // the format/vector word. This is mandatory hardware behavior.
                // Real 68030 hardware always pushes this word — the ROM must handle it.
                bool useFormat2 = NeedsFormat2(vector);

                if (lineFFrame == CpuState.LineFUnitOff)
                {
                    // Format $4, eight words (M68060 User's Manual, section 8.4.4): the address of the
                    // instruction at +12, the address of its memory operand at +8.
                    sp -= 4;
                    MemoryAccess.WriteLong(ref cpu, sp, instrAddr);
                    sp -= 4;
                    MemoryAccess.WriteLong(ref cpu, sp, cpu.LineFAddress);
                    sp -= 2;
                    MemoryAccess.WriteWord(ref cpu, sp, (ushort)(0x4000 | (((byte)vector) * 4)));
                }
                else if (lineFFrame == CpuState.LineFNotInTheChip)
                {
                    // Format $2, six words, with the address of the memory operand where other exceptions
                    // have the address of the instruction (M68040 User's Manual, section 9.6.1; M68060 User's
                    // Manual, section 6.5.1).
                    sp -= 4;
                    MemoryAccess.WriteLong(ref cpu, sp, cpu.LineFAddress);
                    sp -= 2;
                    MemoryAccess.WriteWord(ref cpu, sp, (ushort)(0x2000 | (((byte)vector) * 4)));
                }
                else if (useFormat2)
                {
                    // Format $2: 6-word frame (12 bytes) — CHK, TRAPV, DivByZero, Trace
                    // Layout: [format/vector] [instruction address (long)] [PC (long)] [SR]
                    // Pushed top-down: instruction address first, then format/vector word
                    sp -= 4;
                    MemoryAccess.WriteLong(ref cpu, sp, instrAddr);
                    sp -= 2;
                    ushort formatVectorWord = (ushort)(0x2000 | (((byte)vector) * 4));
                    MemoryAccess.WriteWord(ref cpu, sp, formatVectorWord);
                }
                else
                {
                    // Format $0: 4-word frame (8 bytes) — normal exceptions
                    // Layout: [format/vector] [PC (long)] [SR]
                    sp -= 2;
                    ushort formatVectorWord = (ushort)(((byte)vector) * 4);
                    MemoryAccess.WriteWord(ref cpu, sp, formatVectorWord);
                }
            }

            // Push PC (long). For INSTRUCTION-FAULT exceptions — illegal (4), privilege (8),
            // A-line/Line-1010 (10), F-line/Line-1111 (11) — the 68000/68030 stack the address of
            // the FAULTING INSTRUCTION, not the next one (Musashi m68ki_exception_illegal/
            // _privilege_violation/_1010/_1111 all pass REG_PPC to m68ki_stack_frame_0000; 68000UM:
            // "the saved value of the program counter is the address of the unimplemented
            // instruction"). The handler must read the opcode/trap word AT the stacked PC — e.g. the
            // Mac toolbox A-line dispatcher reads the A-trap word there. Stacking cpu.PC (next) made
            // the dispatcher read the wrong word and loop. TRAP #n and interrupts stack the NEXT
            // instruction (cpu.PC), so only the instruction-fault vectors use the instruction address.
            sp -= 4;
            // A floating point instruction handed to the system is the exception to that: next instruction.
            uint framePC = (vector == TrapVector.IllegalInstruction
                            || vector == TrapVector.PrivilegeViolation
                            || vector == TrapVector.LineA
                            || vector == TrapVector.LineF) && lineFFrame == 0
                ? instrAddr
                : cpu.PC;
            MemoryAccess.WriteLong(ref cpu, sp, framePC);

            // Push SR (word)
            sp -= 2;
            MemoryAccess.WriteWord(ref cpu, sp, oldSR);

            RegisterAccess.WriteA(ref cpu, 7, sp);

            // Read vector address
            uint vectorOffset = (uint)(((byte)vector) * 4);
            uint vectorAddr = cpu.Is010Plus != 0 ? cpu.VBR + vectorOffset : vectorOffset;
            cpu.PC = MemoryAccess.ReadLong(ref cpu, vectorAddr);

            // Fire the exception-entry observer (null when no subscriber).
            // pcAtEntry = instrAddr (the PC of the faulting / next instruction);
            // faultAddress = 0 (non bus/address error).
            if (cpu.ExceptionEntered != null)
            {
                cpu.ExceptionEntered(instrAddr, cpu.PC, (byte)vector, 0u);
            }

            // Call-stack hook for synchronous trap entry (TRAP #n, A-line,
            // F-line, privilege violation, illegal, CHK, divide-by-zero,
            // address error, bus error, trace). Same callerPc == returnPc
            // contract as interrupts (ADR 0002).
            cpu.Owner?.CallStack?.OnCall(instrAddr, cpu.PC, instrAddr);
        }

        /// <summary>
        /// Process a bus/address error (group 0). Pushes extended stack frame.
        /// 68000: 14-byte frame (PC, SR, IR, access address, access type).
        /// 68010: Format $8 — 29-word (58-byte) frame with full processor state.
        /// </summary>
        internal static void ProcessBusAddressError(ref CpuState cpu, TrapVector vector,
            uint accessAddress, bool isRead, ushort instructionRegister)
        {
            cpu.CacheUse = Mc68040Caches.NothingNew;
            // Capture the function code from the faulting access BEFORE we overwrite it.
            // For MOVES: cpu.FunctionCode holds the SFC/DFC value that was active.
            // For normal execution: may be stale from last exception processing (FC=5).
            // If in user mode but FC shows supervisor space, correct to user data space.
            int faultFC = cpu.FunctionCode;
            if (cpu.SupervisorFlag == 0 && (faultFC == 5 || faultFC == 6))
            {
                faultFC = 1; // User data space — FC was stale from exception processing
            }
            else if (faultFC == 0)
            {
                faultFC = cpu.SupervisorFlag != 0 ? 5 : 1; // Derive from current mode
            }

            // For bus errors, use PPC (start of faulting instruction) so the kernel
            // can restart the instruction after fixing the page table.
            // For address errors, use current PC (may have advanced).
            //
            // The plain 68000 is different: it does not save enough to run the instruction again.
            // Motorola: "The value saved for the program counter is advanced 2-10 bytes beyond the
            // address of the first word of the instruction that made the reference causing the bus
            // error." So a bus error routine that only does RTE goes on after the instruction;
            // with the instruction's own address it would fail on it again without end.
            // The saved value here is the address the CPU has read up to, as for address errors.
            // Motorola gives only the range, so the exact distance on the real chip is not known.
            // Source: M68000 8-/16-/32-Bit Microprocessors User's Manual, section 6.3.9.1:
            // https://bitsavers.org/components/motorola/68000/68000/M68000UM_AD_M68000_Microprocessor_Users_Manual_Rev8_1993.pdf#page=109
            uint framePC = vector == TrapVector.BusError && cpu.Is010Plus != 0 ? cpu.PPC : cpu.PC;

            // Save current SR
            ushort oldSR = SRHelpers.GetSR(ref cpu);

            // Enter supervisor mode
            if (cpu.SupervisorFlag == 0)
            {
                cpu.USP = RegisterAccess.ReadA(ref cpu, 7);
                cpu.SupervisorFlag = 1;
                RegisterAccess.WriteA(ref cpu, 7, cpu.SSP);
            }

            // 68020+: clear M bit and switch to ISP if in master mode
            if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
            {
                cpu.MSP = RegisterAccess.ReadA(ref cpu, 7);
                cpu.MasterFlag = 0;
                RegisterAccess.WriteA(ref cpu, 7, cpu.SSP);
            }

            // Clear trace flags
            cpu.TraceFlag = 0;
            cpu.TraceFlagT0 = 0;

            // Set FC to supervisor data space for all exception bus cycles
            cpu.FunctionCode = FC_SUPERVISOR_DATA;

            if (cpu.Is040Plus != 0)
            {
                if (vector == TrapVector.BusError) AccessErrorFrames.PushAccessError(ref cpu, accessAddress, isRead, faultFC, oldSR);
                else AccessErrorFrames.PushAddressError(ref cpu, accessAddress, oldSR);
                EnterFaultHandler(ref cpu, vector, cpu.PPC, accessAddress);
                return;
            }

            uint sp = RegisterAccess.ReadA(ref cpu, 7);

            if (cpu.Is020Plus != 0)
            {
                // 68020/030 SSW (shared by Format $A and $B).
                // Layout from SunOS m68k/excframe.h (struct bei_longb/bei_medium):
                //   Bit  15: FC — fault on stage C of instruction pipe
                //   Bit  14: FB — fault on stage B of instruction pipe
                //   Bit  13: RC — rerun flag, stage C
                //   Bit  12: RB — rerun flag, stage B
                //   Bits 11:9: reserved
                //   Bit   8: DF — fault/rerun on data cycle
                //   Bit   7: RM — read-modify-write
                //   Bit   6: RW — 1=read, 0=write
                //   Bits 5:4: SZ — size code (00=long, 01=byte, 10=word)
                //   Bit   3: reserved
                //   Bits 2:0: Function code from faulting access
                //
                // The SunOS trap handler (sun3/trap.c) checks bei_dfault for data faults
                // and bei_faultc/bei_faultb for instruction prefetch faults. If none are
                // set, pagefault() is never called and the process gets SIGBUS.
                bool isDataFault = (faultFC == 1 || faultFC == 5); // FC=1 user data, FC=5 supervisor data
                bool isInsnFault = (faultFC == 2 || faultFC == 6); // FC=2 user program, FC=6 supervisor program

                ushort ssw = (ushort)(faultFC & 0x07);
                if (isRead)
                    ssw |= 0x0040; // Bit 6: RW (read)
                if (isDataFault)
                    ssw |= 0x0100; // Bit 8: DF (data fault)
                if (isInsnFault)
                    ssw |= 0xA000; // Bit 15: FC (fault stage C) + Bit 13: RC (rerun stage C)

                // Decide frame format: $B for mid-instruction faults (our default since we
                // throw exceptions during execution), $A if we ever add last-write detection.
                int frameFormat = 0xB;

                if (frameFormat == 0xB)
                {
                    // Format $B, the long bus cycle stack frame: the fields after those of format $A.
                    // M68020 User's Manual (Motorola, first edition, 1992), page 6-28, table 6-5: 46 words.
                    //
                    // Offset from SP, after the status register, PC and format word at +$00-$07:
                    //   +$08  internal register (word)
                    //   +$0A  special status word
                    //   +$0C  instruction pipe stage C (word)
                    //   +$0E  instruction pipe stage B (word)
                    //   +$10  data cycle fault address (long)
                    //   +$14  internal registers (2 words)
                    //   +$18  data output buffer (long)
                    //   +$1C  internal registers (4 words)
                    //   +$24  stage B address (long)
                    //   +$28  internal registers (2 words)
                    //   +$2C  data input buffer (long)
                    //   +$30  internal registers (3 words)
                    //   +$36  version number (with internal information, one word)
                    //   +$38  internal registers (18 words), up to +$5B
                    // The label beside the version word is printed as $38; the count of the words gives $36.
                    // The 1984 edition (figure 6-8) has another, shorter frame.
                    //
                    // The frame is pushed from the top down, so the last push is at the lowest offset.
                    // The format $A fields (+$08-$1F) are pushed after these.

                    // +$30-$5B: internal registers and version number (44 bytes = 11 longs), zero
                    for (int i = 0; i < 11; i++)
                    {
                        sp -= 4;
                        MemoryAccess.WriteLong(ref cpu, sp, 0);
                    }

                    // +$2C: data input buffer
                    sp -= 4;
                    MemoryAccess.WriteLong(ref cpu, sp, 0);

                    // +$28: internal registers (2 words)
                    sp -= 4;
                    MemoryAccess.WriteLong(ref cpu, sp, 0);

                    // +$24: stage B address. The stage C word is two bytes before it (manual, section 6.2).
                    // SunOS trap.c computes stage C fault address as (bei_stageb - 2).
                    // For INSTRUCTION FETCH faults (FC=2/6): must be the actual bus fault
                    //   address + 2, so the kernel maps the correct (unmapped) page.
                    // For DATA faults (FC=1/5): must be the instruction pipeline position
                    //   (framePC + 2), so RTE can restart the faulting instruction.
                    sp -= 4;
                    uint stageBAddr = isInsnFault ? (accessAddress + 2) : (framePC + 2);
                    MemoryAccess.WriteLong(ref cpu, sp, stageBAddr);

                    // +$20: the last two of the 4 internal words at +$1C
                    sp -= 4;
                    MemoryAccess.WriteLong(ref cpu, sp, 0);
                }

                // Format $A content (also the top 16 words of Format $B):
                //   SP+$00: SR (word)
                //   SP+$02: PC (long)
                //   SP+$06: Format/vector word (word)
                //   SP+$08: Internal register (word)
                //   SP+$0A: SSW (word)
                //   SP+$0C: Instruction pipe stage C (word)
                //   SP+$0E: Instruction pipe stage B (word)
                //   SP+$10: Data cycle fault address (long)
                //   SP+$14: Internal register (long)
                //   SP+$18: Data output buffer (long)
                //   SP+$1C: Internal register (long)

                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, 0); // Internal register (long)
                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, 0); // Data output buffer (not captured)
                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, 0); // Internal register (long)

                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, accessAddress); // Data cycle fault address

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Instruction pipe stage B
                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, instructionRegister); // Instruction pipe stage C

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, ssw);

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Internal register

                sp -= 2;
                ushort formatVectorWord = (ushort)((frameFormat << 12) | (((byte)vector) * 4));
                MemoryAccess.WriteWord(ref cpu, sp, formatVectorWord);

                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, framePC);

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, oldSR);
            }
            else if (cpu.Is010Plus != 0)
            {
                // 68010 Format $8: 29-word (58-byte) bus/address error frame.
                // Layout from SP (ascending addresses):
                //   SP+$00: SR (word)
                //   SP+$02: PC (long)
                //   SP+$06: Format/vector word (word) — format $8
                //   SP+$08: SSW (word)
                //   SP+$0A: Fault address (long)
                //   SP+$0E..SP+$39: Internal state (22 words — buffers, reserved, internal regs)
                //
                // Push order is highest address first (stack grows downward).
                // Internal state fields are zeroed (implementation-specific on real silicon).

                // 22 words of internal state, laid out from highest offset to lowest:
                //   +20..+48: 15 internal state words (implementation-specific, zeroed)
                //   +18: Version / internal info (zeroed)
                //   +16: Instruction Input Buffer
                //   +14: (reserved)
                //   +12: Data Input Buffer
                //   +10: (reserved)
                //   +8:  Data Output Buffer
                //   +6:  (reserved)

                for (int i = 0; i < 15; i++)
                {
                    sp -= 2;
                    MemoryAccess.WriteWord(ref cpu, sp, 0);
                }

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Version

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, instructionRegister); // Instruction Input Buffer

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Reserved

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Data Input Buffer (not captured)

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Reserved

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Data Output Buffer (not captured)

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, 0); // Reserved

                // Fault address (long, 2 words)
                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, accessAddress);

                // 68010 Special Status Word (SSW) per MC68010 User's Manual:
                //   Bit  15: RR — rerun flag (0 = processor rerun)
                //   Bit  13: IF — instruction fetch (set for program space FC 2, 6)
                //   Bit  12: DF — data fetch (set for data space FC 1, 5)
                //   Bit  11: RM — read-modify-write (0 for emulation)
                //   Bit  10: HB — high byte (0 for emulation)
                //   Bit   9: BY — byte transfer (0 for emulation)
                //   Bit   8: RW — 1=read, 0=write
                //   Bits 2:0: Function code from faulting access
                sp -= 2;
                ushort ssw = (ushort)(faultFC & 0x07);
                if (isRead)
                    ssw |= 0x0100; // Bit 8: R/W
                if (faultFC == 2 || faultFC == 6)
                    ssw |= 0x2000; // Bit 13: IF — instruction fetch
                else if (faultFC == 1 || faultFC == 5)
                    ssw |= 0x1000; // Bit 12: DF — data fetch
                MemoryAccess.WriteWord(ref cpu, sp, ssw);

                // Format/vector word: Format $8, vector offset
                sp -= 2;
                ushort formatVectorWord = (ushort)(0x8000 | (((byte)vector) * 4));
                MemoryAccess.WriteWord(ref cpu, sp, formatVectorWord);

                // PC (long) — PPC for bus errors (instruction restart), PC for address errors
                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, framePC);

                // SR (word)
                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, oldSR);
            }
            else
            {
                // 68000 Group 0 stack frame (14 bytes):
                // Layout from SP upward (per Motorola 68000 PRM):
                //   SP+0:  Access Info — R/W (bit 4) | I/N (bit 3) | FC (bits 2:0)
                //   SP+2:  Access Address (long)
                //   SP+6:  Instruction Register (word)
                //   SP+8:  Status Register (word)
                //   SP+10: Program Counter (long)
                // Push order: PC first (highest address), access info last (TOS).

                // PC — PPC for bus errors, PC for address errors
                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, framePC);

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, oldSR);

                sp -= 2;
                MemoryAccess.WriteWord(ref cpu, sp, instructionRegister);

                sp -= 4;
                MemoryAccess.WriteLong(ref cpu, sp, accessAddress);

                // Access Info word:
                //   Bit  4: R/W — 1=read, 0=write
                //   Bit  3: I/N — 0=instruction fetch, 1=not instruction (data access)
                //   Bits 2:0: Function code from faulting access
                sp -= 2;
                ushort accessInfo = (ushort)(faultFC & 0x07);
                if (isRead)
                    accessInfo |= 0x0010; // R/W bit
                if (faultFC != 2 && faultFC != 6)
                    accessInfo |= 0x0008; // I/N = 1 — not instruction fetch (data access)
                MemoryAccess.WriteWord(ref cpu, sp, accessInfo);
            }

            RegisterAccess.WriteA(ref cpu, 7, sp);
            EnterFaultHandler(ref cpu, vector, framePC, accessAddress);
        }

        private static void EnterFaultHandler(ref CpuState cpu, TrapVector vector, uint framePC, uint accessAddress)
        {
            // Read vector address (no fallback — bus/address errors jump to address 0 if vector is uninitialized)
            uint vectorOffset = (uint)(((byte)vector) * 4);
            uint vectorAddr = cpu.Is010Plus != 0 ? cpu.VBR + vectorOffset : vectorOffset;
            cpu.PC = MemoryAccess.ReadLong(ref cpu, vectorAddr);

            // Fire the exception-entry observer (null when no subscriber).
            // pcAtEntry = framePC (PPC for bus errors, PC for address errors);
            // faultAddress = accessAddress (the VA that triggered the fault).
            if (cpu.ExceptionEntered != null)
            {
                cpu.ExceptionEntered(framePC, cpu.PC, (byte)vector, accessAddress);
            }
        }

        /// <summary>
        /// Process an interrupt. Returns the number of cycles consumed.
        /// 68000: pushes SR + PC (6 bytes).
        /// 68010+: pushes SR + PC + format/vector word (8 bytes, Format 0).
        /// </summary>
        internal static int ProcessInterrupt(ref CpuState cpu, int level, int vector)
        {
            cpu.CacheUse = Mc68040Caches.NothingNew;
            // Save current SR
            ushort oldSR = SRHelpers.GetSR(ref cpu);

            // Enter supervisor mode
            if (cpu.SupervisorFlag == 0)
            {
                cpu.USP = RegisterAccess.ReadA(ref cpu, 7);
                cpu.SupervisorFlag = 1;
                RegisterAccess.WriteA(ref cpu, 7, cpu.SSP);
            }

            // 68020+: clear M bit and switch to ISP if in master mode
            // Push Format $1 throwaway frame on MSP before switching
            if (cpu.Is020Plus != 0 && cpu.MasterFlag != 0)
            {
                // Push Format $1 throwaway frame on MSP (4 words: SR, PC, format/vector)
                uint msp = RegisterAccess.ReadA(ref cpu, 7);
                msp -= 2;
                ushort throwawayFV = (ushort)(0x1000 | (vector * 4)); // Format $1
                MemoryAccess.WriteWord(ref cpu, msp, throwawayFV);
                msp -= 4;
                MemoryAccess.WriteLong(ref cpu, msp, cpu.PC);
                msp -= 2;
                MemoryAccess.WriteWord(ref cpu, msp, oldSR);

                cpu.MSP = msp;
                cpu.MasterFlag = 0;
                RegisterAccess.WriteA(ref cpu, 7, cpu.SSP);
            }

            // Set new interrupt mask
            cpu.InterruptMask = level;

            // Clear trace flags
            cpu.TraceFlag = 0;
            cpu.TraceFlagT0 = 0;

            // Clear stop flag
            cpu.StopFlag = 0;

            // Set FC to supervisor data space for all interrupt bus cycles
            // (stack frame writes and vector table reads)
            cpu.FunctionCode = FC_SUPERVISOR_DATA;

            uint sp = RegisterAccess.ReadA(ref cpu, 7);

            // 68010+: push format/vector word (Format 0)
            if (cpu.Is010Plus != 0)
            {
                sp -= 2;
                ushort formatVectorWord = (ushort)(vector * 4); // Format 0: upper nibble = 0
                MemoryAccess.WriteWord(ref cpu, sp, formatVectorWord);
            }

            // Push PC (long)
            uint pcAtEntry = cpu.PC;
            sp -= 4;
            MemoryAccess.WriteLong(ref cpu, sp, pcAtEntry);

            // Push SR (word)
            sp -= 2;
            MemoryAccess.WriteWord(ref cpu, sp, oldSR);

            RegisterAccess.WriteA(ref cpu, 7, sp);

            // Read vector address with zero-vector fallback
            uint vectorOffset = (uint)(vector * 4);
            cpu.PC = ReadVectorOrFallback(ref cpu, vectorOffset);

            // Fire the exception-entry observer (null when no subscriber).
            // pcAtEntry = the PC pushed onto the stack; faultAddress = 0 (interrupts
            // don't carry a faulting address). Vector is the resolved interrupt vector
            // after autovector / vectored arbitration.
            if (cpu.ExceptionEntered != null)
            {
                cpu.ExceptionEntered(pcAtEntry, cpu.PC, (byte)vector, 0u);
            }

            // Call-stack hook for interrupt entry. Per ADR 0002 the interrupt
            // frame has callerPc == returnPc — the interrupted instruction's
            // address is both the "site" the handler unwinds to AND the
            // logical caller for stack-trace purposes.
            cpu.Owner?.CallStack?.OnCall(pcAtEntry, cpu.PC, pcAtEntry);

            return 44; // Base cycles for interrupt processing
        }

        /// <summary>
        /// Process TRAP #n instruction (vectors 32-47).
        /// </summary>
        internal static void ProcessTrap(ref CpuState cpu, int trapNumber)
        {
            ProcessException(ref cpu, (TrapVector)(32 + (trapNumber & 0xF)));
        }
    }
}
