//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    /// <summary>
    /// The shared "lines before the program counter" builder. Ronny, 2026-11-22: "when the cpu
    /// is stopped it shows the current instruction and its on top - i cannot go back to the
    /// previous and see what was above it". These run it on a made-up CPU whose instruction
    /// length is the value of its first byte, so a wrong start visibly lands somewhere else.
    /// </summary>
    [TestFixture]
    public class DisassemblyWindowTests
    {
        [Test]
        public void HistoryStart_GivesLinesAbove_MarkedExecutedAndDecoded()
        {
            // 0x100: len 3, 0x103: len 1, 0x104: len 2, 0x106: len 1 (the PC), 0x107: len 1.
            LengthDisassembler dis = new LengthDisassembler(0x100, new byte[] { 3, 0, 0, 1, 2, 0, 1, 1 }, 4, 1);
            uint[] history = { 0x100, 0x106 };   // ran 0x100, then the current 0x106 (not run)
            List<DisassemblyLine> lines = DisassemblyWindow.Build(dis, history, null, 0x106, 3, 2, 0x106);

            Assert.That(Addresses(lines), Is.EqualTo(new uint[] { 0x100, 0x103, 0x104, 0x106, 0x107 }));
            Assert.That(lines[0].Kind, Is.EqualTo(DisassemblyLineKind.Executed));
            Assert.That(lines[1].Kind, Is.EqualTo(DisassemblyLineKind.Decoded));
            Assert.That(lines[3].Kind, Is.EqualTo(DisassemblyLineKind.Current));
        }

        [Test]
        public void NoKnownStart_GuessesAStartThatLandsOnThePc_MarkedUnsure()
        {
            // Bytes 0x200..0x207 are all length-2 instructions; PC 0x206. A guess from an odd
            // address would land on 0x207, so only an even start is accepted.
            LengthDisassembler dis = new LengthDisassembler(0x200, new byte[] { 2, 0, 2, 0, 2, 0, 2, 0 }, 4, 1);
            List<DisassemblyLine> lines = DisassemblyWindow.Build(dis, ReadOnlySpan<uint>.Empty, null, 0x206, 2, 1, 0x206);

            Assert.That(Addresses(lines), Is.EqualTo(new uint[] { 0x202, 0x204, 0x206 }));
            Assert.That(lines[0].Kind, Is.EqualTo(DisassemblyLineKind.Unsure));
            Assert.That(lines[1].Kind, Is.EqualTo(DisassemblyLineKind.Unsure));
            Assert.That(lines[2].Kind, Is.EqualTo(DisassemblyLineKind.Current));
        }

        [Test]
        public void FixedLengthCpu_GoesBackByTheSize_MarkedDecoded()
        {
            LengthDisassembler dis = new LengthDisassembler(0x1000, new byte[] { 4, 0, 0, 0, 4, 0, 0, 0, 4, 0, 0, 0 }, 4, 4);
            List<DisassemblyLine> lines = DisassemblyWindow.Build(dis, ReadOnlySpan<uint>.Empty, null, 0x1008, 2, 1, 0x1008);

            Assert.That(Addresses(lines), Is.EqualTo(new uint[] { 0x1000, 0x1004, 0x1008 }));
            Assert.That(lines[0].Kind, Is.EqualTo(DisassemblyLineKind.Decoded));
        }

        [Test]
        public void LinesBefore_IsAnUpperBound_TheNearestAreKept()
        {
            LengthDisassembler dis = new LengthDisassembler(0x100, new byte[] { 1, 1, 1, 1, 1, 1 }, 4, 1);
            uint[] history = { 0x100 };
            List<DisassemblyLine> lines = DisassemblyWindow.Build(dis, history, null, 0x105, 2, 1, 0x105);
            Assert.That(Addresses(lines), Is.EqualTo(new uint[] { 0x103, 0x104, 0x105 }));
        }

        /// <summary>
        /// Every line carries its own length, and the LAST line too: it is measured against the
        /// instruction after it, which the builder decodes for that purpose and does not return.
        /// </summary>
        [Test]
        public void EveryLine_CarriesItsLength_TheLastOneToo()
        {
            // 0x100: 3 bytes, 0x103: 1, 0x104: 2, 0x106: 3 bytes (the last line asked for),
            // 0x109: 1 (decoded only to measure the line before it).
            LengthDisassembler dis = new LengthDisassembler(0x100, new byte[] { 3, 0, 0, 1, 2, 0, 3, 0, 0, 1 }, 4, 1);
            List<DisassemblyLine> lines = DisassemblyWindow.Build(dis, ReadOnlySpan<uint>.Empty, null, 0x100, 0, 4, 0x100);

            Assert.That(Addresses(lines), Is.EqualTo(new uint[] { 0x100, 0x103, 0x104, 0x106 }));
            Assert.That(lines[0].Length, Is.EqualTo(3));
            Assert.That(lines[1].Length, Is.EqualTo(1));
            Assert.That(lines[2].Length, Is.EqualTo(2));
            Assert.That(lines[3].Length, Is.EqualTo(3), "the last line is not cut to one byte");
        }

        /// <summary>
        /// The lines before the address carry their lengths too; the last of them ends where the
        /// address line starts.
        /// </summary>
        [Test]
        public void LinesBeforeTheAddress_CarryTheirLengths()
        {
            LengthDisassembler dis = new LengthDisassembler(0x200, new byte[] { 2, 0, 2, 0, 2, 0, 2, 0 }, 4, 1);
            List<DisassemblyLine> lines = DisassemblyWindow.Build(dis, ReadOnlySpan<uint>.Empty, null, 0x206, 2, 1, 0x206);

            Assert.That(Addresses(lines), Is.EqualTo(new uint[] { 0x202, 0x204, 0x206 }));
            Assert.That(lines[0].Length, Is.EqualTo(2));
            Assert.That(lines[1].Length, Is.EqualTo(2));
            Assert.That(lines[2].Length, Is.EqualTo(2));
        }

        private static uint[] Addresses(List<DisassemblyLine> lines)
        {
            uint[] a = new uint[lines.Count];
            for (int i = 0; i < lines.Count; i++) a[i] = lines[i].Address;
            return a;
        }

        /// <summary>Made-up CPU: the byte at an address is the length of the instruction starting there (0 counts as 1).</summary>
        private sealed class LengthDisassembler : DisassemblerBase
        {
            private readonly uint _base;
            private readonly byte[] _code;
            private readonly int _max;
            private readonly int _align;

            public LengthDisassembler(uint baseAddress, byte[] code, int max, int align)
            {
                _base = baseAddress;
                _code = code;
                _max = max;
                _align = align;
            }

            public override int MaxInstructionLength => _max;

            public override int InstructionAlignment => _align;

            public override Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
            {
                Dictionary<uint, string> d = new Dictionary<uint, string>();
                uint a = startAddress;
                while (a < endAddress)
                {
                    int len = Len(a);
                    d[a] = "op" + len;
                    a += (uint)len;
                }
                return d;
            }

            public override string DisassembleSingleInstruction(uint address) => "op" + Len(address);

            public override string GetMnemonicOnly(uint address) => "op";

            private int Len(uint a)
            {
                long i = (long)a - _base;
                if (i < 0 || i >= _code.Length) return 1;
                return _code[i] == 0 ? 1 : _code[i];
            }
        }
    }
}
