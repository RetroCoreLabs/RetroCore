//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Validates the ADACT one-word EA latch contract (memory op on word N uses the EA
    /// computed on word N-1), the memory access widths, EA_SAVE latching - and runs the
    /// first REAL microcode words from the B30 image through the engine.
    /// </summary>
    [TestFixture]
    public class AdactMemoryTests
    {
        // Operand selects (microcode-5000-def.json): A,SARG=238, ALU,A=4, A,DATA=56.
        private const int ASarg = 238;
        private const int AluPass = 4;

        /// <summary>
        /// Builds a word with raw field insertion (same builder idiom as MicroEngineTests).
        /// </summary>
        private static (ulong hi, ulong lo) Word(
            int alu = 0, int aOp = 0, int bOp = 0, int dest = 24, int sarg = 0,
            int seqType = Sequencer.TypeNext, int addr = 0, int memOp = 0, int dataType = 0,
            int adact = 0, int marg = 0, int aa = 0, int ab = 0, int eaSave = 0, int stop = 0)
        {
            ulong hi = 0;
            ulong lo = 0;
            Bits128.Insert(ref hi, ref lo, 127, 124, (ulong)alu);
            Bits128.Insert(ref hi, ref lo, 96, 89, (ulong)aOp);
            Bits128.Insert(ref hi, ref lo, 88, 84, (ulong)bOp);
            Bits128.Insert(ref hi, ref lo, 83, 76, (ulong)dest);
            Bits128.Insert(ref hi, ref lo, 15, 0, (ulong)sarg);
            Bits128.Insert(ref hi, ref lo, 68, 67, (ulong)seqType);
            Bits128.Insert(ref hi, ref lo, 31, 16, (ulong)addr);
            // Split memory op: bit 3 -> word bit 41, bits 2-0 -> word bits 34-32.
            Bits128.Insert(ref hi, ref lo, 41, 41, (ulong)((memOp >> 3) & 1));
            Bits128.Insert(ref hi, ref lo, 34, 32, (ulong)(memOp & 7));
            Bits128.Insert(ref hi, ref lo, 100, 98, (ulong)dataType);
            Bits128.Insert(ref hi, ref lo, 35, 35, (ulong)adact);
            if (adact != 0)
            {
                // Micro-controlled address arithmetic: real servicer words always carry
                // AD_ARTI = 1 (AD_ARTI = 0 + ADACT means OCA-controlled operand access).
                Bits128.Insert(ref hi, ref lo, 40, 40, 1);
            }
            Bits128.Insert(ref hi, ref lo, 39, 38, (ulong)eaSave);
            Bits128.Insert(ref hi, ref lo, 43, 43, (ulong)stop);
            // AA/AB/SCAL/ORCON and MARG are OVERLAPPING interpretations of the SARG bits
            // (15-0) - a real word carries either an SARG constant or address-arithmetic
            // fields, never both. Insert only what the test word actually uses so the
            // builder cannot silently clobber the constant.
            if (aa != 0)
            {
                Bits128.Insert(ref hi, ref lo, 15, 13, (ulong)aa);
            }
            if (ab != 0)
            {
                Bits128.Insert(ref hi, ref lo, 12, 9, (ulong)ab);
            }
            if (marg != 0)
            {
                Bits128.Insert(ref hi, ref lo, 7, 0, (ulong)marg);
            }
            return (hi, lo);
        }

        private static void Store(CpuND5000UC cpu, int address, (ulong hi, ulong lo) w)
        {
            cpu.Cs.WriteWord(address, w.hi, w.lo);
        }

        /// <summary>
        /// ADACT on word N latches the EA; the READ on word N+1 consumes it and loads the
        /// DATA register; word N+2 reads A,DATA (select 56 = WRF group value 24).
        /// </summary>
        [Test]
        public void Adact_ThenRead_LoadsDataRegister()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            ArrayMicroMemory mem = new ArrayMicroMemory(256);
            cpu.Memory = mem;
            mem.Write(0x10, 4, 0xCAFE1234);

            // Word 0: ADACT with AA=0, AB=MARG(0x10) -> EA 0x10 latched.
            Store(cpu, 0, Word(adact: 1, ab: 1, marg: 0x10));
            // Word 1: READ (word width) using the latched EA.
            Store(cpu, 1, Word(memOp: 15));
            // Word 2: A,DATA -> SC1, stop.
            Store(cpu, 2, Word(alu: AluPass, aOp: 56, dest: 8, stop: 1));

            cpu.Run(10);

            Assert.That(cpu.Regs.Wrf[8], Is.EqualTo(0xCAFE1234u));
        }

        /// <summary>
        /// WRITE stores the writing word's ALU result at the previously latched EA.
        /// </summary>
        [Test]
        public void Adact_ThenWrite_StoresAluResult()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            ArrayMicroMemory mem = new ArrayMicroMemory(256);
            cpu.Memory = mem;

            Store(cpu, 0, Word(adact: 1, ab: 1, marg: 0x20));
            // Word 1: WRITE with ALU result = SARG constant.
            Store(cpu, 1, Word(alu: AluPass, aOp: ASarg, sarg: 0x1234, memOp: 7, stop: 1));

            cpu.Run(10);

            Assert.That(mem.Read(0x20, 4), Is.EqualTo(0x1234u));
        }

        /// <summary>
        /// TYP,HW reads move 16 bits; the EA is a byte address (halfword offset = byte/2,
        /// the section 3.10 convention).
        /// </summary>
        [Test]
        public void HalfwordRead_UsesByteAddressAnd16Bits()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            ArrayMicroMemory mem = new ArrayMicroMemory(256);
            cpu.Memory = mem;
            mem.Bytes[0x0C] = 0xBE;
            mem.Bytes[0x0D] = 0xEF;

            Store(cpu, 0, Word(adact: 1, ab: 1, marg: 0x0C));
            Store(cpu, 1, Word(memOp: 15, dataType: 2));
            Store(cpu, 2, Word(alu: AluPass, aOp: 56, dest: 8, stop: 1));

            cpu.Run(10);

            Assert.That(cpu.Regs.Wrf[8], Is.EqualTo(0xBEEFu));
        }

        /// <summary>
        /// EA_SAVE latches the computed EA into both EA0 and the named EAn register.
        /// </summary>
        [Test]
        public void EaSave_LatchesEa0AndNamedRegister()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            Store(cpu, 0, Word(ab: 1, marg: 0x44, eaSave: 2, stop: 1));

            cpu.Run(10);

            Assert.That(cpu.Regs.Ea[0], Is.EqualTo(0x44u), "EA0 always latched by EA_SAVE");
            Assert.That(cpu.Regs.Ea[2], Is.EqualTo(0x44u), "EA2SAVE target");
            Assert.That(cpu.Regs.Ea[1], Is.EqualTo(0u));
        }

        /// <summary>
        /// LADDR ("load address", MEMORY op 1) resolves an operand's effective address via
        /// the DAC and saves it (EA1SAVE) WITHOUT reading the operand data - the opposite of
        /// READ (ND-05.020.01:6472). The word computes EA = 0x50 and saves it to EA1/EA0; a
        /// sentinel planted at 0x50 must NOT reach the DATA register (proving no data fetch).
        /// </summary>
        [Test]
        public void Laddr_ResolvesAndSavesAddress_WithoutReadingData()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            ArrayMicroMemory mem = new ArrayMicroMemory(256);
            cpu.Memory = mem;
            mem.Write(0x50, 4, 0xDEADBEEF);   // sentinel LADDR must never load
            cpu.Regs.Data = 0;

            // LADDR with ADACT + EA1SAVE, EA = MARG(0x50). memOp = 1 = LADDR.
            Store(cpu, 0, Word(adact: 1, ab: 1, marg: 0x50, memOp: 1, eaSave: 1, stop: 1));

            cpu.Run(10);   // must not throw (LADDR used to be an unimplemented MEMORY op)

            Assert.That(cpu.Regs.Ea[1], Is.EqualTo(0x50u), "LADDR resolves + saves the EA (EA1SAVE)");
            Assert.That(cpu.Regs.Ea[0], Is.EqualTo(0x50u), "EA0 always latched by EA_SAVE");
            Assert.That(cpu.Regs.Data, Is.EqualTo(0u), "LADDR must NOT read the operand data (unlike READ)");
        }

        /// <summary>
        /// The AA base + scaled AB index combination: EA = EA1 + X1*4 (IX*4 scaling).
        /// </summary>
        [Test]
        public void AddressArithmetic_BasePlusScaledIndex()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            ArrayMicroMemory mem = new ArrayMicroMemory(256);
            cpu.Memory = mem;
            cpu.Regs.Ea[1] = 0x40;
            cpu.Regs.Wrf[0] = 3; // X1
            mem.Write(0x40 + 12, 4, 0xAABBCCDD);

            // AA=EA1 (5), AB=IX1 (4), SCAL=IX*4 (2).
            ulong hi = 0;
            ulong lo = 0;
            Bits128.Insert(ref hi, ref lo, 35, 35, 1);            // ADACT
            Bits128.Insert(ref hi, ref lo, 40, 40, 1);            // AD_ARTI (micro-controlled)
            Bits128.Insert(ref hi, ref lo, 15, 13, 5);            // AA,EA1
            Bits128.Insert(ref hi, ref lo, 12, 9, 4);             // AB,IX1
            Bits128.Insert(ref hi, ref lo, 8, 6, 2);              // IX*4
            Bits128.Insert(ref hi, ref lo, 68, 67, (ulong)Sequencer.TypeNext);
            // DEST must be 24 (D,NONE): destination 0 is D,X1, and letting the word's own
            // FZRO result land there would clobber the X1 index BEFORE the ADACT phase
            // reads it - the very reason the hardware's no-op destination is encoded 24.
            Bits128.Insert(ref hi, ref lo, 83, 76, 24);
            cpu.Cs.WriteWord(0, hi, lo);
            Store(cpu, 1, Word(memOp: 15));
            Store(cpu, 2, Word(alu: AluPass, aOp: 56, dest: 8, stop: 1));

            cpu.Tick();
            Assert.That(cpu.Regs.LatchedEa, Is.EqualTo(0x4Cu), "EA = EA1 + X1*4");
            cpu.Tick();
            Assert.That(cpu.Regs.Data, Is.EqualTo(0xAABBCCDDu), "READ loaded DATA");
            cpu.Tick();
            Assert.That(cpu.Regs.Wrf[8], Is.EqualTo(0xAABBCCDDu));
        }

        /// <summary>
        /// SCAL=4 (p = 1/8, the BIT-operand scale) must SIGN-EXTEND: a negative index stays
        /// negative.
        /// </summary>
        /// <remarks>
        /// <para><b>Authority</b></para>
        /// ND-05.020.01 ch.9 §9.11 "Scaling of X-register": "When p = 1/8, the three MSBs shall
        /// be loaded with bit 31 of the selected X-register. This is done by connecting XSEN31 of
        /// the chip in position 1 with XSEXN(0-2) of the same chip." The microcode cannot settle
        /// it - §9.6 says address calculations with 1/8 scaling are not performed by the IDAC, so
        /// the divide happens in hardware and the 14 SCAL=4 words only NAME the scaling. Reported
        /// by nd500uc-47 after the identical bug bit the functional ND-500 on CONVERT-DOM-A03.
        /// <para><b>Assert on the ADDRESS, never on the data read</b></para>
        /// The first version of the sibling ND-500 test checked the loaded DATA and PASSED WITH
        /// THE BUG STILL PRESENT: the wrong offset is an exact multiple of the test memory size,
        /// so it wraps onto the same byte and reads the same value. Only the resolved address
        /// differs - and it differs in the SEGMENT field, which is what makes the live symptom a
        /// protection violation on a segment that is mapped perfectly well.
        /// </remarks>
        [Test]
        public void AddressArithmetic_BitScaleIndexIsSigned()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            ArrayMicroMemory mem = new ArrayMicroMemory(256);
            cpu.Memory = mem;
            cpu.Regs.Ea[1] = 0x1000;
            cpu.Regs.Wrf[0] = 0xFFFFFFF8; // X1 = -8, so -8/8 = -1

            // AA=EA1 (5), AB=IX1 (4), SCAL=IX/8 (4).
            ulong hi = 0;
            ulong lo = 0;
            Bits128.Insert(ref hi, ref lo, 35, 35, 1);            // ADACT
            Bits128.Insert(ref hi, ref lo, 40, 40, 1);            // AD_ARTI (micro-controlled)
            Bits128.Insert(ref hi, ref lo, 15, 13, 5);            // AA,EA1
            Bits128.Insert(ref hi, ref lo, 12, 9, 4);             // AB,IX1
            Bits128.Insert(ref hi, ref lo, 8, 6, 4);              // IX/8
            Bits128.Insert(ref hi, ref lo, 68, 67, (ulong)Sequencer.TypeNext);
            Bits128.Insert(ref hi, ref lo, 83, 76, 24);           // D,NONE - do not clobber X1
            cpu.Cs.WriteWord(0, hi, lo);

            cpu.Tick();

            // 0x1000 + (-1) = 0x0FFF. With a logical shift the index becomes 0x1FFFFFFF and the
            // address comes out 0x20000FFF - four segments away, since segment = address >> 27.
            Assert.That(cpu.Regs.LatchedEa, Is.EqualTo(0x0FFFu),
                "EA = EA1 + (X1 / 8) with X1 negative; a logical shift gives 0x20000FFF");
            Assert.That(cpu.Regs.LatchedEa >> 27, Is.EqualTo(0u),
                "the reference must stay in the operand's own segment - the segment field is the "
                + "only part of the address the wrap-around cannot hide");
        }

        /// <summary>
        /// FIRST REAL MICROCODE EXECUTION: B30 words 017126-017127 (the ADR_CPUPAR tail):
        /// <c>ALU,AND A,SARG SARG=017777 B,SC13 D,SC13</c> masks SC13, then
        /// <c>ALU,A A,SC13 B,X1 D,RF1D</c> stores it into the SRF cell addressed by RFA1
        /// with a descending post-decrement. Runs the actual image words unmodified.
        /// </summary>
        [Test]
        public void RealB30_MaskAndStoreToSrf_ExecutesCorrectly()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            cpu.State.Mpc = 0x1E56;      // octal 017126
            cpu.Regs.Wrf[22] = 0xFFFF;   // SC13
            cpu.Regs.Rfa1 = 0x30;

            cpu.Tick();                  // 017126: SC13 &= 0o17777 (0x1FFF)
            Assert.That(cpu.Regs.Wrf[22], Is.EqualTo(0x1FFFu), "AND with SARG=017777");
            Assert.That(cpu.State.Mpc, Is.EqualTo((ushort)0x1E57), "JMP 017127");

            cpu.Tick();                  // 017127: Srf[RFA1] := SC13, RFA1--
            Assert.That(cpu.Regs.Srf[0x30], Is.EqualTo(0x1FFFu), "RF1D deposited SC13");
            Assert.That(cpu.Regs.Rfa1, Is.EqualTo(0x2Fu), "RFA1 post-decremented");
        }
    }
}
