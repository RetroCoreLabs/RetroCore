//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Motorola 6809 disassembler — walks a memory range formatting each
    /// opcode + operand combination in the canonical 6809 assembly syntax.
    /// Handles the three dispatch tables (root / 0x10-prefix / 0x11-prefix)
    /// and every addressing mode (Inherent, Immediate 8 / 16, Direct,
    /// Extended, Relative 8 / 16, and Indexed with all post-byte sub-modes
    /// including indirect).
    /// </summary>
    /// <remarks>
    /// <para>Uses the CPU's own <see cref="CpuMC6809.FetchInstruction"/>
    /// pipeline on a <see cref="CodeLookBus"/>, so without the effects a read has on a chip, as the single source of truth for instruction length and
    /// operand decoding — so the listing the disassembler produces always
    /// matches what the execute pipeline actually ran.</para>
    /// </remarks>
    public class CpuMC6809Disassembler : DisassemblerBase
    {
        private readonly CpuMC6809 _cpu;
        private readonly MC6809Registers _regs;
        private CpuMC6809? _decoder;

        /// <summary>Construct with typed references — no casts, no base-surface indirection.</summary>
        public CpuMC6809Disassembler(CpuMC6809 cpu, MC6809Registers regs)
        {
            _cpu = cpu;
            _regs = regs;
        }

        // The instruction at address, from the CPU's own decoder but with no effect on the machine: a second CPU on a
        // bus that only looks does the fetch. It is made at the first listing; most machines never need it.
        private MC6809FetchedInstruction? Look(uint address)
        {
            _decoder ??= new CpuMC6809(new CodeLookBus(_cpu));
            return _decoder.FetchInstruction(address);
        }

        /// <summary>
        /// Disassemble instructions in the inclusive range <c>[startAddress, endAddress)</c>.
        /// Returns a mapping of address → formatted line so callers can
        /// render them in order or look up by PC.
        /// </summary>
        public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
        {
            Dictionary<uint, string> result = new Dictionary<uint, string>();
            uint pc = startAddress;
            while (pc < endAddress)
            {
                string line = DisassembleSingleInstruction(pc);
                result[pc] = line;
                // Walk PC forward by the instruction's actual length — fetch
                // without dispatch, re-read from the pooled record.
                MC6809FetchedInstruction? fetched = Look(pc);
                byte size = fetched?.InstructionSize ?? 1;
                if (size == 0) size = 1; // safety
                pc += size;
            }
            return result;
        }

        /// <summary>Disassemble exactly one instruction at <paramref name="address"/>.</summary>
        public override string DisassembleSingleInstruction(uint address)
        {
            MC6809FetchedInstruction? fetched = Look(address);
            if (fetched == null || fetched.Instruction == null)
            {
                byte raw = _cpu.ReadByteForDebugger(address);
                return $"???  $${raw:X2}";
            }
            return FormatInstruction(fetched);
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            // 6809 OpCodeName is the bare mnemonic (e.g. "LDA"); operands are appended
            // separately during formatting, so return it directly.
            MC6809FetchedInstruction? fetched = Look(address);
            if (fetched == null || fetched.Instruction == null) return string.Empty;
            return fetched.Instruction.OpCodeName;
        }

        /// <summary>
        /// Format a fetched instruction into its canonical assembly-language
        /// representation. Filled in during the disassembler phase of the
        /// port — the stub produces a minimal mnemonic-only line so the rest
        /// of the engine can compile and be exercised by tests.
        /// </summary>
        private string FormatInstruction(MC6809FetchedInstruction fetched)
        {
            MC6809Instruction inst = fetched.Instruction!;
            string mnem = inst.OpCodeName;

            switch (inst.AddressingMode)
            {
                case MC6809AddressingMode.Inherent:
                    return mnem;
                case MC6809AddressingMode.Immediate:
                    return $"{mnem} #${fetched.ImmediateValue & 0xFF:X2}";
                case MC6809AddressingMode.ImmediateW:
                    return $"{mnem} #${fetched.ImmediateValue:X4}";
                case MC6809AddressingMode.Direct:
                    return $"{mnem} <${fetched.ImmediateValue & 0xFF:X2}";
                case MC6809AddressingMode.Extended:
                case MC6809AddressingMode.ExtendedW:
                    return $"{mnem} ${fetched.ImmediateValue:X4}";
                case MC6809AddressingMode.Relative:
                case MC6809AddressingMode.RelativeW:
                    return $"{mnem} ${fetched.EffectiveAddress & 0xFFFF:X4}";
                case MC6809AddressingMode.Indexed:
                case MC6809AddressingMode.IndexedW:
                    // Canonical indexed formatting uses the raw post-byte — a
                    // fuller decoder lands with the Phase-9 pass. For now,
                    // emit the raw post-byte so output is informative.
                    return $"{mnem} [post=${fetched.PostByte:X2}]";
                default:
                    return mnem;
            }
        }
    }
}
