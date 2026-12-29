//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.Common;
using RetroCore.SystemBus;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The registers an instruction is said to read and write (<c>ND100RegisterUse</c>), held against
    /// what the instruction does: every instruction word is run with random registers and memory, and
    /// again with one register changed. A register is read when changing it changes anything else, or
    /// the value written to it; it is written when its value changes.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100RegisterUseTests
    {
        private const int MemoryBytes = 0x40000;   // two banks of 64 K words
        private const int Level = 5;
        private const ushort Start = 0x4000;
        private const ushort Init = 0xC05C;   // 140134
        private const int Outcomes = 12;

        // What the page tables are filled with. Some instructions write such a word two words into the
        // list element they are at; at this one element it would make the list go round.
        private const ushort PageTableWord = 0xF9A6;
        private const ushort ListedAtPageTableWord = PageTableWord - 2;

        // For what only shows with fitting values: a page that is there, a decimal number.
        private const int MostTries = 15_000;

        private static readonly char[] Names = { 'A', 'D', 'T', 'X', 'B', 'L' };

        private byte[] _memory = null!;
        private byte[] _filled = null!;
        private byte[] _after = null!;
        private ushort[] _shadowAfter = null!;
        private ushort[] _shadowFilled = null!;
        private CpuND100 _cpu = null!;
        private Registers _regs = null!;
        private Random _random = null!;
        private Numeric.NumericPresentation _baseBefore;

        [SetUp]
        public void SetUp() => _baseBefore = Numeric.currentNumericPresentation;

        [TearDown]
        public void TearDown() => Numeric.currentNumericPresentation = _baseBefore;

        [TestCase(CpuND100.FPPType.FPP48)]
        [TestCase(CpuND100.FPPType.FPP32)]
        public void EveryInstruction_UsesTheRegistersItIsSaidToUse(CpuND100.FPPType floatSize)
        {
            MakeCpu(floatSize);
            StringBuilder wrong = new StringBuilder();
            Dictionary<string, uint> seen = new Dictionary<string, uint>();
            Dictionary<string, uint> said = new Dictionary<string, uint>();
            Dictionary<string, List<ushort>> words = new Dictionary<string, List<ushort>>();
            int instructions = 0;
            for (int word = 0; word < 0x10000; word++)
            {
                FetchedInstruction fetched = _cpu.CreateInstruction(Start, (ushort)word, false);
                if (fetched.Instruction == null || ChangesTheWholeMachine(fetched.Instruction) || IsUndocumentedStatusBit(word)) continue;
                instructions++;
                ND100RegisterUse.Of(fetched, Level, floatSize == CpuND100.FPPType.FPP48, out uint reads, out uint writes);
                Observe((ushort)word, 2, out uint seenRead, out uint seenWritten);
                if ((seenRead & ~reads) != 0 || (seenWritten & ~writes) != 0)
                {
                    if (wrong.Length < 4000) wrong.AppendLine(Describe(fetched, word) + " also reads " + Text(seenRead & ~reads) + ", writes " + Text(seenWritten & ~writes));
                }

                // A shift by nothing changes nothing: what is said must be seen in one of the words
                // that are the same but for a number.
                string group = fetched.Instruction.OpCodeName + ": reads " + Text(reads) + ", writes " + Text(writes);
                // Two uses that nothing can show: AND with a register that is cleared first gives 0
                // whatever the source is, and IRR DA on the own level copies A to itself.
                if (fetched.Instruction.OpCodeName == "RAND" && (word & 0x40) != 0) reads = 0;
                if (fetched.Instruction.OpCodeName == "IRR" && reads == writes) continue;
                said[group] = reads | (writes << 16);
                if (!words.TryGetValue(group, out List<ushort>? same)) words[group] = same = new List<ushort>();
                same.Add((ushort)word);
                seen.TryGetValue(group, out uint before);
                seen[group] = before | seenRead | (seenWritten << 16);
            }

            Dictionary<string, uint>.Enumerator e = said.GetEnumerator();
            while (e.MoveNext())
            {
                string group = e.Current.Key;
                uint never = e.Current.Value & ~seen[group];
                List<ushort> same = words[group];
                for (int i = 0; i < MostTries && never != 0; i++)
                {
                    Observe(same[i % same.Count], 1, out uint seenRead, out uint seenWritten);
                    never &= ~(seenRead | (seenWritten << 16));
                }
                if (never != 0) wrong.AppendLine(e.Current.Key + "; never seen: read " + Text(never & 0xFFFF) + ", written " + Text(never >> 16));
            }

            Assert.That(instructions, Is.GreaterThan(50000));
            Assert.That(wrong.ToString(), Is.Empty);
        }

        // These change the interrupt or paging system, talk to cards, or carry out another word.
        private static bool ChangesTheWholeMachine(Instruction instruction)
        {
            switch (instruction.instrType)
            {
                case InstrType.IOInstruction:
                case InstrType.IOInstruction16:
                case InstrType.AccumulatorTransferInstruction:
                    return true;
            }
            switch (instruction.OpCodeName)
            {
                case "MON":
                case "WAIT":
                case "OPCOM":
                case "LWCS":
                case "ION":
                case "IOF":
                case "PON":
                case "POF":
                case "PION":
                case "PIOF":
                case "SEX":
                case "REX":
                case "IDENT PL10":
                case "IDENT PL11":
                case "IDENT PL12":
                case "IDENT PL13":
                case "EXR":
                    return true;
                default:
                    return false;
            }
        }

        // The bit instructions on status bits 10 to 17 (octal): no manual describes them, and the
        // processor class stops there in a debug build.
        private static bool IsUndocumentedStatusBit(int word) => (word & 0xF847) == 0xF840;

        private void Observe(ushort word, int trials, out uint reads, out uint writes)
        {
            reads = 0;
            writes = 0;
            Span<ushort> before = stackalloc ushort[6];
            Span<ushort> other = stackalloc ushort[6];
            Span<ushort> first = stackalloc ushort[Outcomes];
            Span<ushort> second = stackalloc ushort[Outcomes];
            for (int t = 0; t < trials; t++)
            {
                for (int i = 0; i < before.Length; i++) before[i] = RandomValue();
                for (int i = 1; i <= 4; i++)
                {
                    // INIT has its four values after it.
                    ushort value = word == Init ? RandomValue() : (ushort)0;
                    _filled[(Start + i) * 2] = (byte)(value >> 8);
                    _filled[(Start + i) * 2 + 1] = (byte)value;
                }
                byte flags = (byte)(_random.Next(256) & 0x7F);
                if (!Run(word, before, flags, first)) continue;
                _memory.AsSpan().CopyTo(_after);
                _regs.pagingTables.shadowRam.AsSpan().CopyTo(_shadowAfter);
                for (int i = 0; i < before.Length; i++)
                {
                    uint bit = ND100RegisterUse.BitOf(Names[i].ToString());
                    if (first[i] != before[i]) writes |= bit;

                    before.CopyTo(other);
                    if (_random.Next(2) == 0) other[i] ^= (ushort)(1 << _random.Next(16));
                    while (other[i] == before[i] || other[i] == ListedAtPageTableWord) other[i] = RandomValue();
                    if (!Run(word, other, flags, second)) continue;

                    bool written = first[i] != before[i] || second[i] != other[i];
                    if (written && first[i] != second[i]) reads |= bit;
                    for (int k = 0; k < Outcomes; k++)
                    {
                        if (k != i && first[k] != second[k]) reads |= bit;
                    }
                    if (!_memory.AsSpan().SequenceEqual(_after) || !_regs.pagingTables.shadowRam.AsSpan().SequenceEqual(_shadowAfter)) reads |= bit;
                }
            }
        }

        // False when the word ended in an interrupt of the processor: an address outside memory.
        private bool Run(ushort word, ReadOnlySpan<ushort> values, byte flags, Span<ushort> outcome)
        {
            _filled.AsSpan().CopyTo(_memory);
            _shadowFilled.AsSpan().CopyTo(_regs.pagingTables.shadowRam);   // the page tables, at the top of the addresses
            _memory[Start * 2] = (byte)(word >> 8);
            _memory[Start * 2 + 1] = (byte)word;

            GeneralRegisters now = _regs.currentRegisters;
            now.A = values[0];
            now.D = values[1];
            now.T = values[2];
            now.X = values[3];
            now.B = values[4];
            now.L = values[5];
            now.P = Start;
            now.STS.WriteBits(flags);
            _regs.IID = 0;
            _regs.CMBUK = 0;
            _regs.STBNK = 0;
            _regs.STSRT = 0;

            FetchedInstruction fetched = _cpu.FetchInstruction(Start);
            _regs.fetchedInstructionRef = fetched;
            try
            {
                _cpu.ExecuteDecodedInstruction(fetched);
            }
            catch (CPUException)
            {
                return false;
            }
            if (_regs.IID != 0) return false;

            outcome[0] = now.A;
            outcome[1] = now.D;
            outcome[2] = now.T;
            outcome[3] = now.X;
            outcome[4] = now.B;
            outcome[5] = now.L;
            outcome[6] = now.P;
            outcome[7] = now.STS.ReadBits();
            outcome[8] = (ushort)_regs.CMBUK;
            outcome[9] = (ushort)_regs.STBNK;
            outcome[10] = (ushort)_regs.STSRT;
            outcome[11] = _regs.generalRegisters[Level + 1].T;
            return true;
        }

        // Small numbers for bits, counts and bank numbers, also below zero; the rest anywhere.
        private ushort AnyValue()
        {
            int kind = _random.Next(5);
            if (kind == 0) return (ushort)_random.Next(20);
            if (kind == 1) return (ushort)((_random.Next(256) << 8) | _random.Next(2));
            if (kind == 2) return (ushort)-_random.Next(20);
            return (ushort)_random.Next(0x10000);
        }

        private ushort RandomValue()
        {
            ushort value = AnyValue();
            return value == ListedAtPageTableWord ? (ushort)0 : value;
        }

        private void MakeCpu(CpuND100.FPPType floatSize)
        {
            _random = new Random(1234);
            _memory = new byte[MemoryBytes];
            _filled = new byte[MemoryBytes];
            _after = new byte[MemoryBytes];
            // Zeros; numbers; and decimal digits, two in a byte (the last may be a sign) or as text, for
            // the decimal instructions. A word is zero or more than its own address: some instructions
            // follow a list from word to word, and a list that goes round never ends.
            for (int i = 0; i < MemoryBytes; i += 2)
            {
                int address = (i >> 1) & 0xFFFF;
                int high;
                int low;
                switch ((i >> 3) % 5)
                {
                    case 0:
                    case 1: continue;
                    case 2: high = _random.Next(256); low = _random.Next(256); break;
                    case 3: high = DecimalDigits(); low = DecimalDigits(); break;
                    default: high = '0' + _random.Next(10); low = '0' + _random.Next(10); break;
                }
                int value = (high << 8) | low;
                if (value <= address || value == ListedAtPageTableWord) continue;
                _filled[i] = (byte)high;
                _filled[i + 1] = (byte)low;
            }
            RetroCore.SystemBus.SystemBus bus = new MachineBuilder().Memory().Ram(0, MemoryBytes - 1, _memory, "RAM").Build();
            _cpu = new CpuND100(bus, CpuND100.CpuType.ND110CX, CpuND100.MMSType.MMS2, floatSize);
            _regs = (Registers)_cpu.CpuRegisters;
            _regs.SetProgramlevel(Level);
            _shadowAfter = new ushort[_regs.pagingTables.shadowRam.Length];
            _shadowFilled = new ushort[_shadowAfter.Length];
            for (int i = 0; i < _shadowFilled.Length; i++)
            {
                if (_random.Next(2) == 0) _shadowFilled[i] = PageTableWord;
            }
            for (int i = 0; i < _cpu.VersnInstallationNumber.Length; i++) _cpu.VersnInstallationNumber[i] = (byte)i;
        }

        private int DecimalDigits() => (_random.Next(10) << 4) | (_random.Next(3) == 0 ? 12 + _random.Next(2) : _random.Next(10));

        private static string Describe(FetchedInstruction fetched, int word)
        {
            return fetched.Instruction!.OpCodeName + " (" + Convert.ToString(word, 8).PadLeft(6, '0') + ")";
        }

        private static string Text(uint bits)
        {
            string text = "";
            for (int i = 0; i < Names.Length; i++)
            {
                if ((bits & ND100RegisterUse.BitOf(Names[i].ToString())) != 0) text += Names[i];
            }
            return text.Length == 0 ? "none" : text;
        }
    }
}
