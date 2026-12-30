//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using RetroCore.Abstractions.Cpu;
using RetroCore.Common;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Big-endian memory access for SPARC.
/// </summary>
/// <remarks>
/// <para>
/// MMU dispatch precedence (Option E architecture, mirrors
/// <c>RetroCore.CPU.MC68K.MemoryAccess</c>):
/// </para>
/// <list type="number">
///   <item><description>If <c>CpuState.Translator</c> is non-null and
///   <c>PhysicalBus</c> is set, route through the translator with
///   <c>cpu.ActiveASI</c> as the side-channel; dispatch the resulting
///   (pa, space) to <c>PhysicalBus.ReadPhysical*</c> / <c>WritePhysical*</c>.
///   This is the path Sun-4c (and any future SPARC MMU machine) uses.</description></item>
///   <item><description>Otherwise fall through to <c>cpu.Bus.ReadMemory*</c> /
///   <c>WriteMemory*</c> directly. This is the flat-bus path every
///   non-MMU SPARC test and the CPU-package perf gate exercise — zero
///   regression for the 940 existing tests.</description></item>
/// </list>
/// <para>
/// On a translation fault the CPU enters a Data Access Exception
/// (v7/v8) or Data Access Exception (v9) trap via <see cref="ExceptionHandling"/>
/// and the access returns a sentinel value (zero on read, no-op on write).
/// The OS trap handler is expected to clean up and re-execute the trapped
/// instruction.
/// </para>
/// <para>
/// The sentinel is never used: the fault also sets
/// <see cref="CpuState.AccessTrapTaken"/>, and every instruction handler checks
/// it after each access and returns without writing anything, so the trap is
/// precise (SPARC V8 §7.1-7.2, pp. 69-71). Only the first fault of an
/// instruction enters a trap.
/// </para>
/// </remarks>
internal static class MemoryAccess
{
    // ── ActiveASI side-channel (same pattern as 68K FunctionCode) ──
    // Before every bus access, we set cpu.ActiveASI to the correct value.
    // The machine memory handler reads this to dispatch to the right address space.
    // This keeps all accesses going through ISystemBus — no bypass delegates needed.

    /// <summary>
    /// Set the default ASI based on supervisor/user mode.
    /// Called before normal (non-alt-space) load/store/fetch operations.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetDefaultDataASI(ref CpuState cpu)
    {
        // ASI 0x0B = Supervisor Data, ASI 0x0A = User Data
        cpu.ActiveASI = IsSupervisor(ref cpu) ? 0x0B : 0x0A;
    }

    /// <summary>
    /// Whether the CPU runs in supervisor mode: PSR.S on v7 and v8, PSTATE.PRIV on v9.
    /// </summary>
    /// <param name="cpu">
    /// The CPU state.
    /// </param>
    /// <returns>
    /// <c>true</c> in supervisor mode.
    /// </returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool IsSupervisor(ref CpuState cpu)
    {
        return cpu.Version < 9
            ? (cpu.PSR & CpuState.PSR_S) != 0
            : (cpu.PSTATE & CpuState.PSTATE_PRIV) != 0;
    }

    /// <summary>
    /// Raise the SPARC Data Access Exception trap on a translation fault.
    /// Splits v7/v8 vs v9 trap entry. Always logs once via <see cref="Logger"/>
    /// at the Memory level so post-mortem inspection can find the faulting
    /// access in the trace.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseDataAccessFault(ref CpuState cpu, uint vaddr, TranslationFault fault, bool isWrite)
    {
        // One trap per instruction: the handler returns on the first fault,
        // but a multi-access helper (ReadDoubleWord) may still reach here twice.
        if (cpu.AccessTrapTaken != 0) return;
        cpu.AccessTrapTaken = 1;

        Logger.Log(
            $"[SPARC MMU] Data access fault at VA=0x{vaddr:X8} {(isWrite ? "WRITE" : "READ")} fault={fault}",
            Logger.LogLevel.CPU);
        if (cpu.Version < 9)
        {
            // V8 Table 7-1: an access error (a "peremptory error exception", section 7.6) is
            // data_access_error; every other fault is data_access_exception.
            ExceptionHandling.Trap32(ref cpu, fault == TranslationFault.AccessError
                ? ExceptionHandling.TT_DATA_ACCESS_ERROR
                : ExceptionHandling.TT_DATA_ACCESS_EXCEPTION);
        }
        else
        {
            ThrowIfV9AccessError(fault);
            ExceptionHandling.Trap64(ref cpu, ExceptionHandling.TT64_DATA_ACCESS_EXCEPTION);
        }
    }

