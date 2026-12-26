//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Intelx86.Translation
{
    /// <summary>
    /// Reads the stack for a more privileged level (SS0:ESP0, SS1:ESP1, SS2:ESP2) from the
    /// current task's TSS, in the layout of the TSS type that TR holds.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The two TSS layouts (80386 Programmer's Reference Manual, Figure 7-1 for the 386 TSS
    /// and Figure 7-2 / the 80286 manual for the 286 TSS):
    /// </para>
    /// <list type="bullet">
    ///   <item><description>286 TSS (descriptor type 1 or 3): SP0 at +02, SS0 at +04, SP1 at +06, SS1 at +08, SP2 at +0A, SS2 at +0C. Each entry is 4 bytes.</description></item>
    ///   <item><description>386 TSS (descriptor type 9 or B): ESP0 at +04, SS0 at +08, ESP1 at +0C, SS1 at +10, ESP2 at +14, SS2 at +18. Each entry is 8 bytes; the stack pointer is a full dword.</description></item>
    /// </list>
    /// <para>
    /// The layout follows the TSS type, not the gate size: a 16-bit gate taken in a task with a
    /// 386 TSS still finds its stack at the 386 offsets. Before this helper the interrupt and
    /// call-gate paths always used the 286 offsets, so on a 386 TSS they took the low word of
    /// ESP0 as SS0. Measured on SCO Xenix 386 2.3.4: the first system call from the first user
    /// process raised #SS with error code 0800 (the low word of its ESP0).
    /// </para>
    /// <para>
    /// A stack entry past the TSS limit is #TS with the TSS selector as the error code (80386
    /// Programmer's Reference Manual, INT and CALL pages: "#TS(TSS selector) if the new stack
    /// pointer is beyond the TSS limit"), thrown as <see cref="Cpu8086FaultException"/> so
    /// the instruction (or the delivery) is abandoned. The reads go through <see cref="SystemMemory"/>, so
    /// with paging on they walk the page tables.
    /// </para>
    /// </remarks>
    internal static class TssStack
    {
        /// <summary>
        /// True when TR holds a 386 (32-bit) TSS: descriptor type 9 (available) or B (busy),
        /// that is, bit 3 of the type field set.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <returns>True for a 386 TSS, false for a 286 TSS.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool Is32(ref CpuState8086 cpu) => (cpu.TrAccess & 0x08) != 0;

        /// <summary>
        /// Read the stack selector and stack pointer for <paramref name="targetCpl"/> from the
        /// current TSS.
        /// </summary>
        /// <param name="cpu">CPU state.</param>
        /// <param name="targetCpl">The privilege level whose stack is wanted (0, 1 or 2).</param>
        /// <param name="ss">The stack selector.</param>
        /// <param name="sp">The stack pointer: a dword from a 386 TSS, a zero-extended word from a 286 TSS.</param>
        /// <exception cref="Cpu8086FaultException">#TS (TSS selector) when the entry lies past the TSS limit; #PF from a paged TSS.</exception>
        public static void Read(ref CpuState8086 cpu, int targetCpl, out ushort ss, out uint sp)
        {
            uint spOffset;
            uint ssOffset;
            uint last;
            if (Is32(ref cpu))
            {
                spOffset = 4u + (uint)(targetCpl * 8);
                ssOffset = spOffset + 4u;
                last = ssOffset + 1u;
            }
            else
            {
                spOffset = 2u + (uint)(targetCpl * 4);
                ssOffset = spOffset + 2u;
                last = ssOffset + 1u;
            }

            if (last > cpu.TrLimit)
            {
                throw new Cpu8086FaultException(Instructions.Instructions.VectorInvalidTss,
                    (ushort)(cpu.TrSelector & 0xFFFC), hasErrorCode: true);
            }

            uint b = cpu.TrBase;
            ss = (ushort)(SystemMemory.ReadByte(ref cpu, b + ssOffset)
                | (SystemMemory.ReadByte(ref cpu, b + ssOffset + 1u) << 8));
            if (Is32(ref cpu))
            {
                sp = (uint)(SystemMemory.ReadByte(ref cpu, b + spOffset)
                    | (SystemMemory.ReadByte(ref cpu, b + spOffset + 1u) << 8)
                    | (SystemMemory.ReadByte(ref cpu, b + spOffset + 2u) << 16)
                    | (SystemMemory.ReadByte(ref cpu, b + spOffset + 3u) << 24));
            }
            else
            {
                sp = (uint)(SystemMemory.ReadByte(ref cpu, b + spOffset)
                    | (SystemMemory.ReadByte(ref cpu, b + spOffset + 1u) << 8));
            }
        }

        /// <summary>
        /// Checks the stack the TSS names for a more privileged level before the processor
        /// switches to it: the selector, its descriptor, and room for what is about to be pushed.
        /// </summary>
        /// <remarks>
        /// <para>Both the INT and the far CALL pseudo-code of the 80386 Programmer's Reference
        /// Manual (chapter 17, INT "INTERRUPT-TO-INNER-PRIVILEGE" and CALL "MORE-PRIVILEGE") make
        /// these checks, in this order, and only then "Load new SS and eSP value from TSS":</para>
        ///  - the selector is not null, else a fault the caller passes: INT gives #GP(EXT) on the
        ///    80386 and #TS(EXT) on the i486 (486prm.txt line 29033), CALL gives #TS(0) on both.
        ///  - its index is within its descriptor table, else #TS(SS selector + EXT).
        ///  - its RPL equals the new privilege level, else #TS(SS selector + EXT).
        ///  - the descriptor's DPL equals the new privilege level, else #TS(SS selector + EXT).
        ///  - the descriptor is a writable data segment, else #TS(SS selector + EXT).
        ///  - the segment is present, else #SS(SS selector + EXT).
        ///  - the new stack has room for the pushes, else #SS: INT names 20 bytes for a 32-bit
        ///    gate and 10 for a 16-bit gate, #SS(0) on both processors; CALL names the
        ///    parameters plus 16 bytes (32-bit) or plus 8 bytes (16-bit), #SS(0) on the 80386
        ///    and #SS(SS selector) on the i486 (486prm.txt lines 24764-24772), so the caller
        ///    says which.
        /// <para>Because the checks come before the switch, a failing one is reported with the
        /// interrupted code's SS:ESP still in place.</para>
        /// <para>Room is the offsets from SP minus <paramref name="room"/> up to SP minus 1, in the
        /// new segment's stack width (its B bit: ESP for a 32-bit stack, SP for a 16-bit one). An
        /// expand-up segment needs every one of them at or below the limit; an expand-down segment
        /// needs every one above it, which is the manual's rule for which offsets each kind of
        /// segment allows.</para>
        /// <para>NOT VERIFIED: the manual does not say what "room" means when SP minus the room
        /// wraps below 0 of the stack width. This code counts such a stack as having no room (a
        /// wrapped run of offsets is not "room"); it is our reading, not a quoted rule, and it is
        /// written in BUGS.md.</para>
        /// </remarks>
        /// <param name="cpu">CPU state.</param>
        /// <param name="ss">The stack selector read from the TSS.</param>
        /// <param name="sp">The stack pointer read from the TSS.</param>
        /// <param name="newCpl">The privilege level being entered.</param>
        /// <param name="room">How many bytes the switch is about to push.</param>
        /// <param name="nullVector">The fault for a null selector (INT: #GP; CALL: #TS).</param>
        /// <param name="nullErrorCode">The error code for a null selector (INT: EXT; CALL: 0).</param>
        /// <param name="ext">The EXT bit (1 for an event from outside the program, else 0).</param>
        /// <param name="roomErrorIsSelector">True when a stack without room is #SS(SS selector + EXT) rather than #SS(0).</param>
        /// <param name="vector">The fault to raise when the check fails.</param>
        /// <param name="errorCode">Its error code.</param>
        /// <returns>True when the new stack passes every check.</returns>
        public static bool CheckNewStack(ref CpuState8086 cpu, ushort ss, uint sp, int newCpl, uint room,
            byte nullVector, ushort nullErrorCode, ushort ext, bool roomErrorIsSelector, out byte vector, out ushort errorCode)
        {
            ushort selectorError = (ushort)((ss & 0xFFFC) | ext);
            if ((ss & 0xFFFC) == 0)
            {
                vector = nullVector;
                errorCode = nullErrorCode;
                return false;
            }
            if (!DescriptorReader.TryRead(ref cpu, ss, out SegmentDescriptor descriptor))
            {
                vector = Instructions.Instructions.VectorInvalidTss;
                errorCode = selectorError;
                return false;
            }
            if ((ss & 0x3) != newCpl || descriptor.Dpl != newCpl || !descriptor.Writable)
            {
                vector = Instructions.Instructions.VectorInvalidTss;
                errorCode = selectorError;
                return false;
            }
            if (!descriptor.Present)
            {
                vector = Instructions.Instructions.VectorStackFault;
                errorCode = selectorError;
                return false;
            }

            uint mask = descriptor.DefaultIs32Bit ? 0xFFFF_FFFFu : 0xFFFFu;
            uint top = sp & mask;
            uint highest = (top - 1u) & mask;
            uint lowest = (top - room) & mask;
            bool expandDown = (descriptor.Type & 0x04) != 0;
            bool fits = lowest <= highest
                && (expandDown ? lowest > descriptor.Limit : highest <= descriptor.Limit);
            if (!fits)
            {
                vector = Instructions.Instructions.VectorStackFault;
                errorCode = roomErrorIsSelector ? selectorError : (ushort)0;
                return false;
            }

            vector = 0;
            errorCode = 0;
            return true;
        }
    }
}
