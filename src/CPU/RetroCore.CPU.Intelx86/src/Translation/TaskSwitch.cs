//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Common;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Hardware task switching (Intel SDM Vol 3A §7.3). The switch saves the whole state of the running task into
    /// its TSS, then loads the state of the new task from the new TSS.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A task switch is asked for in four ways:
    /// </para>
    /// <para>
    ///  - Far CALL or far JMP to a TSS descriptor (32-bit: type 0x9 available, 0xB busy; 16-bit: type 0x1
    ///    available, 0x3 busy).
    ///  - Far CALL or far JMP through a task gate descriptor (type 0x5), whose selector field names the TSS.
    ///  - INT n, an exception or an interrupt delivered through a task gate in the IDT.
    ///  - IRET when EFLAGS.NT = 1: a return to the task named by the back link at offset 0 of the running task's
    ///    TSS.
    /// </para>
    /// <para>
    /// The two TSS formats: the 32-bit TSS of the 80386 (104 bytes, layout below) and the 16-bit TSS of the
    /// 80286 (44 bytes; 80286 Programmer's Reference Manual, 1987, Figure 8-1) are both switched to and from, in
    /// any mix: the state of the task that is left goes into its own TSS in that TSS's format. What a 16-bit TSS
    /// does not hold is described at LoadRegistersFromTss16.
    /// </para>
    /// <para>
    /// <b>32-bit TSS layout</b> per Intel SDM Vol 3A §7.2.1 (104
    /// bytes, all offsets in bytes):
    /// </para>
    /// <code>
    /// 0x00 Prev-Task-Link selector + reserved word
    /// 0x04 ESP0          0x08 SS0 + reserved
    /// 0x0C ESP1          0x10 SS1
    /// 0x14 ESP2          0x18 SS2
    /// 0x1C CR3 (PDBR)
    /// 0x20 EIP           0x24 EFLAGS
    /// 0x28 EAX 0x2C ECX 0x30 EDX 0x34 EBX
    /// 0x38 ESP 0x3C EBP 0x40 ESI 0x44 EDI
    /// 0x48 ES  0x4C CS  0x50 SS  0x54 DS  0x58 FS  0x5C GS
    /// 0x60 LDT selector  0x64 T-bit + I/O map base
    /// </code>
    /// <para>
    /// <b>EFLAGS.NT and busy-bit management:</b> CALL/INT entry sets
    /// the new TSS descriptor's busy bit and writes the old TR
    /// selector to the new TSS's Prev-Task-Link slot, then sets
    /// EFLAGS.NT in the new state. JMP entry clears the old TSS's
    /// busy bit and clears NT in the new state (no return expected). IRET-NT
    /// clears NT and the old (current) busy bit before loading the
    /// linked task.
    /// </para>
    /// </remarks>
    internal static class TaskSwitch
    {
        // A descriptor in the GDT or an LDT is eight bytes.
        private const int DescriptorSize = 8;

        // 32-bit TSS layout offsets (Intel SDM Vol 3A §7.2.1).
        private const uint TssOffPrevLink = 0x00;
        private const uint TssOffEsp0     = 0x04;
        private const uint TssOffSs0      = 0x08;
        private const uint TssOffCr3      = 0x1C;
        private const uint TssOffEip      = 0x20;
        private const uint TssOffEflags   = 0x24;
        private const uint TssOffEax      = 0x28;
        private const uint TssOffEs       = 0x48;
        private const uint TssOffCs       = 0x4C;
        private const uint TssOffSs       = 0x50;
        private const uint TssOffDs       = 0x54;
        private const uint TssOffFs       = 0x58;
        private const uint TssOffGs       = 0x5C;
        private const uint TssOffLdtr     = 0x60;

        // 16-bit (80286) TSS layout: 80286 Programmer's Reference Manual (1987), Figure 8-1
        // (286prm.txt lines 6700-6775). Back link 0, SP0/SS0 2/4, SP1/SS1 6/8, SP2/SS2 10/12,
        // then the dynamic part: IP 14, FLAGS 16, AX CX DX BX SP BP SI DI 18-32, ES CS SS DS
        // 34-40, and the LDT selector 42. The limit "must be at least 002BH (43)" (line 6825).
        private const uint Tss16OffIp     = 0x0E;
        private const uint Tss16OffFlags  = 0x10;
        private const uint Tss16OffAx     = 0x12;
        private const uint Tss16OffEs     = 0x22;
        private const uint Tss16OffCs     = 0x24;
        private const uint Tss16OffSs     = 0x26;
        private const uint Tss16OffDs     = 0x28;
        private const uint Tss16OffLdtr   = 0x2A;
        private const uint Tss16MinLimit  = 0x2B;
        private const uint Tss32MinLimit  = 0x67;
        private const uint EflagsVmBit    = 0x00020000;
        // What the upper halves of EAX-EDI read after loading a 16-bit TSS. Intel says only
        // that they are "modified" (see LoadRegistersFromTss16); FFFF is NOT measured.
        private const uint Tss16UpperHalf = 0xFFFF0000u;

        // The way a task switch was asked for. The busy bit, the NT flag and the back link are handled per way
        // (386 DX manual of 1990, Table 7-2, page 7-11), and so is the fault for a TSS selector that cannot be
        // used (VectorForUnusableTssSelector).
        private enum SwitchWay : byte
        {
            Jump,       // far JMP to a TSS or through a task gate
            Call,       // far CALL to a TSS or through a task gate
            Interrupt,  // INT n, an exception or an interrupt through a task gate in the IDT
            Return,     // IRET with NT set: back to the task in the back link
        }

        /// <summary>
        /// Attempt to dispatch a far CALL or far JMP as a task
        /// switch. Returns <c>true</c> if the selector named either
        /// a TSS descriptor (type 0x9 / 0xB) or a task gate
        /// (type 0x5); returns <c>false</c> if it named anything
        /// else (caller falls through to its regular code-segment
        /// load).
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="selector">Selector from the far transfer operand.</param>
        /// <param name="isCall">True for CALL (sets EFLAGS.NT + back-link); false for JMP (clears old busy bit, no back-link).</param>
        /// <param name="callerCs">Caller's CS at the moment of the transfer (saved into old TSS).</param>
        /// <param name="callerEip">Return EIP saved into old TSS.</param>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TryDispatchFar(ref CpuState8086 cpu, ushort selector, bool isCall, ushort callerCs, uint callerEip)
        {
            if ((cpu.CR0 & 0x1u) == 0) return false;
            // Virtual-8086 mode: the segment value is not a selector; CS loads the
            // real-mode way (80386 PRM section 15.1.2). Until 2026-11-09 only CR0.PE was
            // tested here, so a far JMP or CALL in DOS under Windows 3.11 enhanced mode
            // looked the segment up as a descriptor and faulted (tests V86FarTransferTests).
            if (cpu.Vm) return false;
            if ((selector & 0xFFFCu) == 0) return false;

            System.Span<byte> raw = stackalloc byte[DescriptorSize];
            if (!ReadDescriptorBytes(ref cpu, selector, raw, out uint descAddr, out byte access5))
            {
                return false;
            }

            // System descriptor (S=0). Distinguish TSS vs task gate.
            if ((access5 & 0x10) != 0) return false;
            byte type = (byte)(access5 & 0x0F);
            bool isTss = IsTssType(ref cpu, type);
            if (!isTss && type != 0x5) return false;

            // Who may switch. The descriptor the program names - the TSS, or the task gate - must not be more
            // privileged than the program and than the selector it uses: "The DPL of the TSS descriptor and the
            // task gate must be greater than or equal to both the CPL and the RPL of the gate selector" (Intel
            // 386 DX Programmer's Reference Manual, 1990, section 7.5, step 1, page 7-9). Behind a task gate the
            // DPL of the TSS is not looked at (section 7.4, page 7-7), so the check is made once, here.
            // The fault is #GP with the selector the program used: JMP page 17-89 ("Gate descriptor DPL must be
            // >= CPL ELSE #GP(gate selector)", "TSS DPL must be >= CPL ELSE #GP(TSS selector)", and the same for
            // the RPL), and for the 80286 its manual of 1987 (210498-005), pages B-25 (CALL) and B-57, B-58 (JMP).
            // The CALL page of the 386 manual (17-44) prints #TS for these two checks. That does not fit the
            // manual's own Table 9-5, which lists what makes #TS (a new TSS that is not valid, no privilege rule),
            // nor section 9.8.13, which puts "Violating privilege rules" under #GP. #GP is used for CALL too; it
            // is not measured on a real 386. The fault is on the instruction, so its address is the one saved.
            // Until this check was written a program at level 3 could switch to any task.
            int descriptorDpl = (access5 >> 5) & 0x3;
            int rpl = selector & 0x3;
            int cpl = Instructions.Instructions.CurrentCpl(ref cpu);
            if (descriptorDpl < cpl || descriptorDpl < rpl)
            {
                RaiseNoRightToSwitch(ref cpu, selector, descriptorDpl, cpl, rpl);
                return true;
            }

            // Direct TSS reference: a 32-bit TSS (9 available, B busy) or a 16-bit one (1, 3).
            if (isTss)
            {
                SwitchToTss(ref cpu, selector, isCall ? SwitchWay.Call : SwitchWay.Jump, onInstruction: true, external: false, callerCs, callerEip);
                return true;
            }
            // A task gate must be marked present: "Task Gate must be present ELSE #NP(gate selector)" (386 DX
            // manual of 1990, JMP page 17-89 and CALL page 17-44, under TASK-GATE, after the two privilege
            // lines; 80286 manual of 1987, "Task Gate must be PRESENT else #NP (gate selector)", pages B-25 and
            // B-57). Section 9.9.11 (page 9-17) names "a gate descriptor which is marked segment-not-present" as
            // a cause of this fault. It is a fault on the instruction. Until this check was written a task gate
            // with its present bit clear switched tasks.
            if ((access5 & 0x80) == 0)
            {
                RaiseGateNotPresent(ref cpu, selector);
                return true;
            }
            // Task gate — read embedded TSS selector at bytes 2..3 and dispatch.
            {
                byte gateB2 = SystemMemory.ReadByte(ref cpu, descAddr + 2u);
                byte gateB3 = SystemMemory.ReadByte(ref cpu, descAddr + 3u);
                ushort tssSel = (ushort)(gateB2 | (gateB3 << 8));
                SwitchToTss(ref cpu, tssSel, isCall ? SwitchWay.Call : SwitchWay.Jump, onInstruction: true, external: false, callerCs, callerEip);
                return true;
            }
        }

        // The refusal of TryDispatchFar, kept out of it: the text of the log line is only built when it happens.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseNoRightToSwitch(ref CpuState8086 cpu, ushort selector, int descriptorDpl, int cpl, int rpl)
        {
            Logger.Log(
                $"[8086] TaskSwitch: selector {selector:X4} has DPL {descriptorDpl}, below CPL {cpl} or RPL {rpl} — #GP",
                Logger.LogLevel.CPU);
            Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                Instructions.Instructions.VectorGeneralProtection,
                errorCode: (ushort)(selector & 0xFFFC));
        }

        // The other refusal of TryDispatchFar, kept out of it for the same reason.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseGateNotPresent(ref CpuState8086 cpu, ushort selector)
        {
            Logger.Log(
                $"[8086] TaskSwitch: task gate {selector:X4} is not present — #NP",
                Logger.LogLevel.CPU);
            Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                Instructions.Instructions.VectorSegmentNotPresent,
                errorCode: (ushort)(selector & 0xFFFC));
        }

        /// <summary>
        /// Dispatch an INT through an IDT task gate (gate type 0x5).
        /// Called from <c>RaiseProtectedInterruptInternal</c> when
        /// the IDT slot's gate type field is 0x5.
        /// </summary>
        /// <param name="cpu">The CPU state.</param>
        /// <param name="gateTssSelector">The TSS selector held in the task gate.</param>
        /// <param name="errorCode">The exception's error code, pushed when <paramref name="hasErrorCode"/> is set.</param>
        /// <param name="hasErrorCode">True when the exception carries an error code.</param>
        /// <param name="isSoftwareInt">
        /// True for INT n, INT 3 and INTO. A fault found before the switch is then a fault on that instruction and
        /// the saved address is the instruction's. For an exception the address was set by whoever raised it, and
        /// an interrupt from outside arrives between two instructions; neither is moved.
        /// </param>
        /// <param name="isExternal">
        /// True for NMI and an interrupt request. A fault that the task switch itself finds then has the EXT bit
        /// (bit 0) set in its error code: "The processor sets the EXT bit if an event external to the program
        /// caused the exception" (Intel 386 DX Programmer's Reference Manual, 1990, section 9.8, page 9-12), and
        /// for the invalid-TSS fault "e.g., if an external interrupt using a task gate attempted a task switch to
        /// an invalid TSS" (section 9.9.10, page 9-17).
        /// </param>
        /// <remarks>
        /// "Some exceptions return an error code. If the task switch is caused by one of these,
        /// the processor pushes the code onto the stack corresponding to the privilege level of
        /// the interrupt handler" (i486 PRM 1992, section 9.7, 486prm.txt lines 10472-10474; INT
        /// pseudocode, TASK-GATE, lines 29161-29173: the push comes after SWITCH-TASKS, so it
        /// goes onto the new task's stack). Into a 32-bit task it is a doubleword: "The error
        /// code is pushed on the stack as a doubleword" (section 9.8, line 10514). Into a 16-bit
        /// (80286) task the i486 PRM does not give the width; a word is pushed, the only width
        /// the 80286 has (NOT verified on a real 486). Until 2026-11-10 the code was not pushed.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DispatchIdtTaskGate(ref CpuState8086 cpu, ushort gateTssSelector, ushort errorCode, bool hasErrorCode, bool isSoftwareInt, bool isExternal)
        {
            // Through a task gate in the IDT the new task is always nested: back link written, NT set.
            bool switched = SwitchToTss(ref cpu, gateTssSelector, SwitchWay.Interrupt, onInstruction: isSoftwareInt,
                external: isExternal, callerCs: cpu.CS, callerEip: cpu.EIP);
            if (!switched || !hasErrorCode)
            {
                return;
            }
            if ((cpu.TrAccess & 0x8) != 0)
            {
                Instructions.Instructions.PushDword(ref cpu, errorCode);
            }
            else
            {
                Instructions.Instructions.PushWord(ref cpu, errorCode);
            }
        }

        /// <summary>
        /// IRET when EFLAGS.NT=1: task return. Reads the prev-link
        /// selector from the CURRENT TSS+0 and switches to that task,
        /// which must be busy. The current task's busy bit and
        /// EFLAGS.NT are cleared; the linked task's busy bit and NT
        /// are not set (it is the outer task we're returning to).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void TaskReturn(ref CpuState8086 cpu)
        {
            if (cpu.TrBase == 0 && cpu.TrLimit == 0)
            {
                Logger.Log(
                    "[8086] IRET-NT: no TR loaded; cannot perform task return",
                    Logger.LogLevel.CPU);
                return;
            }

            // Read prev-link selector from current TSS.
            byte b0 = SystemMemory.ReadByte(ref cpu, cpu.TrBase + TssOffPrevLink);
            byte b1 = SystemMemory.ReadByte(ref cpu, cpu.TrBase + TssOffPrevLink + 1u);
            ushort prevSel = (ushort)(b0 | (b1 << 8));

            // Switch to the linked task. SwitchToTss checks that it is busy, clears the busy bit and the NT flag
            // of the task that is left, and does not set the busy bit or NT of the task returned to.
            SwitchToTss(ref cpu, prevSel, SwitchWay.Return, onInstruction: true, external: false,
                callerCs: cpu.CS, callerEip: cpu.EIP);
        }

        // ── Core switch ─────────────────────────────────────────────────

        // The fault for a TSS selector that cannot be used: its local bit is set, its index is past the end of the
        // GDT, or the descriptor it names is not a TSS. "TSS descriptors only may reside in the GDT. An attempt to
        // access a TSS using a selector with a set TI bit (which indicates the current LDT) generates an
        // exception" (386 DX manual of 1990, section 7.2, page 7-4); which exception is printed on the page of
        // each instruction, as three lines: "Must specify global in the local/global bit", "Index must be within
        // GDT limits" and a check of the descriptor's type.
        //  - JMP (page 17-89): #GP(TSS selector).
        //  - INT, and an exception or interrupt through a task gate (page 17-76): #TS(TSS selector).
        //  - IRET with NT set (page 17-79): #TS(new TSS selector).
        //  - CALL (page 17-44): the page prints #TS(TSS selector). #GP is raised here, the same as for the
        //    privilege check of CALL in TryDispatchFar, whose comment gives the places in the manual that speak
        //    for #GP and against the CALL page. The two stay the same until the owner decides; this line is the
        //    one to change for these three checks. NOT measured on a real 386.
        //  - 80286 (manual of 1987, 210498-005): #GP (TSS selector) for CALL (page B-25), JMP (page B-57) and INT
        //    (page B-49); #TS (new TSS selector) for IRET (page B-51).
        // Until this was written the local bit was not looked at (the descriptor was read from the LDT and the
        // task was switched), and the other two cases raised #GP for every way.
        private static byte VectorForUnusableTssSelector(ref CpuState8086 cpu, SwitchWay way)
        {
            if (way == SwitchWay.Return
                || (way == SwitchWay.Interrupt && cpu.Level >= (byte)CpuLevel.Intel80386))
            {
                return Instructions.Instructions.VectorInvalidTss;
            }
            return Instructions.Instructions.VectorGeneralProtection;
        }

        // Whether the type field (bits 3-0 of the access byte) of a system descriptor is a TSS for this processor:
        // 1 (available) and 3 (busy) are the 16-bit TSS, on every processor with protected mode; 9 and B are the
        // 32-bit TSS, which only the 80386 and later know. "The 80386 uses more descriptor types than the 80286.
        // Numeric values of 8-15 in bits 3-0 of the access byte for control descriptors will cause a protection
        // exception on the 80286" (80286 and 80287 Programmer's Reference Manual, 1987, 210498-005, Appendix D,
        // item 4, page D-1; Figure 6-4, page 6-6: "9-F = RESERVED BY INTEL"). The exception is the one each
        // caller raises for a descriptor that is not a TSS. Until this was written an 80286 took types 9 and B
        // for a TSS and switched to it. The same rule for the gates is at CallGate.TryDispatch and at the gate
        // type check of RaiseProtectedInterruptInternal.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsTssType(ref CpuState8086 cpu, byte type)
        {
            if (type == 0x1 || type == 0x3)
            {
                return true;
            }
            return (type == 0x9 || type == 0xB) && cpu.Level >= (byte)CpuLevel.Intel80386;
        }

        // Raises a fault found by a check that is made before the old task's state is saved. Such a fault is
        // taken in the old task: "Any errors up to this point occur in the context of the current task ... This
        // lets the return address for the exception handler point to the error-generating instruction" (386 DX
        // manual of 1990, section 7.5, step 2, page 7-9). onInstruction is false for an exception and for an
        // interrupt from outside, whose saved address is not an instruction of its own (see DispatchIdtTaskGate).
        // The error code is the selector of the new TSS with its local bit, and with the EXT bit (bit 0) when an
        // interrupt from outside asked for the switch (section 9.8, page 9-12; see DispatchIdtTaskGate). Until
        // the EXT bit was added here the error code never had it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseBeforeSwitch(ref CpuState8086 cpu, byte vector, ushort newTssSelector, bool onInstruction, bool external, string why)
        {
            Logger.Log(
                $"[8086] TaskSwitch: new TSS selector {newTssSelector:X4} {why} — fault {vector}",
                Logger.LogLevel.CPU);
            ushort errorCode = (ushort)((newTssSelector & 0xFFFC) | (external ? 0x1 : 0x0));
            if (onInstruction)
            {
                Instructions.Instructions.RaiseFaultOnInstruction(ref cpu, vector, errorCode);
            }
            else
            {
                Instructions.Instructions.RaiseFault(ref cpu, vector, errorCode, hasErrorCode: true);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SwitchToTss(
            ref CpuState8086 cpu,
            ushort newTssSelector,
            SwitchWay way,
            bool onInstruction,
            bool external,
            ushort callerCs,
            uint callerEip)
        {
            // CALL and the interrupts nest the new task in the old one; JMP and IRET do not (Table 7-2).
            bool isCall = way == SwitchWay.Call || way == SwitchWay.Interrupt;
            bool forTaskReturn = way == SwitchWay.Return;

            // The selector must name a descriptor in the GDT (see VectorForUnusableTssSelector).
            System.Span<byte> newRaw = stackalloc byte[DescriptorSize];
            if ((newTssSelector & 0x4u) != 0
                || !ReadDescriptorBytes(ref cpu, newTssSelector, newRaw, out uint newDescAddr, out byte newAccess))
            {
                RaiseBeforeSwitch(ref cpu, VectorForUnusableTssSelector(ref cpu, way), newTssSelector, onInstruction, external,
                    "is local, null or past the end of the GDT");
                return false;
            }

            byte newType = (byte)(newAccess & 0x0F);
            // A TSS: 32-bit (type 9 available, B busy) or 16-bit (1 available, 3 busy; i486 PRM
            // 1992, 486prm.txt lines 7521-7525). Until 2026-11-10 a 16-bit TSS raised #GP here.
            bool new32 = (newType & 0x8) != 0;
            // Bit 4 of the access byte is clear in a system descriptor. It is looked at first: the type field of
            // a code or data segment has other meanings, and a writable data segment that was loaded once (type
            // 3: writable, accessed) has the same four bits as a busy 16-bit TSS. Until this was checked a task
            // gate that named such a data segment switched to it as if it were a TSS.
            if ((newAccess & 0x10) != 0 || !IsTssType(ref cpu, newType))
            {
                RaiseBeforeSwitch(ref cpu, VectorForUnusableTssSelector(ref cpu, way), newTssSelector, onInstruction, external,
                    "does not name a TSS");
                return false;
            }

            // The TSS must be marked present: "TSS descriptor is present in memory", NP, error code "New Task's
            // TSS" (386 DX manual of 1990, Table 7-1, step 1, page 7-10; 80286 manual of 1987, Table 8-1, page
            // 8-6). Like every check before the state is saved it is a fault in the old task, on the instruction
            // (see RaiseBeforeSwitch). Until this was changed this fault, and the limit fault below, saved the address of
            // the instruction AFTER the JMP, CALL or INT n, so a handler that made the TSS present and returned
            // skipped the switch.
            if ((newAccess & 0x80) == 0)
            {
                RaiseBeforeSwitch(ref cpu, Instructions.Instructions.VectorSegmentNotPresent, newTssSelector, onInstruction, external,
                    "names a TSS that is not present");
                return false;
            }

            // The busy bit (bit 1 of the type). "Busy bit of new task": for a jump and for a CALL instruction or
            // interrupt "Must have been clear before", for an IRET instruction "Must be set" (386 DX manual of
            // 1990, Table 7-2, page 7-11).
            //  - Busy when it must be clear is #GP with the TSS selector, for every way: "When switching to a
            //    task, the processor generates a general-protection exception if the Busy bit of the new task
            //    already is set" (section 7.6.1, page 7-12); Table 7-1, step 2 (page 7-10); "Switching to a busy
            //    task" in section 9.9.13 (page 9-19); JMP page 17-89. 80286 manual of 1987: Table 8-1, "Incoming
            //    TSS is idle", GP (page 8-6). The CALL page (17-44, for a task gate) and the INT page (17-76)
            //    print #TS for this check; the three places above are followed. NOT measured on a real 386.
            //    Until this was written only CALL and the interrupts were checked, and a far JMP to a busy TSS,
            //    also to the running task itself, switched.
            //  - Clear when it must be set is #TS: "New TSS must be busy, else #TS(new TSS selector)" (IRET,
            //    TASK-RETURN, page 17-79; 80286 manual, page B-51). Until this was written IRET returned to a
            //    task that was not busy.
            // The pages of the instructions print this check before the present check, Table 7-1 and the 80286's
            // Table 8-1 after it. The order of the tables is kept; which one a real processor has is not known.
            bool newBusy = (newType & 0x2) != 0;
            if (forTaskReturn)
            {
                if (!newBusy)
                {
                    RaiseBeforeSwitch(ref cpu, Instructions.Instructions.VectorInvalidTss, newTssSelector, onInstruction, external,
                        "is not busy, and IRET returns to a busy task only");
                    return false;
                }
            }
            else if (newBusy)
            {
                RaiseBeforeSwitch(ref cpu, Instructions.Instructions.VectorGeneralProtection, newTssSelector, onInstruction, external,
                    "is busy");
                return false;
            }

            // Extract new TSS base + limit (newRaw is the 8-byte
            // descriptor blob; we already parsed it via the helper).
            SegmentDescriptor newDesc = SegmentDescriptor.Parse(newRaw);
            uint newTssBase = newDesc.Base;
            uint newTssLimit = newDesc.Limit;
            uint minLimit = new32 ? Tss32MinLimit : Tss16MinLimit;
            // "TSS segment limit greater than or equal to 103", TS, error code "New Task's TSS" (Table 7-1, step 3);
            // "Limit of incoming TSS greater than 43" on the 80286 (its Table 8-1). It is the last check made in
            // the old task: "Check that the TSS descriptor of the new task is marked present and has a valid
            // limit (greater than or equal to 67H). Any errors up to this point occur in the context of the
            // current task" (section 7.5, step 2, page 7-9).
            if (newTssLimit < minLimit)
            {
                RaiseBeforeSwitch(ref cpu, Instructions.Instructions.VectorInvalidTss, newTssSelector, onInstruction, external,
                    "names a TSS whose limit is too small");
                return false;
            }

            uint oldTssBase = cpu.TrBase;
            ushort oldTrSelector = cpu.TrSelector;

            // IRET leaves the old task for good: its busy bit and its NT flag are cleared (Table 7-2, column
            // IRET: "Busy bit of old task: Bit is cleared", "NT flag of old task: Flag is cleared"). NT is cleared
            // before the state is saved, so the flags in the old TSS have NT clear. This is done here, after
            // every check that can refuse the switch: "Mark the task just abandoned as NOT BUSY" stands after
            // SWITCH-TASKS on the IRET page (17-79), and a fault before it leaves the task as it was. Until this
            // was moved here TaskReturn cleared both before the checks.
            if (forTaskReturn)
            {
                ClearBusyBit(ref cpu, oldTrSelector);
                cpu.Nt = false;
            }

            // SAVE the current task's state to the OLD TSS (only if
            // TR is loaded — first task switch from a fresh CPU has
            // no outgoing state to preserve).
            if (oldTssBase != 0 || cpu.TrLimit != 0)
            {
                // The outgoing task's state goes into its own TSS, in that TSS's format.
                if ((cpu.TrAccess & 0x8) != 0)
                {
                    SaveStateToTss(ref cpu, oldTssBase, callerCs, callerEip);
                }
                else
                {
                    SaveStateToTss16(ref cpu, oldTssBase, callerCs, callerEip);
                }
            }

            // JMP-flavoured switch clears the OLD task's busy bit
            // (the outgoing task is no longer running and no return
            // is expected). CALL/INT keeps it set (we'll come back).
            // For IRET (task return) the old busy bit was cleared above.
            if (!isCall && !forTaskReturn)
            {
                ClearBusyBit(ref cpu, oldTrSelector);
            }

            // Set the NEW TSS descriptor's busy bit unless this is
            // a task-return (the link target is already busy).
            if (!forTaskReturn)
            {
                SetBusyBit(ref cpu, newDescAddr);
            }

            // From here on the switch is made, and a fault belongs to the new task: "Load the new task's state
            // from its TSS and continue execution ... Any errors detected in this step occur in the context of
            // the new task. To an exception handler, the first instruction of the new task appears not to have
            // executed" (section 7.5, step 5, page 7-9).
            // First everything the TSS holds is put into the registers, the segment selectors as plain numbers.
            // CR3 changes first, so the rest of the TSS is read through the new task's page tables.
            NewTaskSelectors selectors;
            if (new32)
            {
                LoadRegistersFromTss(ref cpu, newTssBase, out selectors);
            }
            else
            {
                LoadRegistersFromTss16(ref cpu, newTssBase, out selectors);
            }

            // TR names the new task, its back link and NT are set, and CR0.TS is set, BEFORE the selectors are
            // checked: "Once the existence of the new TSS is verified, the task switch is considered complete;
            // i.e., the TR register is loaded with a selector for the new TSS and, if the switch is due to a
            // CALL or interrupt, the Link field of the new TSS references the old TSS. Any errors discovered by
            // the processor after this point are handled in the context of the new task" (section 9.9.10, page
            // 9-17). A fault from the checks below so finds the new task's TSS in TR, which is where the
            // processor looks for the handler's stack. Until this order was made, TR and the back link were
            // written after the segment registers were loaded.
            cpu.TrSelector = (ushort)(newTssSelector & 0xFFFC);
            cpu.TrBase = newTssBase;
            cpu.TrLimit = newTssLimit;
            cpu.TrAccess = (ushort)(newAccess | 0x02);   // mark busy in the shadow too

            // CALL/INT entry: write old TR selector into the new
            // TSS's Prev-Task-Link slot and set EFLAGS.NT so a
            // future IRET in the new task knows to do a task return.
            if (isCall)
            {
                SystemMemory.WriteByte(ref cpu, newTssBase + TssOffPrevLink, (byte)oldTrSelector);
                SystemMemory.WriteByte(ref cpu, newTssBase + TssOffPrevLink + 1u, (byte)(oldTrSelector >> 8));
                // Set the typed NT field so a
                // future IRET in the new task takes the task-return path.
                cpu.Nt = true;
            }
            // A jump: the new task runs with NT clear, whatever the flags in its TSS hold. Each processor of the
            // package follows its own manual, and all three print the same for the NT flag of the new task
            // under the jump:
            //  - 80286: "NT bit in incoming task flag word: Cleared" (80286 and 80287 Programmer's Reference
            //    Manual, 1987, 210498-005, Table 8-2, page 8-7).
            //  - 80386: "NT flag of new task: Flag is cleared." (386 DX manual of 1990, Table 7-2, page 7-11; the
            //    80386 manual of 1986 has "NT bit of incoming task: Cleared" in its Table 7-2).
            //  - 80486: "NT flag of new task: Flag is cleared." (i486 Processor Programmer's Reference Manual,
            //    1990, Table 7-2, page 7-12).
            // Intel's manuals for later processors print "No change" in this cell: the Pentium Processor Family
            // Developer's Manual, Volume 3, 1995 (241430-004, Table 13-2), and the Intel Architecture manual of
            // 1997 (243192-001, Table 6-2, page 6-15). The package has no Pentium; a processor type added later
            // follows its own manual here. Until this was written the flag was left as the new TSS had it. NOT
            // measured on a real processor. IRET is the other way round: "No change", the flag is the one the
            // new TSS holds, and nothing is done for it here.
            else if (way == SwitchWay.Jump)
            {
                cpu.Nt = false;
            }

            // CR0.TS is set on every task switch (Intel SDM Vol 3A
            // §7.3) so the next FPU instruction faults if the FPU
            // state belongs to a different task — lazy-save support.
            cpu.CR0 |= 0x8u;

            // Now the selectors are checked and their descriptors loaded. False when a check raised a fault: the
            // processor is then in that fault's handler, in the new task.
            return LoadSegmentsOfNewTask(ref cpu, in selectors, external);
        }

        // The LDT selector and the six segment selectors as they stand in the new TSS.
        private struct NewTaskSelectors
        {
            public ushort Ldt;
            public ushort Es;
            public ushort Cs;
            public ushort Ss;
            public ushort Ds;
            public ushort Fs;
            public ushort Gs;
        }

        // The checks on the state loaded from the new TSS, and the loading of the descriptors that pass.
        //
        // What is checked, 80386 and later: Intel 386 DX Programmer's Reference Manual (1990), Table 7-1 (page
        // 7-10), steps 5 to 17, with note 2 ("A selector is valid if it is in the compatible type of table ...,
        // occupies an address within the table's segment limit, and refers to a compatible type of descriptor")
        // and Table 9-4 (page 9-17), which adds "Stack segment is not writable" and "Code segment is not
        // executable". 80286: 80286 and 80287 Programmer's Reference Manual (1987, 210498-005), Table 8-1 (page
        // 8-6), tests 4 to 16. The fault of each check is given at the check; where the two processors differ
        // the 80286's is named second.
        //
        // The order. "During a task switch, the processor first loads all the segment registers, then checks
        // their contents for validity" (section 9.9.11, page 9-18), so the selectors go into the registers first
        // and stay there when a check fails: "the remaining segment registers have not been checked and
        // therefore may not be usable for referencing memory". The registers are then checked in the order LDT,
        // CS, SS, DS, ES, FS, GS, which is the order of the 80286's table. The 386's table mixes them (its step 6,
        // the DPL of the code segment, stands before step 11, which finds the code segment) and cannot be
        // followed line by line; Intel's manual of 1997 (243192-001, page 6-13) says of the same table "The exact
        // order is model specific". Which fault a real 386 raises first when two things are wrong is not known.
        //
        // The fault is taken in the new task: EIP already holds the new task's entry point and is not moved, so
        // the saved address is "the first instruction of the new task" (section 9.9.12, page 9-18, said there of
        // the stack fault; section 7.5 step 5 for all of them). The error code is the selector that failed.
        //
        // Until this was written the selectors were loaded one after the other with SegmentLoader.Load, which
        // checks the bounds of the table only; its #GP was raised in the middle, and the routine then went on
        // loading the other registers and the stack pointer over the state of the handler it had just entered.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LoadSegmentsOfNewTask(ref CpuState8086 cpu, in NewTaskSelectors sel, bool external)
        {
            bool is386 = cpu.Level >= (byte)CpuLevel.Intel80386;
            const byte Ts = Instructions.Instructions.VectorInvalidTss;
            const byte Np = Instructions.Instructions.VectorSegmentNotPresent;
            const byte Ss = Instructions.Instructions.VectorStackFault;
            const byte Gp = Instructions.Instructions.VectorGeneralProtection;

            // The selectors go into the registers before anything is checked. In a protected mode task they have
            // no descriptor behind them yet. In a virtual-8086 task (VM set in the flags just loaded) they are
            // 8086 segment numbers, not selectors; they are loaded the real-mode way and there is nothing to
            // check (80386 PRM section 15.1.2). SegmentLoader.Load does that while VM is set.
            if (cpu.Vm)
            {
                SegmentLoader.Load(ref cpu, 0, sel.Es);
                SegmentLoader.Load(ref cpu, 1, sel.Cs);
                SegmentLoader.Load(ref cpu, 2, sel.Ss);
                SegmentLoader.Load(ref cpu, 3, sel.Ds);
                SegmentLoader.Load(ref cpu, 4, sel.Fs);
                SegmentLoader.Load(ref cpu, 5, sel.Gs);
            }
            else
            {
                SegmentLoader.StoreUnchecked(ref cpu, 0, sel.Es);
                SegmentLoader.StoreUnchecked(ref cpu, 1, sel.Cs);
                SegmentLoader.StoreUnchecked(ref cpu, 2, sel.Ss);
                SegmentLoader.StoreUnchecked(ref cpu, 3, sel.Ds);
                SegmentLoader.StoreUnchecked(ref cpu, 4, sel.Fs);
                SegmentLoader.StoreUnchecked(ref cpu, 5, sel.Gs);
            }

            // The LDT is checked first: the other selectors may point into it. "LDT selector of new task is valid" and
            // "LDT of new task is present in memory", both TS (steps 5 and 10; 80286 tests 4 and 5, Invalid
            // TSS). Valid: in the GDT ("an LDT selector may not be in any table except the GDT"), inside it, and
            // an LDT descriptor (system type 2). Error code: the LDT selector, as Table 9-4 ("LDT segment") and
            // the 80286 table have it; Table 7-1 prints "New Task's TSS" for these two steps.
            // A null LDT selector: the new task has no local table. The LDT register is left as LLDT with a null
            // operand leaves it, "the LDTR is marked invalid. All descriptor references (except by the LAR,
            // VERR, VERW or LSL instructions) cause a #GP fault" (LLDT, page 17-102): base 0 and limit 0, so
            // every selector with the local bit fails the bounds check. That a TSS may hold a null LDT selector
            // is not printed in these words; "The system also may be set up with no LDTs" (section 5.1, page
            // 5-7) and, for the 80286, "Load the LDTR selector from the task's GDT or 0000H (null) if an LDT is
            // not needed" (80286 manual, section 10.4.2, page 10-7) say a task without one exists. Until this
            // was written a task with a null LDT selector kept the base and limit of the old task's LDT and
            // could use the old task's local segments.
            cpu.LdtrSelector = sel.Ldt;
            cpu.LdtrBase = 0;
            cpu.LdtrLimit = 0;
            cpu.LdtrAccess = 0;
            if ((sel.Ldt & 0xFFFCu) != 0)
            {
                if ((sel.Ldt & 0x4u) != 0
                    || !DescriptorReader.TryRead(ref cpu, sel.Ldt, out SegmentDescriptor ldt)
                    || ldt.IsCodeOrData || ldt.Type != 0x2 || !ldt.Present)
                {
                    RaiseInNewTask(ref cpu, external, Ts, sel.Ldt, "LDT");
                    return false;
                }
                cpu.LdtrBase = ldt.Base;
                cpu.LdtrLimit = ldt.Limit;
                cpu.LdtrAccess = ldt.PackAccess();
            }

            if (cpu.Vm)
            {
                return true;
            }

            // "The new task begins executing at the privilege level indicated by the RPL of new contents of the
            // CS register, which are loaded from the TSS" (section 7.5, page 7-10).
            int cpl = sel.Cs & 0x3;

            // CS. "CS selector is valid", TS (step 11; 80286 test 6, Invalid TSS): inside its table and a code
            // segment ("Code segment is not executable", Table 9-4). A null selector names no code segment.
            // "Code segment is present in memory", NP (step 12; test 7). "Code segment DPL matches selector
            // RPL", TS (step 6; test 8); Table 9-4 has it as two lines, "Non-conforming code segment DPL not
            // equal to CPL" and "Conforming code segment DPL greater than CPL".
            if (!DescriptorReader.TryRead(ref cpu, sel.Cs, out SegmentDescriptor cs) || !cs.IsCode)
            {
                RaiseInNewTask(ref cpu, external, Ts, sel.Cs, "CS");
                return false;
            }
            if (!cs.Present)
            {
                RaiseInNewTask(ref cpu, external, Np, sel.Cs, "CS");
                return false;
            }
            if (cs.IsConforming ? cs.Dpl > cpl : cs.Dpl != cpl)
            {
                RaiseInNewTask(ref cpu, external, Ts, sel.Cs, "CS");
                return false;
            }
            SegmentLoader.Load(ref cpu, 1, sel.Cs);
            // The entry point (the EIP from the TSS) is not compared with the limit of this code segment here.
            // The fetch of the new task's first instruction makes that check and raises #GP(0) in the new task,
            // with the entry point as saved address (tests TaskSwitchEntryPointTests). Intel prints the check as
            // the last line of a switch, after SWITCH-TASKS, with two different faults:
            //  - #GP(0): 386 DX manual of 1990, JMP, "Instruction pointer must be within code-segment limit ELSE
            //    #GP(0)" (page 17-89), and the same check in other words for INT (page 17-76) and IRET (page
            //    17-79). 80286 manual of 1987: "IP must be in code segment limit else #GP(0)" for CALL (page
            //    B-25), IRET (page B-51) and JMP (pages B-57, B-58), "IP must be in CS limit else #GP(0)" for INT
            //    (page B-50).
            //  - #TS(0): "IP must be in code segment limit ELSE #TS(0)", on the CALL page of the 386 DX manual
            //    (17-44) only.
            // #GP(0) is raised for every way, CALL too: the owner's decision, the same as for the other checks
            // where the CALL page alone prints #TS (see TryDispatchFar). NOT measured on a real 386.

            // SS. "SS selector is valid", TS (step 7), on the 80286 "Stack segment is valid", SF (test 9).
            // "Stack segment is not writable", TS (Table 9-4), on the 80286 "Stack segment is writable data
            // segment", GP (test 10). "Stack segment is present in memory", SF on both (step 8; test 11).
            // "Stack segment DPL matches CPL", TS (step 9), on the 80286 "Stack segment DPL = CPL", SF (test
            // 12). "Stack segment DPL matches selector RPL", TS (step 13); the 80286 table has no such test.
            if (!DescriptorReader.TryRead(ref cpu, sel.Ss, out SegmentDescriptor ss))
            {
                RaiseInNewTask(ref cpu, external, is386 ? Ts : Ss, sel.Ss, "SS");
                return false;
            }
            if (!ss.Writable)
            {
                RaiseInNewTask(ref cpu, external, is386 ? Ts : Gp, sel.Ss, "SS");
                return false;
            }
            if (!ss.Present)
            {
                RaiseInNewTask(ref cpu, external, Ss, sel.Ss, "SS");
                return false;
            }
            if (ss.Dpl != cpl)
            {
                RaiseInNewTask(ref cpu, external, is386 ? Ts : Ss, sel.Ss, "SS");
                return false;
            }
            if (is386 && ss.Dpl != (sel.Ss & 0x3))
            {
                RaiseInNewTask(ref cpu, external, Ts, sel.Ss, "SS");
                return false;
            }
            SegmentLoader.Load(ref cpu, 2, sel.Ss);

            // DS, ES, FS and GS, in the order the table names them. A 16-bit TSS has no FS and GS; they hold
            // the null selector (see LoadRegistersFromTss16).
            return LoadDataSegmentOfNewTask(ref cpu, 3, sel.Ds, cpl, is386, external)
                && LoadDataSegmentOfNewTask(ref cpu, 0, sel.Es, cpl, is386, external)
                && LoadDataSegmentOfNewTask(ref cpu, 4, sel.Fs, cpl, is386, external)
                && LoadDataSegmentOfNewTask(ref cpu, 5, sel.Gs, cpl, is386, external);
        }

        // One of DS, ES, FS and GS of the new task. "DS, ES, FS, and GS selectors are valid", TS (step 14);
        // "... segments are readable", TS (15); "... are present in memory", NP (16); "... segment DPL greater
        // than or equal to CPL (unless these are conforming segments)", TS (17). On the 80286 (tests 13 to 16,
        // for DS and ES) the three that are TS here are GP. A null selector is allowed in these registers and is
        // not checked: "The processor does not generate an exception when a segment register (other than the CS
        // or SS registers) is loaded with a null selector" (section 5.2.2, page 5-11).
        private static bool LoadDataSegmentOfNewTask(ref CpuState8086 cpu, int segIndex, ushort selector, int cpl, bool is386, bool external)
        {
            if ((selector & 0xFFFCu) != 0)
            {
                byte notUsable = is386 ? Instructions.Instructions.VectorInvalidTss : Instructions.Instructions.VectorGeneralProtection;
                if (!DescriptorReader.TryRead(ref cpu, selector, out SegmentDescriptor d) || !d.IsCodeOrData || !d.Readable)
                {
                    RaiseInNewTask(ref cpu, external, notUsable, selector, "data segment");
                    return false;
                }
                if (!d.Present)
                {
                    RaiseInNewTask(ref cpu, external, Instructions.Instructions.VectorSegmentNotPresent, selector, "data segment");
                    return false;
                }
                if (!d.IsConforming && d.Dpl < cpl)
                {
                    RaiseInNewTask(ref cpu, external, notUsable, selector, "data segment");
                    return false;
                }
            }
            SegmentLoader.Load(ref cpu, segIndex, selector);
            return true;
        }

        // Raises a fault of the checks on the loaded state. It is taken in the new task with the new task's
        // entry point as saved address, so EIP is not moved. The error code is the selector that failed, with
        // its local bit, and with the EXT bit when an interrupt from outside asked for the switch.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseInNewTask(ref CpuState8086 cpu, bool external, byte vector, ushort selector, string what)
        {
            Logger.Log(
                $"[8086] TaskSwitch: {what} selector {selector:X4} of the new task cannot be used — fault {vector}",
                Logger.LogLevel.CPU);
            Instructions.Instructions.RaiseFault(ref cpu, vector, (ushort)((selector & 0xFFFC) | (external ? 0x1 : 0x0)), hasErrorCode: true);
        }

        // ── Save / Load helpers ─────────────────────────────────────────

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SaveStateToTss(ref CpuState8086 cpu, uint tssBase, ushort callerCs, uint callerEip)
        {
            WriteDword(ref cpu, tssBase + TssOffEip, callerEip);
            // Derive the saved EFLAGS image from
            // the live flag fields (PackEFlags).
            WriteDword(ref cpu, tssBase + TssOffEflags, RetroCore.CPU.Intelx86.FlagCompute.PackEFlags(ref cpu));
            WriteDword(ref cpu, tssBase + TssOffEax + 0,  cpu.EAX);
            WriteDword(ref cpu, tssBase + TssOffEax + 4,  cpu.ECX);
            WriteDword(ref cpu, tssBase + TssOffEax + 8,  cpu.EDX);
            WriteDword(ref cpu, tssBase + TssOffEax + 12, cpu.EBX);
            WriteDword(ref cpu, tssBase + TssOffEax + 16, cpu.ESP);
            WriteDword(ref cpu, tssBase + TssOffEax + 20, cpu.EBP);
            WriteDword(ref cpu, tssBase + TssOffEax + 24, cpu.ESI);
            WriteDword(ref cpu, tssBase + TssOffEax + 28, cpu.EDI);
            // The segment registers of the running task as they are: "The processor registers are copied into the
            // current TSS (the EAX, ECX, EDX, EBX, ESP, EBP, ESI, EDI, ES, CS, SS, DS, FS, GS, and EFLAGS
            // registers)" (386 DX manual of 1990, section 7.5, step 3, page 7-9). Only CS comes from the caller,
            // together with the EIP it belongs to.
            WriteWord(ref cpu, tssBase + TssOffEs, cpu.ES);
            WriteWord(ref cpu, tssBase + TssOffCs, callerCs);
            WriteWord(ref cpu, tssBase + TssOffSs, cpu.SS);
            WriteWord(ref cpu, tssBase + TssOffDs, cpu.DS);
            WriteWord(ref cpu, tssBase + TssOffFs, cpu.FS);
            WriteWord(ref cpu, tssBase + TssOffGs, cpu.GS);
            // The LDT selector, CR3, the stacks of levels 0 to 2 and the word with the T bit and the I/O map base
            // are NOT written: "Static fields the processor reads, but does not change. These fields are set up
            // when a task is created" (section 7.1, page 7-2, which lists the LDT selector first), and of LLDT
            // "The LDT field in the task state segment does not change" (page 17-102). Until this was changed
            // the LDT register's selector was written into the LDT field here, so a task whose system had
            // loaded another LDT with LLDT came back with that LDT. The back link is written by the loading
            // side, for CALL and the interrupts.
        }

        // The dynamic part of a 16-bit TSS: IP, FLAGS, the eight word registers and ES, CS, SS,
        // DS (80286 PRM, Figure 8-1). The LDT selector and the initial stacks are static and
        // are not written.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SaveStateToTss16(ref CpuState8086 cpu, uint tssBase, ushort callerCs, uint callerEip)
        {
            WriteWord(ref cpu, tssBase + Tss16OffIp, (ushort)callerEip);
            WriteWord(ref cpu, tssBase + Tss16OffFlags, (ushort)RetroCore.CPU.Intelx86.FlagCompute.PackEFlags(ref cpu));
            WriteWord(ref cpu, tssBase + Tss16OffAx + 0,  (ushort)cpu.EAX);
            WriteWord(ref cpu, tssBase + Tss16OffAx + 2,  (ushort)cpu.ECX);
            WriteWord(ref cpu, tssBase + Tss16OffAx + 4,  (ushort)cpu.EDX);
            WriteWord(ref cpu, tssBase + Tss16OffAx + 6,  (ushort)cpu.EBX);
            WriteWord(ref cpu, tssBase + Tss16OffAx + 8,  (ushort)cpu.ESP);
            WriteWord(ref cpu, tssBase + Tss16OffAx + 10, (ushort)cpu.EBP);
            WriteWord(ref cpu, tssBase + Tss16OffAx + 12, (ushort)cpu.ESI);
            WriteWord(ref cpu, tssBase + Tss16OffAx + 14, (ushort)cpu.EDI);
            WriteWord(ref cpu, tssBase + Tss16OffEs, cpu.ES);
            WriteWord(ref cpu, tssBase + Tss16OffCs, callerCs);
            WriteWord(ref cpu, tssBase + Tss16OffSs, cpu.SS);
            WriteWord(ref cpu, tssBase + Tss16OffDs, cpu.DS);
        }

        // Loading a 16-bit TSS. What it holds comes from the 80286 PRM, Figure 8-1. What it does
        // not hold:
        //  - CR3: "switching to a 286 task does not change the value of the PDBR register"
        //    (i486 PRM 1992, 486prm.txt line 19965).
        //  - The upper word of EFLAGS: the processor clears the VM flag in this case (line
        //    20973). The other upper bits keep their values.
        //  - The upper halves of EAX-EDI: "When the general-purpose registers are loaded or
        //    saved from a 16-bit TSS, the upper 16 bits of the registers are modified and not
        //    maintained" (Intel SDM vol. 3A, Task Management, page 7-16). Intel does not say
        //    what they become. No Intel document found for it. They are set to FFFF, the value
        //    the test program test386.asm expects.
        //    NOT measured on a real 386 or 486 (owner's decision of 2026-11-10).
        //  - FS and GS: a 16-bit TSS has no fields for them, and no Intel text says what they
        //    hold. They are loaded with the null selector, from the same source as FFFF. NOT
        //    measured (owner's decision of 2026-11-10).
        //  - EIP is the 16-bit IP, zero-extended.
        // The segment selectors are given back as plain numbers; LoadSegmentsOfNewTask checks and loads them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadRegistersFromTss16(ref CpuState8086 cpu, uint tssBase, out NewTaskSelectors sel)
        {
            cpu.EAX = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 0);
            cpu.ECX = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 2);
            cpu.EDX = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 4);
            cpu.EBX = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 6);
            cpu.EBP = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 10);
            cpu.ESI = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 12);
            cpu.EDI = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 14);
            cpu.ESP = Tss16UpperHalf | ReadWord(ref cpu, tssBase + Tss16OffAx + 8);

            cpu.EIP = ReadWord(ref cpu, tssBase + Tss16OffIp);
            MemoryAccess.DropFetchBlock(ref cpu);
            uint flags = RetroCore.CPU.Intelx86.FlagCompute.PackEFlags(ref cpu);
            flags = (flags & 0xFFFF0000u & ~EflagsVmBit) | ReadWord(ref cpu, tssBase + Tss16OffFlags);
            RetroCore.CPU.Intelx86.FlagCompute.UnpackEFlags(ref cpu, flags);

            sel.Ldt = ReadWord(ref cpu, tssBase + Tss16OffLdtr);
            sel.Es = ReadWord(ref cpu, tssBase + Tss16OffEs);
            sel.Cs = ReadWord(ref cpu, tssBase + Tss16OffCs);
            sel.Ss = ReadWord(ref cpu, tssBase + Tss16OffSs);
            sel.Ds = ReadWord(ref cpu, tssBase + Tss16OffDs);
            sel.Fs = 0;
            sel.Gs = 0;
            cpu.InterruptInhibit = false;
        }

        // Loading a 32-bit TSS: CR3, the general registers, EIP and EFLAGS. The segment selectors are given back
        // as plain numbers; LoadSegmentsOfNewTask checks and loads them.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void LoadRegistersFromTss(ref CpuState8086 cpu, uint tssBase, out NewTaskSelectors sel)
        {
            // Load CR3 first so page tables for the new task become
            // active before any segment-shadow GDT walk that may
            // (via the protected-mode segmenter) need translation.
            uint newCr3 = ReadDword(ref cpu, tssBase + TssOffCr3);
            if (newCr3 != cpu.CR3)
            {
                cpu.CR3 = newCr3;
                cpu.OwningCpu?.OnCr3Changed();
            }

            // GPRs.
            cpu.EAX = ReadDword(ref cpu, tssBase + TssOffEax + 0);
            cpu.ECX = ReadDword(ref cpu, tssBase + TssOffEax + 4);
            cpu.EDX = ReadDword(ref cpu, tssBase + TssOffEax + 8);
            cpu.EBX = ReadDword(ref cpu, tssBase + TssOffEax + 12);
            cpu.EBP = ReadDword(ref cpu, tssBase + TssOffEax + 20);
            cpu.ESI = ReadDword(ref cpu, tssBase + TssOffEax + 24);
            cpu.EDI = ReadDword(ref cpu, tssBase + TssOffEax + 28);
            cpu.ESP = ReadDword(ref cpu, tssBase + TssOffEax + 16);

            cpu.EIP = ReadDword(ref cpu, tssBase + TssOffEip);
            MemoryAccess.DropFetchBlock(ref cpu);
            // Unpack the TSS EFLAGS image into the
            // typed flag fields (including IOPL/NT/VM) — the source of truth.
            // Every flag this processor has; its reserved bits do not take the image's value.
            RetroCore.CPU.Intelx86.FlagCompute.SetFlagsMasked(ref cpu, ReadDword(ref cpu, tssBase + TssOffEflags),
                RetroCore.CPU.Intelx86.FlagCompute.TaskSwitchFlags(in cpu));

            sel.Ldt = ReadWord(ref cpu, tssBase + TssOffLdtr);
            sel.Es = ReadWord(ref cpu, tssBase + TssOffEs);
            sel.Cs = ReadWord(ref cpu, tssBase + TssOffCs);
            sel.Ss = ReadWord(ref cpu, tssBase + TssOffSs);
            sel.Ds = ReadWord(ref cpu, tssBase + TssOffDs);
            sel.Fs = ReadWord(ref cpu, tssBase + TssOffFs);
            sel.Gs = ReadWord(ref cpu, tssBase + TssOffGs);
            cpu.InterruptInhibit = false;
        }

        // ── Busy bit ────────────────────────────────────────────────────

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SetBusyBit(ref CpuState8086 cpu, uint descAddr)
        {
            // Busy bit = bit 1 of the access byte (descriptor byte 5).
            byte access = SystemMemory.ReadByte(ref cpu, descAddr + 5u);
            SystemMemory.WriteByte(ref cpu, descAddr + 5u, (byte)(access | 0x02));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ClearBusyBit(ref CpuState8086 cpu, ushort selector)
        {
            if ((selector & 0xFFFCu) == 0) return;
            bool useLdt = (selector & 0x4u) != 0;
            uint tableBase = useLdt ? cpu.LdtrBase : cpu.GdtrBase;
            uint tableLimit = useLdt ? cpu.LdtrLimit : cpu.GdtrLimit;
            uint slotOffset = (uint)(selector & 0xFFF8);
            if (slotOffset + 7u > tableLimit) return;
            uint descAddr = tableBase + slotOffset;
            byte access = SystemMemory.ReadByte(ref cpu, descAddr + 5u);
            SystemMemory.WriteByte(ref cpu, descAddr + 5u, (byte)(access & ~0x02));
        }

        // ── Descriptor + memory helpers ─────────────────────────────────

        // Reads the eight bytes of the descriptor a selector names into raw, which the caller owns (eight bytes
        // on its stack). False for a null selector and for one past the end of its table. The bytes go into the
        // caller's buffer so that a task switch allocates nothing (test TaskSwitchNoGarbageTests); until this
        // was changed every call made a new array.
        private static bool ReadDescriptorBytes(ref CpuState8086 cpu, ushort selector, System.Span<byte> raw,
            out uint descAddr, out byte access5)
        {
            descAddr = 0;
            access5 = 0;
            if ((selector & 0xFFFCu) == 0) return false;
            bool useLdt = (selector & 0x4u) != 0;
            uint tableBase = useLdt ? cpu.LdtrBase : cpu.GdtrBase;
            uint tableLimit = useLdt ? cpu.LdtrLimit : cpu.GdtrLimit;
            uint slotOffset = (uint)(selector & 0xFFF8);
            if (slotOffset + 7u > tableLimit) return false;
            descAddr = tableBase + slotOffset;
            for (int i = 0; i < DescriptorSize; i++)
            {
                raw[i] = SystemMemory.ReadByte(ref cpu, descAddr + (uint)i);
            }
            access5 = raw[5];
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ReadDword(ref CpuState8086 cpu, uint addr)
        {
            byte b0 = SystemMemory.ReadByte(ref cpu, addr);
            byte b1 = SystemMemory.ReadByte(ref cpu, addr + 1u);
            byte b2 = SystemMemory.ReadByte(ref cpu, addr + 2u);
            byte b3 = SystemMemory.ReadByte(ref cpu, addr + 3u);
            return (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ushort ReadWord(ref CpuState8086 cpu, uint addr)
        {
            byte b0 = SystemMemory.ReadByte(ref cpu, addr);
            byte b1 = SystemMemory.ReadByte(ref cpu, addr + 1u);
            return (ushort)(b0 | (b1 << 8));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteDword(ref CpuState8086 cpu, uint addr, uint v)
        {
            SystemMemory.WriteByte(ref cpu, addr, (byte)v);
            SystemMemory.WriteByte(ref cpu, addr + 1u, (byte)(v >> 8));
            SystemMemory.WriteByte(ref cpu, addr + 2u, (byte)(v >> 16));
            SystemMemory.WriteByte(ref cpu, addr + 3u, (byte)(v >> 24));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WriteWord(ref CpuState8086 cpu, uint addr, ushort v)
        {
            SystemMemory.WriteByte(ref cpu, addr, (byte)v);
            SystemMemory.WriteByte(ref cpu, addr + 1u, (byte)(v >> 8));
        }
    }
}