    /// <summary>
    /// Raise the SPARC Instruction Access Exception trap on a translation
    /// fault during instruction fetch. Same log convention as the data path.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RaiseInstructionAccessFault(ref CpuState cpu, uint vaddr, TranslationFault fault)
    {
        if (cpu.AccessTrapTaken != 0) return;
        cpu.AccessTrapTaken = 1;

        Logger.Log(
            $"[SPARC MMU] Instruction access fault at VA=0x{vaddr:X8} fault={fault}",
            Logger.LogLevel.CPU);
        if (cpu.Version < 9)
        {
            // V8 Table 7-1: instruction_access_error for an access error, instruction_access_exception otherwise.
            ExceptionHandling.Trap32(ref cpu, fault == TranslationFault.AccessError
                ? ExceptionHandling.TT_INSTRUCTION_ACCESS_ERROR
                : ExceptionHandling.TT_INSTRUCTION_ACCESS);
        }
        else
        {
            ThrowIfV9AccessError(fault);
            // v9 has no dedicated instruction-access exception macro yet —
            // reuse the data path's vector until the v9 trap table grows
            // the dedicated entry.
            ExceptionHandling.Trap64(ref cpu, ExceptionHandling.TT64_DATA_ACCESS_EXCEPTION);
        }
    }

    /// <summary>
    /// An access error on the access in progress, raised as a peremptory access error (tt 0x21 / 0x29).
    /// </summary>
    /// <param name="cpu">
    /// CPU state of the access in progress.
    /// </param>
    /// <param name="isFetch">
    /// <c>true</c> for an instruction fetch (instruction_access_error, tt 0x21), <c>false</c> for
    /// a data access (data_access_error, tt 0x29). SPARC V8 Table 7-1.
    /// </param>
    /// <remarks>
    /// Reported by the machine through <see cref="SPARCCpu.SignalAccessErrorTrap"/>, for example
    /// a microSPARC SBus read timeout (TMS390S10 guide, Table 10.1). Same precise trap path as a
    /// translation fault; the VA is not known here.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void RaiseAccessError(ref CpuState cpu, bool isFetch)
    {
        if (isFetch)
        {
            RaiseInstructionAccessFault(ref cpu, cpu.PC, TranslationFault.AccessError);
        }
        else
        {
            RaiseDataAccessFault(ref cpu, 0, TranslationFault.AccessError, isWrite: false);
        }
    }

    /// <summary>
    /// The v9 trap table here has no access error entries, and nothing on a v9 CPU produces
    /// <see cref="TranslationFault.AccessError"/> yet, so one arriving is a wiring defect.
    /// </summary>
    private static void ThrowIfV9AccessError(TranslationFault fault)
    {
        if (fault == TranslationFault.AccessError)
        {
            throw new System.NotSupportedException(
                "SPARC v9: TranslationFault.AccessError has no trap entry here (the v9 access error traps are not modelled).");
        }
    }

    /// <summary>
    /// A bus error on the access in progress, raised as a blocking access exception (tt 0x01 / 0x09).
    /// </summary>
    /// <param name="cpu">
    /// CPU state of the access in progress.
    /// </param>
    /// <param name="isFetch">
    /// <c>true</c> for an instruction fetch (tt 0x01), <c>false</c> for a data access (tt 0x09).
    /// </param>
    /// <remarks>
    /// Reported by the machine through <see cref="SPARCCpu.SignalAccessError"/>. Same precise
    /// trap as a translation fault; the VA is not known here, so the log names the PC.
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static void RaiseBusError(ref CpuState cpu, bool isFetch)
    {
        if (isFetch)
        {
            RaiseInstructionAccessFault(ref cpu, cpu.PC, TranslationFault.BusError);
        }
        else
        {
            if (cpu.AccessTrapTaken != 0) return;
            cpu.AccessTrapTaken = 1;
            Logger.Log(
                $"[SPARC MMU] Data bus error at PC=0x{cpu.PC:X8}",
                Logger.LogLevel.CPU);
            if (cpu.Version < 9)
            {
                ExceptionHandling.Trap32(ref cpu, ExceptionHandling.TT_DATA_ACCESS_EXCEPTION);
            }
            else
            {
                ExceptionHandling.Trap64(ref cpu, ExceptionHandling.TT64_DATA_ACCESS_EXCEPTION);
            }
        }
    }

    /// <summary>
    /// Fetch the next 32-bit instruction word at PC. Does NOT advance PC (SPARC uses nPC model).
    /// Sets ActiveASI to supervisor/user instruction space.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint FetchInstruction(ref CpuState cpu)
    {
        // ASI 0x09 = Supervisor Instruction, ASI 0x08 = User Instruction
        cpu.ActiveASI = IsSupervisor(ref cpu) ? 0x09 : 0x08;

        ISparcMemoryPath? mp = cpu.MemoryPath;
        if (mp != null)
        {
            if (!mp.Read(cpu.PC, AccessKind.InstructionFetch, cpu.ActiveASI, 4, out uint word, out TranslationFault pathFault))
            {
                RaiseInstructionAccessFault(ref cpu, cpu.PC, pathFault);
                return 0;
            }
            return word;
        }

        if (cpu.Translator != null)
        {
            return FetchInstructionTranslated(ref cpu);
        }

        return cpu.Bus.ReadMemory32(cpu.PC);
    }

