//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus; using RetroCore.Buses.NDBus.EthernetII.Machine;
using RetroCore.CPU.ND500;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// MANUAL-DERIVED coverage for the ND-500/5000 string-MOVE family (SMOVE), closing the STRING
    /// category's structural blind spot: the STRING_* golden corpus was regenerated FROM the
    /// functional <see cref="CpuND500"/>, so the JsonVectorSweep is blind to any string bug both cores
    /// share. Worse, EVERY one of the 168 SMOVE golden cases is a degenerate no-op - the generator
    /// encodes the two operands as <c>B.100 / B.200</c> (LOCAL_SHORT, byte displacements 100/200 off
    /// B=0) but seeds the descriptors at 0x2000/0x2008, so the CPU reads all-zero descriptors at
    /// addresses 100/200, moves nothing, writes nothing (every golden's <c>final.ram</c> is empty) and
    /// records only <c>ST=0x100</c> (K=1). The corpus therefore proves NOTHING about actual string
    /// movement, stride, source-preservation, or the K termination polarity.
    /// </summary>
    /// <remarks>
    /// <para><b>What these tests pin, from the manual, independent of any core</b></para>
    /// Every expectation below is derived from the ND-500 Reference Manual chapter 14.2 (SMOVE) and the
    /// real MICRO-5800-B30 microcode, NOT from the golden corpus:
    /// <list type="bullet">
    ///   <item>the moved elements land at the destination base at the correct ELEMENT STRIDE per data
    ///     type (BY=1, H=2, W=4 bytes) - the same stride bug class the SFILL fix (SCAL @0o7024) caught;</item>
    ///   <item>the SOURCE string is left byte-for-byte unchanged (a move reads the source, never writes it);</item>
    ///   <item>bytes before/after the written destination range are untouched;</item>
    ///   <item>the index registers I1/I2 advance to the next element on completion;</item>
    ///   <item>the K termination flag carries the REASON in BOTH polarities: source exhausted -> K=0
    ///     (SOUR_RANGE @0o3117 = <c>K,ZRO</c>); destination full -> K=1 (DEST_RANGE @0o3122 = <c>K,ONE</c>).
    ///     ON A TIE (source and dest exhaust on the SAME element, i.e. equal counts) the SOURCE arm wins
    ///     -> K=0, because SOUR_RANGE @0o3117 is evaluated BEFORE DEST_RANGE @0o3122 in the loop. This
    ///     was adjudicated against the real B30 engine 2026-08-09 (the equal-count tests originally
    ///     asserted K=1 from manual reasoning; the microcode says K=0 and the engine is authority);</item>
    ///   <item>the string-move terminator (<c>ALU,A A,BM00 ... ST,SAVA</c>, e.g. @0o6257/@0o6261;
    ///     A,BM00 = 1&lt;&lt;0 = 1) leaves Z=0 on completion - it never sets Z=1. Commit a0828d31 aligned
    ///     all three cores to this; the manual's older "source empty: Z=1" wording is superseded by the
    ///     microcode per the authority rule (real B30 wins over the PDF).</item>
    /// </list>
    /// <para><b>Scope</b></para>
    /// Integer types BY/H/W only, exactly as the sibling <see cref="MacroOracleStringFillCorpusTests"/>
    /// restricts itself: F/D move from the float registers and BI has known open microword defects.
    /// This is a FUNCTIONAL-vs-manual gate (like the SFILL functional test) - it also reads the K flag,
    /// which the register/flag oracle (<see cref="MacroOracleState"/>) deliberately drops, so only a
    /// direct functional run can assert K at all.
    /// </remarks>
    [TestFixture]
    public class StringManualCoverageTests
    {
        // SMOVE opcodes per integer data type. Verified against STRING_smove.json corpus bytes:
        // BI=0xFD66, BY=0xFD67, H=0xFD68, W=0xFD69, F=0xFD6A, D=0xFD6B.
        private const ushort SmoveBy = 0xFD67;
        private const ushort SmoveH = 0xFD68;
        private const ushort SmoveW = 0xFD69;

        // Program address. Kept well clear of B, the descriptors and BOTH buffers so nothing the test
        // seeds can overwrite the instruction bytes.
        private const uint Program = 0x1000;

        // B base and the two operand bytes. 0x59 = LOCAL_SHORT disp (0x19*4)=100 -> B+100 (source
        // descriptor); 0x72 = LOCAL_SHORT disp (0x32*4)=200 -> B+200 (destination descriptor). Same
        // operand encoding the corpus uses ("B.100, B.200"), but here B is seeded so the operands
        // resolve to REAL descriptors instead of address 100/200.
        private const uint BBase = 0x3000;
        private const byte OperandSrc = 0x59;   // B+100
        private const byte OperandDst = 0x72;   // B+200
        private const uint SrcDescAddr = BBase + 100;   // 0x3064
        private const uint DstDescAddr = BBase + 200;   // 0x30C8

        // Buffers the descriptors point at. Well clear of the descriptors and of each other.
        private const uint SrcBufBase = 0x4000;
        private const uint DstBufBase = 0x6000;

        private const byte Witness = 0xA5;   // seeded into every destination cell that must not change

        /// <summary>Outcome of one SMOVE run on the functional CPU.</summary>
        private sealed class SmoveResult
        {
            public uint I1;
            public uint I2;
            public bool K;
            public bool Z;
            public bool S;
            public bool C;
            public bool O;
            public byte[] SrcBytes = Array.Empty<byte>();
            public byte[] DstBytes = Array.Empty<byte>();
        }

        /// <summary>
        /// Seeds a full SMOVE (two descriptors + two buffers), runs exactly one instruction on the
        /// functional <see cref="CpuND500"/>, and reads everything back. No golden corpus is consulted.
        /// </summary>
        /// <param name="opcode">SMOVE opcode selecting the data type (fixes the element stride).</param>
        /// <param name="srcCount">Source descriptor element count.</param>
        /// <param name="dstCount">Destination descriptor element count.</param>
        /// <param name="i1">Initial source index I1.</param>
        /// <param name="i2">Initial destination index I2.</param>
        /// <param name="srcSeed">Bytes to lay down at the source buffer (element 0 first).</param>
        /// <param name="dstReadLen">How many destination-buffer bytes to read back (includes guard bytes).</param>
        private static SmoveResult RunSmove(ushort opcode, uint srcCount, uint dstCount,
            uint i1, uint i2, byte[] srcSeed, int dstReadLen)
        {
            GenericMachineMemory mem = new GenericMachineMemory(1 * 1024 * 1024);
#pragma warning disable CS0618 // SystemBusAdapter is deprecated but is still the minimal bare-CPU bus.
            SystemBusAdapter bus = new SystemBusAdapter(mem);
#pragma warning restore CS0618
            CpuND500 cpu = new CpuND500(new RetroCore.CPU.ND500.Registers(), bus);

            // Instruction: FD <lo> <srcOperand> <dstOperand>, then a NOOP terminator byte.
            mem.WriteMemory(Program + 0, (byte)(opcode >> 8));
            mem.WriteMemory(Program + 1, (byte)(opcode & 0xFF));
            mem.WriteMemory(Program + 2, OperandSrc);
            mem.WriteMemory(Program + 3, OperandDst);
            mem.WriteMemory(Program + 4, 0x03);   // NOOP terminator

            // 8-byte descriptors: element count @+0, base address @+4, both big-endian.
            WriteBe(mem, SrcDescAddr, 4, srcCount);
            WriteBe(mem, SrcDescAddr + 4, 4, SrcBufBase);
            WriteBe(mem, DstDescAddr, 4, dstCount);
            WriteBe(mem, DstDescAddr + 4, 4, DstBufBase);

            // Source buffer: exactly the seed bytes, nothing else in that neighbourhood matters.
            for (int k = 0; k < srcSeed.Length; k++)
            {
                mem.WriteMemory(SrcBufBase + (uint)k, srcSeed[k]);
            }

            // Destination buffer: blanket with the witness so any stray or short write is visible, and
            // so "unchanged" is a concrete value rather than an accidental zero.
            for (int k = 0; k < dstReadLen; k++)
            {
                mem.WriteMemory(DstBufBase + (uint)k, Witness);
            }

            // Seed the architectural registers directly on the functional CPU.
            cpu.regs.B = BBase;
            cpu.regs.I1 = i1;
            cpu.regs.I2 = i2;
            cpu.regs.PC = Program;
            // Start every status bit CLEAR so a set K/Z after the run can only come from THIS instruction.
            cpu.regs.ST.K = false;
            cpu.regs.ST.Z = false;
            cpu.regs.ST.S = false;
            cpu.regs.ST.C = false;
            cpu.regs.ST.O = false;

            // Execute exactly one instruction: drive clock cycles until the instruction retires (same
            // convention as MacroInstructionOracle.RunFunctional).
            int guard = 0;
            do
            {
                cpu.ExecuteOneClockCycle(false);
                if (++guard > 10000)
                {
                    throw new InvalidOperationException(
                        $"SMOVE did not retire within 10000 cycles at PC=0x{cpu.regs.PC:X8}");
                }
            }
            while (cpu.regs.Cycles > 0);

            SmoveResult r = new SmoveResult
            {
                I1 = cpu.regs.I1,
                I2 = cpu.regs.I2,
                K = cpu.regs.ST.K,
                Z = cpu.regs.ST.Z,
                S = cpu.regs.ST.S,
                C = cpu.regs.ST.C,
                O = cpu.regs.ST.O,
                SrcBytes = new byte[srcSeed.Length],
                DstBytes = new byte[dstReadLen],
            };
            for (int k = 0; k < srcSeed.Length; k++)
            {
                r.SrcBytes[k] = (byte)(mem.ReadMemory(SrcBufBase + (uint)k) & 0xFF);
            }
            for (int k = 0; k < dstReadLen; k++)
            {
                r.DstBytes[k] = (byte)(mem.ReadMemory(DstBufBase + (uint)k) & 0xFF);
            }
            return r;
        }

        /// <summary>Writes <paramref name="value"/> big-endian (MSB first) into byte memory.</summary>
        private static void WriteBe(GenericMachineMemory mem, uint addr, int width, uint value)
        {
            for (int i = 0; i < width; i++)
            {
                int shift = (width - 1 - i) * 8;
                mem.WriteMemory(addr + (uint)i, (byte)((value >> shift) & 0xFF));
            }
        }

        /// <summary>Asserts a destination byte range equals the expected bytes, with a labelled message.</summary>
        private static void AssertBytes(string label, byte[] actual, int offset, byte[] expected)
        {
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(actual[offset + i], Is.EqualTo(expected[i]),
                    $"{label}: dst[+{offset + i}] = 0x{actual[offset + i]:X2}, manual says 0x{expected[i]:X2}");
            }
        }

        // -------------------------------------------------------------------------------------------
        // W (word, stride 4)
        // -------------------------------------------------------------------------------------------

        /// <summary>
        /// W SMOVE of four full words: proves stride-4 placement, full 32-bit width, source unchanged,
        /// guard word untouched. Equal counts is a TIE (source and dest exhaust on the same element);
        /// the microcode resolves it to the SOURCE-exhausted arm (SOUR_RANGE @0o3117 checked before
        /// DEST_RANGE @0o3122), so K=0, Z=0 (adjudicated vs the real B30 engine 2026-08-09).
        /// </summary>
        [Test]
        public void Smove_Word_FullMove_Stride4_SourceUnchanged()
        {
            // Four distinct words, every byte non-witness to prove a full-width copy.
            byte[] src =
            {
                0x11, 0x22, 0x33, 0x44,
                0x55, 0x66, 0x77, 0x88,
                0x99, 0xAA, 0xBB, 0xCC,
                0xDE, 0xAD, 0xBE, 0xEF,
            };
            // Read 20 bytes: the 16 written + a 4-byte guard word that must stay witness.
            SmoveResult r = RunSmove(SmoveW, srcCount: 4, dstCount: 4, i1: 0, i2: 0, srcSeed: src, dstReadLen: 20);

            // Destination = source, at stride 4, contiguous (word stride == word width so no gaps).
            AssertBytes("W full", r.DstBytes, 0, new byte[]
            {
                0x11, 0x22, 0x33, 0x44,
                0x55, 0x66, 0x77, 0x88,
                0x99, 0xAA, 0xBB, 0xCC,
                0xDE, 0xAD, 0xBE, 0xEF,
            });
            // Guard word past the end untouched.
            AssertBytes("W full guard", r.DstBytes, 16, new byte[] { Witness, Witness, Witness, Witness });
            // Source must be byte-for-byte unchanged (a move never writes the source).
            AssertBytes("W full source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(4u), "I1 advances to next source element");
            Assert.That(r.I2, Is.EqualTo(4u), "I2 advances to next dest element");
            Assert.That(r.K, Is.False, "equal counts is a TIE -> source-exhausted arm wins -> K=0 (SOUR_RANGE @0o3117 before DEST_RANGE @0o3122; engine-adjudicated 2026-08-09)");
            Assert.That(r.Z, Is.False, "string-move terminator leaves Z=0 (A,BM00 -> ST,SAVA)");
            Assert.That(r.S, Is.False);
            Assert.That(r.C, Is.False);
            Assert.That(r.O, Is.False);
        }

        /// <summary>
        /// SOURCE EXHAUSTED before dest fills: srcCount(3) &lt; dstCount(8). Manual: K=0 (SOUR_RANGE
        /// @0o3117 K,ZRO), Z=0, I1/I2 := next element. Three words move; the rest of dest stays witness.
        /// </summary>
        [Test]
        public void Smove_Word_SourceExhausted_K0_Z0()
        {
            byte[] src =
            {
                0x01, 0x02, 0x03, 0x04,
                0x05, 0x06, 0x07, 0x08,
                0x09, 0x0A, 0x0B, 0x0C,
            };
            SmoveResult r = RunSmove(SmoveW, srcCount: 3, dstCount: 8, i1: 0, i2: 0, srcSeed: src, dstReadLen: 16);

            AssertBytes("W src-exhausted", r.DstBytes, 0, new byte[]
            {
                0x01, 0x02, 0x03, 0x04,
                0x05, 0x06, 0x07, 0x08,
                0x09, 0x0A, 0x0B, 0x0C,
            });
            // The 4th dest word (dest had room) must remain witness - only three elements moved.
            AssertBytes("W src-exhausted tail", r.DstBytes, 12, new byte[] { Witness, Witness, Witness, Witness });
            AssertBytes("W src-exhausted source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(3u));
            Assert.That(r.I2, Is.EqualTo(3u));
            Assert.That(r.K, Is.False, "source exhausted -> K=0 (SOUR_RANGE @0o3117 K,ZRO)");
            Assert.That(r.Z, Is.False, "microcode leaves Z=0 on completion (supersedes manual 'Z=1')");
        }

        /// <summary>
        /// DEST FULL before source exhausts: srcCount(8) &gt; dstCount(3). Manual: K=1 (DEST_RANGE
        /// @0o3122 K,ONE), Z=0. Only three words move; the source word past the fill must stay put.
        /// </summary>
        [Test]
        public void Smove_Word_DestFull_K1_Z0()
        {
            byte[] src =
            {
                0x10, 0x20, 0x30, 0x40,
                0x50, 0x60, 0x70, 0x80,
                0x90, 0xA0, 0xB0, 0xC0,
                0xD0, 0xE0, 0xF0, 0x11,   // 4th source word - must NOT be moved (dest only holds 3)
            };
            SmoveResult r = RunSmove(SmoveW, srcCount: 8, dstCount: 3, i1: 0, i2: 0, srcSeed: src, dstReadLen: 16);

            AssertBytes("W dest-full", r.DstBytes, 0, new byte[]
            {
                0x10, 0x20, 0x30, 0x40,
                0x50, 0x60, 0x70, 0x80,
                0x90, 0xA0, 0xB0, 0xC0,
            });
            // Dest word #4 (index 3) was never in range - stays witness.
            AssertBytes("W dest-full guard", r.DstBytes, 12, new byte[] { Witness, Witness, Witness, Witness });
            AssertBytes("W dest-full source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(3u), "I1 stops at the last moved source element + 1");
            Assert.That(r.I2, Is.EqualTo(3u), "I2 stops at dest capacity");
            Assert.That(r.K, Is.True, "dest full -> K=1 (DEST_RANGE @0o3122 K,ONE)");
            Assert.That(r.Z, Is.False);
        }

        // -------------------------------------------------------------------------------------------
        // H (halfword, stride 2)
        // -------------------------------------------------------------------------------------------

        /// <summary>
        /// H SMOVE: four halfwords, stride 2. Proves the element stride is the HALFWORD width, not the
        /// byte stride the pre-SCAL bug produced (which would have smeared the halfwords one byte apart).
        /// </summary>
        [Test]
        public void Smove_Halfword_Stride2()
        {
            byte[] src =
            {
                0x12, 0x34,
                0x56, 0x78,
                0x9A, 0xBC,
                0xDE, 0xF0,
            };
            SmoveResult r = RunSmove(SmoveH, srcCount: 4, dstCount: 4, i1: 0, i2: 0, srcSeed: src, dstReadLen: 12);

            AssertBytes("H", r.DstBytes, 0, new byte[]
            {
                0x12, 0x34,
                0x56, 0x78,
                0x9A, 0xBC,
                0xDE, 0xF0,
            });
            AssertBytes("H guard", r.DstBytes, 8, new byte[] { Witness, Witness, Witness, Witness });
            AssertBytes("H source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(4u));
            Assert.That(r.I2, Is.EqualTo(4u));
            Assert.That(r.K, Is.False, "equal counts is a TIE -> source-exhausted arm wins -> K=0 (SOUR_RANGE @0o3117 before DEST_RANGE @0o3122)");
            Assert.That(r.Z, Is.False);
        }

        /// <summary>
        /// H SMOVE starting mid-string (I1=I2=1): the leading halfword of dest must stay witness and
        /// only the tail moves - proves the index registers select the element, at halfword stride.
        /// </summary>
        [Test]
        public void Smove_Halfword_MidIndex_LeadingUntouched()
        {
            byte[] src =
            {
                0xAA, 0xAA,   // element 0 - NOT moved (I1 starts at 1)
                0x11, 0x22,   // element 1
                0x33, 0x44,   // element 2
            };
            SmoveResult r = RunSmove(SmoveH, srcCount: 3, dstCount: 3, i1: 1, i2: 1, srcSeed: src, dstReadLen: 8);

            // Dest element 0 untouched (witness); elements 1,2 receive source 1,2.
            AssertBytes("H mid dest0", r.DstBytes, 0, new byte[] { Witness, Witness });
            AssertBytes("H mid dest1-2", r.DstBytes, 2, new byte[] { 0x11, 0x22, 0x33, 0x44 });
            AssertBytes("H mid guard", r.DstBytes, 6, new byte[] { Witness, Witness });
            AssertBytes("H mid source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(3u));
            Assert.That(r.I2, Is.EqualTo(3u));
            Assert.That(r.K, Is.False, "equal counts is a TIE -> source-exhausted arm wins -> K=0");
            Assert.That(r.Z, Is.False);
        }

        // -------------------------------------------------------------------------------------------
        // BY (byte, stride 1)
        // -------------------------------------------------------------------------------------------

        /// <summary>
        /// BY SMOVE: five bytes, stride 1, source unchanged, guard byte untouched.
        /// </summary>
        [Test]
        public void Smove_Byte_Stride1_SourceUnchanged()
        {
            byte[] src = { 0x48, 0x45, 0x4C, 0x4C, 0x4F };   // "HELLO"
            SmoveResult r = RunSmove(SmoveBy, srcCount: 5, dstCount: 5, i1: 0, i2: 0, srcSeed: src, dstReadLen: 6);

            AssertBytes("BY", r.DstBytes, 0, new byte[] { 0x48, 0x45, 0x4C, 0x4C, 0x4F });
            AssertBytes("BY guard", r.DstBytes, 5, new byte[] { Witness });
            AssertBytes("BY source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(5u));
            Assert.That(r.I2, Is.EqualTo(5u));
            Assert.That(r.K, Is.False, "equal counts is a TIE -> source-exhausted arm wins -> K=0 (SOUR_RANGE @0o3117 before DEST_RANGE @0o3122)");
            Assert.That(r.Z, Is.False);
        }

        // -------------------------------------------------------------------------------------------
        // Degenerate: count=0 (empty strings)
        // -------------------------------------------------------------------------------------------

        /// <summary>
        /// EMPTY strings (both counts 0): nothing is moved, I1/I2 stay 0, no destination byte changes.
        /// Empty source and empty dest exhaust simultaneously - a TIE the microcode resolves to the
        /// source-exhausted arm, so K=0 (Z=0). This is the "fills one element regardless of count"
        /// defect class SFILL had - here it must write NOTHING.
        /// </summary>
        [Test]
        public void Smove_CountZero_EmptyStrings_NoWrite()
        {
            byte[] src = { 0x7E, 0x7E, 0x7E, 0x7E };   // present in memory but count=0 so never read
            SmoveResult r = RunSmove(SmoveW, srcCount: 0, dstCount: 0, i1: 0, i2: 0, srcSeed: src, dstReadLen: 8);

            // Not one destination byte may change.
            for (int i = 0; i < r.DstBytes.Length; i++)
            {
                Assert.That(r.DstBytes[i], Is.EqualTo(Witness),
                    $"empty SMOVE wrote dst[+{i}] = 0x{r.DstBytes[i]:X2}, must stay witness 0x{Witness:X2}");
            }
            AssertBytes("empty source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(0u), "no source element consumed");
            Assert.That(r.I2, Is.EqualTo(0u), "no dest element produced");
            Assert.That(r.K, Is.False, "empty src==empty dst is a TIE -> source-exhausted arm wins -> K=0 (engine-adjudicated 2026-08-09)");
            Assert.That(r.Z, Is.False);
        }

        /// <summary>
        /// INDEX ALREADY PAST THE END (I1=I2=count): no element is in range, nothing moves, I1/I2
        /// unchanged, destination untouched. Source and dest are both at capacity - a TIE resolved to
        /// the source-exhausted arm, so K=0, Z=0.
        /// </summary>
        [Test]
        public void Smove_IndexPastEnd_NoWrite()
        {
            byte[] src =
            {
                0x01, 0x02, 0x03, 0x04,
                0x05, 0x06, 0x07, 0x08,
            };
            SmoveResult r = RunSmove(SmoveW, srcCount: 2, dstCount: 2, i1: 2, i2: 2, srcSeed: src, dstReadLen: 8);

            for (int i = 0; i < r.DstBytes.Length; i++)
            {
                Assert.That(r.DstBytes[i], Is.EqualTo(Witness),
                    $"past-end SMOVE wrote dst[+{i}] = 0x{r.DstBytes[i]:X2}, must stay witness");
            }
            AssertBytes("past-end source", r.SrcBytes, 0, src);

            Assert.That(r.I1, Is.EqualTo(2u), "I1 unmodified when already at the end");
            Assert.That(r.I2, Is.EqualTo(2u), "I2 unmodified when already at the end");
            Assert.That(r.K, Is.False, "src==dst past-end is a TIE -> source-exhausted arm wins -> K=0");
            Assert.That(r.Z, Is.False);
        }
    }
}
