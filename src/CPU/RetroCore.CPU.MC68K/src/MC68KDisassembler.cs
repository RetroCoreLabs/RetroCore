// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// MC68K disassembler — formats opcodes fetched from a system bus into
    /// human-readable assembly text.
    /// </summary>
    /// <remarks>
    /// Uses the 3-layer EA architecture: EADecoder (structural) + EAFormat (text)
    /// via <see cref="InstructionFormatter"/>. Reads instruction words through a
    /// <see cref="Mc68kCodeReader"/> and carries a <see cref="CpuLevel"/> so it can resolve
    /// CPU-variant-specific opcodes (68010 MOVEC, 68020 bitfield, 68040 cache, …).
    /// <para>The reader is either flat (constructed from an <see cref="ISystemBus"/> —
    /// standalone / test use) or translator-aware (constructed from a live
    /// <see cref="MC68KCpu"/>), so disassembly works on MMU machines whose RAM/ROM lives in
    /// a physical memory space reached via the CPU's address translator.</para>
    /// </remarks>
    public class MC68KDisassembler : DisassemblerBase
    {
        private readonly Mc68kCodeReader _reader;
        private readonly CpuLevel _level;

        // Reusable fetched instruction to avoid allocations.
        private readonly MC68KFetchedInstruction _fetchBuffer = new MC68KFetchedInstruction();

        /// <summary>
        /// Construct a disassembler that reads the flat bus directly (no address
        /// translation). Suitable for flat-memory machines and standalone / test use.
        /// </summary>
        /// <param name="bus">System bus the disassembler reads instruction words through.</param>
        /// <param name="level">Target CPU level — controls which 68010+/68020+/68040+ opcodes are recognised.</param>
        public MC68KDisassembler(ISystemBus bus, CpuLevel level = CpuLevel.M68000)
        {
            _reader = new Mc68kCodeReader(bus);
            _level = level;
        }

        /// <summary>
        /// Construct a disassembler bound to a live CPU: instruction words are read through
        /// the CPU's active address translator (the same logical view it executes from), so
        /// code on an MMU/space machine — e.g. the Atari ST — disassembles correctly instead
        /// of rendering 0xFFFF (ILLEGAL) off an empty flat bus.
        /// </summary>
        /// <param name="cpu">The owning CPU whose translator + physical bus are consulted live.</param>
        /// <param name="level">Target CPU level — controls which 68010+/68020+/68040+ opcodes are recognised.</param>
        public MC68KDisassembler(MC68KCpu cpu, CpuLevel level = CpuLevel.M68000)
        {
            _reader = new Mc68kCodeReader(cpu);
            _level = level;
        }

        /// <inheritdoc/>
        public override Dictionary<uint, string> Disassemble(uint address, uint endAddress)
        {
            Dictionary<uint, string> result = new Dictionary<uint, string>();
            StringBuilder sb = new StringBuilder(64);

            while (address < endAddress)
            {
                sb.Clear();
                int size = FormatAt(address, sb);
                if (size <= 0) break;
                result[address] = sb.ToString();
                uint here = address;
                address += (uint)size;

                // At the top of the address space the sum starts again at 0, which is below any end address.
                if (address < here) break;
            }

            return result;
        }

        /// <inheritdoc/>
        public override string DisassembleSingleInstruction(uint address)
        {
            StringBuilder sb = new StringBuilder(64);
            int size = FormatAt(address, sb);
            if (size <= 0) return "???";
            return sb.ToString();
        }

        /// <inheritdoc/>
        public override string GetMnemonicOnly(uint address)
        {
            // The 68K formatter emits "MNEMONIC.S operands" with no leading prefix token,
            // so the first whitespace-delimited token is the bare mnemonic (e.g. "MOVE.L").
            return ExtractMnemonic(DisassembleSingleInstruction(address));
        }

        /// <summary>
        /// Format a single instruction at <paramref name="address"/> into <paramref name="builder"/>.
        /// Returns the total byte length of the formatted instruction (opcode + extension words),
        /// or 0 if the address could not be decoded.
        /// </summary>
        private int FormatAt(uint address, StringBuilder builder)
        {
            _fetchBuffer.Clear();
            _fetchBuffer.Address = address;
            _fetchBuffer.Opcode = _reader.ReadMemory16(address);

            string text = InstructionFormatter.Format(_fetchBuffer.Opcode, _reader, address, _level, out int totalSize);
            _fetchBuffer.Size = totalSize;
            builder.Append(text);
            return totalSize;
        }

        /// <summary>
        /// Format the raw instruction bytes (opcode + extension words) as
        /// space-separated 16-bit hex words — useful for listing output.
        /// </summary>
        public string FormatBytes(uint address, int size)
        {
            StringBuilder builder = new StringBuilder(size);
            for (int offset = 0; offset < size; offset += 2)
            {
                if (offset > 0) builder.Append(' ');
                ushort word = _reader.ReadMemory16(address + (uint)offset);
                builder.Append(word.ToString("X4"));
            }
            return builder.ToString();
        }
    }

    /// <summary>
    /// MC68K-specific fetched-instruction record.
    /// </summary>
    /// <remarks>
    /// Carries 68K-specific fields (instruction address, opcode word, total size in
    /// bytes) on top of the neutral <see cref="FetchedInstructionBase"/>. Used as a
    /// pooled scratch buffer by <see cref="MC68KDisassembler"/>.
    /// </remarks>
    public class MC68KFetchedInstruction : FetchedInstructionBase
    {
        /// <summary>Instruction address.</summary>
        public uint Address { get; internal set; }

        /// <summary>Raw opcode word.</summary>
        public ushort Opcode { get; internal set; }

        /// <summary>Total instruction size in bytes (opcode + extension words).</summary>
        public int Size { get; internal set; }

        /// <inheritdoc/>
        public override void Clear()
        {
            base.Clear();
            Address = 0;
            Opcode = 0;
            Size = 0;
        }
    }
}
