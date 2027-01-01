//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// SPARC disassembler — a thin <see cref="DisassemblerBase"/> wrapper around the
/// existing static <see cref="InstructionFormatter"/>.
/// </summary>
/// <remarks>
/// <para>
/// Exposes SPARC disassembly through the CPU-agnostic <see cref="DisassemblerBase"/>
/// surface so cross-CPU tooling — debugger UI, listing generator, and the unified
/// CPU execution-trace ring (<see cref="GenericDisassemblyTracer"/>) — can render
/// SPARC instructions without knowing the concrete CPU type.
/// </para>
/// <para>
/// SPARC instructions are always 32 bits and big-endian. Each call fetches the
/// instruction word through the owning CPU's bus
/// (<see cref="RetroCore.Abstractions.ISystemBus.ReadMemory32(uint)"/>)
/// and formats it with <see cref="InstructionFormatter.Disassemble(uint, uint, CpuLevel)"/>
/// using the CPU's configured <see cref="CpuLevel"/>.
/// </para>
/// </remarks>
public sealed class SPARCDisassembler : DisassemblerBase
{
    /// <summary>
    /// Owning CPU — supplies the bus (for instruction fetch) and the
    /// <see cref="CpuLevel"/> (which selects the v7/v8/v9 mnemonic set).
    /// </summary>
    private readonly SPARCCpu _cpu;

    /// <summary>
    /// Construct a disassembler bound to <paramref name="cpu"/>.
    /// </summary>
    /// <param name="cpu">The SPARC CPU whose bus and level this disassembler reads.</param>
    public SPARCDisassembler(SPARCCpu cpu)
    {
        _cpu = cpu;
    }

    /// <summary>
    /// Disassemble exactly one instruction at <paramref name="address"/> by reading
    /// the 32-bit big-endian instruction word through the CPU's bus and formatting it.
    /// </summary>
    /// <param name="address">Address of the instruction to disassemble.</param>
    /// <returns>The formatted mnemonic + operands string.</returns>
    public override string DisassembleSingleInstruction(uint address)
    {
        return InstructionFormatter.Disassemble(address, ReadInstructionWord(address), _cpu.Level);
    }

    /// <summary>
    /// Return only the bare mnemonic token for the instruction at <paramref name="address"/>.
    /// </summary>
    /// <param name="address">Address of the instruction whose mnemonic to return.</param>
    /// <returns>The first whitespace-delimited token of the formatted disassembly.</returns>
    public override string GetMnemonicOnly(uint address)
    {
        return ExtractMnemonic(DisassembleSingleInstruction(address));
    }

    /// <summary>
    /// Disassemble every instruction in the range <c>[startAddress, endAddress)</c>.
    /// SPARC instructions are a fixed 4 bytes, so the loop steps by 4.
    /// </summary>
    /// <param name="startAddress">First address to disassemble.</param>
    /// <param name="endAddress">Address one past the last instruction to disassemble.</param>
    /// <returns>A mapping of address to its formatted disassembly string.</returns>
    public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
    {
        Dictionary<uint, string> result = new Dictionary<uint, string>();
        for (uint address = startAddress; address < endAddress; address += 4)
        {
            result[address] = DisassembleSingleInstruction(address);

            // At the top of the address space the sum starts again at 0, which is below any end address.
            if (address > uint.MaxValue - 4) break;
        }
        return result;
    }

    /// <summary>
    /// Read the instruction word at a CPU-visible address the way an instruction fetch
    /// would see it, without changing any CPU or MMU state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With a translator installed, the address is VIRTUAL. It is translated with the
    /// instruction ASI of the current mode (0x09 supervisor, 0x08 user) through
    /// <see cref="RetroCore.Abstractions.Cpu.IAddressTranslator.TranslateAtContext"/>,
    /// which sets no referenced / modified bit, takes no trap and leaves
    /// <see cref="CpuState.ActiveASI"/> alone, the same cold path as
    /// <see cref="SPARCCpu.ReadByteForDebugger"/>. Using the instruction ASI matters: on
    /// a Sun-4c in boot state only a supervisor instruction fetch reaches the EPROM.
    /// </para>
    /// <para>
    /// Reading the flat bus at the virtual address instead (what this class did before)
    /// shows whatever happens to sit at that number on the flat bus, which on an MMU
    /// machine is usually nothing: the trace then printed <c>.word 0xFFFFFFFF</c> for
    /// every PROM instruction.
    /// </para>
    /// <para>
    /// The physical read is a debugger's look (<c>PeekPhysical32</c>): no device is read for real,
    /// and an address where nothing answers latches no fault.
    /// </para>
    /// </remarks>
    /// <param name="address">
    /// CPU-visible address of the instruction.
    /// </param>
    /// <returns>
    /// The 32-bit instruction word, or <c>0xFFFFFFFF</c> when the address does not translate.
    /// </returns>
    private uint ReadInstructionWord(uint address)
    {
        ref CpuState cpu = ref _cpu.State;
        RetroCore.Abstractions.Cpu.IAddressTranslator? translator = cpu.Translator;
        if (translator == null)
        {
            // A debugger read: the bus peeks, so a device is not changed by being disassembled.
            return _cpu.Bus.ReadMemory32(address, RetroCore.Abstractions.Memory.ReadFlags.Debugger);
        }

        bool supervisor = (cpu.Version < 9)
            ? (cpu.PSR & CpuState.PSR_S) != 0
            : (cpu.PSTATE & CpuState.PSTATE_PRIV) != 0;
        int asi = supervisor ? 0x09 : 0x08;
        if (translator.TranslateAtContext(address,
                RetroCore.Abstractions.Cpu.AccessKind.InstructionFetch, asi, -1,
                out uint pa, out int space, out _))
        {
            // A peek, not ReadPhysical32: no device read, no streamer record, and no unmapped
            // handler, which may latch a fault register or throw out of the disassembler.
            uint word = cpu.PhysicalBus!.PeekPhysical32(pa, space);
            for (int i = 0; i < 4 && cpu.MemoryPath != null; i++)
            {
                // Code the program has just stored may still be in a copy-back cache only; the four bytes are in one line.
                if (!cpu.MemoryPath.TryReadStoredForDebugger(pa + (uint)i, space, out byte stored)) break;
                word = (word << 8) | stored;
            }
            return word;
        }
        return 0xFFFF_FFFFu;
    }
}