    // A load or store the CPU's data window does not answer goes the machine's own way.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Load(ref CpuState cpu, ISparcMemoryPath mp, uint address, int size, out uint value, out TranslationFault fault)
    {
        DataWindow? window = cpu.DataWindow;
        if (window != null && window.TryLoad(address, cpu.ActiveASI, size, out value))
        {
            fault = TranslationFault.None;
            return true;
        }
        return mp.Read(address, AccessKind.Read, cpu.ActiveASI, size, out value, out fault);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Store(ref CpuState cpu, ISparcMemoryPath mp, uint address, int size, uint value, out TranslationFault fault)
    {
        DataWindow? window = cpu.DataWindow;
        if (window != null && window.TryStore(address, cpu.ActiveASI, size, value))
        {
            fault = TranslationFault.None;
            return true;
        }
        return mp.Write(address, cpu.ActiveASI, size, value, out fault);
    }

    // ── Byte Access ──────────────────────────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ReadByte(ref CpuState cpu, uint address)
    {
        SetDefaultDataASI(ref cpu);

        ISparcMemoryPath? mp = cpu.MemoryPath;
        if (mp != null)
        {
            if (!Load(ref cpu, mp, address, 1, out uint data, out TranslationFault pathFault))
            {
                RaiseDataAccessFault(ref cpu, address, pathFault, isWrite: false);
                return 0;
            }
            return (byte)data;
        }

        if (cpu.Translator != null)
        {
            return ReadByteTranslated(ref cpu, address);
        }

        return cpu.Bus.ReadMemory(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteByte(ref CpuState cpu, uint address, byte value)
    {
        SetDefaultDataASI(ref cpu);

        ISparcMemoryPath? mp = cpu.MemoryPath;
        if (mp != null)
        {
            if (!Store(ref cpu, mp, address, 1, value, out TranslationFault pathFault))
            {
                RaiseDataAccessFault(ref cpu, address, pathFault, isWrite: true);
            }
            return;
        }

        if (cpu.Translator != null)
        {
            WriteByteTranslated(ref cpu, address, value);
            return;
        }

        cpu.Bus.WriteMemory(address, value);
    }

    // ── Halfword Access (16-bit, big-endian) ─────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ushort ReadHalf(ref CpuState cpu, uint address)
    {
        SetDefaultDataASI(ref cpu);

        ISparcMemoryPath? mp = cpu.MemoryPath;
        if (mp != null)
        {
            if (!Load(ref cpu, mp, address, 2, out uint data, out TranslationFault pathFault))
            {
                RaiseDataAccessFault(ref cpu, address, pathFault, isWrite: false);
                return 0;
            }
            return (ushort)data;
        }

        if (cpu.Translator != null)
        {
            return ReadHalfTranslated(ref cpu, address);
        }

        return cpu.Bus.ReadMemory16(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteHalf(ref CpuState cpu, uint address, ushort value)
    {
        SetDefaultDataASI(ref cpu);

        ISparcMemoryPath? mp = cpu.MemoryPath;
        if (mp != null)
        {
            if (!Store(ref cpu, mp, address, 2, value, out TranslationFault pathFault))
            {
                RaiseDataAccessFault(ref cpu, address, pathFault, isWrite: true);
            }
            return;
        }

        if (cpu.Translator != null)
        {
            WriteHalfTranslated(ref cpu, address, value);
            return;
        }

        cpu.Bus.WriteMemory16(address, value);
    }

    // ── Word Access (32-bit, big-endian) ─────────────────────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ReadWord(ref CpuState cpu, uint address)
    {
        SetDefaultDataASI(ref cpu);

        ISparcMemoryPath? mp = cpu.MemoryPath;
        if (mp != null)
        {
            if (!Load(ref cpu, mp, address, 4, out uint data, out TranslationFault pathFault))
            {
                RaiseDataAccessFault(ref cpu, address, pathFault, isWrite: false);
                return 0;
            }
            return data;
        }

        if (cpu.Translator != null)
        {
            return ReadWordTranslated(ref cpu, address);
        }

        return cpu.Bus.ReadMemory32(address);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteWord(ref CpuState cpu, uint address, uint value)
    {
        SetDefaultDataASI(ref cpu);

        ISparcMemoryPath? mp = cpu.MemoryPath;
        if (mp != null)
        {
            if (!Store(ref cpu, mp, address, 4, value, out TranslationFault pathFault))
            {
                RaiseDataAccessFault(ref cpu, address, pathFault, isWrite: true);
            }
            return;
        }

        if (cpu.Translator != null)
        {
            WriteWordTranslated(ref cpu, address, value);
            return;
        }

        cpu.Bus.WriteMemory32(address, value);
    }

    // ── Doubleword Access (64-bit via two 32-bit reads) ──────────────

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ulong ReadDoubleWord(ref CpuState cpu, uint address)
    {
        // ReadWord handles the translator routing for each 32-bit half;
        // splitting here keeps the dispatch logic in one place. The second
        // half is not read once the first has trapped (precise trap — see
        // CpuState.AccessTrapTaken); the caller sees the flag and discards
        // the value.
        ulong hi = (ulong)ReadWord(ref cpu, address) << 32;
        if (cpu.AccessTrapTaken != 0) return 0;
        ulong lo = ReadWord(ref cpu, address + 4);
        return hi | lo;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void WriteDoubleWord(ref CpuState cpu, uint address, ulong value)
    {
        WriteWord(ref cpu, address, (uint)(value >> 32));
        if (cpu.AccessTrapTaken != 0) return;
        WriteWord(ref cpu, address + 4, (uint)value);
    }

    // ── Accesses through an address translator ───────────────────────
    //
    // Methods of their own: the translator's results live on the stack, and inside the methods above
    // each access of a machine with a memory path would pay for clearing that room.

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint FetchInstructionTranslated(ref CpuState cpu)
    {
        IAddressTranslator t = cpu.Translator!;
        if (!t.Translate(cpu.PC, AccessKind.InstructionFetch, cpu.ActiveASI,
                         out uint pa, out int space, out TranslationFault fault))
        {
            RaiseInstructionAccessFault(ref cpu, cpu.PC, fault);
            return 0;
        }
        return cpu.PhysicalBus!.ReadPhysical32(pa, space);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte ReadByteTranslated(ref CpuState cpu, uint address)
    {
        IAddressTranslator t = cpu.Translator!;
        if (!t.Translate(address, AccessKind.Read, cpu.ActiveASI,
                         out uint pa, out int space, out TranslationFault fault))
        {
            RaiseDataAccessFault(ref cpu, address, fault, isWrite: false);
            return 0;
        }
        return cpu.PhysicalBus!.ReadPhysical(pa, space);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteByteTranslated(ref CpuState cpu, uint address, byte value)
    {
        IAddressTranslator t = cpu.Translator!;
        if (!t.Translate(address, AccessKind.Write, cpu.ActiveASI,
                         out uint pa, out int space, out TranslationFault fault))
        {
            RaiseDataAccessFault(ref cpu, address, fault, isWrite: true);
            return;
        }
        cpu.PhysicalBus!.WritePhysical(pa, space, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ushort ReadHalfTranslated(ref CpuState cpu, uint address)
    {
        IAddressTranslator t = cpu.Translator!;
        if (!t.Translate(address, AccessKind.Read, cpu.ActiveASI,
                         out uint pa, out int space, out TranslationFault fault))
        {
            RaiseDataAccessFault(ref cpu, address, fault, isWrite: false);
            return 0;
        }
        return cpu.PhysicalBus!.ReadPhysical16(pa, space);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteHalfTranslated(ref CpuState cpu, uint address, ushort value)
    {
        IAddressTranslator t = cpu.Translator!;
        if (!t.Translate(address, AccessKind.Write, cpu.ActiveASI,
                         out uint pa, out int space, out TranslationFault fault))
        {
            RaiseDataAccessFault(ref cpu, address, fault, isWrite: true);
            return;
        }
        cpu.PhysicalBus!.WritePhysical16(pa, space, value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint ReadWordTranslated(ref CpuState cpu, uint address)
    {
        IAddressTranslator t = cpu.Translator!;
        if (!t.Translate(address, AccessKind.Read, cpu.ActiveASI,
                         out uint pa, out int space, out TranslationFault fault))
        {
            RaiseDataAccessFault(ref cpu, address, fault, isWrite: false);
            return 0;
        }
        return cpu.PhysicalBus!.ReadPhysical32(pa, space);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteWordTranslated(ref CpuState cpu, uint address, uint value)
    {
        IAddressTranslator t = cpu.Translator!;
        if (!t.Translate(address, AccessKind.Write, cpu.ActiveASI,
                         out uint pa, out int space, out TranslationFault fault))
        {
            RaiseDataAccessFault(ref cpu, address, fault, isWrite: true);
            return;
        }
        cpu.PhysicalBus!.WritePhysical32(pa, space, value);
    }
}
