//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.Machines.Base;
using RetroCore.Machines.C64;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Validation of the C64 PLA + 6510-port memory banking against the documented
    /// configuration table: which of RAM / BASIC / KERNAL / CHARGEN / I/O is visible
    /// at each region for the boot-critical $01 port values, plus the I/O chip and
    /// colour-RAM addressing.
    /// </summary>
    [TestFixture]
    public class C64BankingTests
    {
        // ROM markers so we can tell which source is mapped.
        private const byte BasicMarker = 0xB1;
        private const byte KernalMarker = 0xE1;
        private const byte CharGenMarker = 0xC1;

        private static C64Machine BuildMachine()
        {
            byte[] basic = new byte[0x2000];
            basic[0] = BasicMarker;
            byte[] kernal = new byte[0x2000];
            kernal[0] = KernalMarker;
            kernal[0x1FFC] = 0x00; // reset vector low
            kernal[0x1FFD] = 0xE0; // reset vector high → $E000
            byte[] chargen = new byte[0x1000];
            chargen[0] = CharGenMarker;
            return new C64Machine(basic, kernal, chargen);
        }

        // Set the 6510 port data register ($01).
        // After a reset the bank lines are inputs. $2F makes them outputs, as the KERNAL does.
        private static void SetPort(C64Machine c64, byte value)
        {
            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, value);
        }

        // ── Default banking ($37) ──

        /// <summary>After reset the default $37 port shows BASIC, I/O and KERNAL.</summary>
        [Test]
        public void DefaultPort_ShowsBasicIoKernal()
        {
            C64Machine c64 = BuildMachine();
            Assert.That(c64.Peek(0xA000), Is.EqualTo(BasicMarker), "BASIC ROM at $A000");
            Assert.That(c64.Peek(0xE000), Is.EqualTo(KernalMarker), "KERNAL ROM at $E000");
            Assert.That(c64.IoMode, Is.EqualTo(C64IoMode.Io), "I/O at $D000");
        }

        /// <summary>The reset vector ($FFFC/$FFFD) reads from the KERNAL.</summary>
        [Test]
        public void ResetVector_FromKernal()
        {
            C64Machine c64 = BuildMachine();
            Assert.That(c64.Peek(0xFFFC), Is.EqualTo(0x00));
            Assert.That(c64.Peek(0xFFFD), Is.EqualTo(0xE0));
        }

        // ── CHAREN: character ROM ($33) ──

        /// <summary>$33 (CHAREN low, LORAM+HIRAM high) maps the character ROM at $D000.</summary>
        [Test]
        public void Port33_ShowsCharGen()
        {
            C64Machine c64 = BuildMachine();
            SetPort(c64, 0x33);
            Assert.That(c64.IoMode, Is.EqualTo(C64IoMode.CharGen));
            Assert.That(c64.Peek(0xD000), Is.EqualTo(CharGenMarker), "character ROM at $D000");
            // BASIC + KERNAL still mapped at $33.
            Assert.That(c64.Peek(0xA000), Is.EqualTo(BasicMarker));
            Assert.That(c64.Peek(0xE000), Is.EqualTo(KernalMarker));
        }

        // ── All RAM ($30) ──

        /// <summary>$30 banks out every ROM and the I/O — all regions are RAM.</summary>
        [Test]
        public void Port30_AllRam()
        {
            C64Machine c64 = BuildMachine();

            // Writes fall through the ROM overlays to the underlying RAM.
            c64.Poke(0xA000, 0x5A);
            c64.Poke(0xE000, 0x6B);

            SetPort(c64, 0x30);
            Assert.That(c64.IoMode, Is.EqualTo(C64IoMode.Ram));
            Assert.That(c64.Peek(0xA000), Is.EqualTo(0x5A), "RAM at $A000");
            Assert.That(c64.Peek(0xE000), Is.EqualTo(0x6B), "RAM at $E000");

            // RAM under the I/O window is read/writable in this mode.
            c64.Poke(0xD000, 0x7C);
            Assert.That(c64.Peek(0xD000), Is.EqualTo(0x7C), "RAM under $D000");
        }

        /// <summary>
        /// A write to $D000-$DFFF while the I/O is shown reaches the chip and leaves the RAM below alone:
        /// the PLA does not select the DRAM then ("The C64 PLA Dissected", product terms for #CASRAM).
        /// </summary>
        /// <param name="address">An address of a chip, of the colour RAM or of the expansion pages.</param>
        [TestCase(0xD000)]
        [TestCase(0xD805)]
        [TestCase(0xDE00)]
        public void Port37_WriteToIo_LeavesTheRamBelowAlone(int address)
        {
            C64Machine c64 = BuildMachine();
            SetPort(c64, 0x34);
            c64.Poke((uint)address, 0x7C);
            SetPort(c64, 0x37);
            c64.Poke((uint)address, 0x15);
            SetPort(c64, 0x34);
            Assert.That(c64.Peek((uint)address), Is.EqualTo(0x7C));
        }

        /// <summary>A write while the character ROM is shown does reach the RAM: that ROM is selected for reads only.</summary>
        [Test]
        public void Port33_WriteToCharacterRom_ReachesTheRamBelow()
        {
            C64Machine c64 = BuildMachine();
            SetPort(c64, 0x33);
            c64.Poke(0xD000, 0x7C);
            SetPort(c64, 0x34);
            Assert.That(c64.Peek(0xD000), Is.EqualTo(0x7C));
        }

        /// <summary>
        /// The CPU keeps a value written to $00 or $01 to itself, so the RAM there takes the byte the VIC
        /// read in the same cycle. Only the VIC can show it: the text screen is moved to $0000 to see it.
        /// Every address the VIC reads outside the picture (refresh, sprite pointers, idle) holds $15,
        /// the screen code of U.
        /// </summary>
        [Test]
        public void WriteToThePort_PutsTheByteTheVicReadInRam()
        {
            C64Machine c64 = BuildMachine();
            c64.Cpu.ExecuteOne();            // the reset at power-on
            for (uint address = 0x3F00; address <= 0x3FFF; address++)
            {
                c64.Poke(address, 0x15);
            }
            for (uint address = 0x03F8; address <= 0x03FF; address++)
            {
                c64.Poke(address, 0x15);
            }
            c64.Poke(0xD018, 0x04);          // text screen at $0000
            c64.Poke(0x0400, 0x85);          // STA $01, then STA $00
            c64.Poke(0x0401, 0x01);
            c64.Poke(0x0402, 0x85);
            c64.Poke(0x0403, 0x00);
            Assert.That(c64.ReadScreenText()[0].Substring(0, 2), Is.Not.EqualTo("UU"), "before the writes");
            c64.Cpu.Registers.State.A = 0x37;
            c64.Cpu.Registers.State.PC = 0x0400;
            c64.Cpu.ExecuteOne();
            c64.Cpu.ExecuteOne();
            Assert.That(c64.ReadScreenText()[0].Substring(0, 2), Is.EqualTo("UU"));
        }

        /// <summary>
        /// The memory holds the pattern read out of a real C64C (board 250469 R4) when the power comes on:
        /// 00 00 FF FF FF FF 00 00, over and over, inverted in $4000-$7FFF and $C000-$FFFF. Tape loaders refuse to run when a page holds one value.
        /// </summary>
        /// <param name="start">The first address of a group of eight.</param>
        /// <param name="inverted">Whether the pattern is the other way round there.</param>
        [TestCase(0x1000, false)]
        [TestCase(0x3FF8, false)]
        [TestCase(0x4000, true)]
        [TestCase(0x9FF8, false)]
        [TestCase(0xA000, false)]
        [TestCase(0xD000, true)]
        [TestCase(0xF378, true)]
        public void PowerOn_MemoryHoldsThePattern(int start, bool inverted)
        {
            byte[] expected = { 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x00, 0x00 };
            C64Machine c64 = BuildMachine();
            SetPort(c64, 0x34);
            for (int i = 0; i < expected.Length; i++)
            {
                byte value = inverted ? (byte)~expected[i] : expected[i];
                Assert.That(c64.Peek((uint)(start + i)), Is.EqualTo(value), "address " + (start + i).ToString("X4"));
            }
        }

        /// <summary>A reset keeps what is in the memory.</summary>
        [Test]
        public void Reset_KeepsTheMemory()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0x4000, 0x12);
            c64.Reset();
            Assert.That(c64.Peek(0x4000), Is.EqualTo(0x12));
        }

        // ── Plain RAM region ──

        /// <summary>The general RAM area round-trips reads and writes.</summary>
        [Test]
        public void Ram_RoundTrips()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0x4000, 0x12);
            c64.Poke(0xC000, 0x34); // $C000-$CFFF is always RAM
            Assert.That(c64.Peek(0x4000), Is.EqualTo(0x12));
            Assert.That(c64.Peek(0xC000), Is.EqualTo(0x34));
        }

        // ── I/O chip + colour-RAM addressing ──

        /// <summary>A VIC-II register write/read round-trips through the I/O window.</summary>
        [Test]
        public void Io_VicRegister_RoundTrips()
        {
            C64Machine c64 = BuildMachine(); // default $37 ⇒ I/O mapped
            c64.Poke(0xD020, 0x06);          // border colour
            Assert.That(c64.Peek(0xD020) & 0x0F, Is.EqualTo(0x06));
        }

        /// <summary>
        /// Colour RAM at $D800 has only the low nibble. The high one is what the VIC-II left on the data
        /// bus, as at any address where nothing answers.
        /// </summary>
        [Test]
        public void Io_ColorRam_LowNibble()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0xD800, 0x0A);
            Assert.That(c64.Peek(0xD800) & 0x0F, Is.EqualTo(0x0A), "colour stored");
            Vic2Base vic = (Vic2Base)((IGraphicsMachine)c64).Display;
            c64.Poke(0x0400, 0xEA);     // NOPs, to let the VIC-II read until its byte is not $Fx
            int steps = 0;
            do
            {
                c64.Cpu.Registers.State.PC = 0x0400;
                c64.Cpu.ExecuteOne();
                steps++;
            }
            while ((vic.FirstHalfByte() & 0xF0) == 0xF0 && steps < 20000);
            Assert.That(steps, Is.LessThan(20000), "the VIC-II read a byte other than $Fx");
            Assert.That(c64.Peek(0xD800) & 0xF0, Is.EqualTo(vic.FirstHalfByte() & 0xF0), "high nibble open");
        }

        /// <summary>A debugger read of $DC0D leaves the interrupt flags alone; a real read clears them.</summary>
        [Test]
        public void Io_DebuggerReadOfTheInterruptRegister_ClearsNothing()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0xDC0D, 0x7F);      // no interrupts, the flags still show
            c64.Poke(0xDC04, 0x02);
            c64.Poke(0xDC05, 0x00);
            c64.Poke(0xDC0E, 0x09);      // timer A, one shot
            c64.Poke(0x0400, 0xEA);      // NOPs, to let the clock run
            for (int i = 0; i < 20; i++)
            {
                c64.Cpu.Registers.State.PC = 0x0400;
                c64.Cpu.ExecuteOne();
            }
            byte first = c64.Cpu.ReadByteForDebugger(0xDC0D);
            Assert.That(first & 0x01, Is.EqualTo(0x01), "timer A ran out");
            Assert.That(c64.Cpu.ReadByteForDebugger(0xDC0D), Is.EqualTo(first));
            Assert.That(c64.Peek(0xDC0D) & 0x01, Is.EqualTo(0x01), "still there for the program");
            Assert.That(c64.Peek(0xDC0D) & 0x01, Is.EqualTo(0), "and gone after its read");
        }

        /// <summary>A SID register write/read round-trips through the I/O window.</summary>
        [Test]
        public void Io_SidRegister_RoundTrips()
        {
            C64Machine c64 = BuildMachine();
            c64.Poke(0xD400, 0x7E); // voice 1 freq low
            Assert.That(c64.Peek(0xD400), Is.EqualTo(0x7E));
        }

        // ── Boot smoke: the machine constructs, resets and runs without throwing ──

        /// <summary>The machine runs (with placeholder ROMs) without throwing.</summary>
        [Test]
        public void Machine_RunsWithoutThrowing()
        {
            C64Machine c64 = BuildMachine();
            Assert.That(() => c64.Run(1000), Throws.Nothing);
        }
    }
}
