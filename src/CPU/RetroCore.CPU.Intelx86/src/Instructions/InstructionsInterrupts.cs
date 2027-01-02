//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86.Instructions
{
    /// <summary>
    /// Software-interrupt + halt family for the Intel 8086 / 8088 —
    /// <c>INT 3</c>, <c>INT imm8</c>, <c>INTO</c>, <c>HLT</c>. IRET lives in
    /// InstructionsControlFlow.cs (it pairs with CALL / RET there).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Software-interrupt entry sequence</b> (Intel 8086 manual §2.7.2):
    /// </para>
    /// <list type="number">
    ///   <item><description>Push FLAGS (with the 8086 reserved-bit baseline applied).</description></item>
    ///   <item><description>Push CS.</description></item>
    ///   <item><description>Push IP (offset of the instruction <i>after</i> the INT — already advanced by the fetch loop).</description></item>
    ///   <item><description>Clear IF (mask maskable interrupts during the ISR).</description></item>
    ///   <item><description>Clear TF (so single-step does not fire on every ISR instruction).</description></item>
    ///   <item><description>Load CS:IP from the IVT entry at linear address <c>vector * 4</c>: IP at offset 0, CS at offset 2.</description></item>
    /// </list>
    /// <para>
    /// <b>The IVT</b> lives at physical 0x00000–0x003FF (256 vectors × 4 bytes).
    /// We read it via the bus's raw memory surface — the IVT is a real-mode
    /// physical-address table, not a segmented operand.
    /// </para>
    /// <para>
    /// <b>HLT</b> sets <see cref="CpuState8086.Halted"/>; the host machine is
    /// expected to lift it on the next interrupt acknowledge.
    /// </para>
    /// </remarks>
    internal static partial class Instructions
    {
        // ── Fault vectors ───────────────────────────────────────────────
        //
        // Intel SDM Vol 3A §6.15 enumerates the architectural exception
        // vectors. We expose the ones we deliver from protected-mode
        // code paths as named constants for call-site readability.

        /// <summary>#UD — invalid opcode (Intel SDM Vol 3A §6.15).</summary>
        internal const byte VectorInvalidOpcode = 6;
        /// <summary>#DF — double fault. Pushed with error code 0.</summary>
        internal const byte VectorDoubleFault = 8;
        /// <summary>#TS — invalid TSS. Pushed with selector error code.</summary>
        internal const byte VectorInvalidTss = 10;
        /// <summary>#NP — segment not present. Pushed with selector error code.</summary>
        internal const byte VectorSegmentNotPresent = 11;
        /// <summary>#SS — stack-segment fault. Pushed with selector error code.</summary>
        internal const byte VectorStackFault = 12;
        /// <summary>#GP — general protection. Pushed with selector error code (or 0).</summary>
        internal const byte VectorGeneralProtection = 13;
        /// <summary>#PF — page fault. Pushed with the page-fault error code; CR2 = faulting linear.</summary>
        internal const byte VectorPageFault = 14;
        /// <summary>#AC — alignment check (80486+). Pushed with error code 0. Raised only when CR0.AM &amp; EFLAGS.AC &amp; CPL==3.</summary>
        internal const byte VectorAlignmentCheck = 17;

        /// <summary>
        /// Current Privilege Level. Real mode and (by convention) the
        /// no-protection paths are CPL 0; V86 mode is pinned to CPL 3; protected
        /// mode reads the low two bits of CS (the visible selector RPL, which on
        /// our non-conforming-gate model equals the CPL). Intel SDM Vol 3A §5.5:
        /// the CPL is in bits 0 and 1 of CS.
        /// </summary>
        /// <remarks>
        /// <para>The CPL is held in the processor, not in the visible CS value. Setting
        /// CR0.PE (LMSW or MOV CR0) does not change it: the program is still at privilege 0
        /// until it reloads CS with a far jump, and the switch sequence in the 80386
        /// Programmer's Reference Manual has that far jump come AFTER the write to CR0, so
        /// the instructions in between run at CPL 0. A CS loaded in real mode
        /// carries the real-mode access byte 0x93, whose DPL is 0, and the low two bits of
        /// a real-mode CS value (a paragraph number) are not a privilege level at all.</para>
        /// <para>So: when CS still holds what a real-mode load put there (the cached access
        /// byte is the real-mode one, and the shadow was written for this same CS value),
        /// the CPL is 0. A protected-mode CS load always installs a code descriptor (type
        /// bit 3 set), which can never be 0x93, so this cannot hide a real ring-3 CS.</para>
        /// <para>Measured 2026-11-02: IBM PC Xenix 2.00 does LMSW, then LLDT 0 with CS still
        /// 0DCF (low bits 3), then the far jump. With the CPL read from CS &amp; 3 the LLDT took
        /// #GP; the kernel's trap handler never returned, and the next ordinary fault was
        /// promoted to a double fault ("TRAP 0008 in SYSTEM", panic).</para>
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <returns>The current privilege level, 0-3.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CurrentCpl(ref CpuState8086 cpu)
        {
            if (!cpu.Pmode)
            {
                return 0;
            }
            if (cpu.Vm)
            {
                return 3;
            }
            if (cpu.CsAccess == Translation.SegmentLoader.RealModeAccessByte && cpu.CsShadowSelector == cpu.CS)
            {
                return 0;
            }
            return cpu.CS & 0x3;
        }

        /// <summary>
        /// True when a memory access is made at user level for paging: at CPL 3. "If CPL is 0, 1,
        /// or 2, the processor is executing at supervisor level" (80386 Programmer's Reference
        /// Manual §6.4.1.1). While the
        /// processor pushes onto a more privileged stack (<see cref="CpuState8086.InnerStackCplPlusOne"/>),
        /// the level is the new one, not the caller's still held in CS.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <returns>True for a user-level access.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool PagingAccessIsUser(ref CpuState8086 cpu)
        {
            int inner = cpu.InnerStackCplPlusOne;
            return inner != 0 ? inner == 4 : CurrentCpl(ref cpu) == 3;
        }

        /// <summary>
        /// Start the processor's own pushes onto the stack of privilege level
        /// <paramref name="newCpl"/> (see <see cref="CpuState8086.InnerStackCplPlusOne"/>).
        /// Must be paired with <see cref="EndInnerStackAccess"/> in a <c>finally</c>, so a
        /// fault on the inner stack does not leave it set.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="newCpl">The privilege level being entered (0-3).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void BeginInnerStackAccess(ref CpuState8086 cpu, int newCpl)
        {
            cpu.InnerStackCplPlusOne = (byte)(newCpl + 1);
        }

        /// <summary>End the pushes started by <see cref="BeginInnerStackAccess"/>.</summary>
        /// <param name="cpu">CPU state.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void EndInnerStackAccess(ref CpuState8086 cpu)
        {
            cpu.InnerStackCplPlusOne = 0;
        }

        /// <summary>
        /// The Intel SDM Vol 3A §6.15 Table 6-4 class
        /// of an exception vector, as a <c>CpuState8086.FaultClass*</c> value.
        /// #DE / #TS / #NP / #SS / #GP are contributory, #PF is its own class,
        /// #DF is its own class (so a fault during #DF delivery can be told
        /// apart), everything else is benign.
        /// </summary>
        /// <param name="vector">The exception vector.</param>
        /// <returns>The fault class constant.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static byte FaultClassOf(byte vector)
        {
            if (vector == VectorDoubleFault)
            {
                return CpuState8086.FaultClassDoubleFault;
            }
            if (vector == VectorPageFault)
            {
                return CpuState8086.FaultClassPageFault;
            }
            if (vector == 0 || vector == VectorInvalidTss || vector == VectorSegmentNotPresent ||
                vector == VectorStackFault || vector == VectorGeneralProtection)
            {
                return CpuState8086.FaultClassContributory;
            }
            return CpuState8086.FaultClassBenign;
        }

        /// <summary>
        /// Deliver a CPU fault. Dispatches through
        /// <see cref="RaiseInterrupt(ref CpuState8086, byte, ushort, bool)"/>
        /// with the appropriate error code, in real mode (IVT) or protected
        /// mode (IDT). Increments <see cref="CpuState8086.FaultDepth"/> (a
        /// diagnostic count that IRET brings back down; it decides nothing).
        /// Escalation to #DF and to shutdown follows Intel SDM Vol 3A §6.15
        /// Table 6-5 only: it depends on what is being DELIVERED when the new
        /// fault is raised, never on how many handlers are running.
        /// </summary>
        /// <remarks>
        /// <para>
        /// With an IDTR limit of 0 the chain is #UD → #GP (gate past the IDT limit) → #DF →
        /// shutdown, and the PC/AT board turns shutdown into a reset. (Measured on pcat386 /
        /// pcat486 with a freely available PC BIOS that was run as a test: when the delivery only
        /// logged and returned, a #UD was raised 85,788 times at the same EIP, the CPU running the
        /// faulting instruction again for ever.)
        /// </para>
        /// <para>
        /// A fault raised WHILE another fault is being delivered (the
        /// <see cref="CpuState8086.DeliveringFaultClass"/> latch is set — the
        /// IDT walk itself faulted, or a stack push during delivery faulted) is
        /// escalated per Intel SDM Vol 3A §6.15 Table 6-5: contributory during
        /// contributory → #DF; contributory or page fault during page fault →
        /// #DF; anything during #DF → shutdown (<see cref="EnterShutdown"/>).
        /// Benign-first combinations are delivered serially, as the table says.
        /// </para>
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="vector">The exception vector to deliver.</param>
        /// <param name="errorCode">The error code to push when <paramref name="hasErrorCode"/> is set.</param>
        /// <param name="hasErrorCode">True when the vector pushes an error code.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RaiseFault(ref CpuState8086 cpu, byte vector, ushort errorCode, bool hasErrorCode)
        {
            // The instruction did not complete, so no single-step trap follows it
            // (CpuState8086.FaultRaisedThisInstruction).
            cpu.FaultRaisedThisInstruction = true;

            // Already shut down: nothing more can happen until RESET.
            if (cpu.Shutdown)
            {
                return;
            }

            byte newClass = FaultClassOf(vector);
            byte delivering = cpu.DeliveringFaultClass;

            // Table 6-5, last row: any fault while delivering #DF → shutdown.
            if (delivering == CpuState8086.FaultClassDoubleFault)
            {
                EnterShutdown(ref cpu, vector);
                return;
            }

            // Table 6-5 escalation to #DF for the in-delivery combinations.
            bool escalateToDoubleFault =
                (delivering == CpuState8086.FaultClassContributory && newClass == CpuState8086.FaultClassContributory) ||
                (delivering == CpuState8086.FaultClassPageFault &&
                    (newClass == CpuState8086.FaultClassContributory || newClass == CpuState8086.FaultClassPageFault));

            // No other escalation. A "handler-nesting" rule (a
            // fault raised while FaultDepth was 1 became #DF, at 2 a shutdown)
            // was removed 2026-11-02: it is not in the Intel manuals, and
            // because FaultDepth only falls on IRET it stayed up after every
            // handler an OS left another way, so SCO Xenix 386 and QNX 4 had
            // ordinary demand page faults turned into #DF and then shutdown.
            // A fault inside a running handler is delivered as itself.

            if (escalateToDoubleFault)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] #{FaultName(vector)} (err {errorCode:X4}) raised while delivering class {delivering} at FaultDepth={cpu.FaultDepth} — escalating to #DF",
                    RetroCore.Common.Logger.LogLevel.CPU);
                vector = VectorDoubleFault;
                errorCode = 0;
                hasErrorCode = true;
                newClass = CpuState8086.FaultClassDoubleFault;
            }

            cpu.FaultDepth++;
            // Arm the latch for the whole IDT walk + frame push. A nested
            // RaiseFault (bad gate → #GP / #NP, or a #SS / #PF thrown by a
            // frame push and caught below) sees it and escalates.
            cpu.DeliveringFaultClass = newClass;
            try
            {
                RaiseInterrupt(ref cpu, vector, errorCode, hasErrorCode);
            }
            catch (Cpu8086FaultException nested)
            {
                // A frame push during delivery faulted (#SS past the stack
                // limit, #PF on a not-present stack page). The pushes already
                // done are NOT unwound: the escalated #DF (or the shutdown)
                // is what silicon reports, and neither resumes the frame.
                // (2026-11-08) The bytes stay written, but when the delivery had
                // switched to a more privileged stack, SS and ESP were already put
                // back to the interrupted code's by RaiseProtectedInterruptInternal
                // before the fault reached this catch.
                RaiseFault(ref cpu, nested.Vector, nested.ErrorCode, nested.HasErrorCode);
            }
            // Delivery finished (handler entered, or shutdown): no longer
            // "delivering" — a fault inside the handler is a fresh fault.
            cpu.DeliveringFaultClass = CpuState8086.FaultClassNone;
        }

        /// <summary>
        /// Raise a FAULT found by an instruction's own checks before it changed any state:
        /// point EIP back at the start of the instruction (its prefixes included), then
        /// deliver the fault. Intel 80386 Programmer's Reference Manual §9.1: for a fault,
        /// the saved CS:EIP names the instruction that faulted, so the handler can fix the
        /// cause and restart it. The far CALL / JMP target checks used to raise their
        /// #GP / #NP / #TS with EIP already past the instruction, so a handler saw (and an
        /// OS kernel printed) the address of the NEXT instruction - QNX 4 reported 00F0:0B3A
        /// for the far CALL at 00F0:0B36 (traced 2026-11-04).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="vector">The fault vector.</param>
        /// <param name="errorCode">The error code pushed with it.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void RaiseFaultOnInstruction(ref CpuState8086 cpu, byte vector, ushort errorCode)
        {
            cpu.EIP = cpu.InstructionStartEip;   // full 32-bit fault rewind
            MemoryAccess.DropFetchBlock(ref cpu);
            RaiseFault(ref cpu, vector, errorCode, hasErrorCode: true);
        }

        /// <summary>
        /// The fault an interrupt raises when the TSS holds an empty stack selector for the
        /// level it enters.
        /// </summary>
        /// <remarks>
        /// The 80386 Programmer's Reference Manual, INT INTERRUPT-TO-INNER-PRIVILEGE: "Selector
        /// must be non-null, else #GP(EXT)". The i486 Programmer's Reference Manual (1992) has
        /// the same line with #TS(EXT) (486prm.txt line 29033).
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <returns>The invalid-TSS vector on an i486, the general-protection vector before it.</returns>
        private static byte NullTssStackVector(ref CpuState8086 cpu)
        {
            return cpu.Level >= (byte)CpuLevel.Intel80486 ? VectorInvalidTss : VectorGeneralProtection;
        }

        /// <summary>
        /// Before raising the #GP / #NP for an unusable
        /// IDT gate during INT n / INT 3 / INTO delivery, point EIP back at the
        /// INT instruction: that #GP / #NP is a FAULT on the INT (Intel SDM Vol
        /// 3A §6.5: the saved address is the faulting instruction, so it can be
        /// restarted), and the INT handler had already advanced EIP past the
        /// opcode. Only the software-INT case rewinds: a CPU fault (#UD, #DE,
        /// ...) rewound EIP itself before raising; an EXTERNAL event (NMI /
        /// IRQ) is delivered at an instruction boundary where EIP already
        /// names the next instruction; and a fault raised from inside a task
        /// switch belongs to the NEW task's context, whose EIP must stay.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="isSoftwareInt">True for INT n / INT 3 / INTO delivery.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void RewindForGateFault(ref CpuState8086 cpu, bool isSoftwareInt)
        {
            if (isSoftwareInt)
            {
                cpu.EIP = cpu.InstructionStartEip;
                MemoryAccess.DropFetchBlock(ref cpu);
            }
        }

        /// <summary>
        /// Enter CPU shutdown after a triple fault.
        /// Intel SDM Vol 3A §6.15 "#DF": "the processor enters shutdown mode",
        /// leaving it only on RESET# (later parts also NMI / INIT#, not
        /// modelled). Sets <see cref="CpuState8086.Shutdown"/> (which makes
        /// <c>Cpu8086.ExecuteOne</c> retire nothing) and <see cref="CpuState8086.Halted"/>
        /// (which older tests and the PCAT run loop
        /// observe), logs one line, then fires <see cref="Cpu8086.OnShutdown"/>
        /// so the machine can pulse its reset line — on a PC/AT the board
        /// wires shutdown to CPU RESET, which is how an AT BIOS gets back to
        /// real mode from the protected-mode memory test.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="vector">The vector whose delivery could not proceed (for the log line).</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void EnterShutdown(ref CpuState8086 cpu, byte vector)
        {
            RetroCore.Common.Logger.Log(
                $"[8086] Triple fault — #{FaultName(vector)} raised while delivering class {cpu.DeliveringFaultClass} at FaultDepth={cpu.FaultDepth}, CS:EIP={cpu.CS:X4}:{cpu.EIP:X8}, IDTR={cpu.IdtrBase:X8}/{cpu.IdtrLimit:X4}; CPU shutdown",
                RetroCore.Common.Logger.LogLevel.CPU);
            cpu.Shutdown = true;
            cpu.Halted = true;
            cpu.OwningCpu?.OnShutdown?.Invoke();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static string FaultName(byte v) => v switch
        {
            VectorInvalidOpcode => "UD",
            VectorDoubleFault => "DF",
            VectorInvalidTss => "TS",
            VectorSegmentNotPresent => "NP",
            VectorStackFault => "SS",
            VectorGeneralProtection => "GP",
            VectorPageFault => "PF",
            _ => $"INT{v:X2}",
        };


        /// <summary>
        /// Raise #UD (invalid-opcode, INT 6) for an illegal operand-form
        /// encoding on the 80186+. #UD is a FAULT: the saved CS:IP must point
        /// at the START of the faulting instruction so a handler can restart
        /// it, NOT the post-decode IP. We restore IP to the captured
        /// <see cref="CpuState8086.InstructionStartEip"/> before vectoring.
        /// #UD pushes no error code. (Same discipline as BOUND's #BR / #UD.)
        /// </summary>
        /// <param name="cpu">CPU state to fault.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]   // rare: not copied into the instruction handlers
        internal static void RaiseInvalidOpcode(ref CpuState8086 cpu)
        {
            cpu.EIP = cpu.InstructionStartEip;   // full 32-bit fault rewind
            MemoryAccess.DropFetchBlock(ref cpu);
            cpu.FaultRaisedThisInstruction = true;   // a fault: no single-step trap follows
            RaiseInterrupt(ref cpu, VectorInvalidOpcode);
        }

        /// <summary>
        /// Raise the divide-error exception (#DE, INT 0) from DIV / IDIV / AAM.
        /// On the 80286+ #DE is a FAULT: the pushed CS:IP must point at the
        /// faulting instruction's start, so we restore IP to the captured
        /// <see cref="CpuState8086.InstructionStartEip"/> first. On the 8086 /
        /// 8088 #DE pushed the IP of the NEXT instruction (a microcode quirk),
        /// so IP is left at its post-decode value. Gated by
        /// <see cref="CpuState8086.DivideErrorPushesStartIp"/>. No error code.
        /// </summary>
        /// <param name="cpu">CPU state to fault.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]   // rare: not copied into the instruction handlers
        internal static void RaiseDivideError(ref CpuState8086 cpu)
        {
            if (cpu.DivideErrorPushesStartIp)
            {
                cpu.EIP = cpu.InstructionStartEip;   // full 32-bit fault rewind
                MemoryAccess.DropFetchBlock(ref cpu);
                // A fault (80286 and later): no single-step trap follows it. On the 8086 the
                // divide error saves the next instruction like INT 0, so it is left unmarked.
                cpu.FaultRaisedThisInstruction = true;
            }
            RaiseInterrupt(ref cpu, 0);
        }

        /// <summary>
        /// Decide whether a LOCK prefix is legal for the instruction whose
        /// primary opcode is <paramref name="opcode"/> and whose ModR/M byte
        /// (if any) is at <c>CS:IP</c> (IP currently points just past the
        /// opcode). LOCK is legal ONLY on a read-modify-write to a MEMORY
        /// destination from the Intel-documented lockable set; everything else
        /// (including a register-destination form of a lockable opcode) is #UD
        /// on the 80286+. Returns <c>true</c> when the LOCK is allowed (do NOT
        /// fault). Conservatively returns <c>true</c> for anything it is not
        /// certain is illegal, so it never spuriously faults a legal LOCK.
        /// </summary>
        /// <param name="cpu">CPU state (the ModR/M is peeked, IP is not advanced).</param>
        /// <param name="opcode">The primary opcode byte after prefixes.</param>
        /// <returns><c>true</c> when LOCK is legal for this instruction.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]   // rare: not copied into the instruction handlers
        internal static bool LockIsLegal(ref CpuState8086 cpu, byte opcode)
        {
            switch (opcode)
            {
                // ALU r/m,r — ADD/OR/ADC/SBB/AND/SUB/XOR with a memory dest.
                case 0x00: case 0x01: case 0x08: case 0x09:
                case 0x10: case 0x11: case 0x18: case 0x19:
                case 0x20: case 0x21: case 0x28: case 0x29:
                case 0x30: case 0x31:
                // XCHG r/m,r. Two registers with LOCK are interrupt 6 on the 80386 (measured,
                // SingleStepTests/80386, files 86 and 87); the 80286 exchanges them and does not
                // come here (LockUdChecks).
                case 0x86: case 0x87:
                    return LockModRmIsMemory(ref cpu, cpu.EIP);

                // Group 1 (OP r/m,imm) — lockable for all sub-ops EXCEPT 7 (CMP),
                // and only with a memory destination.
                case 0x80: case 0x81: case 0x82: case 0x83:
                {
                    byte m = MemoryAccess.FetchInstructionAt(ref cpu, cpu.EIP);
                    return ((m >> 6) != 3) && (((m >> 3) & 7) != 7);
                }

                // Group 3 (F6/F7) — only NOT (/2) and NEG (/3) are lockable.
                case 0xF6: case 0xF7:
                {
                    byte m = MemoryAccess.FetchInstructionAt(ref cpu, cpu.EIP);
                    int reg = (m >> 3) & 7;
                    return ((m >> 6) != 3) && (reg == 2 || reg == 3);
                }

                // Group 4 / 5 — only INC (/0) and DEC (/1) are lockable.
                case 0xFE: case 0xFF:
                {
                    byte m = MemoryAccess.FetchInstructionAt(ref cpu, cpu.EIP);
                    int reg = (m >> 3) & 7;
                    return ((m >> 6) != 3) && (reg == 0 || reg == 1);
                }

                // Two-byte 0F escape — BTS/BTR/BTC + (80486) XADD/CMPXCHG.
                case 0x0F:
                {
                    byte op2 = MemoryAccess.FetchInstructionAt(ref cpu, cpu.EIP);
                    switch (op2)
                    {
                        case 0xAB: case 0xB3: case 0xBB:                 // BTS/BTR/BTC r/m,r
                        case 0xB0: case 0xB1: case 0xC0: case 0xC1:      // CMPXCHG / XADD (486)
                            return (MemoryAccess.FetchInstructionAt(ref cpu, (cpu.EIP + 1u) & (CpuState8086.EipMask16 | cpu.EipMaskHigh)) >> 6) != 3;
                        case 0xBA:                                       // Group 8: BTS/BTR/BTC imm (/5,/6,/7)
                        {
                            byte m = MemoryAccess.FetchInstructionAt(ref cpu, (cpu.EIP + 1u) & (CpuState8086.EipMask16 | cpu.EipMaskHigh));
                            return ((m >> 6) != 3) && (((m >> 3) & 7) >= 5);
                        }
                        case 0xC7:                                       // Group 9: CMPXCHG8B (/1)
                        {
                            byte m = MemoryAccess.FetchInstructionAt(ref cpu, (cpu.EIP + 1u) & (CpuState8086.EipMask16 | cpu.EipMaskHigh));
                            return ((m >> 6) != 3) && (((m >> 3) & 7) == 1);
                        }
                        default:
                            return false;                                // other 0F ops are not lockable
                    }
                }

                default:
                    // Everything else (MOV, shifts, MUL/DIV, TEST, CALL/JMP/RET,
                    // PUSH/POP, LEA, INC/DEC-reg, ALU r,r/m / acc,imm, …) cannot
                    // be locked.
                    return false;
            }
        }

        /// <summary>Peek the ModR/M byte at <paramref name="offset"/> and report whether its mod field selects a memory operand (mod != 11).</summary>
        /// <param name="cpu">CPU state (EIP not advanced).</param>
        /// <param name="offset">Full 32-bit segment offset of the ModR/M byte.</param>
        /// <returns><c>true</c> when the operand is a memory location.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool LockModRmIsMemory(ref CpuState8086 cpu, uint offset)
        {
            return (MemoryAccess.FetchInstructionAt(ref cpu, offset) >> 6) != 3;
        }

        /// <summary>
        /// Service an 8086 software interrupt: push FLAGS / CS / IP, clear
        /// IF / TF, jump through the IVT entry at <paramref name="vector"/>.
        /// Used by INT 3, INT imm8, INTO, and (eventually) hardware NMI / IRQ
        /// entry from <see cref="RetroCore.CPU.Base.CpuBase"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RaiseInterrupt(ref CpuState8086 cpu, byte vector)
        {
            RaiseInterrupt(ref cpu, vector, errorCode: 0, hasErrorCode: false);
        }

        /// <summary>
        /// Protected-mode aware interrupt entry.
        /// CR0.PE=0 uses the real-mode IVT path; CR0.PE=1 consults the IDT
        /// at <see cref="CpuState8086.IdtrBase"/> and parses the gate
        /// descriptor (interrupt or trap gate) to fetch the target
        /// CS:EIP. Error code (when <paramref name="hasErrorCode"/> is
        /// true) is pushed on the stack after FLAGS/CS/IP per Intel SDM
        /// Vol 3A §6.13.
        /// </summary>
        /// <remarks>
        /// <para><b>Protected-mode scope</b></para>
        /// <para>
        /// Interrupt gates, trap gates and task gates are handled. A 32-bit gate (type 0xE /
        /// 0xF) pushes EFLAGS / CS / EIP as dwords, a 16-bit gate (type 0x6 / 0x7) as words. A
        /// task gate (type 0x5) makes a task switch. When the handler runs at a more privileged
        /// level than the interrupted code, the stack is switched to the SS:ESP the TSS holds for
        /// that level and the old SS:ESP is pushed first. An interrupt taken in virtual-8086 mode
        /// goes to <c>DeliverV86Interrupt</c>.
        /// </para>
        /// <para><b>Bad-IDT handling</b></para>
        /// <para>
        /// If the IDT walk
        /// fails — gate past IDTR.Limit or wrong gate type → #GP, gate not
        /// present → #NP, each with error code <c>(vector &lt;&lt; 3) | 2</c>
        /// (| 1 for an external event) — the fault is raised through
        /// <see cref="RaiseFault"/>, which escalates to #DF and then to CPU
        /// shutdown when those cannot be delivered either (Intel SDM Vol 3A
        /// §6.15 Table 6-5).
        /// </para>
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RaiseInterrupt(ref CpuState8086 cpu, byte vector, ushort errorCode, bool hasErrorCode)
        {
            RaiseInterruptInternal(ref cpu, vector, errorCode, hasErrorCode, isSoftwareInt: false,
                isExternal: IsExternalEventOn80286(ref cpu, vector), isIntN: false);
        }

        // Whether a processor exception counts as an event from outside the program for the EXT bit (bit 0) of
        // the error code of a fault found while it is delivered. On the 80286 three do: "EXT is 1 if an external
        // event (i.e., a single step, an external interrupt, an MF exception, or an MP exception) caused the
        // interrupt; 0 if not (i.e., an INT instruction or other exceptions)" (80286 and 80287 Programmer's
        // Reference Manual, 1987, 210498-005, INT, page B-50; #MP is vector 9 and #MF vector 16, Table B-2, page
        // B-8). Section 9.4 (page 9-5) has the same three and gives the reason: "The EXT bit signals that the
        // interrupt or exception is not related to the instruction at CS:IP."
        // NOT KNOWN, left clear:
        //  - vector 7 on the 80286: page 9-5 lists the "numeric processor not-present exception" as external,
        //    page B-50 does not.
        //  - the 80386 and later: their manuals have no such list. The 386 DX manual of 1990 says only "The
        //    processor sets the EXT bit if an event external to the program caused the exception" (section 9.8,
        //    page 9-12), and Intel's manual of 1997 (243192-001, page 5-34) names "an external event (NMI or
        //    INTR)".
        // Until this was written the bit was clear for every processor exception, also these three on the 80286.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsExternalEventOn80286(ref CpuState8086 cpu, byte vector)
        {
            return cpu.Level == (byte)CpuLevel.Intel80286 && (vector == 1 || vector == 9 || vector == 16);
        }

        /// <summary>
        /// Entry for an EXTERNAL event (NMI, or a
        /// maskable IRQ acknowledged from the PIC). Same delivery as
        /// <see cref="RaiseInterrupt(ref CpuState8086, byte)"/>, but a #GP / #NP
        /// raised because the IDT gate is unusable carries the EXT bit (bit 0)
        /// in its error code — Intel SDM Vol 3A §6.13, "EXT: the exception
        /// occurred during delivery of an event external to the program".
        /// The code is <c>vector * 8 + 2 + EXT</c> (80386 PRM, INT, operation).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="vector">The interrupt vector (2 for NMI, the PIC's vector for an IRQ).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RaiseExternalInterrupt(ref CpuState8086 cpu, byte vector)
        {
            RaiseInterruptInternal(ref cpu, vector, errorCode: 0, hasErrorCode: false, isSoftwareInt: false, isExternal: true, isIntN: false);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]   // rare: not copied into the instruction handlers
        private static void RaiseInterruptInternal(ref CpuState8086 cpu, byte vector, ushort errorCode, bool hasErrorCode, bool isSoftwareInt, bool isExternal, bool isIntN)
        {
            // Tell a listening test or debugging tool which vector is being delivered (see the member for when).
            Cpu8086.DebugVectorRaised?.Invoke(vector);
            if ((cpu.CR0 & 0x1u) != 0)
            {
                RaiseProtectedInterrupt(ref cpu, vector, errorCode, hasErrorCode, isSoftwareInt, isExternal, isIntN);
                return;
            }

            // Real-mode IVT path (8086 / DOS).
            // The 80286+ has a real IDTR in real mode too
            // (reset: base 0, limit 0x3FF), and a vector whose 4-byte IVT entry
            // lies past the limit is #GP — Intel SDM Vol 2A "INT n", Real-
            // Address-Mode Exceptions: "#GP if the interrupt vector number is
            // outside the IDT limits". The 8086/8088/80186 have no IDTR, so the
            // check is gated on the 80286+ (Level byte ≥ Intel80286 = 3).
            // NOTE: Intel's manuals do not agree. For an entry beyond the IDTR limit in
            // real mode the 80386 PRM (section 14.3) and the i486 PRM (section 22.3,
            // page 22-3) say exception 8, double fault; the SDM says #GP. The SDM is
            // followed here. Real mode pushes no error code, so the #GP code is
            // only informative; with IDTR limit 0 the #GP itself is out of
            // range → #DF → shutdown, exactly like the protected-mode chain.
            if (cpu.Level >= (byte)CpuLevel.Intel80286 && (uint)vector * 4u + 3u > cpu.IdtrLimit)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2} in real mode: IVT entry beyond IDTR.Limit={cpu.IdtrLimit:X4} — #GP",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection,
                    errorCode: (ushort)((vector << 3) | 0x2 | (isExternal ? 0x1 : 0x0)), hasErrorCode: true);
                return;
            }
            ushort flags = FlagCompute.PackFlags(ref cpu);
            PushWord(ref cpu, flags);
            PushWord(ref cpu, cpu.CS);
            PushWord(ref cpu, cpu.IP);
            cpu.IF = false;
            cpu.TF = false;
            // The IVT sits at IDTR.Base (0 after reset; a real-mode LIDT can move
            // it — 80386 PRM section 14.3).
            uint ivtBase = cpu.IdtrBase + (uint)(vector * 4);
            // The table is read over the board's A20 gate like any physical access
            // (CpuState8086.A20ClearMask); an entry is four-byte aligned, so it never straddles bit 20.
            ivtBase &= ~cpu.A20ClearMask;
            byte ipLo = cpu.DataBus.ReadMemory(ivtBase);
            byte ipHi = cpu.DataBus.ReadMemory(ivtBase + 1);
            byte csLo = cpu.DataBus.ReadMemory(ivtBase + 2);
            byte csHi = cpu.DataBus.ReadMemory(ivtBase + 3);
            cpu.IP = (ushort)(ipLo | (ipHi << 8));
            MemoryAccess.DropFetchBlock(ref cpu);
            Translation.SegmentLoader.Load(ref cpu, 1, (ushort)(csLo | (csHi << 8)));
            _ = errorCode; _ = hasErrorCode;
        }

        /// <summary>
        /// Call site for software INT (INT 3,
        /// INT imm8, INTO). Performs the DPL ≥ CPL check that
        /// hardware/fault entries bypass per Intel SDM Vol 3A §6.12.1.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="vector">The vector the instruction names.</param>
        /// <param name="isIntN">
        /// True for INT n (opcode CD), the only one of the three that virtual-8086 mode checks
        /// against IOPL; false for INT 3 (CC) and INTO (CE). "#GP(0) fault if IOPL is less than
        /// 3, for the INT n instruction only" (i486 PRM 1992, INT, virtual-8086 mode
        /// exceptions, 486prm.txt lines 29219-29221). INT n with vector 3 (CD 03) is still
        /// INT n.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RaiseSoftwareInterrupt(ref CpuState8086 cpu, byte vector, bool isIntN = true)
        {
            RaiseInterruptInternal(ref cpu, vector, errorCode: 0, hasErrorCode: false, isSoftwareInt: true, isExternal: false, isIntN: isIntN);
        }

        /// <summary>
        /// Protected-mode interrupt delivery through the IDT.
        /// Reads the 8-byte gate descriptor at IDTR.Base + vector*8,
        /// validates Present + gate type, pushes FLAGS / CS / IP (and
        /// the error code if applicable), and jumps to the gate's
        /// target CS:Offset via <see cref="Translation.SegmentLoader.Load"/>
        /// so the CS shadow is correctly populated. When the target
        /// CPL is lower (more privileged) than the current CPL it switches to the SS:ESP
        /// from the TSS.
        /// <paramref name="isSoftwareInt"/> marks INT n /
        /// INT 3 / INTO (gate DPL check, EIP rewind on a bad gate);
        /// <paramref name="isExternal"/> marks an NMI / IRQ so a bad-gate
        /// #GP / #NP carries the EXT error-code bit.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseProtectedInterrupt(ref CpuState8086 cpu, byte vector, ushort errorCode, bool hasErrorCode, bool isSoftwareInt, bool isExternal, bool isIntN)
        {
            RaiseProtectedInterruptInternal(ref cpu, vector, errorCode, hasErrorCode, isSoftwareInt, isExternal, isIntN);
        }

        /// <summary>
        /// The IDT walk. The three "unusable gate"
        /// cases raise the fault the
        /// SDM prescribes, with the selector-style error code
        /// <c>(vector &lt;&lt; 3) | IDT(bit 1) | EXT(bit 0)</c> (Intel SDM Vol 3A
        /// §6.13): gate past IDTR.Limit → #GP; gate not an interrupt / trap /
        /// task gate → #GP; gate not present → #NP. Check order follows the
        /// SDM Vol 2A "INT n" protected-mode pseudo-code and the INT operation of
        /// the 80386 PRM: limit, type, (software) DPL, present.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="vector">The vector being delivered.</param>
        /// <param name="errorCode">Error code to push when <paramref name="hasErrorCode"/> is set.</param>
        /// <param name="hasErrorCode">True when the vector pushes an error code.</param>
        /// <param name="isSoftwareInt">True for INT n / INT 3 / INTO (gate DPL check applies).</param>
        /// <param name="isExternal">True for NMI / IRQ (EXT bit in a bad-gate error code).</param>
        /// <param name="isIntN">True for INT n only (the virtual-8086 IOPL check applies).</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseProtectedInterruptInternal(ref CpuState8086 cpu, byte vector, ushort errorCode, bool hasErrorCode, bool isSoftwareInt, bool isExternal, bool isIntN)
        {
            // Error code for every "this gate is unusable" fault below:
            // vector*8 with the IDT bit and, for NMI / IRQ, the EXT bit.
            ushort gateErrorCode = (ushort)((vector << 3) | 0x2 | (isExternal ? 0x1 : 0x0));

            // Range check against IDTR.Limit (size in bytes minus one).
            uint slotOffset = (uint)vector * 8u;
            if (slotOffset + 7u > cpu.IdtrLimit)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2} in protected mode: IDT slot beyond IDTR.Limit={cpu.IdtrLimit:X4} — #GP({gateErrorCode:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection, gateErrorCode, hasErrorCode: true);
                return;
            }

            // Read 8 gate descriptor bytes from the IDT.
            uint gateAddr = cpu.IdtrBase + slotOffset;
            byte offLo0 = Translation.SystemMemory.ReadByte(ref cpu, gateAddr);
            byte offLo1 = Translation.SystemMemory.ReadByte(ref cpu, gateAddr + 1);
            byte selLo  = Translation.SystemMemory.ReadByte(ref cpu, gateAddr + 2);
            byte selHi  = Translation.SystemMemory.ReadByte(ref cpu, gateAddr + 3);
            // byte 4 reserved on interrupt/trap gates (param-count on call gates).
            byte access = Translation.SystemMemory.ReadByte(ref cpu, gateAddr + 5);
            byte offHi0 = Translation.SystemMemory.ReadByte(ref cpu, gateAddr + 6);
            byte offHi1 = Translation.SystemMemory.ReadByte(ref cpu, gateAddr + 7);

            // Gate type — bits 0..3 of access byte: 16/32-bit interrupt
            // and trap gates and the task gate are accepted.
            // The type check comes BEFORE the present
            // check — SDM Vol 2A "INT n": "IF ... selected IDT descriptor is
            // not an interrupt-, trap-, or task-gate type THEN #GP", and only
            // after the DPL check "IF gate not present THEN #NP". Any other
            // type is #GP with the gate error code (80386 PRM, INT, operation).
            byte gateType = (byte)(access & 0x0F);
            bool isInterruptGate = gateType == 0x6 || gateType == 0xE;     // 16/32-bit interrupt gate
            bool isTrapGate      = gateType == 0x7 || gateType == 0xF;     // 16/32-bit trap gate
            // Types E and F, the 32-bit gates, are gates on the 80386 and later only. An 80286 does not know
            // them: "Numeric values of 8-15 in bits 3-0 of the access byte for control descriptors will cause a
            // protection exception on the 80286" (80286 and 80287 Programmer's Reference Manual, 1987,
            // 210498-005, Appendix D, item 4, page D-1), and the INT page has the exception: "Descriptor AR byte
            // must indicate interrupt gate, trap gate, or task gate else #GP(vector number X 8+2+EXT)" (page
            // B-49). Until this was written an 80286 went through a 32-bit gate.
            bool gateTypeNotKnown = (gateType & 0x8) != 0 && cpu.Level < (byte)CpuLevel.Intel80386;
            if ((gateType != 0x5 && !isInterruptGate && !isTrapGate) || gateTypeNotKnown)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2} in protected mode: gate type {gateType:X1} is not an interrupt/trap/task gate — #GP({gateErrorCode:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection, gateErrorCode, hasErrorCode: true);
                return;
            }

            // A software INT n in virtual-8086 mode
            // requires IOPL == 3, else #GP — so the V86 monitor can intercept
            // INT n when IOPL < 3.
            // The error code is 0: "#GP(0) fault if IOPL is less than 3, for the INT n
            // instruction only" (i486 PRM 1992, INT, virtual-8086 mode exceptions, 486prm.txt
            // line 29212). It is a fault on the INT, so EIP goes back to it. Until 2026-11-09
            // this pushed the gate error code (vector * 8 + 2) and the next instruction's
            // address (V86TrapRestartTests).
            // INT 3 and INTO are not checked against IOPL (486prm.txt lines 29219-29221); until
            // 2026-11-10 all three were.
            // It comes after the gate limit and type checks and before the present
            // check and the task-gate switch. The i486 PRM gives no order. The INT operation in the
            // SDM Vol 2A (page 3-473) puts this check FIRST, before the IDT is looked at, so with an
            // unusable gate the two differ: #GP(0) there, the gate error code here.
            // The rule names no gate type, so a task gate is
            // trapped too. Until 2026-11-10 a task gate switched tasks before this check.
            if (isIntN && cpu.Vm && cpu.Iopl < 3)
            {
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection, errorCode: 0, hasErrorCode: true);
                return;
            }

            // A software interrupt through a task gate: the gate must not be more privileged than the program.
            // "IF software interrupt (* i.e. caused by INT n, INT 3, or INTO *) THEN IF gate descriptor DPL <
            // CPL THEN #GP(vector number * 8+2+EXT)" stands before the split into interrupt, trap and task
            // gates (Intel 386 DX Programmer's Reference Manual, 1990, INT, page 17-74). The 80286 manual of
            // 1987 (210498-005): "The DPL controls access to interrupts with the INT n and INT 3 instructions"
            // (section 9.4, page 9-4) and "Like a trap or an interrupt gate, privilege and presence rules are
            // applied to accessing a task gate during an interrupt" (section 9.5, page 9-7). An interrupt from
            // outside and an exception are not checked: "Exceptions, interrupts, and IRET instructions are
            // permitted to switch tasks regardless of the DPL of the destination task gate" (section 7.5,
            // page 7-9). Until this check was written INT n at level 3 went through a level 0 task gate. The
            // interrupt and trap gates have the same check further down.
            if (isSoftwareInt && gateType == 0x5 && ((access >> 5) & 0x3) < CurrentCpl(ref cpu))
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] Software INT {vector:X2}: task gate DPL {(access >> 5) & 0x3} < CPL {CurrentCpl(ref cpu)} — #GP",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection,
                    errorCode: (ushort)((vector << 3) | 0x2), hasErrorCode: true);
                return;
            }

            // Present check — #NP with the gate error code (SDM Vol 3A
            // §6.12.1; 80386 PRM, INT: "Gate must be present, else
            // #NP(vector number * 8+2+EXT)"). For a software interrupt the DPL
            // check runs first, as in the pseudo-code: above for a task gate,
            // below for an interrupt or trap gate.
            if ((access & 0x80) == 0 && (gateType == 0x5 || !isSoftwareInt))
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2} in protected mode: gate not present (access={access:X2}) — #NP({gateErrorCode:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorSegmentNotPresent, gateErrorCode, hasErrorCode: true);
                return;
            }

            // Task gate (type 0x5) in the
            // IDT triggers a hardware task switch to the TSS named
            // by the gate's selector field (bytes 2..3 of the
            // descriptor).
            if (gateType == 0x5)
            {
                ushort tssSel = (ushort)(selLo | (selHi << 8));
                Translation.TaskSwitch.DispatchIdtTaskGate(ref cpu, tssSel, errorCode, hasErrorCode, isSoftwareInt, isExternal);
                return;
            }

            // Decode target selector + offset.
            // 32-bit gates (type 0xE / 0xF) push 4-byte EFLAGS/CS/EIP
            // frames; 16-bit gates (type 0x6 / 0x7) push 2-byte words.
            ushort targetSelector = (ushort)(selLo | (selHi << 8));
            bool gate32 = (gateType & 0x8) != 0;     // bit 3 of type distinguishes 32 vs 16-bit gate
            // A 16-bit (80286) gate holds a 16-bit offset: "CS:IP <- selector:offset from gate"
            // (i486 PRM 1992, INT n, 486prm.txt lines 29147-29151); bytes 6 and 7 are not part of
            // it. Until 2026-11-10 they were read as offset bits 16-31, so a 286 gate whose upper
            // bytes held anything sent the CPU to that offset plus a garbage high half
            // (test386.asm test 20h, INT 27h, went to FFFF4EF1).
            uint targetOffset = gate32
                ? (uint)(offLo0 | (offLo1 << 8) | (offHi0 << 16) | (offHi1 << 24))
                : (uint)(offLo0 | (offLo1 << 8));

            // DPL check for software interrupts.
            // Hardware/fault entries bypass this check per Intel SDM
            // Vol 3A §6.12.1.2.
            byte gateDpl = (byte)((access >> 5) & 0x3);
            byte cpl = (byte)CurrentCpl(ref cpu);
            // The gate privilege check applies in virtual-8086 mode too, where CPL is 3:
            // "IF software interrupt (* i.e. caused by INT n, INT 3, or INTO *) THEN IF gate
            // descriptor DPL < CPL THEN #GP(vector number * 8 + 2 + EXT)" (486prm.txt lines
            // 28993-28996). Until 2026-11-10 it was skipped there, so a privilege 0 gate was
            // entered from virtual-8086 mode at IOPL 3, and by INT 3 and INTO at any IOPL.
            if (isSoftwareInt && gateDpl < cpl)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] Software INT {vector:X2}: gate DPL {gateDpl} < CPL {cpl} — #GP",
                    RetroCore.Common.Logger.LogLevel.CPU);
                // A fault on the INT, like the other unusable-gate cases here: EIP goes back
                // to it. Until 2026-11-09 it was left past the INT; Windows 3.11 emulates
                // ring 3 int 41h in its #GP handler (CplTransitionTests).
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection,
                    errorCode: (ushort)((vector << 3) | 0x2), hasErrorCode: true);
                return;
            }
            // Present check for a software INT — after the DPL check, per the
            // SDM Vol 2A "INT n" pseudo-code order (see above).
            if (isSoftwareInt && (access & 0x80) == 0)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] Software INT {vector:X2}: gate not present (access={access:X2}) — #NP({gateErrorCode:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorSegmentNotPresent, gateErrorCode, hasErrorCode: true);
                return;
            }

            // The code segment the gate names, checked before anything is pushed or loaded:
            // i486 Programmer's Reference Manual (1992), INT, TRAP-GATE-OR-INTERRUPT-GATE
            // (486prm.txt lines 29008-29025): "Selector must be non-null, else #GP (EXT);
            // Selector must be within its descriptor table limits ELSE #GP(selector+EXT);
            // Descriptor AR byte must indicate code segment ELSE #GP(selector + EXT); Segment
            // must be present, else #NP(selector+EXT); IF code segment is non-conforming AND
            // DPL < CPL THEN GOTO INTERRUPT-TO-INNER-PRIVILEGE; ELSE IF code segment is
            // conforming OR code segment DPL = CPL THEN GOTO INTERRUPT-TO-SAME-PRIVILEGE-LEVEL;
            // ELSE #GP(CS selector + EXT)". These come before the manual's branch to
            // INTERRUPT-FROM-V86-MODE, so they hold for an interrupt taken in virtual-8086 mode
            // too. Until 2026-11-10 none was made: an unusable target was loaded as it was.
            ushort ext = (ushort)(isExternal ? 1 : 0);
            ushort targetError = (ushort)((targetSelector & 0xFFFC) | ext);
            if ((targetSelector & 0xFFFC) == 0)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2}: the gate names a null code selector — #GP({ext:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection, ext, hasErrorCode: true);
                return;
            }
            if (!Translation.DescriptorReader.TryRead(ref cpu, targetSelector, out Translation.SegmentDescriptor targetDesc)
                || !targetDesc.IsCode)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2}: the gate's selector {targetSelector:X4} is not a code segment — #GP({targetError:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection, targetError, hasErrorCode: true);
                return;
            }
            if (!targetDesc.Present)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2}: the gate's code segment {targetSelector:X4} is not present — #NP({targetError:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorSegmentNotPresent, targetError, hasErrorCode: true);
                return;
            }
            if (!targetDesc.IsConforming && targetDesc.Dpl > cpl)
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] INT {vector:X2}: the gate's code segment {targetSelector:X4} has DPL {targetDesc.Dpl} above CPL {cpl} — #GP({targetError:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection, targetError, hasErrorCode: true);
                return;
            }

            // An interrupt/exception taken in
            // virtual-8086 mode is always delivered to the CPL-0 monitor with
            // the extended V86 frame (GS/FS/DS/ES + SS/ESP), clearing VM. The
            // monitor then runs in protected mode (80386 PRM section 15.3.2).
            if (cpu.Vm)
            {
                DeliverV86Interrupt(ref cpu, vector, targetSelector, targetOffset, isInterruptGate, gate32, hasErrorCode, errorCode, isSoftwareInt, isExternal);
                return;
            }

            // The privilege the handler runs at, from the checks above: a conforming segment
            // is entered at the caller's privilege whatever its DPL ("IF code segment is
            // conforming OR code segment DPL = CPL THEN GOTO INTERRUPT-TO-SAME-PRIVILEGE-LEVEL"),
            // with CS RPL set to CPL; a non-conforming one at its DPL, which is CPL or lower.
            // A DPL below CPL is INTERRUPT-TO-INNER-PRIVILEGE: the stack switches to the TSS
            // stack for that level. Until 2026-11-10 a conforming segment with DPL above CPL
            // was entered as non-conforming.
            bool targetIsConforming = targetDesc.IsConforming;
            byte targetCpl = targetIsConforming ? cpl : targetDesc.Dpl;
            bool privTransition = targetCpl < cpl;

            // Save old SS:SP so we can push them on the new stack after
            // the swap (silicon does this in one atomic sequence per
            // Intel SDM Vol 3A §6.12.1).
            ushort oldSs = cpu.SS;
            // The whole ESP: a 32-bit gate pushes it as a dword (80386
            // Programmer's Reference Manual, INT: "Push long pointer to old
            // stack (SS:ESP)"); a 16-bit gate pushes its low word.
            uint oldEsp = cpu.ESP;

            // The interrupted code's SS (selector and hidden part) and ESP, put back if a push
            // onto the new stack faults (see the catch below).
            Translation.SegmentLoader.SavedStack stackBefore = Translation.SegmentLoader.SaveStack(ref cpu);

            // From here to the last push the processor writes the handler's stack at the
            // handler's level (see CpuState8086.InnerStackCplPlusOne): CS still holds the
            // interrupted code's selector until the gate's CS is loaded below.
            BeginInnerStackAccess(ref cpu, targetCpl);
            try
            {
                if (privTransition)
                {
                    // Read SS<n>:ESP<n> from the TSS where n = targetCpl, in the
                    // layout of the TSS type TR holds (286: SP0 at +02 / SS0 at
                    // +04, 4 bytes per level; 386: ESP0 at +04 / SS0 at +08, 8
                    // bytes per level). See Translation.TssStack.
                    // With no TSS loaded TR's limit is 0, so TssStack.Read raises
                    // #TS(TR selector) for the out-of-limit read, as the processor does.
                    {
                        Translation.TssStack.Read(ref cpu, targetCpl, out ushort newSs, out uint newSp);
                        // The 80386 Programmer's Reference Manual, INT
                        // "INTERRUPT-TO-INNER-PRIVILEGE", checks the new stack before it
                        // loads it: "IF 32-bit gate THEN New stack must have room for 20
                        // bytes else #SS(0) ELSE New stack must have room for 10 bytes
                        // else #SS(0)". A failing check leaves the interrupted SS:ESP in
                        // place. The manual's figure leaves out the error code.
                        // An empty SS in the TSS: "Selector must be non-null, else #GP(EXT)" in
                        // the 80386 manual, "#TS(EXT)" in the i486 one (486prm.txt line 29033).
                        if (!Translation.TssStack.CheckNewStack(ref cpu, newSs, newSp, targetCpl,
                                gate32 ? 20u : 10u, NullTssStackVector(ref cpu),
                                (ushort)(isExternal ? 1 : 0), (ushort)(isExternal ? 1 : 0), false,
                                out byte stackVector, out ushort stackError))
                        {
                            RetroCore.Common.Logger.Log(
                                $"[8086] INT {vector:X2}: the TSS stack {newSs:X4}:{newSp:X8} for CPL {targetCpl} fails its check, fault {stackVector:X2}({stackError:X4})",
                                RetroCore.Common.Logger.LogLevel.CPU);
                            EndInnerStackAccess(ref cpu);
                            RewindForGateFault(ref cpu, isSoftwareInt);
                            RaiseFault(ref cpu, stackVector, stackError, hasErrorCode: true);
                            return;
                        }
                        // Switch to the new stack via SegmentLoader so the
                        // SS shadow updates from the descriptor. A 386 TSS
                        // supplies the whole ESP; a 286 TSS only SP.
                        Translation.SegmentLoader.Load(ref cpu, 2, newSs);
                        if (Translation.TssStack.Is32(ref cpu)) { cpu.ESP = newSp; } else { cpu.SP = (ushort)newSp; }
                        cpu.InterruptInhibit = false;
                        // Push old SS / ESP — push width matches gate width.
                        if (gate32)
                        {
                            PushDword(ref cpu, oldSs);
                            PushDword(ref cpu, oldEsp);
                        }
                        else
                        {
                            PushWord(ref cpu, oldSs);
                            PushWord(ref cpu, (ushort)oldEsp);
                        }
                    }
                }

                // Push FLAGS / CS / IP. A 32-bit gate pushes 4
                // bytes per slot (EFLAGS / CS-padded-to-dword / EIP).
                // The pushed image is the freshly
                // derived EFLAGS (PackEFlags) — including the live IOPL/NT.
                // A 16-bit gate pushes the low word.
                uint packedEflags = FlagCompute.PackEFlags(ref cpu);
                ushort packedFlags = (ushort)packedEflags;
                if (gate32)
                {
                    PushDword(ref cpu, packedEflags);
                    PushDword(ref cpu, cpu.CS);
                    PushDword(ref cpu, cpu.EIP);
                    if (hasErrorCode)
                    {
                        PushDword(ref cpu, errorCode);
                    }
                }
                else
                {
                    PushWord(ref cpu, packedFlags);
                    PushWord(ref cpu, cpu.CS);
                    PushWord(ref cpu, cpu.IP);
                    if (hasErrorCode)
                    {
                        PushWord(ref cpu, errorCode);
                    }
                }
            }
            catch (Cpu8086FaultException) when (privTransition)
            {
                // A push onto the new stack faulted after SS was loaded from the TSS (a page
                // that is not present, a limit the room check above does not cover). The fault
                // is reported with the interrupted code's own SS:ESP, not the new SS with the
                // old ESP. 80386 Programmer's Reference Manual (1986) §9.1 (page 153): a fault
                // detected during an instruction "is reported with the machine restored to a
                // state that permits the instruction to be restarted"; Table 9-6 (pages 172-173)
                // marks the page fault and the stack exception restartable. Only the old SS:ESP
                // lets the interrupted program be resumed: the fault handler's IRET returns to
                // the SS:ESP its frame holds. The bytes already written to the new stack stay
                // (the manuals do not say they are undone, and nothing reads them). The fault
                // goes on to the caller: Cpu8086.ExecuteOne for an instruction, the external
                // interrupt entry, or RaiseFault when this was a fault's own delivery.
                Translation.SegmentLoader.RestoreStack(ref cpu, in stackBefore);
                throw;
            }
            finally
            {
                EndInnerStackAccess(ref cpu);
            }

            // Interrupt gate clears IF (mask further maskable interrupts
            // during the handler); trap gate leaves IF alone. Both clear
            // TF, NT and RF on entry per Intel SDM Vol 3A §6.12.1.3.
            // NT is now a typed field, so the IRET
            // task-return key (cpu.Nt) is correctly cleared on plain INT entry.
            if (isInterruptGate)
            {
                cpu.IF = false;
            }
            cpu.TF = false;
            cpu.Nt = false;
            cpu.Rf = false;

            // Jump to gate target. SegmentLoader.Load handles the
            // GDT/LDT walk for the target CS and populates the CS
            // shadow. 32-bit gates load EIP; 16-bit gates load IP
            // (upper 16 cleared via EIP write).
            // The RPL of CS is set to the new CPL: "Set RPL of CS to CPL" in both the
            // inner-privilege and the same-privilege paths of INT n (i486 PRM 1992, 486prm.txt
            // lines 29088-29089 and 29153). The new CPL is targetCpl: the target's DPL for a
            // non-conforming segment, the old CPL for a conforming one. The gate's own selector
            // RPL plays no part. Until 2026-11-10 a non-conforming target kept the gate's RPL,
            // so a ring-3 handler entered through a gate holding selector 00A8 ran with CS 00A8
            // instead of 00AB (test386.asm test 20h stopped there).
            ushort loadSel = (ushort)((targetSelector & 0xFFFC) | targetCpl);
            cpu.EIP = targetOffset;
            MemoryAccess.DropFetchBlock(ref cpu);
            Translation.SegmentLoader.Load(ref cpu, 1, loadSel);
        }

        /// <summary>
        /// Deliver an interrupt/exception that was
        /// taken while in virtual-8086 mode to the CPL-0 monitor. Switches to the
        /// monitor stack (SS0:ESP0 from the 32-bit TSS), pushes the extended V86
        /// frame as dwords (GS, FS, DS, ES, old SS, old ESP, EFLAGS, CS, EIP, and
        /// an error code if any), clears the V86 data segment registers, leaves
        /// V86 (clears VM), and loads the monitor CS:EIP. The pushed EFLAGS keeps
        /// VM = 1 so the monitor's IRET can resume the V86 task.
        /// 80386 PRM section 15.3.2; the frame is its Figure 15-3.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="vector">The interrupt vector, for the log.</param>
        /// <param name="targetSelector">Monitor handler code selector (from the gate).</param>
        /// <param name="targetOffset">Monitor handler entry offset (from the gate).</param>
        /// <param name="isInterruptGate">True for an interrupt gate (clears IF); false for a trap gate.</param>
        /// <param name="gate32">True for a 32-bit gate (the stack check needs 20 bytes), false for a 16-bit one (10 bytes).</param>
        /// <param name="hasErrorCode">True when an error code must be pushed.</param>
        /// <param name="errorCode">The error code to push when <paramref name="hasErrorCode"/> is set.</param>
        /// <param name="isSoftwareInt">True for INT n, INT 3 and INTO, so a stack fault names the INT itself.</param>
        /// <param name="isExternal">True for an event from outside the program (the EXT bit of an error code).</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DeliverV86Interrupt(ref CpuState8086 cpu, byte vector, ushort targetSelector, uint targetOffset,
            bool isInterruptGate, bool gate32, bool hasErrorCode, ushort errorCode, bool isSoftwareInt, bool isExternal)
        {
            // Capture the V86 task state (EFLAGS includes VM = 1 while still in V86).
            ushort oldGs = cpu.GS, oldFs = cpu.FS, oldDs = cpu.DS, oldEs = cpu.ES, oldSs = cpu.SS;
            uint oldEsp = cpu.ESP;
            uint oldEflags = FlagCompute.PackEFlags(ref cpu);
            ushort oldCs = cpu.CS;
            uint oldEip = cpu.EIP & 0xFFFFu;

            ushort ext = (ushort)(isExternal ? 1 : 0);

            // The handler must run at privilege 0: "Interrupt or exception through an
            // interrupt or trap gate from virtual-8086 mode to a handler at a privilege level
            // other than 0" is a #GP (486prm.txt lines 10950-10951), and "If loading a
            // descriptor causes the exception, the error code contains a selector to the
            // descriptor" (lines 10954-10955), so the error code is the gate's code selector
            // plus EXT. A conforming segment runs at the caller's privilege (3 in virtual-8086
            // mode), so it fails the rule too; section 23.3.1 asks for "a nonconforming,
            // privilege-level 0 ... code segment" (lines 20996-20997). The selector was
            // checked as a present code segment before this path was entered.
            if (Translation.DescriptorReader.TryRead(ref cpu, targetSelector, out Translation.SegmentDescriptor handlerCode)
                && (handlerCode.Dpl != 0 || handlerCode.IsConforming))
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] V86 INT {vector:X2}: handler segment {targetSelector:X4} is not nonconforming privilege 0 — #GP",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, VectorGeneralProtection, (ushort)((targetSelector & 0xFFFC) | ext), hasErrorCode: true);
                return;
            }

            // The monitor stack comes from the TSS and is checked before it is loaded. The
            // i486 manual reaches INTERRUPT-FROM-V86-MODE from INTERRUPT-TO-INNER-PRIVILEGE,
            // which first does "Check selector and descriptor for new stack in current TSS"
            // and "IF 32-bit gate THEN New stack must have room for 20 bytes else #SS(0) ELSE
            // New stack must have room for 10 bytes else #SS(0)" (486prm.txt lines 29029-
            // 29059), and only then "SS <- TSS.SS0" and "ESP <- TSS.ESP0" (lines 29105-29106).
            // TssStack.Read raises #TS(TR selector) when the TSS is too short to hold SS0:ESP0,
            // which is the case with no TSS loaded (TR limit 0). Until 2026-11-10 this path
            // read SS0:ESP0 unchecked, and with no TSS it dropped the interrupt and went on in
            // virtual-8086 mode.
            Translation.TssStack.Read(ref cpu, 0, out ushort ss0, out uint esp0);
            if (!Translation.TssStack.CheckNewStack(ref cpu, ss0, esp0, 0, gate32 ? 20u : 10u,
                    NullTssStackVector(ref cpu), ext, ext, false, out byte stackVector, out ushort stackError))
            {
                RetroCore.Common.Logger.Log(
                    $"[8086] V86 INT {vector:X2}: the TSS stack {ss0:X4}:{esp0:X8} fails its check, fault {stackVector:X2}({stackError:X4})",
                    RetroCore.Common.Logger.LogLevel.CPU);
                RewindForGateFault(ref cpu, isSoftwareInt);
                RaiseFault(ref cpu, stackVector, stackError, hasErrorCode: true);
                return;
            }

            // The V86 SS (selector and hidden part) and ESP, put back with VM if a push onto
            // the monitor stack faults (see the catch below).
            Translation.SegmentLoader.SavedStack stackBefore = Translation.SegmentLoader.SaveStack(ref cpu);

            // Leave V86 so the segment loads use the descriptor tables.
            cpu.Vm = false;
            Translation.SegmentLoader.Load(ref cpu, 2, ss0);
            cpu.ESP = esp0;
            cpu.InterruptInhibit = false;

            // Push the V86 frame (dwords): GS, FS, DS, ES, old SS, old ESP,
            // EFLAGS, CS, EIP, then the error code if present. These are ring-0
            // stack writes (CS still holds the V86 code segment until the gate's
            // CS is loaded below).
            // A 16-bit gate pushes the same nine items as words: "Following pushes are 16 bits
            // for 16-bit IDT gates and 32 bits for 32-bit IDT gates" (Intel SDM vol. 2, INT n,
            // INTERRUPT-FROM-VIRTUAL-8086-MODE). The i486 PRM 1992 shows only the 32-bit frame
            // (486prm.txt lines 29095-29120), but its room check already asks 10 bytes, not 20,
            // for a 16-bit gate (lines 29029-29059). Until 2026-11-10 the frame was always
            // dwords (test386.asm test 21h, 128 KB ROM: ESP must drop by 18 bytes).
            BeginInnerStackAccess(ref cpu, 0);
            try
            {
                if (gate32)
                {
                    PushDword(ref cpu, oldGs);
                    PushDword(ref cpu, oldFs);
                    PushDword(ref cpu, oldDs);
                    PushDword(ref cpu, oldEs);
                    PushDword(ref cpu, oldSs);
                    PushDword(ref cpu, oldEsp);
                    PushDword(ref cpu, oldEflags);
                    PushDword(ref cpu, oldCs);
                    PushDword(ref cpu, oldEip);
                    if (hasErrorCode)
                    {
                        PushDword(ref cpu, errorCode);
                    }
                }
                else
                {
                    PushWord(ref cpu, oldGs);
                    PushWord(ref cpu, oldFs);
                    PushWord(ref cpu, oldDs);
                    PushWord(ref cpu, oldEs);
                    PushWord(ref cpu, oldSs);
                    PushWord(ref cpu, (ushort)oldEsp);
                    PushWord(ref cpu, (ushort)oldEflags);
                    PushWord(ref cpu, oldCs);
                    PushWord(ref cpu, (ushort)oldEip);
                    if (hasErrorCode)
                    {
                        PushWord(ref cpu, errorCode);
                    }
                }
            }
            catch (Cpu8086FaultException)
            {
                // A push faulted past the room the manual's check covers (the frame is 36
                // bytes, or 40 with an error code, and the check names 20; 18 or 20 against
                // 10 for a 16-bit gate), or on a page that
                // is not present. The fault is reported from the interrupted virtual-8086
                // program, as the inner-privilege path above does: i486 manual section 9.2
                // (486prm.txt lines 9986-9988), "the processor registers are restored to the
                // state they held before execution of the instruction began". So VM, SS and
                // ESP go back. The data segment registers are not cleared until after the
                // pushes, so they still hold the V86 values.
                cpu.Vm = true;
                Translation.SegmentLoader.RestoreStack(ref cpu, in stackBefore);
                throw;
            }
            finally
            {
                EndInnerStackAccess(ref cpu);
            }

            // The V86 data segment registers are cleared entering the monitor.
            Translation.SegmentLoader.Load(ref cpu, 0, 0);   // ES
            Translation.SegmentLoader.Load(ref cpu, 3, 0);   // DS
            Translation.SegmentLoader.Load(ref cpu, 4, 0);   // FS
            Translation.SegmentLoader.Load(ref cpu, 5, 0);   // GS

            if (isInterruptGate)
            {
                cpu.IF = false;
            }
            cpu.TF = false;
            cpu.Nt = false;
            cpu.Rf = false;

            cpu.EIP = targetOffset;
            MemoryAccess.DropFetchBlock(ref cpu);
            Translation.SegmentLoader.Load(ref cpu, 1, targetSelector);
        }

        // ── 0xCC — INT 3 (one-byte breakpoint) ──────────────────────────

        /// <summary><c>0xCC</c> — INT 3: software breakpoint, vector 3.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel8086, Reg = 52, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-56 and Table 4-6 page 4-18")]
        [Cycles(CpuLevel.Intel80186, Reg = 45, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-82, printed as 52(45); 80186/80188 data sheet (272430-002, Nov 1994) page 31")]
        [Cycles(CpuLevel.Intel80286, Reg = 23, Protected = 40, Source = "80286 PRM (210498-005, 1987), page B-48; printed as 23 (real mode), 40 (protected, same privilege), 78 (more privilege), 167 (via task gate)")]
        [Cycles(CpuLevel.Intel80386, Reg = 33, Source = "80386 PRM (1986), 386INTEL.PT2 line 5058")]
        [Cycles(CpuLevel.Intel80486, Reg = 26, Source = "i486 PRM (1992), ch26 486prm.txt line 28928; App E 486prm.txt line 35952 (page E-13, PDF p.825) and App E 486prm.txt line 36023 (page E-14, PDF p.826)")]
        internal static void OpInt3_CC(ref CpuState8086 cpu) => RaiseSoftwareInterrupt(ref cpu, 3, isIntN: false);

        // ── 0xCD — INT imm8 ─────────────────────────────────────────────

        /// <summary><c>0xCD</c> — INT imm8: software interrupt with vector from immediate byte.</summary>
        /// <remarks>
        /// HLE BIOS-trap hook: after the vector byte is fetched (so IP already
        /// points past the whole 2-byte INT instruction) but BEFORE FLAGS/CS/IP
        /// are pushed and the IVT entry is taken, the owning CPU's
        /// <see cref="Cpu8086.OnSoftwareInterrupt"/> handler (when wired) gets a
        /// chance to service the call entirely in C#. If it returns <c>true</c>
        /// we return immediately — no push, no vectoring — so the caller resumes
        /// at the next instruction with the registers/flags (including CF) the
        /// handler set. This is the x86 equivalent of the 6502 KERNAL PC-trap.
        /// Only the software <c>INT imm8</c> path is trapped; INT 3 / INTO / CPU
        /// faults / hardware IRQ + NMI are never routed through this hook.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel8086, Reg = 51, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-56 and Table 4-6 page 4-18")]
        [Cycles(CpuLevel.Intel80186, Reg = 47, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-82, printed as 51(47); 80186/80188 data sheet (272430-002, Nov 1994) page 31")]
        [Cycles(CpuLevel.Intel80286, Reg = 23, Protected = 40, Source = "80286 PRM (210498-005, 1987), page B-48; printed as 23 (real mode), 40 (protected, same privilege), 78 (more privilege), 167 (via task gate)")]
        [Cycles(CpuLevel.Intel80386, Reg = 37, Source = "80386 PRM (1986), 386INTEL.PT2 line 5066")]
        [Cycles(CpuLevel.Intel80486, Reg = 30, Source = "i486 PRM (1992), ch26 486prm.txt line 28933; App E 486prm.txt line 35952 (page E-13, PDF p.825) and App E 486prm.txt line 36023 (page E-14, PDF p.826)")]
        internal static void OpInt_CD_Imm(ref CpuState8086 cpu)
        {
            byte vec = MemoryAccess.FetchByte(ref cpu);

            // HLE software-interrupt intercept. cpu.OwningCpu is the Cpu8086 that
            // owns this state struct; its OnSoftwareInterrupt delegate (if any)
            // services the vector in C#. A true result means "fully handled" —
            // skip the IVT entry entirely (the handler has already written CF and
            // any output registers the caller expects after IRET).
            Cpu8086? owner = cpu.OwningCpu;
            if (owner != null)
            {
                SoftwareInterruptHandler? hook = owner.OnSoftwareInterrupt;
                if (hook != null && hook(vec))
                {
                    return;
                }
            }

            RaiseSoftwareInterrupt(ref cpu, vec);
        }

        // ── 0xCE — INTO (interrupt on overflow) ─────────────────────────

        /// <summary><c>0xCE</c> — INTO: raise vector 4 if OF is set; otherwise no-op.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        // 80286 PRM (210498-005, 1987), page B-48: "the clock counts for the four forms of INT db are
        // valid for INTO, with the number of clocks increased by 1 for the overflow flag test", so
        // the real-mode INT db count 23 becomes 24. The protected-mode forms are not charged yet.
        [Cycles(CpuLevel.Intel8086, Reg = 4, Taken = 53, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-56; printed as 53 or 4 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80186, Reg = 4, Taken = 48, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-83, printed as 53 or 4 (48 or 4); 80186/80188 data sheet (272430-002, Nov 1994) page 31")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Taken = 24, Source = "80286 PRM (210498-005, 1987), page B-48; printed as 24,noj=3")]
        [Cycles(CpuLevel.Intel80386, Reg = 3, Taken = 35, Source = "80386 PRM (1986), 386INTEL.PT2 line 5075; printed as 35,3 (taken, not taken)")]
        [Cycles(CpuLevel.Intel80486, Reg = 3, Taken = 28, Source = "i486 PRM (1992), ch26 486prm.txt line 28938; App E 486prm.txt line 35952 (page E-13, PDF p.825); printed as 28,3 (taken, not taken)")]
        internal static void OpInto_CE(ref CpuState8086 cpu)
        {
            if (cpu.OF)
            {
                cpu.BranchTaken = 1;
                RaiseSoftwareInterrupt(ref cpu, 4, isIntN: false);
            }
        }

        // ── 0xF4 — HLT ──────────────────────────────────────────────────

        /// <summary>
        /// <c>0xF4</c> — HLT: park the CPU in the halted state until the
        /// next interrupt fires. We don't decrement IP — the next <see cref="Cpu8086.ExecuteOne"/>
        /// call simply observes <see cref="CpuState8086.Halted"/> and skips.
        /// (Host should clear Halted via interrupt service.)
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost (the 80186's is whole); read from Intel's manuals, the page in Source.
        [Cycles(CpuLevel.Intel8086, Reg = 2, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-55")]
        [Cycles(CpuLevel.Intel80186, Reg = 2, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-74, printed as 2(2); 80C186XL data sheet (272431-005, 2002) page 47")]
        [Cycles(CpuLevel.Intel80286, Reg = 2, Source = "80286 PRM (210498-005, 1987), page B-42")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 5, Source = "80386 PRM (1986), 386INTEL.PT2 line 4653")]
        [Cycles(CpuLevel.Intel80486, Reg = 4, Source = "i486 PRM (1992), ch26 486prm.txt line 28464; App E 486prm.txt line 35792 (page E-11, PDF p.823)")]
        internal static void OpHlt_F4(ref CpuState8086 cpu)
        {
            // Privileged: "#GP(0); the HLT instruction is a privileged instruction" at CPL
            // above 0 and in virtual-8086 mode (i486 PRM 1992, HLT, 486prm.txt line 28486;
            // list at 21338-21348). Until 2026-11-09 it halted at any privilege
            // (V86TrapRestartTests).
            if (RaiseGpIfCplNonZero(ref cpu))
            {
                return;
            }
            cpu.Halted = true;
        }
    }
}
