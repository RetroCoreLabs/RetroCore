//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.Intelx86.Tests.Instructions
{
    /// <summary>
    /// Behaviour measured on real 8088, 80286 and 80386 chips that the core once had wrong.
    /// </summary>
    /// <remarks>
    /// Found 2026-12-27, when the complete SingleStepTests data (3 million cases for the 8088,
    /// 1.5 million for the 80286, 1.8 million for the 80386) was run for the first time. The data is
    /// too large for the normal test run, so one case of each fault stands here.
    /// </remarks>
    [TestFixture]
    public class MeasuredProcessorTests
    {
        private const ushort CodeSegment = 0x1000;
        private const ushort StackSegment = 0x2000;
        private const ushort DataSegment = 0x3000;

        private TestBus _bus = null!;
        private Cpu8086 _cpu = null!;

        private void Make(CpuLevel level, params byte[] code)
        {
            _bus = new TestBus();
            for (int i = 0; i < code.Length; i++) _bus.Memory[(CodeSegment << 4) + i] = code[i];
            _cpu = new Cpu8086(_bus, level);
            _cpu.Reset();
            _cpu.Registers.State.CS = CodeSegment;
            _cpu.Registers.State.SS = StackSegment;
            _cpu.Registers.State.DS = DataSegment;
            _cpu.Registers.State.ES = DataSegment;
            _cpu.Registers.State.IP = 0;
            _cpu.Registers.State.SP = 0x0100;
            // Each interrupt vector n points to n * 100h : 0.
            for (int n = 0; n < 32; n++) _bus.Memory[n * 4 + 3] = (byte)n;
        }

        /// <summary>
        /// A word that crosses the end of the stack segment is interrupt 12 on the 80386 in real mode
        /// (POP AX with SP = FFFFh), and interrupt 13 on the 80286.
        /// </summary>
        [TestCase(CpuLevel.Intel80286, 13)]
        [TestCase(CpuLevel.Intel80386, 12)]
        [TestCase(CpuLevel.Intel80486, 12)]
        public void PopAcrossTheEndOfTheStackSegment_RealMode(CpuLevel level, int vector)
        {
            Make(level, 0x58);   // pop ax
            _cpu.Registers.State.SP = 0xFFFF;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.CS, Is.EqualTo((ushort)(vector << 8)));
        }

        /// <summary>
        /// A POP of 32 bits at SP = FFFEh is one access that crosses the end, not two words with the
        /// second at 0. SP and the register keep their values.
        /// </summary>
        [Test]
        public void PopOf32BitsAcrossTheEndOfTheStackSegment_IsInterrupt12()
        {
            Make(CpuLevel.Intel80386, 0x66, 0x58);   // pop eax
            _cpu.Registers.State.EAX = 0x12345678;
            _cpu.Registers.State.SP = 0xFFFE;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.CS, Is.EqualTo((ushort)0x0C00));
            Assert.That(_cpu.Registers.State.EAX, Is.EqualTo(0x12345678u));
            Assert.That(_cpu.Registers.State.SP, Is.EqualTo((ushort)0xFFF8), "three words pushed by the interrupt");
        }

        /// <summary>
        /// A segment register popped with a 32-bit operand size reads one word, so it does not cross the
        /// end at SP = FFFEh, and moves SP by 4.
        /// </summary>
        [Test]
        public void PopOfASegmentRegisterWith32Bits_ReadsOneWord()
        {
            Make(CpuLevel.Intel80386, 0x66, 0x07);   // pop es
            _bus.Memory[(StackSegment << 4) + 0xFFFE] = 0x34;
            _bus.Memory[(StackSegment << 4) + 0xFFFF] = 0x12;
            _cpu.Registers.State.SP = 0xFFFE;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.ES, Is.EqualTo((ushort)0x1234));
            Assert.That(_cpu.Registers.State.SP, Is.EqualTo((ushort)0x0002));
        }

        /// <summary>
        /// LOCK XCHG of two registers: the 80386 raises interrupt 6, the 80286 exchanges them.
        /// </summary>
        [TestCase(CpuLevel.Intel80286, (ushort)0x2222, (ushort)0x1000)]
        [TestCase(CpuLevel.Intel80386, (ushort)0x1111, (ushort)0x0600)]
        public void LockedExchangeOfTwoRegisters(CpuLevel level, ushort ax, ushort cs)
        {
            Make(level, 0xF0, 0x87, 0xD8);   // lock xchg ax,bx
            _cpu.Registers.State.AX = 0x1111;
            _cpu.Registers.State.BX = 0x2222;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.AX, Is.EqualTo(ax));
            Assert.That(_cpu.Registers.State.CS, Is.EqualTo(cs));
        }

        /// <summary>
        /// A 32-bit return address past FFFFh is interrupt 13 in real mode; the high half is not
        /// thrown away.
        /// </summary>
        [Test]
        public void ReturnPastTheEndOfTheCodeSegment_IsInterrupt13()
        {
            Make(CpuLevel.Intel80386, 0x66, 0xC3);   // ret with a 32-bit address
            _bus.Memory[(StackSegment << 4) + 0x0102] = 1;   // 00010000h

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.CS, Is.EqualTo((ushort)0x0D00));
            Assert.That(_cpu.Registers.State.SP, Is.EqualTo((ushort)0x00FA), "three words pushed by the interrupt");
        }

        /// <summary>
        /// SHLD and SHRD of 16 bits by more than 16 places take the source in twice.
        /// </summary>
        [TestCase((byte)0xA4, (ushort)0x3412)]
        [TestCase((byte)0xAC, (ushort)0x3412)]
        public void DoubleShiftBy24_Of16Bits_TurnsTheSource(byte opcode, ushort result)
        {
            Make(CpuLevel.Intel80386, 0x0F, opcode, 0xD8, 24);   // shld ax,bx,24 / shrd ax,bx,24
            _cpu.Registers.State.AX = 0x5555;
            _cpu.Registers.State.BX = 0x1234;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.AX, Is.EqualTo(result));
        }

        /// <summary>
        /// The same word through DS is interrupt 13 on every type that checks it.
        /// </summary>
        [TestCase(CpuLevel.Intel80286)]
        [TestCase(CpuLevel.Intel80386)]
        public void ReadAcrossTheEndOfADataSegment_IsInterrupt13(CpuLevel level)
        {
            Make(level, 0xA1, 0xFF, 0xFF);   // mov ax,[FFFFh]

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.CS, Is.EqualTo((ushort)0x0D00));
        }

        /// <summary>
        /// The 8088 looks at two bits of the segment register number only: number 6 is SS.
        /// </summary>
        [Test]
        public void SegmentRegisterNumber_Has2BitsOnThe8088_Store()
        {
            Make(CpuLevel.Intel8088, 0x8C, 0xF0);   // mov ax, segment register 6

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.AX, Is.EqualTo(StackSegment));
        }

        /// <summary>
        /// Number 7 is DS when loaded.
        /// </summary>
        [Test]
        public void SegmentRegisterNumber_Has2BitsOnThe8088_Load()
        {
            Make(CpuLevel.Intel8088, 0x8E, 0xF8);   // mov segment register 7, ax
            _cpu.Registers.State.AX = 0x4321;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.DS, Is.EqualTo((ushort)0x4321));
        }

        /// <summary>
        /// Numbers 4 and 5 are ES and CS on the 8088; FS and GS came with the 80386.
        /// </summary>
        [Test]
        public void SegmentRegisterNumber5_IsCsOnThe8088()
        {
            Make(CpuLevel.Intel8088, 0x8C, 0xE8);   // mov ax, segment register 5

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.AX, Is.EqualTo(CodeSegment));
        }

        /// <summary>
        /// A repeat prefix in front of IDIV turns the sign of the quotient on the 8088. Its microcode
        /// uses the repeat flag to remember the sign.
        /// </summary>
        [TestCase((byte)0xF3)]
        [TestCase((byte)0xF2)]
        public void RepeatedSignedDivide_OnThe8088_NegatesTheQuotient(byte prefix)
        {
            Make(CpuLevel.Intel8088, prefix, 0xF6, 0xFB);   // rep idiv bl
            _cpu.Registers.State.AX = 100;
            _cpu.Registers.State.BX = 7;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.AX, Is.EqualTo((ushort)0x02F2), "quotient -14, remainder 2");
        }

        /// <summary>
        /// Three quotients that do not fit in a byte get through the check of the 80286 and 80386 and
        /// give 80h, without a divide error.
        /// </summary>
        [TestCase((ushort)0x81C1, (byte)0x7C, (ushort)0xC180)]
        [TestCase((ushort)0x8C60, (byte)0x67, (ushort)0xE080)]
        [TestCase((ushort)0x63B9, (byte)0xB9, (ushort)0x3980)]
        public void SignedDivide_QuotientThatGetsThroughTheCheck(ushort dividend, byte divisor, ushort result)
        {
            Make(CpuLevel.Intel80286, 0xF6, 0xFB);   // idiv bl
            _cpu.Registers.State.AX = dividend;
            _cpu.Registers.State.BX = divisor;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.CS, Is.EqualTo(CodeSegment), "no divide error");
            Assert.That(_cpu.Registers.State.AX, Is.EqualTo(result));
        }

        /// <summary>
        /// A quotient just past the ones that get through is a divide error, as is +128. On the 80486,
        /// which nobody has measured, every quotient that does not fit is one, as Intel's manual says.
        /// </summary>
        [TestCase(CpuLevel.Intel80286, (ushort)0xBF80, (byte)0x01)]
        [TestCase(CpuLevel.Intel80286, (ushort)0x0080, (byte)0x01)]
        [TestCase(CpuLevel.Intel80486, (ushort)0x81C1, (byte)0x7C)]
        public void SignedDivide_OtherQuotientsThatDoNotFit_AreADivideError(CpuLevel level, ushort dividend, byte divisor)
        {
            Make(level, 0xF6, 0xFB);   // idiv bl
            _cpu.Registers.State.AX = dividend;
            _cpu.Registers.State.BX = divisor;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.CS, Is.EqualTo((ushort)0), "the divide error handler");
        }

        /// <summary>
        /// On the 80386 a byte shifted 16 or 24 places leaves in CF what 8 places would.
        /// </summary>
        [TestCase((byte)0xE3, (byte)16, (byte)0x01, true)]
        [TestCase((byte)0xE3, (byte)24, (byte)0xFE, false)]
        [TestCase((byte)0xE3, (byte)17, (byte)0xFF, false)]
        [TestCase((byte)0xEB, (byte)16, (byte)0x80, true)]
        [TestCase((byte)0xEB, (byte)24, (byte)0x7F, false)]
        public void ByteShiftOf16Or24_CarryOnThe80386(byte modRm, byte count, byte value, bool carry)
        {
            Make(CpuLevel.Intel80386, 0xD2, modRm);   // shl bl,cl / shr bl,cl
            _cpu.Registers.State.CX = count;
            _cpu.Registers.State.BX = value;

            _cpu.ExecuteOne();

            Assert.That(_cpu.Registers.State.CF, Is.EqualTo(carry));
            Assert.That(_cpu.Registers.State.BX, Is.EqualTo((ushort)0));
        }
    }
}
