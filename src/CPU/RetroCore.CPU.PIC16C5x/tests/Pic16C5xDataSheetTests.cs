//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// What Microchip's "PIC16C5X Data Sheet" DS30453D (2002) prints for the CMOS parts: the example of every
    /// instruction, the flags, the cycles, the registers with a function, and the two figures of the timer.
    /// Each test names its page.
    /// </summary>
    [TestFixture]
    public class Pic16C5xDataSheetTests : Pic16C5xTestFixture
    {
        private const int CarryBit = 1;
        private const int DigitBit = 2;
        private const int ZeroBit = 4;
        private const int AllThree = CarryBit | DigitBit | ZeroBit;
        private const byte TimerFile = 0x01;
        private const byte PclFile = 0x02;
        private const byte StatusFile = 0x03;
        private const byte FsrFile = 0x04;

        protected override Pic16C5xVariant Variant => Pic16C5xVariant.Pic16C54;

        private int Flags => (byte)cpu.Registers.State.STATUS & AllThree;

        private void SetFlags(int flags) => cpu.Registers.State.STATUS = StatusBits.TO | StatusBits.PD | (StatusBits)flags;

        private Pic16C5xCpu Make(Pic16C5xVariant variant, params ushort[] program)
        {
            Pic16C5xCpu made = new Pic16C5xCpu(bus, variant);
            made.LoadProgram(program);
            made.Registers.PC = 0;
            return made;
        }

        // ── Every instruction that works on a file register (pages 51 to 60) ─

        // W, file and flags (1 = C, 2 = DC, 4 = Z) before, then after. Each is tried with d = 0 and d = 1.
        // The values are the data sheet's examples where it has one; the other rows show each flag at 0 and 1.
        [TestCase(ADDWF, 0x17, 0xC2, AllThree, 0xD9, 0, TestName = "ADDWF, example page 51")]
        [TestCase(ADDWF, 0x01, 0xFF, 0, 0x00, AllThree, TestName = "ADDWF sets C, DC and Z")]
        [TestCase(ADDWF, 0x08, 0x08, 0, 0x10, DigitBit, TestName = "ADDWF sets DC alone")]
        [TestCase(ADDWF, 0x80, 0x90, 0, 0x10, CarryBit, TestName = "ADDWF sets C alone")]
        [TestCase(ANDWF, 0x17, 0xC2, AllThree, 0x02, CarryBit | DigitBit, TestName = "ANDWF, example page 51")]
        [TestCase(ANDWF, 0xF0, 0x0F, 0, 0x00, ZeroBit, TestName = "ANDWF sets Z")]
        [TestCase(COMF, 0x00, 0x13, AllThree, 0xEC, CarryBit | DigitBit, TestName = "COMF, example page 54")]
        [TestCase(COMF, 0x00, 0xFF, 0, 0x00, ZeroBit, TestName = "COMF sets Z")]
        [TestCase(DECF, 0x00, 0x01, 0, 0x00, ZeroBit, TestName = "DECF, example page 54")]
        [TestCase(DECF, 0x00, 0x00, AllThree, 0xFF, CarryBit | DigitBit, TestName = "DECF leaves C and DC")]
        [TestCase(INCF, 0x00, 0xFF, 0, 0x00, ZeroBit, TestName = "INCF, example page 55")]
        [TestCase(INCF, 0x00, 0x0F, AllThree, 0x10, CarryBit | DigitBit, TestName = "INCF leaves C and DC")]
        [TestCase(IORWF, 0x91, 0x13, AllThree, 0x93, CarryBit | DigitBit, TestName = "IORWF, example page 56")]
        [TestCase(IORWF, 0x00, 0x00, 0, 0x00, ZeroBit, TestName = "IORWF sets Z")]
        [TestCase(MOVF, 0x00, 0x42, AllThree, 0x42, CarryBit | DigitBit, TestName = "MOVF clears Z")]
        [TestCase(MOVF, 0x11, 0x00, 0, 0x00, ZeroBit, TestName = "MOVF sets Z")]
        [TestCase(RLF, 0x00, 0xE6, 0, 0xCC, CarryBit, TestName = "RLF, example page 58")]
        [TestCase(RLF, 0x00, 0x00, AllThree, 0x01, DigitBit | ZeroBit, TestName = "RLF takes C in and leaves DC and Z")]
        [TestCase(RRF, 0x00, 0xE6, 0, 0x73, 0, TestName = "RRF, example page 58")]
        [TestCase(RRF, 0x00, 0x01, CarryBit, 0x80, CarryBit, TestName = "RRF takes C in and gives bit 0 out")]
        [TestCase(SUBWF, 0x02, 0x03, 0, 0x01, CarryBit | DigitBit, TestName = "SUBWF, example 1 page 59")]
        [TestCase(SUBWF, 0x02, 0x02, 0, 0x00, AllThree, TestName = "SUBWF, example 2 page 59")]
        [TestCase(SUBWF, 0x02, 0x01, AllThree, 0xFF, 0, TestName = "SUBWF, example 3 page 59")]
        [TestCase(SUBWF, 0x01, 0x10, 0, 0x0F, CarryBit, TestName = "SUBWF borrows from the high digit")]
        [TestCase(SWAPF, 0x00, 0xA5, AllThree, 0x5A, AllThree, TestName = "SWAPF, example page 59")]
        [TestCase(XORWF, 0xB5, 0xAF, AllThree, 0x1A, CarryBit | DigitBit, TestName = "XORWF, example page 60")]
        [TestCase(XORWF, 0x55, 0x55, 0, 0x00, ZeroBit, TestName = "XORWF sets Z")]
        [TestCase(DECFSZ, 0x00, 0x05, AllThree, 0x04, AllThree, TestName = "DECFSZ leaves the flags")]
        [TestCase(INCFSZ, 0x00, 0x05, 0, 0x06, 0, TestName = "INCFSZ leaves the flags")]
        public void FileInstruction(int opcode, int w, int file, int flags, int result, int flagsAfter)
        {
            for (int toFile = 0; toFile < 2; toFile++)
            {
                LoadProg(Enc(opcode, toFile == 1, GP));
                Poke(GP, (byte)file);
                W = (byte)w;
                SetFlags(flags);

                Assert.That(Step(), Is.EqualTo(1), "cycles");
                Assert.That(W, Is.EqualTo((byte)(toFile == 1 ? w : result)), "W with d = " + toFile);
                Assert.That(Peek(GP), Is.EqualTo((byte)(toFile == 1 ? result : file)), "file with d = " + toFile);
                Assert.That(Flags, Is.EqualTo(flagsAfter), "flags with d = " + toFile);
                Assert.That(PC, Is.EqualTo(1u));
            }
        }

        [TestCase(CLRF | GP, 0x77, 0x5A, 0x77, 0x00, ZeroBit, TestName = "CLRF, example page 53")]
        [TestCase(CLRW, 0x5A, 0x5A, 0x00, 0x5A, ZeroBit, TestName = "CLRW, example page 53")]
        [TestCase(MOVWF | GP, 0x4F, 0xFF, 0x4F, 0x4F, 0, TestName = "MOVWF, example page 57")]
        [TestCase(NOP, 0x12, 0x34, 0x12, 0x34, 0, TestName = "NOP, page 57")]
        [TestCase(BCF | (7 << 5) | GP, 0, 0xC7, 0, 0x47, 0, TestName = "BCF, example page 51")]
        [TestCase(BSF | (7 << 5) | GP, 0, 0x0A, 0, 0x8A, 0, TestName = "BSF, example page 52")]
        [TestCase(ANDLW | 0x5F, 0xA3, 0, 0x03, 0, 0, TestName = "ANDLW, example page 51")]
        [TestCase(ANDLW | 0x0F, 0xF0, 0, 0x00, 0, ZeroBit, TestName = "ANDLW sets Z")]
        [TestCase(IORLW | 0x35, 0x9A, 0, 0xBF, 0, 0, TestName = "IORLW, example page 56")]
        [TestCase(IORLW, 0x00, 0, 0x00, 0, ZeroBit, TestName = "IORLW sets Z")]
        [TestCase(XORLW | 0xAF, 0xB5, 0, 0x1A, 0, 0, TestName = "XORLW, example page 60")]
        [TestCase(XORLW | 0xB5, 0xB5, 0, 0x00, 0, ZeroBit, TestName = "XORLW sets Z")]
        [TestCase(MOVLW | 0x5A, 0x00, 0, 0x5A, 0, 0, TestName = "MOVLW, example page 56")]
        public void OtherInstruction(int word, int w, int file, int wAfter, int fileAfter, int flagsAfter)
        {
            LoadProg((ushort)word);
            Poke(GP, (byte)file);
            W = (byte)w;
            SetFlags(0);

            Assert.That(Step(), Is.EqualTo(1), "cycles");
            Assert.That(W, Is.EqualTo((byte)wAfter));
            Assert.That(Peek(GP), Is.EqualTo((byte)fileAfter));
            Assert.That(Flags, Is.EqualTo(flagsAfter));
        }

        [TestCase(DECFSZ, 0x01, true)]
        [TestCase(DECFSZ, 0x02, false)]
        [TestCase(INCFSZ, 0xFF, true)]
        [TestCase(INCFSZ, 0x00, false)]
        [TestCase(BTFSC | (1 << 5), 0xFD, true)]
        [TestCase(BTFSC | (1 << 5), 0x02, false)]
        [TestCase(BTFSS | (1 << 5), 0x02, true)]
        [TestCase(BTFSS | (1 << 5), 0xFD, false)]
        public void Skip_TakesTwoCycles_AndLeavesTheFlags(int opcode, int file, bool skips)
        {
            // Pages 52, 54 and 55.
            LoadProg((ushort)(opcode | GP));
            Poke(GP, (byte)file);
            SetFlags(AllThree);
            Assert.That(Step(), Is.EqualTo(skips ? 2 : 1));
            Assert.That(PC, Is.EqualTo(skips ? 2u : 1u));
            Assert.That(Flags, Is.EqualTo(AllThree));
        }

        [Test]
        public void JumpsAndReturns_TakeTwoCycles()
        {
            // Table 10-2, page 50.
            LoadProg(CALL | 3, NOP, NOP, RETLW | 0x42, NOP);
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(PC, Is.EqualTo(3u));
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(PC, Is.EqualTo(1u));
            Assert.That(W, Is.EqualTo((byte)0x42));
            LoadProg(GOTO | 0x1FF);
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(PC, Is.EqualTo(0x1FFu));
        }

        // ── The program counter (6.5 and 6.6, pages 31 and 32) ───────────────

        [Test]
        public void CallAndWriteToPcl_ClearBit8_AndTakeThePageFromStatus()
        {
            Pic16C5xCpu c = Make(Pic16C5xVariant.Pic16C57);
            ushort[] program = new ushort[2048];
            program[0x100] = CALL | 0x55;
            program[0x655] = MOVWF | PclFile;
            program[0x6AA] = GOTO | 0x133;
            c.LoadProgram(program);
            c.Registers.PC = 0x100;
            c.Registers.W = 0xAA;
            c.Registers.State.STATUS |= StatusBits.PA0 | StatusBits.PA1;

            Assert.That(c.ExecuteOne(), Is.EqualTo(2));
            Assert.That(c.Registers.PC, Is.EqualTo(0x655u));
            Assert.That(c.Registers.STK1, Is.EqualTo(0x101));
            Assert.That(c.ExecuteOne(), Is.EqualTo(2));
            Assert.That(c.Registers.PC, Is.EqualTo(0x6AAu));
            Assert.That(c.ExecuteOne(), Is.EqualTo(2));
            Assert.That(c.Registers.PC, Is.EqualTo(0x733u), "GOTO has nine bits of address");
        }

        [Test]
        public void AddwfPcl_StartsFromTheNextInstruction_AndBit8IsLost()
        {
            ushort[] program = new ushort[512];
            program[0x110] = ADDWF | 0x20 | PclFile;
            LoadProg(program);
            cpu.Registers.PC = 0x110;
            W = 3;
            Assert.That(Step(), Is.EqualTo(2));
            Assert.That(PC, Is.EqualTo(0x014u));
        }

        [TestCase(Pic16C5xVariant.Pic16C54, 0x033)]
        [TestCase(Pic16C5xVariant.Pic16C56, 0x233)]
        [TestCase(Pic16C5xVariant.Pic16C58, 0x633)]
        public void Goto_UsesOnlyThePageBitsTheDeviceHas(Pic16C5xVariant variant, int target)
        {
            Pic16C5xCpu c = Make(variant, GOTO | 0x033);
            c.Registers.State.STATUS |= StatusBits.PA;
            c.ExecuteOne();
            Assert.That(c.Registers.PC, Is.EqualTo((uint)target));
        }

        [Test]
        public void ProgramCounter_GoesFromTheTopToZero()
        {
            LoadProg(NOP);
            cpu.Registers.PC = 0x1FF;
            Step();
            Assert.That(PC, Is.Zero);
        }

        [Test]
        public void Retlw_CopiesLevel2ToLevel1_AndKeepsIt()
        {
            LoadProg(RETLW, NOP, RETLW);
            cpu.Registers.STK1 = 0x002;
            cpu.Registers.STK0 = 0x000;
            Step();
            Assert.That(PC, Is.EqualTo(2u));
            Step();
            Step();
            Assert.That(PC, Is.Zero, "the third return gives level 2 again");
        }

        // ── INDF, FSR and the RAM banks (pages 26, 27 and 33) ────────────────

        [Test]
        public void Indf_ReadsAndWritesTheRegisterFsrPointsTo()
        {
            LoadProg(CLRF, INCF | 0x20 | FsrFile, MOVWF);
            Poke(GP, 0x77);
            Poke(FsrFile, GP);
            W = 0x99;
            Step();
            Step();
            Step();
            Assert.That(Peek(GP), Is.Zero);
            Assert.That(Peek(GP + 1), Is.EqualTo((byte)0x99));
        }

        [TestCase(Pic16C5xVariant.Pic16C54, 0xE0)]
        [TestCase(Pic16C5xVariant.Pic16C55, 0xE0)]
        [TestCase(Pic16C5xVariant.Pic16C56, 0xE0)]
        [TestCase(Pic16C5xVariant.Pic16C57, 0x80)]
        [TestCase(Pic16C5xVariant.Pic16C58, 0x80)]
        [TestCase(Pic16C5xVariant.Pic1650, 0xE0)]
        [TestCase(Pic16C5xVariant.Pic1654S, 0xE0)]
        [TestCase(Pic16C5xVariant.Pic1655, 0xE0)]
        public void Fsr_BitsThatDoNotExist_ReadAsOne_AndIndfThroughZeroReadsZero(Pic16C5xVariant variant, int ones)
        {
            Pic16C5xCpu c = Make(variant, CLRF | FsrFile, MOVF | FsrFile, MOVWF, MOVF);
            c.ExecuteOne();
            c.ExecuteOne();
            Assert.That(c.Registers.W, Is.EqualTo((byte)ones));
            c.ExecuteOne();
            c.ExecuteOne();
            Assert.That(c.Registers.W, Is.Zero, "INDF with FSR = 0");
        }

        [TestCase(Pic16C5xVariant.Pic16C57)]
        [TestCase(Pic16C5xVariant.Pic16C58)]
        public void Banks_AreFourTimesSixteenBytes_AndTheLowAddressesAreShared(Pic16C5xVariant variant)
        {
            Pic16C5xCpu c = Make(variant);
            for (int bank = 0; bank < 4; bank++)
            {
                c.WriteFile(FsrFile, (byte)(bank << 5));
                // Named directly.
                c.WriteFile(c.FindFile(0x10), (byte)(0x40 + bank));
                // Through FSR: 2Fh, 4Fh and 6Fh are 0Fh again (page 27).
                c.WriteFile(FsrFile, (byte)((bank << 5) | 0x0F));
                c.WriteFile(c.FindFile(0), (byte)(0x80 + bank));
            }
            for (int bank = 0; bank < 4; bank++)
            {
                c.WriteFile(FsrFile, (byte)((bank << 5) | 0x10));
                Assert.That(c.ReadFile(c.FindFile(0)), Is.EqualTo((byte)(0x40 + bank)), "bank " + bank);
                Assert.That(c.ReadFile(c.FindFile(0x0F)), Is.EqualTo((byte)0x83), "0Fh seen from bank " + bank);
            }
        }

        [TestCase(Pic16C5xVariant.Pic16C54)]
        [TestCase(Pic16C5xVariant.Pic1654S)]
        public void OneBankDevice_IgnoresTheHighBitsOfFsr(Pic16C5xVariant variant)
        {
            Pic16C5xCpu c = Make(variant);
            c.WriteFile(c.FindFile(0x15), 0x12);
            c.WriteFile(FsrFile, 0x75);
            Assert.That(c.ReadFile(c.FindFile(0)), Is.EqualTo((byte)0x12));
        }

        // ── STATUS (6.3, page 29) ────────────────────────────────────────────

        [Test]
        public void ClrfStatus_Leaves000u_u1uu()
        {
            LoadProg(CLRF | StatusFile);
            cpu.Registers.State.STATUS = StatusBits.PA | StatusBits.PD | StatusBits.C;
            Step();
            Assert.That(Peek(StatusFile), Is.EqualTo((byte)0x0D));
        }

        [Test]
        public void MovwfStatus_WritesTheFlags_ButNotToAndPd()
        {
            LoadProg(MOVWF | StatusFile, MOVWF | StatusFile);
            W = 0xFF;
            cpu.Registers.State.STATUS = StatusBits.None;
            Step();
            Assert.That(Peek(StatusFile), Is.EqualTo((byte)0xE7));
            W = 0;
            cpu.Registers.State.STATUS = (StatusBits)0xFF;
            Step();
            Assert.That(Peek(StatusFile), Is.EqualTo((byte)0x18));
        }

        [Test]
        public void StatusAsResult_TakesTheFlagsFromTheInstruction()
        {
            // 1Bh + E6h = 101h: the result has only bit 0 set, the instruction gives C and DC.
            LoadProg(ADDWF | 0x20 | StatusFile);
            cpu.Registers.State.STATUS = (StatusBits)0x1B;
            W = 0xE6;
            Step();
            Assert.That(Peek(StatusFile), Is.EqualTo((byte)0x1B));
        }

        // ── Timer and prescaler (8.0, pages 37 to 41) ────────────────────────

        [TestCase(0x0F, 0, 0, 0, 1, 2, TestName = "Figure 8-3, page 38: no prescaler")]
        [TestCase(0x00, 0, 0, 0, 0, 1, TestName = "Figure 8-4, page 38: prescaler 1:2")]
        public void Timer_StandsStillAfterAWrite(int option, int first, int second, int third, int fourth, int fifth)
        {
            int[] wanted = { first, second, third, fourth, fifth };
            LoadProg(OPTION, MOVLW | 0x30, NOP, MOVWF | TimerFile, MOVF | TimerFile, MOVF | TimerFile, MOVF | TimerFile, MOVF | TimerFile, MOVF | TimerFile);
            W = (byte)option;
            for (int i = 0; i < 4; i++) Step();
            for (int i = 0; i < wanted.Length; i++)
            {
                Step();
                Assert.That(W, Is.EqualTo((byte)(0x30 + wanted[i])), "read " + (i + 1));
            }
        }

        [Test]
        public void Timer_CountsCycles_NotInstructions()
        {
            LoadProg(OPTION, GOTO | 1);
            W = 0x0F;
            Step();
            byte start = cpu.Registers.TMR0;
            for (int i = 0; i < 10; i++) Step();
            Assert.That((byte)(cpu.Registers.TMR0 - start), Is.EqualTo((byte)20));
        }

        [Test]
        public void Prescaler_DividesBy2To256()
        {
            // OPTION register, page 30.
            for (int ps = 0; ps < 8; ps++)
            {
                Pic16C5xCpu c = Make(Pic16C5xVariant.Pic16C54, OPTION, CLRF | TimerFile, NOP, NOP, GOTO | 4);
                c.Registers.W = (byte)ps;
                // The timer stands still in the three cycles that start with the write.
                for (int i = 0; i < 4; i++) c.ExecuteOne();
                int rate = 2 << ps;
                for (int i = 0; i < (3 * rate / 2) - 1; i++) c.ExecuteOne();
                Assert.That(c.Registers.TMR0, Is.EqualTo((byte)2), "1:" + rate + " just before the third count");
                c.ExecuteOne();
                Assert.That(c.Registers.TMR0, Is.EqualTo((byte)3), "1:" + rate);
            }
        }

        [Test]
        public void WriteToTimer_ClearsItsPrescaler_ClrwdtDoesNot()
        {
            // 8.2, page 40.
            LoadProg(OPTION, CLRWDT, CLRF | TimerFile);
            W = 0x07;
            Step();
            cpu.Registers.State.Prescaler = 0x55;
            Step();
            Assert.That(cpu.Registers.State.Prescaler, Is.EqualTo((byte)0x56));
            Step();
            Assert.That(cpu.Registers.State.Prescaler, Is.Zero);
        }

        [TestCase(0x38, 3, TestName = "T0SE = 1 counts falling edges, page 30")]
        [TestCase(0x28, 4, TestName = "T0SE = 0 counts rising edges, page 30")]
        public void ClockPin_CountsTheChosenEdge(int option, int count)
        {
            LoadProg(OPTION, CLRF | TimerFile, NOP);
            W = (byte)option;
            Step();
            Step();
            for (int i = 0; i < 4; i++)
            {
                cpu.SetT0CKI(1);
                if (i < 3) cpu.SetT0CKI(0);
            }
            Step();
            Assert.That(cpu.Registers.TMR0, Is.EqualTo((byte)count));
        }

        // ── OPTION, TRIS, and the ports (pages 30, 35, 36, 57 and 59) ────────

        [Test]
        public void OptionAndTris_LoadTheirRegisters()
        {
            LoadProg(OPTION, MOVLW | 0xA5, TRIS_B);
            W = 0x07;
            Assert.That(Step(), Is.EqualTo(1));
            Assert.That(cpu.Registers.OPTION, Is.EqualTo((byte)0x07));
            Step();
            Assert.That(Step(), Is.EqualTo(1));
            Assert.That(cpu.Registers.TRISB, Is.EqualTo((byte)0xA5));
        }

        [Test]
        public void BitInstructionOnAPort_ReadsThePins_AndWritesTheWholeLatch()
        {
            // 7.6.1, page 36: "the input signal present on the pin itself would be read into the CPU and rewritten
            // to the data latch of this particular pin, overwriting the previous content".
            LoadProg(TRIS_B, BSF | 6);
            W = 0x80;
            cpu.Registers.PORTB = 0xF0;
            cpu.OnPortRead = port => 0x00;
            Step();
            Step();
            Assert.That(cpu.Registers.PORTB, Is.EqualTo((byte)0x71));
        }

        [TestCase(CLRF | 6)]
        [TestCase(MOVWF | 6)]
        public void ClrfAndMovwf_DoNotReadThePort(int word)
        {
            int reads = 0;
            cpu.OnPortRead = port => { reads++; return 0; };
            LoadProg((ushort)word);
            Step();
            Assert.That(reads, Is.Zero);
        }

        [Test]
        public void PortA_HighBitsReadAsZero()
        {
            // 7.1, page 35.
            cpu.OnPortRead = port => 0xFF;
            Assert.That(Peek(0x05), Is.EqualTo((byte)0x0F));
        }

        // ── Watchdog and sleep (9.2 and 9.3, pages 46 and 47) ────────────────

        [TestCase(0x08, 1)]
        [TestCase(0x09, 2)]
        [TestCase(0x0A, 4)]
        [TestCase(0x00, 1, Description = "the prescaler belongs to the timer")]
        public void Watchdog_RunsOut_AfterItsPeriodTimesThePrescaler(int option, int periods)
        {
            Pic16C5xCpu c = Make(Pic16C5xVariant.Pic16C54, OPTION, GOTO | 1);
            c.SetConfig(ConfigBits.WDTE);
            c.Reset();
            c.Registers.PC = 0;
            c.Registers.W = (byte)option;
            long cycles = 0;
            do cycles += c.ExecuteOne();
            while (c.Registers.TO && cycles < 1_000_000);

            // 18 ms at 1 us for a cycle, and up to one more cycle for the end of the last GOTO.
            Assert.That(cycles, Is.InRange(18000L * periods, 18000L * periods + 1));
        }

        [Test]
        public void WatchdogReset_SetsWhatTables5_1To5_3Say()
        {
            // Pages 19 and 20: STATUS 0000 1uuu, PC all ones, OPTION and TRIS all ones; W, FSR and RAM stay.
            Pic16C5xCpu c = Make(Pic16C5xVariant.Pic16C57, OPTION, TRIS_B, GOTO | 2);
            c.SetConfig(ConfigBits.WDTE);
            c.Reset();
            c.Registers.PC = 0;
            c.Registers.W = 0x08;
            c.ExecuteMany(2);
            c.Registers.State.STATUS = StatusBits.TO | StatusBits.PD | StatusBits.Z | StatusBits.C;
            c.Registers.FSR = 0xB3;
            c.WriteFile(0x33, 0x66);
            List<Pic16C5xPort> ports = new List<Pic16C5xPort>();
            c.OnTrisChange += (port, direction) => { Assert.That(direction, Is.EqualTo((byte)0xFF)); ports.Add(port); };
            while (c.Registers.TO) c.ExecuteOne();

            Assert.That((byte)c.Registers.State.STATUS, Is.EqualTo((byte)0x0D));
            Assert.That(c.Registers.PC, Is.EqualTo(0x7FFu));
            Assert.That(c.Registers.OPTION, Is.EqualTo((byte)0x3F));
            Assert.That(c.Registers.TRISB, Is.EqualTo((byte)0xFF));
            Assert.That(c.Registers.W, Is.EqualTo((byte)0x08));
            Assert.That(c.Registers.FSR, Is.EqualTo((byte)0xB3));
            Assert.That(c.ReadFile(0x33), Is.EqualTo((byte)0x66));
            Assert.That(ports, Is.EqualTo(new List<Pic16C5xPort> { Pic16C5xPort.PortA, Pic16C5xPort.PortB, Pic16C5xPort.PortC }));
        }

        [Test]
        public void Clrwdt_KeepsTheWatchdogFromRunningOut()
        {
            Pic16C5xCpu c = Make(Pic16C5xVariant.Pic16C54, CLRWDT, GOTO | 0);
            c.SetConfig(ConfigBits.WDTE);
            c.Reset();
            c.Registers.PC = 0;
            c.Registers.State.STATUS = StatusBits.None;
            Assert.That(c.ExecuteOne(), Is.EqualTo(1));
            Assert.That(c.Registers.TO && c.Registers.PD, Is.True);
            c.ExecuteMany(60000);
            Assert.That(c.Registers.TO, Is.True);
        }

        [Test]
        public void Sleep_StopsTheTimer_UntilTheWatchdogResets()
        {
            Pic16C5xCpu c = Make(Pic16C5xVariant.Pic16C54, OPTION, SLEEP, NOP);
            c.SetConfig(ConfigBits.WDTE);
            c.Reset();
            c.Registers.PC = 0;
            c.Registers.W = 0x0F & ~0x07;
            c.ExecuteMany(2);
            Assert.That(c.Registers.TO, Is.True);
            Assert.That(c.Registers.PD, Is.False);
            Assert.That(c.Registers.stopMode, Is.EqualTo(StopMode.WAIT));
            byte timer = c.Registers.TMR0;
            Assert.That(c.ExecuteMany(17990), Is.EqualTo(17990L));
            Assert.That(c.Registers.TMR0, Is.EqualTo(timer));
            Assert.That(c.Registers.PC, Is.EqualTo(2u));

            int more = 0;
            while (c.Registers.TO && more < 20)
            {
                c.ExecuteOne();
                more++;
            }
            Assert.That(c.Registers.TO, Is.False, "TO = 0 and PD = 0: wake-up by the watchdog (Table 5-1, page 19)");
            Assert.That(c.Registers.PD, Is.False);
            Assert.That(c.Registers.stopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(c.Registers.PC, Is.EqualTo(0x1FFu));
            c.ExecuteOne();
            Assert.That(c.Registers.TotalInstructionsExecuted, Is.EqualTo(3L), "the program runs again");
        }

        [TestCase(0x001)]
        [TestCase(0x008)]
        [TestCase(0x01F)]
        [TestCase(0x041)]
        [TestCase(0x05F)]
        public void WordWithoutAnInstruction_DoesNothingForOneCycle(int word)
        {
            // Not documented; this is how the package treats it.
            LoadProg((ushort)word);
            CpuStatePic16C5x before = cpu.Registers.State;
            Assert.That(cpu.Instructionset.Lookup((ushort)word), Is.Null);
            Assert.That(Step(), Is.EqualTo(1));
            Assert.That(cpu.Registers.State.STATUS, Is.EqualTo(before.STATUS));
            Assert.That(W, Is.EqualTo(before.W));
            Assert.That(PC, Is.EqualTo(1u));
        }
    }
}
