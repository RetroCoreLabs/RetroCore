//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;
using RetroCore.Common;
using RetroCore.SystemBus;

namespace RetroCore.CPU.RiscV;

/// <summary>
/// Little-endian memory access. Three-tier MMU dispatch per the Option E architecture
/// (see retrocore-cpu-mmu skill + SPARC MemoryAccess.cs).
/// </summary>
/// <remarks>
/// MMU dispatch precedence:
///  - Paging first: when satp is not Bare and the access runs below M-mode, <see cref="PageTranslation"/> turns the virtual address into a physical one (Sv32 or Sv39). Page faults are raised there.
///  - If <see cref="CpuStateRiscV.Translator"/> is non-null, route the address through it with <c>cpu.PrivMode</c> as the side-channel and dispatch the resulting (pa, space) to <c>PhysicalBus.ReadPhysical*</c> / <c>WritePhysical*</c>. The RISC-V machines leave it null; it was the plug-in surface before Sv32 and Sv39 were built in.
///  - Otherwise fall through to <see cref="RetroCore.Abstractions.ISystemBus.ReadMemory(uint)"/> directly. This is the flat-bus path every non-MMU test exercises — zero regression for the v1 perf gate.
/// <para>On translation fault the CPU records the matching RISC-V access-fault
/// trap via <see cref="TrapHandling.RaiseException"/>.</para>
/// <para>Every access is then checked against PMP (Vol II section 2.1.7) on its physical
/// address; a refusal is the same access fault. M-mode with no locked PMP entry skips the
/// check after one compare.</para>
/// <para>Misaligned halfword, word and doubleword accesses are done in hardware (Vol I, RV32I
/// "Load and Store Instructions", lets the EEI choose): the aligned path costs one test, and a
/// misaligned one goes to <see cref="ReadMisaligned"/> / <see cref="WriteMisaligned"/>, which
/// move one byte at a time.</para>
/// <para>Addresses are XLEN wide; the handlers pass an RV32 address zero-extended. The bus and
/// the translator take 32-bit addresses, so this hart's address space is 32 bits. An address
/// above it has no memory behind it and raises the access fault of its kind, as any empty
/// physical address does (Vol II "Physical Memory Attributes"). Only RV64 code can form one.</para>
/// </remarks>
internal static class MemoryAccess
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseLoadFault(ref CpuStateRiscV cpu, ulong vaddr, TranslationFault fault)
    {
        if (Logger.IsLogEnabled(Logger.LogLevel.CPU)) Logger.Log($"[RISC-V MMU] Load fault VA=0x{vaddr:X8} fault={fault}", Logger.LogLevel.CPU);
        TrapHandling.RaiseException(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseStoreFault(ref CpuStateRiscV cpu, ulong vaddr, TranslationFault fault)
    {
        if (Logger.IsLogEnabled(Logger.LogLevel.CPU)) Logger.Log($"[RISC-V MMU] Store fault VA=0x{vaddr:X8} fault={fault}", Logger.LogLevel.CPU);
        TrapHandling.RaiseException(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseFetchFault(ref CpuStateRiscV cpu, ulong vaddr, TranslationFault fault)
    {
        if (Logger.IsLogEnabled(Logger.LogLevel.CPU)) Logger.Log($"[RISC-V MMU] Fetch fault VA=0x{vaddr:X8} fault={fault}", Logger.LogLevel.CPU);
        TrapHandling.RaiseException(ref cpu, ExceptionCause.InstructionAccessFault, vaddr);
    }

    // A PMP refusal, an address above the 32-bit address space, or an address nothing answers
    // at, is an access fault of the same kind, with the virtual address in mtval.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseAccessFault(ref CpuStateRiscV cpu, ExceptionCause cause, ulong vaddr)
    {
        if (Logger.IsLogEnabled(Logger.LogLevel.CPU)) Logger.Log($"[RISC-V] {cause} VA=0x{vaddr:X8}", Logger.LogLevel.CPU);
        TrapHandling.RaiseException(ref cpu, cause, vaddr);
    }

    // True when the hart may reach these bytes straight in the RAM array (CpuRiscV.DirectRam):
    // the bus has the window open and all of them lie in it. RAM always answers, so the
    // no-memory check is not needed after a direct access. The hart is little-endian.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Direct(ref CpuStateRiscV cpu, uint address, int size, out byte[] ram, out int offset)
    {
        DirectMemoryWindow? window = cpu.DirectRam;
        if (window != null)
        {
            byte[]? data = window.Data;
            uint at = address - window.Start;
            if (data != null && at <= (uint)(data.Length - size))
            {
                ram = data;
                offset = (int)at;
                return true;
            }
        }
        ram = null!;
        offset = 0;
        return false;
    }

    // After a bus access: true when memory answered. When it did not, the bus has called
    // CpuRiscV.SignalNoMemory, and the access fault of this kind is raised with the virtual
    // address. Callers clear cpu.NoMemory just before their bus access (BeginBusAccess).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Answered(ref CpuStateRiscV cpu, ExceptionCause cause, ulong vaddr)
    {
        if (cpu.NoMemory == 0) return true;
        RaiseAccessFault(ref cpu, cause, vaddr);
        return false;
    }

    // Called just before each bus access the hart makes: a miss is then known to be its own
    // (see Answered), and a run of decoded instructions ends after this one (LeftRam).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void BeginBusAccess(ref CpuStateRiscV cpu)
    {
        cpu.NoMemory = 0;
        cpu.LeftRam = 1;
    }

    // After a load or a store straight in the RAM array: the JIT's page tables may take the page
    // (JitMemoryTables says when). One field test while the JIT is off.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void NoteLoad(ref CpuStateRiscV cpu, ulong vaddr, uint address, byte priv)
    {
        JitMemoryTables? jit = cpu.JitMemory;
        if (jit != null) jit.NoteLoad(ref cpu, vaddr, address, priv);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void NoteStore(ref CpuStateRiscV cpu, ulong vaddr, uint address, byte priv)
    {
        JitMemoryTables? jit = cpu.JitMemory;
        if (jit != null) jit.NoteStore(ref cpu, vaddr, address, priv);
    }

    // True when any byte of the access lies above the 32-bit address space.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Beyond32(ulong address, int size) => ((address + (ulong)(size - 1)) >> 32) != 0;

    // Virtual to physical: through the page tables when satp is not Bare and the access runs
    // below M-mode, else the same address. A physical address above the 32-bit space is an
    // access fault with the virtual address in the trap value. False when a trap is pending.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ToPhysical(ref CpuStateRiscV cpu, ulong vaddr, int size, MemoryOperation op, byte priv, ExceptionCause accessFault, out uint address)
    {
        ulong pa = vaddr;
        if (cpu.Csrs.PagingMode != 0 && priv != CpuStateRiscV.PRIV_M && !PageTranslation.Translate(ref cpu, vaddr, op, priv, out pa))
        {
            address = 0;
            return false;
        }
        if (Beyond32(pa, size))
        {
            RaiseAccessFault(ref cpu, accessFault, vaddr);
            address = 0;
            return false;
        }
        address = (uint)pa;
        return true;
    }

    // Privilege for loads and stores: MPP when mstatus.MPRV is set (Vol II section 2.1.1.6.4).
    // Fetches always use the current privilege.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte DataPriv(ref CpuStateRiscV cpu)
    {
        uint mstatus = cpu.Csrs.Mstatus;
        return (mstatus & CSRFile.MSTATUS_MPRV) != 0
            ? (byte)((mstatus & CSRFile.MSTATUS_MPP) >> CSRFile.MSTATUS_MPP_SHIFT)
            : cpu.PrivMode;
    }

    // True when PMP refuses the access. M-mode with no locked entry is always allowed, so the
    // common case costs one compare and one field test.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool PmpDenies(ref CpuStateRiscV cpu, uint pa, int size, byte priv, byte permission)
    {
        CSRFile csrs = cpu.Csrs;
        if (priv == CpuStateRiscV.PRIV_M && !csrs.PmpLocksMachine) return false;
        return !csrs.PmpAllows(pa, size, priv, permission);
    }

    /// <summary>
    /// Fetches the 32-bit instruction word at PC. Does not advance PC.
    /// </summary>
    /// <remarks>
    /// On a fetch fault the trap is recorded and 0 returned; ExecuteOne sees
    /// <see cref="CpuStateRiscV.TrapPending"/> and runs nothing.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint FetchInstruction(ref CpuStateRiscV cpu) => Fetch(ref cpu, cpu.PC, 4);

    /// <summary>
    /// Fetches the instruction at PC on a hart with the C extension: one 16-bit parcel, and a
    /// second one only when the first says the instruction is 32 bits long. Does not advance PC.
    /// </summary>
    /// <returns>
    /// The 16-bit instruction zero-extended, or the 32-bit instruction.
    /// </returns>
    /// <remarks>
    /// With C, PC is only 2-byte aligned, so a 32-bit instruction can cross a page or a PMP
    /// boundary. Each parcel is checked on its own: a fault on the second one reports pc+2 in
    /// mtval while mepc stays at the instruction (Vol II, "Machine Trap Value Register").
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint FetchCompressed(ref CpuStateRiscV cpu)
    {
        ulong address = cpu.PC;
        uint low = Fetch(ref cpu, address, 2);
        if ((low & 0x3u) != 0x3u) return low;   // a 16-bit instruction, or a fault (0)
        return low | (Fetch(ref cpu, address + 2, 2) << 16);
    }

    // One fetch of 2 or 4 bytes at address. On a fault the trap is recorded and 0 returned.
    // A fetch never crosses a page (2 bytes at an even address, or 4 at a multiple of 4), so a
    // fetch from the page the last one came from, at the same privilege, reuses its checked
    // physical page (see TranslationCache.FetchTag).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Fetch(ref CpuStateRiscV cpu, ulong address, int size)
    {
        CSRFile csrs = cpu.Csrs;
        if ((csrs.TriggerArm & CSRFile.MCONTROL_EXECUTE) != 0 && Trigger.Fires(ref cpu, address, size, CSRFile.MCONTROL_EXECUTE)) return 0;
        byte priv = cpu.PrivMode;
        TranslationCache tlb = csrs.Tlb;
        ulong fetchTag = (address >> 12) + 1;
        if (tlb.FetchTag == fetchTag && tlb.FetchPriv == priv && cpu.Translator == null)
        {
            uint cached = (uint)(tlb.FetchPage | (address & 0xFFF));
            if (Direct(ref cpu, cached, size, out byte[] code, out int at))
            {
                return size == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(at));
            }
            BeginBusAccess(ref cpu);
            uint hit = size == 4 ? cpu.Bus.ReadMemory32(cached) : cpu.Bus.ReadMemory16(cached);
            return Answered(ref cpu, ExceptionCause.InstructionAccessFault, address) ? hit : 0;
        }
        if (!ToPhysical(ref cpu, address, size, MemoryOperation.Fetch, priv, ExceptionCause.InstructionAccessFault, out uint pc)) return 0;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(pc, AccessKind.InstructionFetch, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseFetchFault(ref cpu, pc, fault);
                return 0;
            }
            if (PmpDenies(ref cpu, pa, size, priv, CSRFile.PMP_X))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.InstructionAccessFault, address);
                return 0;
            }
            BeginBusAccess(ref cpu);
            uint word = size == 4 ? cpu.PhysicalBus!.ReadPhysical32(pa, space) : cpu.PhysicalBus!.ReadPhysical16(pa, space);
            return Answered(ref cpu, ExceptionCause.InstructionAccessFault, address) ? word : 0;
        }
        if (PmpDenies(ref cpu, pc, size, priv, CSRFile.PMP_X))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.InstructionAccessFault, address);
            return 0;
        }
        // Remember the page when it went through the page tables and PMP lets the whole page run.
        if (csrs.PagingMode != 0 && priv != CpuStateRiscV.PRIV_M && csrs.PmpPageAllows(pc >> 12, priv, CSRFile.PMP_X))
        {
            tlb.FetchTag = fetchTag;
            tlb.FetchPage = pc & ~0xFFFul;
            tlb.FetchPriv = priv;
        }
        if (Direct(ref cpu, pc, size, out byte[] ram, out int offset))
        {
            return size == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan(offset)) : BinaryPrimitives.ReadUInt16LittleEndian(ram.AsSpan(offset));
        }
        BeginBusAccess(ref cpu);
        uint fetched = size == 4 ? cpu.Bus.ReadMemory32(pc) : cpu.Bus.ReadMemory16(pc);
        return Answered(ref cpu, ExceptionCause.InstructionAccessFault, address) ? fetched : 0;
    }

    // ── Byte Access ──────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadByte(ref CpuStateRiscV cpu, ulong vaddr)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_LOAD) != 0 && Trigger.Fires(ref cpu, vaddr, 1, CSRFile.MCONTROL_LOAD)) return 0;
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 1, MemoryOperation.Load, priv, ExceptionCause.LoadAccessFault, out uint address)) return 0;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Read, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseLoadFault(ref cpu, address, fault);
                return 0;
            }
            if (PmpDenies(ref cpu, pa, 1, priv, CSRFile.PMP_R))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
                return 0;
            }
            BeginBusAccess(ref cpu);
            byte b = cpu.PhysicalBus!.ReadPhysical(pa, space);
            return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? b : (byte)0;
        }
        if (PmpDenies(ref cpu, address, 1, priv, CSRFile.PMP_R))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
            return 0;
        }
        if (Direct(ref cpu, address, 1, out byte[] ram, out int offset))
        {
            NoteLoad(ref cpu, vaddr, address, priv);
            return ram[offset];
        }
        BeginBusAccess(ref cpu);
        byte value = cpu.DataBus.ReadMemory(address);
        return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? value : (byte)0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteByte(ref CpuStateRiscV cpu, ulong vaddr, byte value)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_STORE) != 0 && Trigger.Fires(ref cpu, vaddr, 1, CSRFile.MCONTROL_STORE)) return;
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 1, MemoryOperation.Store, priv, ExceptionCause.StoreAccessFault, out uint address)) return;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Write, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseStoreFault(ref cpu, address, fault);
                return;
            }
            if (PmpDenies(ref cpu, pa, 1, priv, CSRFile.PMP_W))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
                return;
            }
            BeginBusAccess(ref cpu);
            cpu.PhysicalBus!.WritePhysical(pa, space, value);
            Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (PmpDenies(ref cpu, address, 1, priv, CSRFile.PMP_W))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (Direct(ref cpu, address, 1, out byte[] ram, out int offset))
        {
            ram[offset] = value;
            NoteStore(ref cpu, vaddr, address, priv);
            return;
        }
        BeginBusAccess(ref cpu);
        cpu.DataBus.WriteMemory(address, value);
        Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
    }

    // ── Halfword Access (16-bit, little-endian) ──────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort ReadHalf(ref CpuStateRiscV cpu, ulong vaddr)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_LOAD) != 0 && Trigger.Fires(ref cpu, vaddr, 2, CSRFile.MCONTROL_LOAD)) return 0;
        if ((vaddr & 0x1u) != 0) return (ushort)ReadMisaligned(ref cpu, vaddr, 2);
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 2, MemoryOperation.Load, priv, ExceptionCause.LoadAccessFault, out uint address)) return 0;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Read, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseLoadFault(ref cpu, address, fault);
                return 0;
            }
            if (PmpDenies(ref cpu, pa, 2, priv, CSRFile.PMP_R))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
                return 0;
            }
            BeginBusAccess(ref cpu);
            ushort h = cpu.PhysicalBus!.ReadPhysical16(pa, space);
            return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? h : (ushort)0;
        }
        if (PmpDenies(ref cpu, address, 2, priv, CSRFile.PMP_R))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
            return 0;
        }
        if (Direct(ref cpu, address, 2, out byte[] ram, out int offset))
        {
            NoteLoad(ref cpu, vaddr, address, priv);
            return BinaryPrimitives.ReadUInt16LittleEndian(ram.AsSpan(offset));
        }
        BeginBusAccess(ref cpu);
        ushort half = cpu.DataBus.ReadMemory16(address);
        return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? half : (ushort)0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteHalf(ref CpuStateRiscV cpu, ulong vaddr, ushort value)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_STORE) != 0 && Trigger.Fires(ref cpu, vaddr, 2, CSRFile.MCONTROL_STORE)) return;
        if ((vaddr & 0x1u) != 0) { WriteMisaligned(ref cpu, vaddr, 2, value); return; }
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 2, MemoryOperation.Store, priv, ExceptionCause.StoreAccessFault, out uint address)) return;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Write, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseStoreFault(ref cpu, address, fault);
                return;
            }
            if (PmpDenies(ref cpu, pa, 2, priv, CSRFile.PMP_W))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
                return;
            }
            BeginBusAccess(ref cpu);
            cpu.PhysicalBus!.WritePhysical16(pa, space, value);
            Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (PmpDenies(ref cpu, address, 2, priv, CSRFile.PMP_W))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (Direct(ref cpu, address, 2, out byte[] ram, out int offset))
        {
            BinaryPrimitives.WriteUInt16LittleEndian(ram.AsSpan(offset), value);
            NoteStore(ref cpu, vaddr, address, priv);
            return;
        }
        BeginBusAccess(ref cpu);
        cpu.DataBus.WriteMemory16(address, value);
        Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
    }

    // ── Word Access (32-bit, little-endian) ──────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReadWord(ref CpuStateRiscV cpu, ulong vaddr)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_LOAD) != 0 && Trigger.Fires(ref cpu, vaddr, 4, CSRFile.MCONTROL_LOAD)) return 0;
        if ((vaddr & 0x3u) != 0) return (uint)ReadMisaligned(ref cpu, vaddr, 4);
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 4, MemoryOperation.Load, priv, ExceptionCause.LoadAccessFault, out uint address)) return 0;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Read, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseLoadFault(ref cpu, address, fault);
                return 0;
            }
            if (PmpDenies(ref cpu, pa, 4, priv, CSRFile.PMP_R))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
                return 0;
            }
            BeginBusAccess(ref cpu);
            uint w = cpu.PhysicalBus!.ReadPhysical32(pa, space);
            return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? w : 0;
        }
        if (PmpDenies(ref cpu, address, 4, priv, CSRFile.PMP_R))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
            return 0;
        }
        if (Direct(ref cpu, address, 4, out byte[] ram, out int offset))
        {
            NoteLoad(ref cpu, vaddr, address, priv);
            return BinaryPrimitives.ReadUInt32LittleEndian(ram.AsSpan(offset));
        }
        BeginBusAccess(ref cpu);
        uint word = cpu.DataBus.ReadMemory32(address);
        return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? word : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteWord(ref CpuStateRiscV cpu, ulong vaddr, uint value)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_STORE) != 0 && Trigger.Fires(ref cpu, vaddr, 4, CSRFile.MCONTROL_STORE)) return;
        if ((vaddr & 0x3u) != 0) { WriteMisaligned(ref cpu, vaddr, 4, value); return; }
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 4, MemoryOperation.Store, priv, ExceptionCause.StoreAccessFault, out uint address)) return;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Write, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseStoreFault(ref cpu, address, fault);
                return;
            }
            if (PmpDenies(ref cpu, pa, 4, priv, CSRFile.PMP_W))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
                return;
            }
            BeginBusAccess(ref cpu);
            cpu.PhysicalBus!.WritePhysical32(pa, space, value);
            Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (PmpDenies(ref cpu, address, 4, priv, CSRFile.PMP_W))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (Direct(ref cpu, address, 4, out byte[] ram, out int offset))
        {
            BinaryPrimitives.WriteUInt32LittleEndian(ram.AsSpan(offset), value);
            NoteStore(ref cpu, vaddr, address, priv);
            return;
        }
        BeginBusAccess(ref cpu);
        cpu.DataBus.WriteMemory32(address, value);
        Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
    }

    // ── Doubleword Access (64-bit, little-endian; RV64 only) ─────────
    // The bus moves at most 32 bits, so a doubleword is two word transfers, low word first.
    // An aligned doubleword never crosses a page, so one translation and one PMP check cover it.

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong ReadDouble(ref CpuStateRiscV cpu, ulong vaddr)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_LOAD) != 0 && Trigger.Fires(ref cpu, vaddr, 8, CSRFile.MCONTROL_LOAD)) return 0;
        if ((vaddr & 0x7u) != 0) return ReadMisaligned(ref cpu, vaddr, 8);
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 8, MemoryOperation.Load, priv, ExceptionCause.LoadAccessFault, out uint address)) return 0;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Read, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseLoadFault(ref cpu, address, fault);
                return 0;
            }
            if (PmpDenies(ref cpu, pa, 8, priv, CSRFile.PMP_R))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
                return 0;
            }
            BeginBusAccess(ref cpu);
            uint lo = cpu.PhysicalBus!.ReadPhysical32(pa, space);
            ulong d = lo | ((ulong)cpu.PhysicalBus.ReadPhysical32(pa + 4, space) << 32);
            return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? d : 0;
        }
        if (PmpDenies(ref cpu, address, 8, priv, CSRFile.PMP_R))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.LoadAccessFault, vaddr);
            return 0;
        }
        if (Direct(ref cpu, address, 8, out byte[] ram, out int offset))
        {
            NoteLoad(ref cpu, vaddr, address, priv);
            return BinaryPrimitives.ReadUInt64LittleEndian(ram.AsSpan(offset));
        }
        BeginBusAccess(ref cpu);
        uint low = cpu.DataBus.ReadMemory32(address);
        ulong dword = low | ((ulong)cpu.DataBus.ReadMemory32(address + 4) << 32);
        return Answered(ref cpu, ExceptionCause.LoadAccessFault, vaddr) ? dword : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteDouble(ref CpuStateRiscV cpu, ulong vaddr, ulong value)
    {
        if ((cpu.Csrs.TriggerArm & CSRFile.MCONTROL_STORE) != 0 && Trigger.Fires(ref cpu, vaddr, 8, CSRFile.MCONTROL_STORE)) return;
        if ((vaddr & 0x7u) != 0) { WriteMisaligned(ref cpu, vaddr, 8, value); return; }
        byte priv = DataPriv(ref cpu);
        if (!ToPhysical(ref cpu, vaddr, 8, MemoryOperation.Store, priv, ExceptionCause.StoreAccessFault, out uint address)) return;
        IAddressTranslator? t = cpu.Translator;
        if (t != null)
        {
            if (!t.Translate(address, AccessKind.Write, priv,
                             out uint pa, out int space, out TranslationFault fault))
            {
                RaiseStoreFault(ref cpu, address, fault);
                return;
            }
            if (PmpDenies(ref cpu, pa, 8, priv, CSRFile.PMP_W))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
                return;
            }
            BeginBusAccess(ref cpu);
            cpu.PhysicalBus!.WritePhysical32(pa, space, (uint)value);
            cpu.PhysicalBus.WritePhysical32(pa + 4, space, (uint)(value >> 32));
            Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (PmpDenies(ref cpu, address, 8, priv, CSRFile.PMP_W))
        {
            RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
            return;
        }
        if (Direct(ref cpu, address, 8, out byte[] ram, out int offset))
        {
            BinaryPrimitives.WriteUInt64LittleEndian(ram.AsSpan(offset), value);
            NoteStore(ref cpu, vaddr, address, priv);
            return;
        }
        BeginBusAccess(ref cpu);
        cpu.DataBus.WriteMemory32(address, (uint)value);
        cpu.DataBus.WriteMemory32(address + 4, (uint)(value >> 32));
        Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
    }

    // ── Atomic accesses (A extension) ────────────────────────────────

    /// <summary>
    /// Checks and translates the address of an LR, SC or AMO, raising the trap when it is refused.
    /// </summary>
    /// <param name="cpu">
    /// Hart state.
    /// </param>
    /// <param name="vaddr">
    /// Virtual address, XLEN wide.
    /// </param>
    /// <param name="size">
    /// 4 or 8.
    /// </param>
    /// <param name="kind">
    /// Which of the three kinds of atomic access this is.
    /// </param>
    /// <param name="pa">
    /// Physical address when the check passes.
    /// </param>
    /// <param name="space">
    /// Physical address space when the check passes.
    /// </param>
    /// <returns>
    /// True when the access may go ahead; false when a trap is now pending.
    /// </returns>
    /// <remarks>
    /// Rules (Vol I chapter "A", Vol II "Physical Memory Attributes"):
    ///  - the address must be naturally aligned; this hart raises address-misaligned, not access-fault, the first of the two the spec allows.
    ///  - LR faults as a load. SC and the AMOs fault as a store ("store/AMO"), even for the read half of an AMO.
    ///  - an AMO needs read and write permission.
    ///  - a trigger match ranks above the misaligned exception (Sdtrig "Priority"); an AMO matches a load or a store trigger.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static bool TranslateAtomic(ref CpuStateRiscV cpu, ulong vaddr, int size, AtomicKind kind, out uint pa, out int space)
    {
        pa = 0;
        space = 0;
        bool load = kind == AtomicKind.LoadReserved;
        int arm = kind switch
        {
            AtomicKind.LoadReserved => CSRFile.MCONTROL_LOAD,
            AtomicKind.StoreConditional => CSRFile.MCONTROL_STORE,
            _ => CSRFile.MCONTROL_LOAD | CSRFile.MCONTROL_STORE,
        };
        if ((cpu.Csrs.TriggerArm & arm) != 0 && Trigger.Fires(ref cpu, vaddr, size, arm)) return false;
        if ((vaddr & (ulong)(size - 1)) != 0)
        {
            TrapHandling.RaiseException(ref cpu, load ? ExceptionCause.LoadAddressMisaligned : ExceptionCause.StoreAddressMisaligned, vaddr);
            return false;
        }
        ExceptionCause accessFault = load ? ExceptionCause.LoadAccessFault : ExceptionCause.StoreAccessFault;
        byte priv = DataPriv(ref cpu);
        // An AMO needs W in the page table; W without R is reserved, so W implies R as well.
        if (!ToPhysical(ref cpu, vaddr, size, load ? MemoryOperation.Load : MemoryOperation.Store, priv, accessFault, out uint address)) return false;
        pa = address;
        IAddressTranslator? t = cpu.Translator;
        if (t != null && !t.Translate(address, load ? AccessKind.Read : AccessKind.Write, priv, out pa, out space, out TranslationFault fault))
        {
            if (load) RaiseLoadFault(ref cpu, address, fault);
            else RaiseStoreFault(ref cpu, address, fault);
            return false;
        }
        bool denied = kind switch
        {
            AtomicKind.LoadReserved => PmpDenies(ref cpu, pa, size, priv, CSRFile.PMP_R),
            AtomicKind.StoreConditional => PmpDenies(ref cpu, pa, size, priv, CSRFile.PMP_W),
            _ => PmpDenies(ref cpu, pa, size, priv, CSRFile.PMP_R) || PmpDenies(ref cpu, pa, size, priv, CSRFile.PMP_W),
        };
        if (denied)
        {
            RaiseAccessFault(ref cpu, accessFault, vaddr);
            return false;
        }
        // The page went through the same translation and PMP checks a plain load (LR) or store
        // (SC, AMO) makes, so the JIT's page tables may take it as after one: a word only ever
        // touched by atomics, such as a lock, would otherwise never be in them, and every atomic
        // on it would leave generated code. Note takes the page only when it lies in the RAM array.
        if (t == null)
        {
            if (load) NoteLoad(ref cpu, vaddr, address, priv);
            else NoteStore(ref cpu, vaddr, address, priv);
        }
        return true;
    }

    /// <summary>
    /// Reads 4 or 8 bytes at a physical address that <see cref="TranslateAtomic"/> returned.
    /// </summary>
    /// <param name="cpu">
    /// Hart state.
    /// </param>
    /// <param name="pa">
    /// Physical address.
    /// </param>
    /// <param name="space">
    /// Physical address space.
    /// </param>
    /// <param name="size">
    /// 4 or 8.
    /// </param>
    /// <param name="accessFault">
    /// The fault to raise when nothing answers: load for LR, store/AMO for an AMO.
    /// </param>
    /// <param name="vaddr">
    /// The virtual address, for the trap value.
    /// </param>
    /// <returns>
    /// The value, zero-extended; 0 when a trap is now pending.
    /// </returns>
    internal static ulong ReadAtomic(ref CpuStateRiscV cpu, uint pa, int space, int size, ExceptionCause accessFault, ulong vaddr)
    {
        BeginBusAccess(ref cpu);
        ulong value;
        if (cpu.Translator == null)
        {
            ulong low = cpu.DataBus.ReadMemory32(pa);
            value = size == 4 ? low : low | ((ulong)cpu.DataBus.ReadMemory32(pa + 4) << 32);
        }
        else
        {
            ulong lo = cpu.PhysicalBus!.ReadPhysical32(pa, space);
            value = size == 4 ? lo : lo | ((ulong)cpu.PhysicalBus.ReadPhysical32(pa + 4, space) << 32);
        }
        return Answered(ref cpu, accessFault, vaddr) ? value : 0;
    }

    /// <summary>
    /// Writes 4 or 8 bytes at a physical address that <see cref="TranslateAtomic"/> returned.
    /// </summary>
    /// <param name="cpu">
    /// Hart state.
    /// </param>
    /// <param name="pa">
    /// Physical address.
    /// </param>
    /// <param name="space">
    /// Physical address space.
    /// </param>
    /// <param name="size">
    /// 4 or 8.
    /// </param>
    /// <param name="value">
    /// The value; only the low <paramref name="size"/> bytes are written.
    /// </param>
    /// <param name="vaddr">
    /// The virtual address, for the trap value. Nothing answering is a store/AMO access fault.
    /// </param>
    internal static void WriteAtomic(ref CpuStateRiscV cpu, uint pa, int space, int size, ulong value, ulong vaddr)
    {
        BeginBusAccess(ref cpu);
        if (cpu.Translator == null)
        {
            cpu.DataBus.WriteMemory32(pa, (uint)value);
            if (size == 8) cpu.DataBus.WriteMemory32(pa + 4, (uint)(value >> 32));
        }
        else
        {
            cpu.PhysicalBus!.WritePhysical32(pa, space, (uint)value);
            if (size == 8) cpu.PhysicalBus.WritePhysical32(pa + 4, space, (uint)(value >> 32));
        }
        Answered(ref cpu, ExceptionCause.StoreAccessFault, vaddr);
    }

    // ── Misaligned halfword / word / doubleword, done in hardware ────

    // Reads size bytes little-endian, one byte access each. A fault on any byte traps with that
    // byte's address in mtval: "the portion of the access that caused the fault" (Vol II, mtval).
    // PMP checks each byte on its own, which the spec allows for a split access (section 2.1.7.1.3).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong ReadMisaligned(ref CpuStateRiscV cpu, ulong address, int size)
    {
        ulong value = 0;
        for (int i = 0; i < size; i++)
        {
            byte b = ReadByte(ref cpu, address + (ulong)i);
            if (cpu.TrapPending != 0) return 0;
            value |= (ulong)b << (8 * i);
        }
        return value;
    }

    // Writes size bytes little-endian. Every byte is translated and PMP-checked before any is
    // written, so a translation or PMP fault leaves memory unchanged. Whether memory answers is
    // found only by the write itself: when a later byte has nothing behind it, the bytes before
    // it are already written (Nuget/BUGS.md, "RISC-V split store into a hole").
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteMisaligned(ref CpuStateRiscV cpu, ulong address, int size, ulong value)
    {
        Span<uint> pas = stackalloc uint[8];
        Span<int> spaces = stackalloc int[8];
        byte priv = DataPriv(ref cpu);
        IAddressTranslator? t = cpu.Translator;
        for (int i = 0; i < size; i++)
        {
            ulong va = address + (ulong)i;
            if (!ToPhysical(ref cpu, va, 1, MemoryOperation.Store, priv, ExceptionCause.StoreAccessFault, out uint pa)) return;
            int space = 0;
            if (t != null && !t.Translate(pa, AccessKind.Write, priv, out pa, out space, out TranslationFault fault))
            {
                RaiseStoreFault(ref cpu, va, fault);
                return;
            }
            if (PmpDenies(ref cpu, pa, 1, priv, CSRFile.PMP_W))
            {
                RaiseAccessFault(ref cpu, ExceptionCause.StoreAccessFault, va);
                return;
            }
            pas[i] = pa;
            spaces[i] = space;
        }
        // Each byte as WriteByte writes it: straight in the RAM array when it lies there (and the
        // JIT's store table may take its page), else through the bus. Before, every byte went
        // through the bus, so a page written only by misaligned stores never entered the store
        // table, and every such store also ended the decoded run (LeftRam). Measured 2026-11-01
        // on the first 2 billion desktop-boot instructions: 3.9 million calls to generated code
        // left at a store to a page the table never got, 3.7 million of them in two pages the
        // kernel's copy loop filled with misaligned doubleword stores.
        bool onBus = false;
        for (int i = 0; i < size; i++)
        {
            byte b = (byte)(value >> (8 * i));
            ulong va = address + (ulong)i;
            if (t == null && Direct(ref cpu, pas[i], 1, out byte[] ram, out int offset))
            {
                ram[offset] = b;
                NoteStore(ref cpu, va, pas[i], priv);
                continue;
            }
            if (!onBus)
            {
                BeginBusAccess(ref cpu);
                onBus = true;
            }
            if (t == null) cpu.DataBus.WriteMemory(pas[i], b);
            else cpu.PhysicalBus!.WritePhysical(pas[i], spaces[i], b);
            if (!Answered(ref cpu, ExceptionCause.StoreAccessFault, va)) return;
        }
    }
}

/// <summary>
/// The three kinds of atomic access, which differ in the trap they raise and the permission they need.
/// </summary>
internal enum AtomicKind
{
    /// <summary>
    /// LR: a load that registers a reservation.
    /// </summary>
    LoadReserved,

    /// <summary>
    /// SC: a store that happens only while the reservation holds.
    /// </summary>
    StoreConditional,

    /// <summary>
    /// AMO: a read, an operation and a write, done as one.
    /// </summary>
    Amo,
}
