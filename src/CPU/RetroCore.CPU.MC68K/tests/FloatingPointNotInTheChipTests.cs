// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The floating point unit inside a 68040 and a 68060 does not run every instruction of the 68881. The rest is
    /// handed to the system: vector 11 with a frame of format 2, which holds the address of the NEXT instruction and
    /// the address of the memory operand.
    /// </summary>
    /// <remarks>
    /// M68040 User's Manual, section 9.6.1 with table 9-10 (the list) and section 9.8 with figure 9-10 (d) and table
    /// 9-16 (the save frame of 26 words that FSAVE writes afterwards). M68060 User's Manual, section 6.5.1 with table
    /// 6-11: the same exception, no special save frame, FPIAR holds the address of the instruction, and no address
    /// register is stepped (that last point is not in the manual).
    /// </remarks>
    [TestFixture]
    [Timeout(5000)]
    public class FloatingPointNotInTheChipTests
    {
        private const uint Program = 0x1000;
        private const uint LineF = 0x5000;
        private const uint OtherVector = 0x6000;
        private const uint StackTop = 0x10000;
        private const uint Data = 0x2000;
        private const uint SaveArea = 0x3000;
        private const ushort General = 0xF200;
        private const ushort FsaveAtA1 = 0xF311;
        private const ushort FrestoreAtA1 = 0xF351;

        private MockSystemBus _bus = null!;
        private MC68KCpu _cpu = null!;

        private void Start(CpuLevel level)
        {
            _bus = new MockSystemBus();
            _bus.WriteLong(0, StackTop);
            _bus.WriteLong(4, Program);
            for (uint vector = 2; vector < 64; vector++) _bus.WriteLong(vector * 4, OtherVector);
            _bus.WriteLong(11 * 4, LineF);
            _cpu = new MC68KCpu(_bus, level);
            _cpu.Reset();
            _cpu.State.A1 = SaveArea;
            // A 68060 runs as it leaves a reset: unit on.
        }

        private uint Run(params ushort[] words)
        {
            uint pc = _cpu.State.PC;
            for (int i = 0; i < words.Length; i++) _bus.WriteWord(pc + (uint)(i * 2), words[i]);
            _cpu.ExecuteOneSafe();
            return pc;
        }

        private uint Frame32(uint offset) => _bus.ReadMemory32(_cpu.State.SSP + offset);

        private ushort Frame16(uint offset) => _bus.ReadMemory16(_cpu.State.SSP + offset);

        private uint Saved(uint offset) => _bus.ReadMemory32(SaveArea + offset);

        private void AssertHandedOver(uint next, uint address)
        {
            Assert.That(_cpu.State.PC, Is.EqualTo(LineF), "vector 11");
            Assert.That(_cpu.State.SSP, Is.EqualTo(StackTop - 12), "a frame of six words");
            Assert.That(Frame32(2), Is.EqualTo(next), "the stacked PC is the next instruction");
            Assert.That(Frame16(6), Is.EqualTo(0x202C), "format 2, vector offset $2C");
            Assert.That(Frame32(8), Is.EqualTo(address), "effective address");
        }

        /// <summary>
        /// FSIN FP1,FP0 is handed over by both chips; the register keeps its value.
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void Fsin_IsHandedToTheSystem(CpuLevel level)
        {
            Start(level);
            _cpu.State.Fpu.FP0 = 1.0;
            _cpu.State.Fpu.FP1 = 2.0;
            uint at = Run(General, 0x040E);
            AssertHandedOver(at + 4, 0);
            Assert.That(_cpu.State.Fpu.FP0, Is.EqualTo(1.0));
            Assert.That(_cpu.State.Fpu.FPIAR, Is.EqualTo(at), "FPIAR");
        }

        /// <summary>
        /// Every instruction of table 9-10 (68040) and table 6-11 (68060), by its command code.
        /// </summary>
        [TestCase(CpuLevel.M68040, new byte[] { 0x01, 0x02, 0x03, 0x06, 0x08, 0x09, 0x0A, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x12, 0x14, 0x15, 0x16, 0x19, 0x1C, 0x1D, 0x1E, 0x1F, 0x21, 0x25, 0x26, 0x30, 0x37 })]
        [TestCase(CpuLevel.M68060, new byte[] { 0x02, 0x06, 0x08, 0x09, 0x0A, 0x0C, 0x0D, 0x0E, 0x0F, 0x10, 0x11, 0x12, 0x14, 0x15, 0x16, 0x19, 0x1C, 0x1D, 0x1E, 0x1F, 0x21, 0x25, 0x26, 0x30, 0x37 })]
        public void TheWholeList_IsHandedToTheSystem(CpuLevel level, byte[] commands)
        {
            for (int i = 0; i < commands.Length; i++)
            {
                Start(level);
                uint at = Run(General, (ushort)(0x0400 | commands[i]));
                Assert.That(_cpu.State.PC, Is.EqualTo(LineF), "command $" + commands[i].ToString("X2"));
                Assert.That(Frame32(2), Is.EqualTo(at + 4), "command $" + commands[i].ToString("X2"));
            }
        }

        /// <summary>
        /// What the chips do run: FMOVE, FSQRT, FABS, FNEG, FDIV, FADD, FMUL, FSUB, FCMP, FTST, and on the 68060 also
        /// FINT and FINTRZ.
        /// </summary>
        [TestCase(CpuLevel.M68040, new byte[] { 0x00, 0x04, 0x18, 0x1A, 0x20, 0x22, 0x23, 0x28, 0x38, 0x3A })]
        [TestCase(CpuLevel.M68060, new byte[] { 0x00, 0x01, 0x03, 0x04, 0x18, 0x1A, 0x20, 0x22, 0x23, 0x28, 0x38, 0x3A })]
        public void TheRest_RunsInTheChip(CpuLevel level, byte[] commands)
        {
            for (int i = 0; i < commands.Length; i++)
            {
                Start(level);
                _cpu.State.Fpu.FP0 = 4.0;
                _cpu.State.Fpu.FP1 = 2.0;
                uint at = Run(General, (ushort)(0x0400 | commands[i]));
                Assert.That(_cpu.State.PC, Is.EqualTo(at + 4), "command $" + commands[i].ToString("X2"));
            }
        }

        /// <summary>
        /// FMOVECR, a constant from the ROM of the 68881, is in neither chip.
        /// </summary>
        [TestCase(CpuLevel.M68040)]
        [TestCase(CpuLevel.M68060)]
        public void Fmovecr_IsHandedToTheSystem(CpuLevel level)
        {
            Start(level);
            uint at = Run(General, 0x5C00);
            AssertHandedOver(at + 4, 0);
        }

        /// <summary>
        /// FSIN.D (A0)+,FP0 on the 68040: the chip reads the number, so the register is stepped, and the frame holds
        /// the address the number was at.
        /// </summary>
        [Test]
        public void The68040_ReadsTheOperand_AndStepsTheRegister()
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(Data, 0x3FE0_0000);   // 0.5
            _bus.WriteLong(Data + 4, 0);
            _cpu.State.A0 = Data;
            uint at = Run(0xF218, 0x540E);
            AssertHandedOver(at + 4, Data);
            Assert.That(_cpu.State.A0, Is.EqualTo(Data + 8));
        }

        /// <summary>
        /// The same on the 68060: its software reads the number from the address in the frame, and the register
        /// stays.
        /// </summary>
        [Test]
        public void The68060_LeavesTheOperand_AndTheRegister()
        {
            Start(CpuLevel.M68060);
            _cpu.State.A0 = Data;
            uint at = Run(0xF218, 0x540E);
            AssertHandedOver(at + 4, Data);
            Assert.That(_cpu.State.A0, Is.EqualTo(Data));
        }

        /// <summary>
        /// FSAVE after it on the 68040: the frame of 26 words with the command word, both operands in extended
        /// precision and their tags (figure 9-10 (d), table 9-16). Bit E1 is clear: set, it says that the source is
        /// a packed decimal number (section 9.8), and the system would convert the operand from decimal. The next
        /// FSAVE writes an idle frame.
        /// </summary>
        [Test]
        public void The68040_SavesTheOperandsForTheSystem()
        {
            Start(CpuLevel.M68040);
            _cpu.State.Fpu.FP0 = 1.0;
            _cpu.State.Fpu.FP1 = -2.0;
            Run(General, 0x0421);                 // FMOD FP1,FP0
            Run(FsaveAtA1);
            Assert.That(Saved(0x00), Is.EqualTo(0x4130_0000u), "version $41, size $30");
            Assert.That(Saved(0x04), Is.EqualTo(0x0011_0000u), "CMDREG3B: the command in the unit's own order of bits");
            Assert.That(Saved(0x0C), Is.EqualTo(0u), "STAG: normalized; exponent of -2.0 has bit 14 set");
            Assert.That(Saved(0x10) >> 16, Is.EqualTo(0x0421u), "CMDREG1B");
            Assert.That(Saved(0x14), Is.EqualTo(0x1000_0000u), "DTAG: normalized; exponent of 1.0 has bit 14 clear");
            Assert.That(Saved(0x18), Is.EqualTo(0x0020_0000u), "E1, E3 and T clear; bit 21 marks this frame");
            Assert.That(Saved(0x1C), Is.EqualTo(0x3FFF_0000u), "FPTEMP: 1.0");
            Assert.That(Saved(0x20), Is.EqualTo(0x8000_0000u));
            Assert.That(Saved(0x24), Is.EqualTo(0u));
            Assert.That(Saved(0x28), Is.EqualTo(0xC000_0000u), "ETEMP: -2.0");
            Assert.That(Saved(0x2C), Is.EqualTo(0x8000_0000u));
            Assert.That(Saved(0x30), Is.EqualTo(0u));

            Run(FsaveAtA1);
            Assert.That(Saved(0x00), Is.EqualTo(0x4100_0000u), "idle");
        }

        /// <summary>
        /// The tag of the source operand: zero, infinity, not a number.
        /// </summary>
        [TestCase(0.0, 1u)]
        [TestCase(double.PositiveInfinity, 2u)]
        [TestCase(double.NaN, 3u)]
        public void The68040_TagsTheSource(double source, uint tag)
        {
            Start(CpuLevel.M68040);
            _cpu.State.Fpu.FP1 = source;
            Run(General, 0x040E);
            Run(FsaveAtA1);
            Assert.That(Saved(0x0C) >> 29, Is.EqualTo(tag));
        }

        /// <summary>
        /// An extended number from memory goes into the frame bit for bit, also one that is not normalized (tag 4).
        /// </summary>
        [Test]
        public void The68040_KeepsAnExtendedOperandBitForBit()
        {
            Start(CpuLevel.M68040);
            _bus.WriteLong(Data, 0x0000_0000);
            _bus.WriteLong(Data + 4, 0x0000_0000);
            _bus.WriteLong(Data + 8, 0x0000_0001);
            _cpu.State.A0 = Data;
            uint at = Run(0xF210, 0x480E);        // FSIN.X (A0),FP0
            AssertHandedOver(at + 4, Data);
            Run(FsaveAtA1);
            Assert.That(Saved(0x0C) >> 29, Is.EqualTo(4u), "STAG: denormalized");
            Assert.That(Saved(0x28), Is.EqualTo(0u));
            Assert.That(Saved(0x2C), Is.EqualTo(0u));
            Assert.That(Saved(0x30), Is.EqualTo(1u));
        }

        /// <summary>
        /// A reset clears the unit: the operands of an instruction handed over before it are not saved after it.
        /// </summary>
        [Test]
        public void The68040_ForgetsTheOperands_AtAReset()
        {
            Start(CpuLevel.M68040);
            Run(General, 0x040E);
            _cpu.Reset();
            _cpu.State.A1 = SaveArea;
            _bus.WriteLong(SaveArea, 0xFFFF_FFFF);
            Run(FsaveAtA1);
            Assert.That(Saved(0x00), Is.EqualTo(0u), "the null frame of a unit that did nothing since the reset");
        }

        /// <summary>
        /// The frame with the operands is for the last instruction only (section 9.8). After one that the unit ran
        /// by itself FSAVE writes an idle frame.
        /// </summary>
        [Test]
        public void The68040_ForgetsTheOperands_AfterAnInstructionItRuns()
        {
            Start(CpuLevel.M68040);
            Run(General, 0x040E);                 // FSIN FP1,FP0
            Run(General, 0x0422);                 // FADD FP1,FP0
            Run(FsaveAtA1);
            Assert.That(Saved(0x00), Is.EqualTo(0x4100_0000u), "idle");
        }

        /// <summary>
        /// A packed decimal source: bit E1 is set and the 12 bytes are in the frame as they are in memory, bits
        /// 63 to 0 as the mantissa of the source and bits 95 to 64 in the low half of the destination's (table 9-16).
        /// </summary>
        [Test]
        public void The68040_MarksAPackedDecimalSource()
        {
            Start(CpuLevel.M68040);
            _cpu.State.Fpu.FP0 = 1.0;
            _bus.WriteLong(Data, 0x0001_0002);
            _bus.WriteLong(Data + 4, 0x1234_5678);
            _bus.WriteLong(Data + 8, 0x9ABC_DEF0);
            _cpu.State.A0 = Data;
            uint at = Run(0xF210, 0x4C0E);        // FSIN.P (A0),FP0
            AssertHandedOver(at + 4, Data);
            Run(FsaveAtA1);
            Assert.That(Saved(0x0C) >> 29, Is.EqualTo(7u), "STAG of a packed number");
            Assert.That(Saved(0x18), Is.EqualTo(0x0420_0000u), "E1 set");
            Assert.That(Saved(0x1C), Is.EqualTo(0x3FFF_0000u), "FPTEMP: 1.0");
            Assert.That(Saved(0x20), Is.EqualTo(0x8000_0000u));
            Assert.That(Saved(0x24), Is.EqualTo(0x0001_0002u), "bits 95 to 64 of the packed number");
            Assert.That(Saved(0x2C), Is.EqualTo(0x1234_5678u), "bits 63 to 32");
            Assert.That(Saved(0x30), Is.EqualTo(0x9ABC_DEF0u), "bits 31 to 0");
        }

        /// <summary>
        /// FRESTORE takes the frame of 26 words back; after it the unit is idle.
        /// </summary>
        [Test]
        public void The68040_TakesTheFrameBack()
        {
            Start(CpuLevel.M68040);
            Run(General, 0x040E);
            Run(FsaveAtA1);
            _bus.WriteLong(SaveArea + 0x34, 0x1234_5678);
            uint at = Run(FrestoreAtA1);
            Assert.That(_cpu.State.PC, Is.EqualTo(at + 2));
            Run(FsaveAtA1);
            Assert.That(Saved(0x00), Is.EqualTo(0x4100_0000u), "idle");
        }

        /// <summary>
        /// The 68060 has no FScc, FDBcc and FTRAPcc (table 6-11); the 68040 has them.
        /// </summary>
        [TestCase((ushort)0xF240, 4u, 0u)]       // FSF D0
        [TestCase((ushort)0xF250, 4u, Data)]     // FSF (A0)
        [TestCase((ushort)0xF248, 6u, 0u)]       // FDBF D0,label
        [TestCase((ushort)0xF27C, 4u, 0u)]       // FTRAPF
        [TestCase((ushort)0xF27A, 6u, 0u)]       // FTRAPF.W #data
        [TestCase((ushort)0xF27B, 8u, 0u)]       // FTRAPF.L #data
        public void The68060_HandsTheConditionalsOver(ushort opcode, uint length, uint address)
        {
            Start(CpuLevel.M68060);
            _cpu.State.A0 = Data;
            uint at = Run(opcode, 0x0000, 0x0010, 0x0000);
            AssertHandedOver(at + length, address);
            Assert.That(_cpu.State.Fpu.FPIAR, Is.EqualTo(at), "FPIAR");

            Start(CpuLevel.M68040);
            _cpu.State.A0 = Data;
            Run(opcode, 0x0000, 0x0010, 0x0000);
            Assert.That(_cpu.State.PC, Is.Not.EqualTo(LineF), "the 68040 runs it");
        }
    }
}
