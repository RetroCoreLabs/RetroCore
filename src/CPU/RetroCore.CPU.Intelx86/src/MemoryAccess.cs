//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;
using RetroCore.Abstractions.Memory;
using RetroCore.Common;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Little-endian memory access for the Intel 8086 / 8088, with Option-E
    /// MMU dispatch wired from day one (mirrors the canonical SPARC and
    /// MC68K shape).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Dispatch precedence:
    /// </para>
    /// <list type="number">
    ///   <item><description>If <see cref="CpuState8086.Translator"/> is non-null
    ///   and <see cref="CpuState8086.PhysicalBus"/> is set, route through the
    ///   translator with <see cref="CpuState8086.ActiveSegment"/> as the
    ///   side-channel; dispatch the resulting <c>(pa, space)</c> to
    ///   <c>PhysicalBus.ReadPhysical*</c> / <c>WritePhysical*</c>.</description></item>
    ///   <item><description>Otherwise fall through to
    ///   <c>cpu.Bus.ReadMemory*</c> / <c>WriteMemory*</c> directly with the
    ///   linear address computed inline. CPU-only tests and the perf gate
    ///   exercise this path.</description></item>
    /// </list>
    /// <para>
    /// <b>Real-mode never faults.</b> The 8086's segmentation produces a
    /// 20-bit linear address with silent wrap; the translator's
    /// <c>fault</c> output stays <see cref="TranslationFault.None"/>. The
    /// fault-handling code is a stub for the eventual 80286 follow-up.
    /// </para>
    /// <para>
    /// <b>Cross-segment wraps on 16-bit accesses.</b> A word access at offset
    /// 0xFFFF wraps to offset 0x0000 of the same segment (8086 silicon
    /// behaviour). <see cref="ReadWord"/> and <see cref="WriteWord"/> split
    /// into two single-byte accesses when <c>(offset == 0xFFFF)</c> so the
    /// translator sees each byte individually.
    /// </para>
    /// </remarks>
    internal static class MemoryAccess
    {
        /// <summary>
        /// Read one byte from the flat bus at a physical (or, on the CPU-only path, linear)
        /// address: straight from the board's paged read window when it is open and the address
        /// is plain memory, else through <see cref="CpuState8086.Bus"/>.
        /// </summary>
        /// <remarks>
        /// Both ways give the same byte with the same effects: the window is open only while a
        /// bus read of plain memory would do nothing but return that byte (see
        /// <see cref="RetroCore.SystemBus.PagedMemoryWindow"/>), and any other
        /// address (a register, the ISA bus, a page two banks drive) goes through the bus.
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <param name="address">The address to put on the bus.</param>
        /// <returns>The byte read.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static byte ReadBus(ref CpuState8086 s, uint address)
        {
            RetroCore.SystemBus.PagedMemoryWindow? window = s.PagedMemory;
            if (window != null && window.TryRead(address, out byte value))
            {
                return value;
            }
            return s.DataBus.ReadMemory(address);
        }

        /// <summary>
        /// Read one byte that is no data of the program, such as an instruction byte: as <see cref="ReadBus"/>, but
        /// a debugger that watches the program's data does not see it.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="address">The address to put on the bus.</param>
        /// <returns>The byte read.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static byte ReadBusUnwatched(ref CpuState8086 s, uint address)
        {
            RetroCore.SystemBus.PagedMemoryWindow? window = s.PagedMemory;
            if (window != null && window.TryRead(address, out byte value))
            {
                return value;
            }
            return s.Bus.ReadMemory(address);
        }

        /// <summary>
        /// Read one byte from the flat bus for the debugger: a device answers with a look at its register
        /// instead of a read, and nothing that watches the bus sees it.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="address">The physical address.</param>
        /// <returns>The byte.</returns>
        internal static byte PeekBus(ref CpuState8086 s, uint address) => s.Bus.ReadMemory(address, ReadFlags.Debugger);

        /// <summary>
        /// Write one byte on the flat bus: straight into the board's paged memory window when it
        /// is open and the address is plain memory, else through <see cref="CpuState8086.Bus"/>.
        /// </summary>
        /// <remarks>
        /// The same terms as <see cref="ReadBus"/>: a page two banks take, a register or the ISA
        /// bus is written through the bus.
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <param name="address">The address to put on the bus.</param>
        /// <param name="value">The byte to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WriteBus(ref CpuState8086 s, uint address, byte value)
        {
            RetroCore.SystemBus.PagedMemoryWindow? window = s.PagedMemory;
            if (window != null && window.TryWrite(address, value))
            {
                return;
            }
            s.DataBus.WriteMemory(address, value);
        }

        /// <summary>
        /// Write one byte that is no data of the program, such as a bit in a page table: as <see cref="WriteBus"/>,
        /// but a debugger that watches the program's data does not see it.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="address">The address to put on the bus.</param>
        /// <param name="value">The byte to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void WriteBusUnwatched(ref CpuState8086 s, uint address, byte value)
        {
            RetroCore.SystemBus.PagedMemoryWindow? window = s.PagedMemory;
            if (window != null && window.TryWrite(address, value))
            {
                return;
            }
            s.Bus.WriteMemory(address, value);
        }

        /// <summary>
        /// Effective real-mode address mask for the inline flat-bus fast path:
        /// the per-CPU <see cref="CpuState8086.RealModeAddressMask"/> (20-bit on
        /// 8086 / 80186, 24-bit on 80286, 32-bit on 80386+), falling back to the
        /// 8086 20-bit mask when the field is unset (a raw
        /// <see cref="CpuState8086"/> built without a CPU — e.g. some decode
        /// unit tests).
        /// </summary>
        /// <param name="s">CPU state carrying the latched mask.</param>
        /// <returns>The mask to AND the inline linear address with.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint RealMask(ref CpuState8086 s)
        {
            uint m = s.RealModeAddressMask;
            return m != 0 ? m : 0x000FFFFFu;
        }

        /// <summary>
        /// Phase 1b (2026-09-06) — real-mode linear address for the inline
        /// flat-bus fast path. On an 80386 or later the base is the cached
        /// segment base (<see cref="CpuState8086.RealModeBase"/>: the hidden
        /// descriptor survives a CR0.PE clear until the register is reloaded,
        /// as on silicon); on the 8086 / 80186 / 80286 it stays the
        /// classic <c>selector &lt;&lt; 4</c>, so those parts' behaviour and
        /// corpus numbers do not move. One level compare on the hot path; a
        /// hand-built <see cref="CpuState8086"/> with <c>Level == 0</c> takes
        /// the 8086 branch.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">Offset within the segment (already wrapped by the caller's width rules).</param>
        /// <returns>The linear address, masked to the part's bus width.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ActiveLinear(ref CpuState8086 s, uint offset)
        {
            uint segBase = s.Level >= (byte)CpuLevel.Intel80386
                ? CpuState8086.ActiveRealModeBase(ref s)
                : (uint)s.ActiveSegment << 4;
            return ToRealBus(ref s, segBase + offset);
        }

        /// <summary>
        /// The same as <see cref="ActiveLinear"/> for the code segment.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">Offset within the code segment.</param>
        /// <returns>The linear address, masked to the part's bus width.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint CodeLinear(ref CpuState8086 s, uint offset)
        {
            uint segBase = s.Level >= (byte)CpuLevel.Intel80386 && s.CsShadowSelector == s.CS
                ? s.CsBase
                : (uint)s.CS << 4;
            return ToRealBus(ref s, segBase + offset);
        }

        // A20ClearMask: the board's A20 gate on the physical address (CpuState8086.A20ClearMask);
        // with paging off in real mode the linear address is the physical one.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint ToRealBus(ref CpuState8086 s, uint linear)
        {
            return linear & RealMask(ref s) & ~s.A20ClearMask;
        }

        /// <summary>
        /// Raise a data-access fault (#PF or #GP) for a read or write that the
        /// translator refused. On real 8086 silicon there is no fault for
        /// address arithmetic (silent wrap), so in real mode this only logs.
        /// In protected mode the fault is THROWN as a
        /// <see cref="Cpu8086FaultException"/>, exactly like
        /// <see cref="RaiseInstructionFault"/>: the instruction that made the
        /// access is abandoned by <see cref="Cpu8086.ExecuteOne"/> (EIP rewound
        /// to its first byte) and the fault is delivered once. A fault is
        /// reported before the instruction finishes; it never lets the
        /// instruction carry on (Intel SDM Vol 3A §6.5, "faults").
        /// Measured 2026-11-03 on SCO Xenix 386: the old inline delivery
        /// returned 0 and let a multi-byte read carry on with its next byte
        /// AFTER the CPU had already switched to the kernel stack, so
        /// <c>mov eax,[ebp+8]</c> faulting on its first byte made the kernel's
        /// fault handler fault again at kernel-SS-base + offset + 1, + 2, + 3,
        /// and the kernel stopped with "TRAP 0000000E in SYSTEM".
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseDataFault(ref CpuState8086 s, ushort offset, TranslationFault fault, bool isWrite)
        {
            Logger.Log(
                $"[8086 MMU] Data access fault at SEG:{s.ActiveSegment:X4} OFF:{offset:X4} {(isWrite ? "WRITE" : "READ")} fault={fault}",
                Logger.LogLevel.CPU);
            // Phase C-8 (2026-05-18) — route to the protected-mode fault
            // delivery path. Page faults → #PF with CR2 already set by
            // the segmenter, error code per Intel SDM Vol 3A §6.15:
            //   bit 0 P: 0 = not-present, 1 = protection violation
            //   bit 1 W/R: 0 = read, 1 = write
            //   bit 2 U/S: 0 = supervisor, 1 = user (CPL 3)
            // Segment-related faults → #GP with error code 0 (the
            // selector that caused the fault isn't readily available at
            // this code site).
            if ((s.CR0 & 0x1u) == 0) return;     // real mode — no fault delivery
            byte vector;
            ushort errorCode;
            if (fault == TranslationFault.PageFault || fault == TranslationFault.WriteToReadOnly
                || fault == TranslationFault.SupervisorViolation)
            {
                vector = Instructions.Instructions.VectorPageFault;
                int code = 0;
                // P = 1: the page is present and the access broke its rights (U/S or R/W).
                if (fault != TranslationFault.PageFault) code |= 0x1;
                if (isWrite) code |= 0x2;
                // U/S = 1 only for a user-level access: CPL 0, 1 and 2 are all supervisor
                // level for paging, and so are the processor's own pushes onto an inner
                // stack (Instructions.PagingAccessIsUser; 80386 PRM §6.4).
                if (Instructions.Instructions.PagingAccessIsUser(ref s)) code |= 0x4;
                errorCode = (ushort)code;
            }
            else
            {
                // A segment fault: "#GP(0) for an illegal memory operand effective address in
                // the CS, DS, ES, FS, or GS segments; #SS(0) for an illegal address in the SS
                // segment" (i486 PRM 1992, MOV, 486prm.txt lines 31057-31060; the same words
                // stand on every instruction that touches memory). The REGISTER the access
                // went through decides, as in GuardEa32. Until 2026-11-10 an SS operand past
                // its limit raised #GP (test386.asm test 12h, MOV EAX,[SS:-1]).
                vector = Translation.SegmentRegisterIndex.FromSideChannel(ref s, Translation.SegmentRegisterIndex.ActiveSideChannel(ref s)) == Translation.SegmentRegisterIndex.Ss
                    ? Instructions.Instructions.VectorStackFault
                    : Instructions.Instructions.VectorGeneralProtection;
                errorCode = 0;
            }
            throw new Cpu8086FaultException(vector, errorCode, hasErrorCode: true);
        }

        /// <summary>
        /// Raise the instruction-fetch fault. Phase C-8 mirrors
        /// <see cref="RaiseDataFault"/> with the InstructionFetch error-
        /// code bit cleared. 32-bit-EIP Phase 1 (2026-09-06): in protected
        /// mode the fault is THROWN as a <see cref="Cpu8086FaultException"/>
        /// rather than delivered inline, so the instruction whose bytes could
        /// not be fetched is abandoned by <see cref="Cpu8086.ExecuteOne"/>
        /// (EIP rewound to the instruction start, fault delivered once). The
        /// old inline delivery returned 0 to the caller, which then kept
        /// decoding at the HANDLER's EIP and double-faulted. Real mode keeps
        /// the log-only behaviour (no segment-limit faults on the 8086).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RaiseInstructionFault(ref CpuState8086 s, uint eip, TranslationFault fault)
        {
            Logger.Log(
                $"[8086 MMU] Instruction access fault at CS:{s.CS:X4} EIP:{eip:X8} fault={fault}",
                Logger.LogLevel.CPU);
            if ((s.CR0 & 0x1u) == 0) return;
            byte vector;
            ushort errorCode;
            if (fault == TranslationFault.PageFault || fault == TranslationFault.WriteToReadOnly
                || fault == TranslationFault.SupervisorViolation)
            {
                vector = Instructions.Instructions.VectorPageFault;
                int code = 0;
                if (fault != TranslationFault.PageFault) code |= 0x1;     // P = 1: a rights violation
                if (Instructions.Instructions.PagingAccessIsUser(ref s)) code |= 0x4;     // user level = CPL 3 only
                // No I/D bit: the 80386 and 80486 #PF error code has only P, W/R and U/S
                // (80386 PRM §9.8.14); bit 4 (instruction fetch) exists only on processors
                // with execute-disable paging, which this core does not model.
                errorCode = (ushort)code;
            }
            else
            {
                vector = Instructions.Instructions.VectorGeneralProtection;
                errorCode = 0;
            }
            throw new Cpu8086FaultException(vector, errorCode, hasErrorCode: true);
        }

        // ── Instruction fetch ────────────────────────────────────────────

        /// <summary>
        /// Fetch the byte at CS:EIP and advance EIP. Convenience wrapper
        /// over <see cref="FetchInstruction"/> + EIP increment used by the
        /// ModR/M decoder, immediate decoders, and per-handler displacement
        /// readers. Hot-path inlined. The advance wraps with
        /// <see cref="CpuState8086.EipMaskHigh"/>: at 0xFFFF in a 16-bit code
        /// segment (the 8086/286 behaviour the SingleStep corpus locks) and
        /// at 0xFFFFFFFF in a 32-bit code segment, so flat 32-bit code above
        /// 64 KB keeps its high EIP half (Intel SDM Vol 1 §3.6).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte FetchByte(ref CpuState8086 s)
        {
            byte b = FetchInstruction(ref s);
            s.EIP = (s.EIP + 1u) & (CpuState8086.EipMask16 | s.EipMaskHigh);
            GuardInstructionLength(ref s);
            return b;
        }

        /// <summary>
        /// 80286+ maximum-instruction-length guard. After a byte is consumed
        /// from the instruction stream, the running length
        /// (<c>EIP - InstructionStartEip</c>, wrap-safe under
        /// <see cref="CpuState8086.EipMaskHigh"/>) is compared against the
        /// per-CPU <see cref="CpuState8086.MaxInstructionLength"/> (0 = no
        /// limit on 8086 / 80186, 10 on the 80286, 15 on 80386+). Exceeding it
        /// raises #GP(0) — the 80286 enforces this on instructions padded past
        /// 10 bytes with redundant prefixes.
        /// </summary>
        /// <param name="s">CPU state carrying the latched length limit and instruction-start IP.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void GuardInstructionLength(ref CpuState8086 s)
        {
            byte limit = s.MaxInstructionLength;
            if (limit != 0)
            {
                // 32-bit subtraction masked by the code-segment wrap mask: a
                // 16-bit CS still measures modulo 64 KB; a 32-bit CS with a
                // start EIP above 64 KB must not see a false wrap.
                uint len = (s.EIP - s.InstructionStartEip) & (CpuState8086.EipMask16 | s.EipMaskHigh);
                if (len > limit)
                {
                    ThrowGeneralProtection();
                }
            }
        }

        // A throw inside an inlined routine keeps its code in every caller.
        private static void ThrowGeneralProtection()
        {
            throw new Cpu8086FaultException(
                Instructions.Instructions.VectorGeneralProtection, errorCode: 0, hasErrorCode: true);
        }

        /// <summary>
        /// Fetch a little-endian 16-bit word at CS:IP and advance IP by 2.
        /// Used by ModR/M for displacement words, by immediate decoders for
        /// imm16, and by control-flow handlers for near JMP/CALL targets.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort FetchWord(ref CpuState8086 s)
        {
            if (TryFetchFromBlock(ref s, 2, out uint word))
            {
                return (ushort)word;
            }
            return (ushort)FetchByteByByte(ref s, 2);
        }

        /// <summary>
        /// Fetch a little-endian 32-bit dword at CS:EIP and advance EIP by 4.
        /// 80386+ only — used by the 32-bit ModR/M decoder for disp32
        /// displacements, by immediate decoders for imm32, and by the
        /// 32-bit memory accessors below. The advance wraps per
        /// <see cref="CpuState8086.EipMaskHigh"/> (0xFFFF in a 16-bit code
        /// segment, full 32 bits in a 32-bit one); IP is the low half of EIP
        /// at the same struct offset (Wave 4.5a.2 alias).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint FetchDword(ref CpuState8086 s)
        {
            if (TryFetchFromBlock(ref s, 4, out uint dword))
            {
                return dword;
            }
            return FetchByteByByte(ref s, 4);
        }

        // The bytes of a word or dword that is not in one code block, each with its own checks. A method
        // of its own for the same reason as FetchTranslated: with it copied in, the 32-bit address
        // decoder was 20 KB with a stack frame of 1352 bytes, and clearing that frame was 7 % of the
        // host work in a game (measured 2026-12-27).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint FetchByteByByte(ref CpuState8086 s, int count)
        {
            uint value = 0;
            for (int shift = 0; shift < 8 * count; shift += 8)
            {
                value |= (uint)FetchByte(ref s) << shift;
            }
            return value;
        }

        /// <summary>
        /// Fetch the next <paramref name="count"/> instruction bytes in one step when every one of
        /// them is in the current 80486 code block, and the instruction stays inside its length
        /// limit and does not wrap EIP.
        /// </summary>
        /// <remarks>
        /// The same as <paramref name="count"/> calls of <see cref="FetchByte"/>: the same bytes
        /// are read from the same physical addresses in the same order, and EIP, the code block
        /// and the active segment end the same. What it saves is the per-byte block check, EIP
        /// wrap and length check. When any byte would not come from the block, when EIP would wrap
        /// at the code segment's size, or when the length limit would be passed (a #GP that must
        /// come at its own byte), it fetches nothing and returns false, and the caller goes byte by
        /// byte as before.
        /// </remarks>
        /// <param name="s">
        /// CPU state.
        /// </param>
        /// <param name="count">
        /// The number of bytes, 2 or 4.
        /// </param>
        /// <param name="value">
        /// The bytes, the first in the low 8 bits.
        /// </param>
        /// <returns>
        /// True when the bytes were fetched.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TryFetchFromBlock(ref CpuState8086 s, uint count, out uint value)
        {
            uint eip = s.EIP;
            uint end = eip + count;
            uint mask = CpuState8086.EipMask16 | s.EipMaskHigh;
            byte limit = s.MaxInstructionLength;
            if (s.FetchBlockBytesLeft < count || eip != s.FetchBlockNextEip || s.CsBase != s.FetchBlockCsBase
                || (end & mask) != end || end < eip
                || (limit != 0 && ((end - s.InstructionStartEip) & mask) > limit))
            {
                value = 0;
                return false;
            }
            Translation.SegmentRegisterIndex.Use(ref s, Translation.SegmentRegisterIndex.Cs);
            uint physical = s.FetchBlockNextPhysical;
            uint v = s.FetchBlockIsHeld ? HeldBytes(ref s, physical, count) : FetchSeen(ref s, physical, count);
            s.FetchBlockNextPhysical = physical + count;
            s.FetchBlockNextEip = end;
            s.FetchBlockBytesLeft -= count;
            s.EIP = end;
            value = v;
            return true;
        }

        // One, two or four bytes of the held code block; the caller has checked that they are all in it.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint HeldBytes(ref CpuState8086 s, uint physical, uint count)
        {
            ref byte first = ref Unsafe.Add(ref Unsafe.As<ulong, byte>(ref s.FetchBlockLow), (int)(physical & 15u));
            if (count == 1) return first;
            return count == 4 ? Unsafe.ReadUnaligned<uint>(ref first) : Unsafe.ReadUnaligned<ushort>(ref first);
        }

        // Takes the bytes of a code block from a bus that has no window on them, or whose window is closed
        // because something watches the memory: as a debugger's look, so nothing is told of bytes that may
        // never be executed. A program runs the same whether it is watched or not.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void PeekFetchBlock(ref CpuState8086 s, uint physical)
        {
            ref byte first = ref Unsafe.As<ulong, byte>(ref s.FetchBlockLow);
            for (int i = 0; i < 16; i++)
            {
                Unsafe.Add(ref first, i) = PeekBus(ref s, (physical & ~15u) + (uint)i);
            }
        }

        // Bytes of a code block that PeekFetchBlock took: each is also read over the bus, for whoever
        // watches it, and the byte held is the one executed. A physical bus has no such look, so there the
        // bytes are those the bus has now.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint FetchSeen(ref CpuState8086 s, uint physical, uint count)
        {
            if (s.PhysicalBus != null) return ReadPhysicalValue(ref s, physical, s.FetchBlockSpace, count);
            for (uint i = 0; i < count; i++) ReadBusUnwatched(ref s, physical + i);
            return HeldBytes(ref s, physical, count);
        }

        /// <summary>
        /// Reads a little-endian value whose bytes stand one after the other in physical memory:
        /// from the page table of the board when it is all plain memory of one page, else byte by
        /// byte, the lowest address first.
        /// </summary>
        /// <param name="s">
        /// CPU state.
        /// </param>
        /// <param name="physical">
        /// The physical address of the first byte.
        /// </param>
        /// <param name="space">
        /// The physical address space.
        /// </param>
        /// <param name="count">
        /// The number of bytes, 1 to 4.
        /// </param>
        /// <returns>
        /// The value; bytes not asked for are 0.
        /// </returns>
        private static uint ReadPhysicalValue(ref CpuState8086 s, uint physical, int space, uint count)
        {
            if (s.PhysicalBus == null && s.PagedMemory != null)
            {
                if (count == 4 && s.PagedMemory.TryReadDword(physical, out uint dword)) return dword;
                if (count == 2 && s.PagedMemory.TryReadWord(physical, out ushort word)) return word;
            }
            uint value = 0;
            for (uint i = 0; i < count; i++)
            {
                uint b = s.PhysicalBus != null ? s.PhysicalBus.ReadPhysical(physical + i, space) : ReadBus(ref s, physical + i);
                value |= b << (int)(8 * i);
            }
            return value;
        }

        // The write that goes with ReadPhysicalValue. Copied into its callers: a REP STOS comes here for every
        // word, and a call of its own made the 286's memory fill 3 % dearer (host instructions, 2026-12-28).
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void WritePhysicalValue(ref CpuState8086 s, uint physical, int space, uint count, uint value)
        {
            if (s.PhysicalBus == null && s.PagedMemory != null)
            {
                if (count == 4 && s.PagedMemory.TryWriteDword(physical, value)) return;
                if (count == 2 && s.PagedMemory.TryWriteWord(physical, (ushort)value)) return;
            }
            for (uint i = 0; i < count; i++)
            {
                byte b = (byte)(value >> (int)(8 * i));
                if (s.PhysicalBus != null) s.PhysicalBus.WritePhysical(physical + i, space, b);
                else WriteBus(ref s, physical + i, b);
            }
        }

        /// <summary>
        /// Fetch the byte at CS:EIP. Does <b>not</b> advance EIP — the caller
        /// (the prefix loop / opcode handler) increments EIP as it consumes
        /// bytes. Sets <see cref="CpuState8086.ActiveSegment"/> to CS so the
        /// translator side-channel is correct for instruction fetch. The full
        /// 32-bit EIP is handed to the translator (Phase 1 of the 32-bit-EIP
        /// work): a 16-bit code segment always keeps EIP's high half at zero
        /// (every advance is masked by <see cref="CpuState8086.EipMaskHigh"/>), so
        /// this is the same address as before there, while a flat 32-bit code
        /// segment now fetches above 64 KB instead of aliasing into low RAM.
        /// The protected-mode segmenter limit-checks the offset against
        /// CsLimit and raises #GP(0) past it (Intel SDM Vol 3A §5.3).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte FetchInstruction(ref CpuState8086 s)
        {
            Translation.SegmentRegisterIndex.Use(ref s, Translation.SegmentRegisterIndex.Cs);
            // The next byte of the 80486 code block already translated (see
            // CpuState8086.FetchBlockNextEip): no second segment or page lookup.
            if (s.FetchBlockBytesLeft != 0 && s.EIP == s.FetchBlockNextEip && s.CsBase == s.FetchBlockCsBase)
            {
                uint next = s.FetchBlockNextPhysical;
                s.FetchBlockNextPhysical = next + 1u;
                s.FetchBlockNextEip = s.EIP + 1u;
                s.FetchBlockBytesLeft--;
                return (byte)(s.FetchBlockIsHeld ? HeldBytes(ref s, next, 1) : FetchSeen(ref s, next, 1));
            }
            IAddressTranslator? t = s.Translator;
            // Phase C-5 (2026-05-18): route through translator whenever
            // PhysicalBus is set OR CR0.PE is 1 (protected mode demands
            // the segmenter's descriptor walk). When PhysicalBus is null
            // (CPU-only tests in protected mode) the post-translation
            // read falls through to cpu.Bus directly with the linear
            // address the translator produced.
            if (t != null && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0))
            {
                return FetchTranslated(ref s, t);
            }

            // Flat-bus fallback (CPU-only tests + perf gate; PE=0 only).
            // Real mode: EIP's high half is zero (16-bit CS mask), so
            // (CS base) + EIP is the classic 20-bit address. Phase 1b: on
            // the 80386+ the CS base is the cached one (CodeLinear).
            uint linear = CodeLinear(ref s, s.EIP);
            if (s.Level >= (byte)CpuLevel.Intel80486 && s.CS == s.CsShadowSelector && EnterCodeBlock(ref s, linear, 0))
            {
                return (byte)HeldBytes(ref s, linear, 1);
            }
            return ReadBusUnwatched(ref s, linear);
        }

        // The first byte of a 486 code block: the clocks of getting the block, and the block's bytes. True when
        // they are held, the first byte among them, so it needs no read of its own.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EnterCodeBlock(ref CpuState8086 s, uint physical, int space)
        {
            s.MemoryClock?.EnterCodeBlock(ref s, physical, s.EIP == s.FetchBlockNextEip);
            return StartFetchBlock(ref s, physical, space);
        }

        // The accesses that go through the translator (protected mode, or a physical bus) are methods of
        // their own, not copied into the callers. Every instruction handler reads its operands through
        // the routines here, so whatever stands in them is in the machine code of all handlers: with
        // these paths copied in, MOV r8,r/m8 was 22 KB with a stack frame of 1640 bytes, which is cleared
        // at each call (measured 2026-12-27).

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static byte FetchTranslated(ref CpuState8086 s, IAddressTranslator t)
        {
            uint pa;
            int space;
            TranslationFault fault;
            bool translated = t is Translation.ProtectedModeSegmenter pm
                ? pm.TranslateByte(ref s, s.EIP, AccessKind.InstructionFetch, Translation.SegmentRegisterIndex.Cs, out pa, out space, out fault)
                : t.Translate(s.EIP, AccessKind.InstructionFetch, Translation.SegmentRegisterIndex.Tag(s.CS, Translation.SegmentRegisterIndex.Cs),
                              out pa, out space, out fault);
            if (!translated)
            {
                RaiseInstructionFault(ref s, s.EIP, fault);
                return 0;
            }
            if (s.Level >= (byte)CpuLevel.Intel80486 && EnterCodeBlock(ref s, pa, space))
            {
                return (byte)HeldBytes(ref s, pa, 1);
            }
            return s.PhysicalBus != null ? s.PhysicalBus.ReadPhysical(pa, space) : ReadBusUnwatched(ref s, pa);
        }

        // A byte of the active segment through the translator. The protected-mode one is asked for by its
        // type: it is nearly always that one, and the call then is no interface call and needs no side channel.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool TranslateActive(ref CpuState8086 s, IAddressTranslator t, uint offset, AccessKind kind,
                                            out uint physical, out int space, out TranslationFault fault)
        {
            return t is Translation.ProtectedModeSegmenter pm
                ? pm.TranslateByte(ref s, offset, kind, Translation.SegmentRegisterIndex.ActiveRegister(ref s), out physical, out space, out fault)
                : t.Translate(offset, kind, Translation.SegmentRegisterIndex.ActiveSideChannel(ref s), out physical, out space, out fault);
        }

        // A data byte of the active segment, at an offset of any width.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static byte ReadTranslated(ref CpuState8086 s, IAddressTranslator t, uint offset)
        {
            if (!TranslateActive(ref s, t, offset, AccessKind.Read, out uint pa, out int space, out TranslationFault fault))
            {
                RaiseDataFault(ref s, (ushort)offset, fault, isWrite: false);
                return 0;
            }
            s.MemoryClock?.Read(ref s, pa, 1);
            return s.PhysicalBus != null ? s.PhysicalBus.ReadPhysical(pa, space) : ReadBus(ref s, pa);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteTranslated(ref CpuState8086 s, IAddressTranslator t, uint offset, byte value)
        {
            if (!TranslateActive(ref s, t, offset, AccessKind.Write, out uint pa, out int space, out TranslationFault fault))
            {
                RaiseDataFault(ref s, (ushort)offset, fault, isWrite: true);
                return;
            }
            s.MemoryClock?.Write(ref s, pa, 1);
            if (s.PhysicalBus != null) s.PhysicalBus.WritePhysical(pa, space, value);
            else WriteBus(ref s, pa, value);
        }

        /// <summary>
        /// Leave the current 80486 code block, so the next instruction fetch translates its
        /// address again.
        /// </summary>
        /// <remarks>
        /// Called wherever EIP is loaded with anything but the next byte: jumps, calls,
        /// returns, interrupts, exceptions, task switches, a fault rewinding EIP, and a
        /// debugger writing EIP. The prefetch unit "is flushed whenever the next instruction
        /// needed is not in numerical sequence with the previous instruction" (i486 Hardware
        /// Reference Manual 1990, section 2.4), and a jump fetches the block of its
        /// destination even when that is the very next byte (i486 PRM 1992, section 2.3).
        /// </remarks>
        /// <param name="s">
        /// CPU state.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void DropFetchBlock(ref CpuState8086 s)
        {
            s.FetchBlockBytesLeft = 0;
        }

        // Starts the code block holding the byte just translated at physAddr: the bytes after it
        // up to the end of its aligned 16-byte block, and no further than the code segment limit.
        // An aligned 16-byte block never crosses a page, so its bytes are physically contiguous,
        // and the A20 gate (bit 20) is the same for all of them. Returns CpuState8086.FetchBlockIsHeld.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool StartFetchBlock(ref CpuState8086 s, uint physAddr, int space)
        {
            if ((s.CsAccess & 0x1Cu) == 0x14u)
            {
                return false;   // an expand-down data segment as CS: its limit means the other way round
            }
            uint linear = s.CsBase + s.EIP;
            uint after = 15u - (linear & 15u);              // bytes of the block after this one
            uint room = s.CsLimit - s.EIP;                  // bytes after this one inside the limit
            if (room < after)
            {
                after = room;
            }
            s.FetchBlockNextEip = s.EIP + 1u;
            s.FetchBlockNextPhysical = physAddr + 1u;
            s.FetchBlockSpace = space;
            s.FetchBlockCsBase = s.CsBase;
            s.FetchBlockBytesLeft = after;
            bool held = s.PhysicalBus == null && s.PagedMemory != null
                && s.PagedMemory.TryReadBlock(physAddr, out s.FetchBlockLow, out s.FetchBlockHigh);
            s.FetchBlockIsHeld = held;
            if (!held && s.PhysicalBus == null) PeekFetchBlock(ref s, physAddr);
            return held;
        }

        /// <summary>
        /// Fetch the byte at CS:<paramref name="offset"/> without advancing
        /// EIP. Used by the disassembler and by handlers that need to peek
        /// displacement / immediate bytes after the opcode. The offset is the
        /// full 32-bit segment offset so peeks in a flat 32-bit code segment
        /// above 64 KB reach the right bytes; 16-bit callers pass a value
        /// whose high half is zero.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte FetchInstructionAt(ref CpuState8086 s, uint offset)
        {
            Translation.SegmentRegisterIndex.Use(ref s, Translation.SegmentRegisterIndex.Cs);
            IAddressTranslator? t = s.Translator;
            if (t != null && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0))
            {
                if (!t.Translate(offset, AccessKind.InstructionFetch, Translation.SegmentRegisterIndex.Tag(s.CS, Translation.SegmentRegisterIndex.Cs),
                                 out uint pa, out int space, out TranslationFault fault))
                {
                    RaiseInstructionFault(ref s, offset, fault);
                    return 0;
                }
                return s.PhysicalBus != null ? s.PhysicalBus.ReadPhysical(pa, space) : ReadBusUnwatched(ref s, pa);
            }

            uint linear = CodeLinear(ref s, offset);
            return ReadBusUnwatched(ref s, linear);
        }

        // ── Byte access ──────────────────────────────────────────────────

        /// <summary>Read a byte at <paramref name="offset"/> within the segment named by <see cref="CpuState8086.ActiveSegment"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadByte(ref CpuState8086 s, ushort offset)
        {
            IAddressTranslator? t = s.Translator;
            if (t != null && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0))
            {
                return ReadTranslated(ref s, t, offset);
            }

            uint linear = ActiveLinear(ref s, offset);
            s.MemoryClock?.Read(ref s, linear, 1);
            return ReadBus(ref s, linear);
        }

        /// <summary>Write a byte at <paramref name="offset"/> within the segment named by <see cref="CpuState8086.ActiveSegment"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteByte(ref CpuState8086 s, ushort offset, byte value)
        {
            IAddressTranslator? t = s.Translator;
            if (t != null && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0))
            {
                WriteTranslated(ref s, t, offset, value);
                return;
            }

            uint linear = ActiveLinear(ref s, offset);
            s.MemoryClock?.Write(ref s, linear, 1);
            WriteBus(ref s, linear, value);
        }

        /// <summary>
        /// 80386+ real-mode 32-bit-address-mode segment-limit guard. Under a
        /// 32-bit address size (the 0x67 prefix in real mode) the effective
        /// address is a full 32-bit value, but a real-mode segment still has a
        /// 0xFFFF limit. An operand whose last byte would lie above 0xFFFF is a
        /// limit violation → #GP(0). (The 16-bit-address path is covered by
        /// <see cref="GuardSegmentEndStraddle"/> instead.) Gated by
        /// <see cref="CpuState8086.SegmentLimitFaults"/> and real mode (PE = 0);
        /// only the operand helpers call this, and only when the decoded ModR/M
        /// used the 32-bit addressing table.
        /// </summary>
        /// <param name="s">CPU state carrying the latched fault selector.</param>
        /// <param name="ea32">The full 32-bit effective address.</param>
        /// <param name="accessBytes">Access width in bytes (1 / 2 / 4).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void GuardEa32(ref CpuState8086 s, uint ea32, int accessBytes)
        {
            if (s.SegmentLimitFaults && (s.CR0 & 0x1u) == 0 &&
                (ulong)ea32 + (uint)accessBytes > 0x10000UL)
            {
                CheckEa32PastSegment(ref s, ea32, accessBytes);
            }
        }

        // The rare part of GuardEa32: a real-mode operand that ends past offset FFFF.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CheckEa32PastSegment(ref CpuState8086 s, uint ea32, int accessBytes)
        {
            // Phase 1b (2026-09-06): on the 80386+ the real-mode limit is
            // the CACHED one, not a fixed 64 KB. A segment loaded in
            // protected mode with a 4 GB limit keeps it after CR0.PE is
            // cleared ("unreal mode"), so an operand that fits under that
            // limit is legal. Resolved only on this rare past-64 KB path
            // so the common case stays a single compare. Pre-386 parts
            // never get here with a non-64 KB limit.
            if (s.Level >= (byte)CpuLevel.Intel80386 &&
                (ulong)ea32 + (uint)accessBytes - 1UL <= CpuState8086.RealModeLimit(ref s, Translation.SegmentRegisterIndex.ActiveSideChannel(ref s)))
            {
                return;
            }
            throw new Cpu8086FaultException(RealModeLimitVector(ref s), errorCode: 0, hasErrorCode: true);
        }

        /// <summary>
        /// The interrupt of a real-mode operand that ends past its segment: 12 through SS on the 80386
        /// and later, 13 through any other segment, and 13 for all segments on the 80286.
        /// </summary>
        /// <remarks>
        /// Measured on real chips: SingleStepTests/80286 (POP and stack operands at offset FFFFh are
        /// all interrupt 13) and SingleStepTests/80386 (interrupt 12). The active segment was set to the operand's just
        /// before; the REGISTER it names decides, so a DS operand whose selector happens to equal
        /// SS's is still 13.
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <returns>
        /// The interrupt number.
        /// </returns>
        private static byte RealModeLimitVector(ref CpuState8086 s)
        {
            return s.Level >= (byte)CpuLevel.Intel80386
                && Translation.SegmentRegisterIndex.FromSideChannel(ref s, Translation.SegmentRegisterIndex.ActiveSideChannel(ref s)) == Translation.SegmentRegisterIndex.Ss
                ? Instructions.Instructions.VectorStackFault
                : Instructions.Instructions.VectorGeneralProtection;
        }

        /// <summary>
        /// True when the 80486+ alignment check is active for a data operand:
        /// CR0.AM (bit 18) set, EFLAGS.AC set, and CPL == 3 (which V86 mode
        /// always is). CPL 0-2 never alignment-fault. #AC is raised in the data-access path.
        /// </summary>
        /// <param name="s">CPU state.</param>
        /// <returns><c>true</c> when an unaligned data operand must raise #AC.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool AlignmentCheckActive(ref CpuState8086 s)
        {
            // CR0.AM = bit 18 (0x00040000). V86 is CPL 3 by definition; protected
            // mode reads the CS RPL. Real mode (no Pmode, no Vm) never faults.
            return s.Ac
                && (s.CR0 & 0x00040000u) != 0
                && Instructions.Instructions.CurrentCpl(ref s) == 3;
        }

        /// <summary>
        /// The alignment of a word or dword operand on the 80486+: the clocks of a misaligned one, and
        /// the alignment check. When the check is active (<see cref="AlignmentCheckActive"/>) and the
        /// operand offset is not naturally aligned for its width, raise #AC (vector 17, error code 0).
        /// Byte operands are always aligned, so only the word / dword accessors call this. The #AC
        /// handler runs at CPL 0, where the check is inactive, so the fault-delivery stack pushes
        /// cannot recurse.
        /// </summary>
        /// <remarks>
        /// The clocks go by the offset alone: a segment that does not begin on a multiple of four is
        /// taken as if it did.
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">Operand offset (effective address) within the active segment.</param>
        /// <param name="accessBytes">Access width in bytes (2 or 4) — a power of two.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void CheckAlignment(ref CpuState8086 s, ushort offset, int accessBytes)
        {
            // "2-byte words split between two physical 4-byte words. These are referred to as unaligned
            // transfers" (Embedded Intel486 Processor Family Developer's Manual, section 10.1.5)
            if ((offset & 3) + accessBytes > 4 && s.Level >= (byte)CpuLevel.Intel80486)
            {
                s.Cycles += CycleTiming.ExtraClocks486.MisalignedAccess;
            }
            if (AlignmentCheckActive(ref s) && (offset & (accessBytes - 1)) != 0)
            {
                ThrowAlignmentCheck();
            }
        }

        private static void ThrowAlignmentCheck()
        {
            throw new Cpu8086FaultException(
                Instructions.Instructions.VectorAlignmentCheck, errorCode: 0, hasErrorCode: true);
        }

        // ── One translation per operand (protected mode) ─────────────────
        //
        // A word or dword whose bytes are all inside the segment limit and on one page is
        // translated once (the processor looks a page up once per access), and its bytes are
        // read or written in the same order as before. Anything else returns false and the
        // caller goes byte by byte, which raises every fault exactly as before.

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadSpan(ref CpuState8086 s, uint offset, uint length, out uint value)
        {
            if (s.Translator is Translation.ProtectedModeSegmenter pm
                && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0)
                && pm.TranslateSpan(offset, length, AccessKind.Read, Translation.SegmentRegisterIndex.ActiveRegister(ref s),
                                    out uint pa, out int space))
            {
                s.MemoryClock?.Read(ref s, pa, length);
                value = ReadPhysicalValue(ref s, pa, space, length);
                return true;
            }
            value = 0;
            return s.MemoryClock != null && TryReadRealMode(ref s, s.MemoryClock, offset, length, out value);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryWriteSpan(ref CpuState8086 s, uint offset, uint length, uint value)
        {
            if (s.Translator is Translation.ProtectedModeSegmenter pm
                && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0)
                && pm.TranslateSpan(offset, length, AccessKind.Write, Translation.SegmentRegisterIndex.ActiveRegister(ref s),
                                    out uint pa, out int space))
            {
                s.MemoryClock?.Write(ref s, pa, length);
                WritePhysicalValue(ref s, pa, space, length, value);
                return true;
            }
            return s.MemoryClock != null && TryWriteRealMode(ref s, s.MemoryClock, offset, length, value);
        }

        // Real mode on a 486 that waits for memory: an operand inside the segment is one access or, across
        // a 4-byte limit, two, not one for each byte. Not when its bytes lie on both sides of a megabyte
        // limit, where the A20 gate may part them. Without a memory clock the byte by byte way stays.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryReadRealMode(ref CpuState8086 s, CycleTiming.MemoryClock486 clock, uint offset, uint length, out uint value)
        {
            value = 0;
            if (!IsOneRealModeAccess(ref s, offset, length, out uint linear)) return false;
            clock.Read(ref s, linear, length);
            value = ReadPhysicalValue(ref s, linear, 0, length);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool TryWriteRealMode(ref CpuState8086 s, CycleTiming.MemoryClock486 clock, uint offset, uint length, uint value)
        {
            if (!IsOneRealModeAccess(ref s, offset, length, out uint linear)) return false;
            clock.Write(ref s, linear, length);
            WritePhysicalValue(ref s, linear, 0, length, value);
            return true;
        }

        private static bool IsOneRealModeAccess(ref CpuState8086 s, uint offset, uint length, out uint linear)
        {
            linear = 0;
            if (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0 || offset + length > 0x10000u) return false;
            linear = ActiveLinear(ref s, offset);
            return (linear & 0x000FFFFFu) + length <= 0x00100000u;
        }

        // ── 32-bit-offset access (Phase 4.2 — 32-bit "big" stack) ────────
        //
        // These mirror the byte/word/dword helpers but take a full 32-bit
        // segment offset. They are used ONLY by the stack primitives when the
        // SS descriptor's B bit is set (a 32-bit stack in 80386+ protected
        // mode), where ESP can exceed 0xFFFF and the 16-bit-offset path cannot
        // represent the address. A 32-bit stack is always in protected mode, so
        // these always route through the translator (no real-mode flat-bus
        // fallback) and never apply the 64 KB segment-end wrap.

        /// <summary>
        /// Tell whether an operand at a 32-bit-address-size offset must go through the 32-bit
        /// offset accessors (<see cref="ReadDword32"/> and the others): true when its LAST byte
        /// lies above offset FFFF, not only its first.
        /// </summary>
        /// <remarks>
        /// With a 32-bit address size the offset of each byte of an operand is a 32-bit sum,
        /// so a dword at FFFD ends at 10000. The 16-bit accessors wrap the bytes past FFFF to
        /// offset 0 of the segment, which is right only for a 16-bit address size. Before
        /// 2026-11-18 the callers tested the first byte only: under DOS 6.22 a 32-bit-address
        /// dword copy (ECX down by one per dword, as REP MOVSD counts; the instruction bytes
        /// were not read) with ES base 0 and EDI = 0000FFFD put its fourth byte at ES:0000 and left
        /// linear 10000 unchanged, which corrupted a file read Quake made through that buffer.
        /// The segment limit is checked before this (<see cref="GuardEa32"/>).
        /// </remarks>
        /// <param name="a32">True when the address size is 32 bits.</param>
        /// <param name="offset">The operand's 32-bit offset (effective address or ESI / EDI).</param>
        /// <param name="bytes">The operand size in bytes (1, 2 or 4).</param>
        /// <returns>True to use the 32-bit offset accessors.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool NeedsOffset32(bool a32, uint offset, int bytes)
        {
            return a32 && offset > 0x10000u - (uint)bytes;
        }

        /// <summary>Read a byte at a 32-bit <paramref name="offset"/> within the active segment (protected mode only).</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">32-bit segment offset.</param>
        /// <returns>The byte read, or 0 if a translation fault was raised.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadByte32(ref CpuState8086 s, uint offset)
        {
            IAddressTranslator? t = s.Translator;
            if (t != null)
            {
                return ReadTranslated(ref s, t, offset);
            }
            return ReadBus(ref s, ActiveLinear(ref s, offset));
        }

        /// <summary>
        /// Check that a write at <paramref name="offset"/> in the stack segment would succeed, and raise
        /// its fault if not, without writing anything.
        /// </summary>
        /// <remarks>
        /// ENTER needs this: "#PF(fault-code) If a page fault occurs or if a write using the final
        /// value of the stack pointer (within the current stack segment) would cause a page fault",
        /// and "#SS(0) If the new value of the SP or ESP register is outside the stack segment
        /// limit" (Intel SDM vol. 2, ENTER). A segment fault on SS comes out of
        /// <see cref="RaiseDataFault"/> as #SS(0). The check translates as a write, so on a page
        /// whose dirty bit is clear it sets that bit, as a real write would; whether a real 486
        /// sets it for this check alone is not known (not verified).
        /// Only protected mode faults here; real mode has no translator fault to raise.
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">The stack offset to check: a 32-bit ESP, or a 16-bit SP zero-extended.</param>
        public static void ProbeStackWrite(ref CpuState8086 s, uint offset)
        {
            Translation.SegmentRegisterIndex.Use(ref s, Translation.SegmentRegisterIndex.Ss);
            IAddressTranslator? t = s.Translator;
            if (t == null || (s.CR0 & 0x1u) == 0)
            {
                return;
            }
            if (!t.Translate(offset, AccessKind.Write, Translation.SegmentRegisterIndex.ActiveSideChannel(ref s),
                             out _, out _, out TranslationFault fault))
            {
                RaiseDataFault(ref s, (ushort)offset, fault, isWrite: true);
            }
        }

        /// <summary>Write a byte at a 32-bit <paramref name="offset"/> within the active segment (protected mode only).</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">32-bit segment offset.</param>
        /// <param name="value">Byte to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteByte32(ref CpuState8086 s, uint offset, byte value)
        {
            IAddressTranslator? t = s.Translator;
            if (t != null)
            {
                WriteTranslated(ref s, t, offset, value);
                return;
            }
            WriteBus(ref s, ActiveLinear(ref s, offset), value);
        }

        /// <summary>Read a 16-bit little-endian word at a 32-bit stack offset.</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">32-bit segment offset.</param>
        /// <returns>The word read.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadWord32(ref CpuState8086 s, uint offset)
        {
            CheckAlignment(ref s, (ushort)offset, 2);
            if (TryReadSpan(ref s, offset, 2, out uint w)) return (ushort)w;
            byte lo = ReadByte32(ref s, offset);
            byte hi = ReadByte32(ref s, offset + 1u);
            return (ushort)(lo | (hi << 8));
        }

        /// <summary>Write a 16-bit little-endian word at a 32-bit stack offset.</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">32-bit segment offset.</param>
        /// <param name="value">Word to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteWord32(ref CpuState8086 s, uint offset, ushort value)
        {
            CheckAlignment(ref s, (ushort)offset, 2);
            if (TryWriteSpan(ref s, offset, 2, value)) return;
            WriteByte32(ref s, offset, (byte)value);
            WriteByte32(ref s, offset + 1u, (byte)(value >> 8));
        }

        /// <summary>Read a 32-bit little-endian dword at a 32-bit stack offset.</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">32-bit segment offset.</param>
        /// <returns>The dword read.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadDword32(ref CpuState8086 s, uint offset)
        {
            CheckAlignment(ref s, (ushort)offset, 4);
            if (TryReadSpan(ref s, offset, 4, out uint d)) return d;
            byte b0 = ReadByte32(ref s, offset);
            byte b1 = ReadByte32(ref s, offset + 1u);
            byte b2 = ReadByte32(ref s, offset + 2u);
            byte b3 = ReadByte32(ref s, offset + 3u);
            return (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
        }

        /// <summary>Write a 32-bit little-endian dword at a 32-bit stack offset.</summary>
        /// <param name="s">CPU state.</param>
        /// <param name="offset">32-bit segment offset.</param>
        /// <param name="value">Dword to write.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteDword32(ref CpuState8086 s, uint offset, uint value)
        {
            CheckAlignment(ref s, (ushort)offset, 4);
            if (TryWriteSpan(ref s, offset, 4, value)) return;
            WriteByte32(ref s, offset, (byte)value);
            WriteByte32(ref s, offset + 1u, (byte)(value >> 8));
            WriteByte32(ref s, offset + 2u, (byte)(value >> 16));
            WriteByte32(ref s, offset + 3u, (byte)(value >> 24));
        }

        // ── Word access (16-bit, little-endian) ──────────────────────────

        /// <summary>
        /// 80286+ real-mode segment-end straddle guard. When the current CPU
        /// faults on segment-limit violations (<see cref="CpuState8086.SegmentLimitFaults"/>)
        /// and we are in real mode (CR0.PE = 0), a multi-byte access whose last
        /// byte would lie past offset 0xFFFF straddles the fixed 64 KB segment
        /// limit and raises #GP(0). The 8086 / 80186 instead wrap the offset to
        /// 0 (their callers below handle that). For a word
        /// <paramref name="accessBytes"/> is 2 (faults only at offset 0xFFFF);
        /// for a dword it is 4 (faults at offsets 0xFFFD..0xFFFF).
        /// </summary>
        /// <param name="s">CPU state carrying the latched fault selector.</param>
        /// <param name="offset">Operand offset within the active segment.</param>
        /// <param name="accessBytes">Access width in bytes (2 or 4).</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void GuardSegmentEndStraddle(ref CpuState8086 s, ushort offset, int accessBytes)
        {
            // The last byte index exceeds 0xFFFF.
            if (offset > (ushort)(0x10000 - accessBytes))
            {
                CheckSegmentEndStraddle(ref s, offset, accessBytes);
            }
        }

        // The rare part of GuardSegmentEndStraddle: the operand's last byte is past offset FFFF.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CheckSegmentEndStraddle(ref CpuState8086 s, ushort offset, int accessBytes)
        {
            // Real mode (PE=0): the fixed 64 KB limit of the 80286 and later.
            if (s.SegmentLimitFaults && (s.CR0 & 0x1u) == 0)
            {
                // Phase 1b (2026-09-06): an 80386+ "unreal mode" segment whose
                // cached limit is above 64 KB does not fault on a word that
                // runs past offset 0xFFFF — the cached limit is the real one
                // (see GuardEa32). Resolved only on this rare straddle path.
                if (s.Level >= (byte)CpuLevel.Intel80386 &&
                    (uint)offset + (uint)accessBytes - 1u <= CpuState8086.RealModeLimit(ref s, Translation.SegmentRegisterIndex.ActiveSideChannel(ref s)))
                {
                    return;
                }
                throw new Cpu8086FaultException(RealModeLimitVector(ref s), errorCode: 0, hasErrorCode: true);
            }

            // Protected and virtual-8086 mode, a 16-bit offset: the second byte's offset is
            // computed in 16 bits, so FFFF + 1 came out as 0, inside the limit, and the access
            // wrapped to the start of the segment. On the 486 an operand crossing offset
            // 65,535 is "a general-protection exception if the segment is a data segment ...
            // or a stack exception if the segment is a stack segment" (i486 PRM 1992, chapter
            // 23 item 7, 486prm.txt lines 21240-21250; SegmentEndCrossingTests, 2026-11-09).
            // A segment whose limit reaches past FFFF does not fault here. When the segment
            // register is not known nothing is checked, as before.
            if ((s.CR0 & 0x1u) != 0)
            {
                byte index = Translation.SegmentRegisterIndex.Active(ref s);
                if (index == Translation.SegmentRegisterIndex.None)
                {
                    return;
                }
                Translation.SegmentRegisterIndex.Shadow(ref s, index, out _, out uint limit, out ushort access);
                // An expand-down data segment (type bits: data, expand-down) holds the
                // offsets above its limit, so a byte past FFFF is outside it whatever the limit.
                bool expandDown = (access & 0x1C) == 0x14;
                if (!expandDown && (uint)offset + (uint)accessBytes - 1u <= limit)
                {
                    return;
                }
                byte vector = index == Translation.SegmentRegisterIndex.Ss
                    ? Instructions.Instructions.VectorStackFault
                    : Instructions.Instructions.VectorGeneralProtection;
                throw new Cpu8086FaultException(vector, errorCode: 0, hasErrorCode: true);
            }
        }

        /// <summary>
        /// Read a 16-bit little-endian word at <paramref name="offset"/>.
        /// When <paramref name="offset"/> is 0xFFFF, the high byte wraps to
        /// offset 0x0000 of the same segment — 8086 / 80186 silicon behaviour.
        /// On the 80286+ the same straddle raises #GP(0) instead (see
        /// <see cref="GuardSegmentEndStraddle"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadWord(ref CpuState8086 s, ushort offset)
        {
            GuardSegmentEndStraddle(ref s, offset, 2);
            CheckAlignment(ref s, offset, 2);

            // Split when straddling the segment-end wrap (8086 silicon
            // behaviour: offset 0xFFFF + 1 wraps to 0x0000 same segment).
            // Two single-byte accesses keep the translator's contract simple
            // and produce the correct physical-address sequence.
            if (offset == 0xFFFF)
            {
                byte lo = ReadByte(ref s, 0xFFFF);
                byte hi = ReadByte(ref s, 0x0000);
                return (ushort)(lo | (hi << 8));
            }

            IAddressTranslator? t = s.Translator;
            if (t != null && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0))
            {
                if (TryReadSpan(ref s, offset, 2, out uint w)) return (ushort)w;
                byte lo = ReadByte(ref s, offset);
                byte hi = ReadByte(ref s, (ushort)(offset + 1));
                return (ushort)(lo | (hi << 8));
            }

            uint linear = ActiveLinear(ref s, offset);
            s.MemoryClock?.Read(ref s, linear, 2);
            if (s.A20ClearMask != 0 && (linear & 0x000FFFFFu) == 0x000FFFFFu)
            {
                // A word at the top of the first megabyte with the A20 line low: its second
                // byte is at address bit 20 set, which the gate takes away, so it comes from
                // address 0 (the 8086 wrap the gate exists for).
                byte lo = ReadBus(ref s, linear);
                byte hi = ReadBus(ref s, (linear + 1u) & ~s.A20ClearMask);
                return (ushort)(lo | (hi << 8));
            }
            if (s.PagedMemory != null && s.PagedMemory.TryReadWord(linear, out ushort word))
            {
                return word;
            }
            return s.DataBus.ReadMemory16(linear);
        }

        /// <summary>
        /// Write a 16-bit little-endian word at <paramref name="offset"/>.
        /// When <paramref name="offset"/> is 0xFFFF, the high byte wraps to
        /// offset 0x0000 of the same segment — 8086 / 80186 silicon behaviour.
        /// On the 80286+ the same straddle raises #GP(0) (see
        /// <see cref="GuardSegmentEndStraddle"/>).
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteWord(ref CpuState8086 s, ushort offset, ushort value)
        {
            GuardSegmentEndStraddle(ref s, offset, 2);
            CheckAlignment(ref s, offset, 2);
            if (offset == 0xFFFF)
            {
                WriteByte(ref s, 0xFFFF, (byte)value);
                WriteByte(ref s, 0x0000, (byte)(value >> 8));
                return;
            }

            IAddressTranslator? t = s.Translator;
            if (t != null && (s.PhysicalBus != null || (s.CR0 & 0x1u) != 0))
            {
                if (TryWriteSpan(ref s, offset, 2, value)) return;
                WriteByte(ref s, offset, (byte)value);
                WriteByte(ref s, (ushort)(offset + 1), (byte)(value >> 8));
                return;
            }

            uint linear = ActiveLinear(ref s, offset);
            s.MemoryClock?.Write(ref s, linear, 2);
            if (s.A20ClearMask != 0 && (linear & 0x000FFFFFu) == 0x000FFFFFu)
            {
                // As in ReadWord: the second byte wraps to address 0 through the A20 gate.
                WriteBus(ref s, linear, (byte)value);
                WriteBus(ref s, (linear + 1u) & ~s.A20ClearMask, (byte)(value >> 8));
                return;
            }
            if (s.PagedMemory != null && s.PagedMemory.TryWriteWord(linear, value))
            {
                return;
            }
            s.DataBus.WriteMemory16(linear, value);
        }

        // ── Dword access (32-bit, little-endian — 80386+) ────────────────
        //
        // Real-mode 80386+ segmentation still produces a 20-bit linear
        // address (segment selector treated as a 16-bit base shifted left
        // 4). 80386+ protected-mode flat code uses the segmenter's
        // descriptor-driven translation — wiring a ProtectedModeSegmenter
        // : IAddressTranslator is the future expansion path; the call
        // sites here are unchanged because they already route through the
        // pluggable Translator. The 16-bit ushort offset parameter is
        // preserved on the 16-bit-address-mode paths (Wave 4.5a 8086 /
        // 80186 / 80286); 80386+ 32-bit-address-mode handlers will use
        // ReadDwordAt32 / WriteDwordAt32 added in Wave 4.5b once those
        // handlers land. For Wave 4.5a the 16-bit-offset surface is
        // sufficient — protected-mode 32-bit addresses simply pass an
        // address that happens to fit in 16 bits within the segment, and
        // the segmenter handles the linear arithmetic.

        /// <summary>
        /// Read a 32-bit little-endian dword at <paramref name="offset"/>.
        /// Decomposes into 4 single-byte reads so the translator's
        /// per-byte contract is honoured (including the 8086 segment-end
        /// wrap that splits the access at the 0xFFFF boundary). For 80386+
        /// protected-mode flat memory the byte-by-byte path is still
        /// faithful — the translator yields the contiguous physical
        /// address sequence the CPU would issue.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadDword(ref CpuState8086 s, ushort offset)
        {
            // 80286+ real mode: a dword whose last byte passes offset 0xFFFF
            // straddles the segment limit and raises #GP(0). 8086/80186 wrap.
            GuardSegmentEndStraddle(ref s, offset, 4);
            CheckAlignment(ref s, offset, 4);
            // One translation when the dword is inside one page (protected mode only; a
            // dword past offset 0xFFFC wraps or straddles and goes byte by byte).
            if (offset <= 0xFFFC && s.Translator != null && TryReadSpan(ref s, offset, 4, out uint d)) return d;
            // Split across the segment-end wrap if the dword straddles
            // 0xFFFF. Cleanest correct path: four byte reads using the
            // 16-bit-offset wrap rules baked into ReadByte.
            byte b0 = ReadByte(ref s, offset);
            byte b1 = ReadByte(ref s, (ushort)(offset + 1));
            byte b2 = ReadByte(ref s, (ushort)(offset + 2));
            byte b3 = ReadByte(ref s, (ushort)(offset + 3));
            return (uint)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
        }

        /// <summary>
        /// Write a 32-bit little-endian dword at <paramref name="offset"/>.
        /// Same decomposition as <see cref="ReadDword"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteDword(ref CpuState8086 s, ushort offset, uint value)
        {
            // 80286+ real mode: a dword straddling offset 0xFFFF raises #GP(0).
            GuardSegmentEndStraddle(ref s, offset, 4);
            CheckAlignment(ref s, offset, 4);
            if (offset <= 0xFFFC && s.Translator != null && TryWriteSpan(ref s, offset, 4, value)) return;
            WriteByte(ref s, offset, (byte)value);
            WriteByte(ref s, (ushort)(offset + 1), (byte)(value >> 8));
            WriteByte(ref s, (ushort)(offset + 2), (byte)(value >> 16));
            WriteByte(ref s, (ushort)(offset + 3), (byte)(value >> 24));
        }
    }
}
