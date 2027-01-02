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
    /// Far CALL through a call gate
    /// (Intel SDM Vol 3A §5.8.3). Call gates allow controlled
    /// transfer of execution between privilege levels: the caller
    /// supplies a selector pointing at a system descriptor whose
    /// type field is 0x4 (16-bit call gate) or 0xC (32-bit call
    /// gate). The gate holds the actual target CS:offset plus a
    /// parameter count for copying caller arguments to the new
    /// stack on a CPL drop.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Privilege rules</b> per Intel SDM Vol 3A §5.8.3.1:
    /// </para>
    ///  - Gate DPL must be ≥ max(CPL, selector RPL) — otherwise #GP(selector).
    ///  - Target code segment DPL must be ≤ CPL — otherwise #GP(selector).
    ///  - If target.DPL is less than CPL the call switches to the new ring's stack from the TSS, copies <c>paramCount</c> parameters from the caller stack, and pushes old SS/ESP before the return CS/EIP.
    ///  - If target.DPL == CPL no stack switch occurs; just CS:return-IP is pushed.
    ///  - Conforming target: CPL is preserved.
    /// <para><b>Scope</b></para>
    /// <para>
    /// The code supports 16-bit and 32-bit call
    /// gates via a single shared code path. Width is keyed off the
    /// gate type's bit 3 (0xC = 32-bit). 32-bit gates push CS/EIP
    /// as dwords and copy <c>paramCount</c> dwords; 16-bit gates use
    /// words.
    /// </para>
    /// </remarks>
    internal static class CallGate
    {
        /// <summary>
        /// Attempt to dispatch a far CALL as a call gate. Returns
        /// <c>true</c> if the selector resolved to a call gate and
        /// the transfer completed (CPL handling, stack switch,
        /// parameter copy, push of return CS:IP); returns <c>false</c>
        /// if the selector is NOT a call gate, in which case the
        /// caller should fall through to the regular code-segment
        /// load.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="selector">The far-branch target selector (may name a call gate).</param>
        /// <param name="callerOffset">Return offset to push (CALL only).</param>
        /// <param name="isCall">
        /// <c>true</c> for far CALL (pushes the return CS:IP, may switch to a more
        /// privileged stack and copy parameters); <c>false</c> for far JMP, which
        /// must NOT change privilege level (a privilege drop through the gate is
        /// #GP) and pushes nothing. Intel SDM Vol 3A §5.8.3, 80386 PRM section 6.3.4
        /// ("Only CALL instructions can use gates to transfer to smaller privilege levels").
        /// </param>
        /// <returns><c>true</c> if the selector was a call gate (dispatched or faulted); <c>false</c> to fall through to a plain code-segment load.</returns>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool TryDispatch(ref CpuState8086 cpu, ushort selector, uint callerOffset, bool isCall = true)
        {
            if ((cpu.CR0 & 0x1u) == 0) return false;
            // Virtual-8086 mode: the segment value is not a selector; CS loads the
            // real-mode way (80386 PRM section 15.1.2). Until 2026-11-09 only CR0.PE was
            // tested here, so a far JMP or CALL in DOS under Windows 3.11 enhanced mode
            // looked the segment up as a descriptor and faulted (tests V86FarTransferTests).
            if (cpu.Vm) return false;
            if ((selector & 0xFFFCu) == 0) return false;

            // Read raw 8 descriptor bytes — we need parameter count
            // (byte 4 low 5 bits) and high offset (bytes 6..7) that
            // SegmentDescriptor.Parse doesn't surface.
            bool useLdt = (selector & 0x4u) != 0;
            uint tableBase = useLdt ? cpu.LdtrBase : cpu.GdtrBase;
            uint tableLimit = useLdt ? cpu.LdtrLimit : cpu.GdtrLimit;
            uint slotOffset = (uint)(selector & 0xFFF8);
            if (slotOffset + 7u > tableLimit) return false;

            uint addr = tableBase + slotOffset;
            byte b4 = SystemMemory.ReadByte(ref cpu, addr + 4u);
            byte b5 = SystemMemory.ReadByte(ref cpu, addr + 5u);

            // System descriptor (S=0) with type 0x4 / 0xC = call gate.
            if ((b5 & 0x10) != 0) return false;
            byte gateType = (byte)(b5 & 0x0F);
            if (gateType != 0x4 && gateType != 0xC) return false;
            // Type C, the 32-bit call gate, is a gate on the 80386 and later only. An 80286 does not know it:
            // "Numeric values of 8-15 in bits 3-0 of the access byte for control descriptors will cause a
            // protection exception on the 80286" (80286 and 80287 Programmer's Reference Manual, 1987,
            // 210498-005, Appendix D, item 4, page D-1). Not dispatched here, the selector falls to the check of
            // a plain code segment, which raises the #GP(selector) that the JMP and CALL pages print for every
            // access byte not in their list ("Else GP (selector)", page B-58; page B-25). Until this was written
            // an 80286 went through a 32-bit call gate.
            if (gateType == 0xC && cpu.Level < (byte)CpuLevel.Intel80386) return false;
            bool gate32 = gateType == 0xC;

            if ((b5 & 0x80) == 0)
            {
                Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                    Instructions.Instructions.VectorSegmentNotPresent,
                    errorCode: (ushort)(selector & 0xFFFC));
                return true;
            }

            byte gateDpl = (byte)((b5 >> 5) & 0x3);
            byte cpl = (byte)Instructions.Instructions.CurrentCpl(ref cpu);
            byte rpl = (byte)(selector & 0x3);
            byte maxCallerPriv = cpl > rpl ? cpl : rpl;
            if (gateDpl < maxCallerPriv)
            {
                Logger.Log(
                    $"[8086] Call gate {selector:X4}: gate DPL={gateDpl} < max(CPL={cpl},RPL={rpl}) — #GP",
                    Logger.LogLevel.CPU);
                Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                    Instructions.Instructions.VectorGeneralProtection,
                    errorCode: (ushort)(selector & 0xFFFC));
                return true;
            }

            byte b0 = SystemMemory.ReadByte(ref cpu, addr);
            byte b1 = SystemMemory.ReadByte(ref cpu, addr + 1u);
            byte b2 = SystemMemory.ReadByte(ref cpu, addr + 2u);
            byte b3 = SystemMemory.ReadByte(ref cpu, addr + 3u);
            byte b6 = SystemMemory.ReadByte(ref cpu, addr + 6u);
            byte b7 = SystemMemory.ReadByte(ref cpu, addr + 7u);

            ushort targetSelector = (ushort)(b2 | (b3 << 8));
            uint targetOffset = gate32
                ? (uint)(b0 | (b1 << 8) | (b6 << 16) | (b7 << 24))
                : (uint)(b0 | (b1 << 8));
            byte paramCount = (byte)(b4 & 0x1F);

            if (!DescriptorReader.TryRead(ref cpu, targetSelector, out SegmentDescriptor targetDesc) || !targetDesc.IsCode)
            {
                Logger.Log(
                    $"[8086] Call gate {selector:X4}: target {targetSelector:X4} is not a code segment — #GP",
                    Logger.LogLevel.CPU);
                Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                    Instructions.Instructions.VectorGeneralProtection,
                    errorCode: (ushort)(targetSelector & 0xFFFC));
                return true;
            }
            if (targetDesc.Dpl > cpl)
            {
                Logger.Log(
                    $"[8086] Call gate {selector:X4}: target DPL={targetDesc.Dpl} > CPL={cpl} — #GP",
                    Logger.LogLevel.CPU);
                Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                    Instructions.Instructions.VectorGeneralProtection,
                    errorCode: (ushort)(targetSelector & 0xFFFC));
                return true;
            }

            // A target code segment that is not present is a segment-not-present fault naming
            // it, not a general-protection fault. i486 PRM 1992 section 9.9.11: #NP is raised
            // "while attempting to load the CS ... registers" when the descriptor's present bit
            // is clear, and "this fault is restartable. If the exception handler loads the
            // segment and returns, the interrupted program resumes execution"; the JMP pseudo-code
            // for a call gate, after the code and DPL checks, has "Code segment must be present
            // ELSE #NP(CS selector)" (486prm.txt line 29973). Until 2026-11-10 this case raised
            // #GP, so a guest that marks code segments not present and loads them in its #NP
            // handler saw a general-protection fault instead.
            if (!targetDesc.Present)
            {
                Logger.Log(
                    $"[8086] Call gate {selector:X4}: target {targetSelector:X4} not present — #NP",
                    Logger.LogLevel.CPU);
                Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                    Instructions.Instructions.VectorSegmentNotPresent,
                    errorCode: (ushort)(targetSelector & 0xFFFC));
                return true;
            }

            byte targetCpl = targetDesc.IsConforming ? cpl : targetDesc.Dpl;
            bool privTransition = targetCpl < cpl;

            // A far JMP through a call gate cannot change privilege level
            // (Intel SDM Vol 3A §5.8.3): a non-conforming target whose DPL is
            // more privileged than the current CPL is #GP. Only far CALL may
            // drop to a more-privileged ring (via the TSS stack switch below).
            if (!isCall && privTransition)
            {
                Logger.Log(
                    $"[8086] JMP through call gate {selector:X4}: privilege drop to CPL={targetCpl} not allowed — #GP",
                    Logger.LogLevel.CPU);
                Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                    Instructions.Instructions.VectorGeneralProtection,
                    errorCode: (ushort)(targetSelector & 0xFFFC));
                return true;
            }

            // Capture caller state BEFORE any switch so we can push
            // old SS/ESP and read parameter words from the old stack.
            ushort oldCs = cpu.CS;
            ushort oldSs = cpu.SS;
            uint oldEsp = gate32 ? cpu.ESP : cpu.SP;
            uint oldSsBase = cpu.SsBase;

            // The parameters are read from the caller's stack the way every implicit stack
            // reference reads it: through SP when the caller's stack segment is 16-bit (B bit
            // clear), through ESP when it is 32-bit. The gate's size sets only the size of each
            // item. i486 PRM 1992 section 24.1: the B bit of the stack segment "specifies the
            // size of stack pointer (the 32-bit ESP register or the 16-bit SP register) used by
            // the processor for implicit stack references" (486prm.txt lines 21503-21505), and
            // section 24.3 names CALL among them (lines 21575-21578). Until 2026-11-10 a 32-bit
            // gate read at SS:ESP, so 16-bit OS/2 code whose ESP upper half was not zero
            // (DOSCALL1 calling the kernel through a 32-bit gate with ESP = 00020FF0 and a
            // 1AEF-byte stack) handed the kernel four doublewords from past its stack.
            bool oldStack32 = Instructions.Instructions.StackBig(in cpu);
            uint oldTop = oldStack32 ? cpu.ESP : cpu.SP;

            // The caller's SS (selector and hidden part) and ESP, put back if a push onto the
            // new stack, or a read of a parameter from the caller's stack, faults after the
            // switch (see the catch below).
            SegmentLoader.SavedStack stackBefore = SegmentLoader.SaveStack(ref cpu);

            // From the stack switch to the return-address push the processor writes the
            // target's stack at the target's level (CpuState8086.InnerStackCplPlusOne): CS
            // still holds the caller's selector until the gate's CS is loaded below.
            Instructions.Instructions.BeginInnerStackAccess(ref cpu, targetDesc.IsConforming ? cpl : targetCpl);
            try
            {
                if (privTransition)
                {
                    if (cpu.TrBase == 0 && cpu.TrLimit == 0)
                    {
                        Logger.Log(
                            $"[8086] Call gate {selector:X4}: CPL drop but no TSS loaded — #TS",
                            Logger.LogLevel.CPU);
                        Instructions.Instructions.RaiseFaultOnInstruction(ref cpu,
                            Instructions.Instructions.VectorInvalidTss,
                            errorCode: 0);
                        return true;
                    }

                    // SS<n>:ESP<n> in the layout of the TSS type TR holds (see
                    // TssStack: a 386 TSS has ESP0 at +04 / SS0 at +08).
                    TssStack.Read(ref cpu, targetCpl, out ushort newSs, out uint newSp);

                    // The 80386 Programmer's Reference Manual, CALL "MORE-PRIVILEGE",
                    // checks the new stack before it loads it: a null selector is
                    // #TS(0), and the stack "must have room for parameters plus 16
                    // bytes" through a 32-bit gate ("plus 8 bytes" through a 16-bit
                    // one) "ELSE #SS(0)". The i486 manual has "ELSE #SS(SS selector)" there
                    // (486prm.txt lines 24764-24772). A failing check leaves the caller's
                    // SS:ESP in place.
                    uint room = (uint)(paramCount * (gate32 ? 4 : 2)) + (gate32 ? 16u : 8u);
                    if (!TssStack.CheckNewStack(ref cpu, newSs, newSp, targetCpl, room,
                            Instructions.Instructions.VectorInvalidTss, 0, 0,
                            cpu.Level >= (byte)CpuLevel.Intel80486,
                            out byte stackVector, out ushort stackError))
                    {
                        Logger.Log(
                            $"[8086] Call gate {selector:X4}: the TSS stack {newSs:X4}:{newSp:X8} for CPL {targetCpl} fails its check, fault {stackVector:X2}({stackError:X4})",
                            Logger.LogLevel.CPU);
                        Instructions.Instructions.EndInnerStackAccess(ref cpu);
                        Instructions.Instructions.RaiseFaultOnInstruction(ref cpu, stackVector, stackError);
                        return true;
                    }

                    Translation.SegmentLoader.Load(ref cpu, 2, newSs);
                    if (TssStack.Is32(ref cpu)) { cpu.ESP = newSp; } else { cpu.SP = (ushort)newSp; }
                    cpu.InterruptInhibit = false;

                    // Push old SS / ESP first.
                    if (gate32)
                    {
                        Instructions.Instructions.PushDword(ref cpu, oldSs);
                        Instructions.Instructions.PushDword(ref cpu, oldEsp);
                    }
                    else
                    {
                        Instructions.Instructions.PushWord(ref cpu, oldSs);
                        Instructions.Instructions.PushWord(ref cpu, (ushort)oldEsp);
                    }

                    // Copy paramCount items from the caller stack
                    // (linear address = oldSsBase + oldEsp + i*size, paged
                    // through SystemMemory when CR0.PG = 1) to
                    // the new stack. Source order is preserved: caller's
                    // [SP+0], [SP+size], ... are pushed in reverse so
                    // they land in the same logical order on the new
                    // stack relative to its SP.
                    int itemSize = gate32 ? 4 : 2;
                    for (int i = paramCount - 1; i >= 0; i--)
                    {
                        // A 16-bit stack offset wraps at 64 KB.
                        uint srcOffset = oldTop + (uint)(i * itemSize);
                        if (!oldStack32) srcOffset &= 0xFFFFu;
                        uint srcLinear = oldSsBase + srcOffset;
                        if (gate32)
                        {
                            uint val = (uint)(
                                  SystemMemory.ReadByte(ref cpu, srcLinear)
                                | (SystemMemory.ReadByte(ref cpu, srcLinear + 1u) << 8)
                                | (SystemMemory.ReadByte(ref cpu, srcLinear + 2u) << 16)
                                | (SystemMemory.ReadByte(ref cpu, srcLinear + 3u) << 24));
                            Instructions.Instructions.PushDword(ref cpu, val);
                        }
                        else
                        {
                            ushort val = (ushort)(
                                  SystemMemory.ReadByte(ref cpu, srcLinear)
                                | (SystemMemory.ReadByte(ref cpu, srcLinear + 1u) << 8));
                            Instructions.Instructions.PushWord(ref cpu, val);
                        }
                    }
                }

                // Push return CS / EIP onto the (possibly switched) stack — CALL
                // only; a far JMP through a gate transfers control without a return.
                if (isCall)
                {
                    if (gate32)
                    {
                        Instructions.Instructions.PushDword(ref cpu, oldCs);
                        Instructions.Instructions.PushDword(ref cpu, callerOffset);
                    }
                    else
                    {
                        Instructions.Instructions.PushWord(ref cpu, oldCs);
                        Instructions.Instructions.PushWord(ref cpu, (ushort)callerOffset);
                    }
                }
            }
            catch (Cpu8086FaultException) when (privTransition)
            {
                // A push onto the new stack (or a parameter read from the caller's stack)
                // faulted after SS was loaded from the TSS. The fault is reported with the
                // caller's own SS:ESP: 80386 Programmer's Reference Manual (1986) §9.1 (page
                // 153), a fault detected during an instruction "is reported with the machine
                // restored to a state that permits the instruction to be restarted", and Table
                // 9-6 (pages 172-173) marks the page fault and the stack exception restartable.
                // Cpu8086.ExecuteOne then points EIP back at the CALL and delivers the fault.
                SegmentLoader.RestoreStack(ref cpu, in stackBefore);
                throw;
            }
            finally
            {
                Instructions.Instructions.EndInnerStackAccess(ref cpu);
            }

            // Load target CS. Conforming preserves caller's CPL;
            // non-conforming uses targetCpl (= target DPL).
            ushort newCs = targetDesc.IsConforming
                ? (ushort)((targetSelector & 0xFFFC) | cpl)
                : (ushort)((targetSelector & 0xFFFC) | targetCpl);
            cpu.EIP = gate32 ? targetOffset : (targetOffset & 0xFFFFu);
            MemoryAccess.DropFetchBlock(ref cpu);
            Translation.SegmentLoader.Load(ref cpu, 1, newCs);
            return true;
        }
    }
}
