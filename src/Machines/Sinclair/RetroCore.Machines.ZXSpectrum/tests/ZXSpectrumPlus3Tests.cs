//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Controllers;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines;
using RetroCore.Machines.ZXSpectrum.Joystick;
using RetroCore.Machines.ZXSpectrum.Rom;
using RetroCore.Machines.ZXSpectrum.Snapshot;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The ZX Spectrum +2A and +3 (Amstrad): four ROMs, the second paging port <c>$1FFD</c>, the gate array with its
    /// own rules for holding the processor, and the printer port.
    /// </summary>
    /// <remarks>
    /// Sources of the expected values: "ZX Spectrum +3" manual (Amstrad), chapter 8, parts 23 and 24; "Spectrum +3
    /// Service Manual" (Amstrad); comp.sys.sinclair FAQ, "128K ZX Spectrum Reference", section "ZX Spectrum +2A / +3".
    /// The tests that need the four ROM files are left out cleanly when the files are not there.
    /// </remarks>
    [TestFixture]
    public sealed class ZXSpectrumPlus3Tests
    {
        private const string NoRoms =
            "+2A/+3 ROMs (plus3-40-0.rom to plus3-40-3.rom, or plus3-41-0.rom to plus3-41-3.rom) not present in ROOT/Machines/ZXSpectrum/ROMs.";

        /// <summary>
        /// The machines of the list: 128 KB, the sound chip, the clock of the service manual, PDF page 2 ("Z80A running
        /// at 3.54690 MHz"), and the disk drive on the +3 alone.
        /// </summary>
        [Test]
        public void TheMachinesOfTheList_AreAPlus2AAndAPlus3()
        {
            ZXSpectrumMachine a = new ZXSpectrumPlus2AMachine();
            ZXSpectrumMachine three = new ZXSpectrumPlus3Machine();

            Assert.That(a.Config.Variant, Is.EqualTo(ZXSpectrumVariant.SpectrumPlus2A));
            Assert.That(three.Config.Variant, Is.EqualTo(ZXSpectrumVariant.SpectrumPlus3));
            Assert.That(a.Config.HasDiskDrive, Is.False);
            Assert.That(three.Config.HasDiskDrive, Is.True);
            ZXSpectrumMachine[] both = { a, three };
            for (int i = 0; i < both.Length; i++)
            {
                ZXSpectrumMachine m = both[i];
                Assert.That(m.Config.RamSizeKB, Is.EqualTo(128));
                Assert.That(m.Config.HasAy, Is.True);
                Assert.That(m.Config.HasPlus3Paging, Is.True);
                Assert.That(m.Config.HasResetButton, Is.True);
                Assert.That(m.Cpu.ClockSpeed, Is.EqualTo(3_546_900));
                Assert.That(m.CpuClockHz, Is.EqualTo(3_546_900));
                Assert.That(m.Mixer.ChipCount, Is.EqualTo(2), "beeper and sound chip");
                Assert.That(m.JoystickDevice.Interface, Is.EqualTo(ZXSpectrumJoystickInterface.Sinclair), "the two sockets in the case");
                Assert.That(m.ControllerPorts.Ports, Has.Count.EqualTo(2));
            }
        }

        /// <summary>
        /// One scheduler tick is one T-state of the processor, and the gate array asks for an interrupt every 70908
        /// T-states, as the 128 ("The +2A/+3 share the same timing information ... as the 128K/+2 machines").
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [TestCase("+2a")]
        [TestCase("+3")]
        public void TheChipsRunFromTheScheduler_AndAFrameIs70908TStates(string model)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            m.Bus.WriteMemory(0x9000, 0x18);   // JR to itself
            m.Bus.WriteMemory(0x9001, 0xFE);
            m.Z80.Registers.PC = 0x9000;

            List<long> interrupts = new List<long>();
            m.Ula.OnInterruptRaised += () => interrupts.Add(m.DeviceScheduler!.CurrentTick);
            long cycles0 = m.Cpu.TotalCycles;
            long ticks0 = m.DeviceScheduler!.CurrentTick;
            while (m.Cpu.TotalCycles - cycles0 < 3_546_900) m.Run(1000);

            Assert.That(m.DeviceScheduler.CurrentTick - ticks0, Is.EqualTo(m.Cpu.TotalCycles - cycles0), "ticks and T-states");
            Assert.That(interrupts, Has.Count.EqualTo(50).Or.Count.EqualTo(51), "3546900 / 70908 is 50.02 frames a second");
            for (int i = 1; i < interrupts.Count; i++)
            {
                Assert.That(interrupts[i] - interrupts[i - 1], Is.EqualTo(228 * 311), "frame " + i);
            }
        }

        /// <summary>
        /// Port <c>$7FFD</c> switches the memory at <c>$C000</c> as on the 128, with bank 5 at <c>$4000</c> and bank 2
        /// at <c>$8000</c> ("ZX Spectrum +3" manual, chapter 8, part 24).
        /// </summary>
        [Test]
        public void Port7FFD_SwitchesTheBankAtC000()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            MarkTheBanks(m);

            for (byte bank = 0; bank < 8; bank++)
            {
                m.Bus.WriteIO(0x7FFD, bank);
                Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0xA0 + bank), "bank " + bank);
            }
            Assert.That(m.Bus.ReadMemory(0x4000), Is.EqualTo(0xA5), "bank 5 is also at $4000");
            Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(0xA2), "bank 2 is also at $8000");
        }

        /// <summary>
        /// With bit 0 of port <c>$1FFD</c> set the whole address space is RAM, in one of four maps picked by bits 2
        /// and 1: banks 0, 1, 2, 3; 4, 5, 6, 7; 4, 5, 6, 3; and 4, 7, 6, 3 ("ZX Spectrum +3" manual, chapter 8,
        /// part 24).
        /// </summary>
        /// <param name="port1FFD">
        /// The value written to the port.
        /// </param>
        /// <param name="banks">
        /// The banks expected at <c>$0000</c>, <c>$4000</c>, <c>$8000</c> and <c>$C000</c>.
        /// </param>
        [TestCase((byte)0x01, new[] { 0, 1, 2, 3 })]
        [TestCase((byte)0x03, new[] { 4, 5, 6, 7 })]
        [TestCase((byte)0x05, new[] { 4, 5, 6, 3 })]
        [TestCase((byte)0x07, new[] { 4, 7, 6, 3 })]
        public void Port1FFD_Bit0_GivesAMapOfRamOnly(byte port1FFD, int[] banks)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+2a");
            MarkTheBanks(m);

            m.Bus.WriteIO(0x7FFD, 0x06);   // a bank at $C000 that no map of RAM only has there
            m.Bus.WriteIO(0x1FFD, port1FFD);
            for (int quarter = 0; quarter < 4; quarter++)
            {
                uint address = (uint)(quarter * 0x4000);
                Assert.That(m.Bus.ReadMemory(address), Is.EqualTo(0xA0 + banks[quarter]), "the bank at $" + address.ToString("X4"));
                Assert.That(SpectrumSnapshot.RamOnlyBank(port1FFD, quarter), Is.EqualTo(banks[quarter]));
            }
            for (int n = 0; n < 4; n++) Assert.That(RomIsIn(m, "ROM" + n), Is.False, "no ROM in a map of RAM only");

            // The memory at $0000 can be written now.
            m.Bus.WriteMemory(0x0001, 0x5A);
            Assert.That(m.Bus.ReadMemory(0x0001), Is.EqualTo(0x5A));

            // Back to the usual map: the bank $7FFD picked is at $C000 again.
            m.Bus.WriteIO(0x1FFD, 0x00);
            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0xA6));
            Assert.That(m.Bus.ReadMemory(0x4000), Is.EqualTo(0xA5));
            Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(0xA2));
        }

        /// <summary>
        /// The ROM number is bit 2 of port <c>$1FFD</c> (high) and bit 4 of port <c>$7FFD</c> (low): ROM 0 the editor,
        /// 1 the syntax checker, 2 +3DOS, 3 48 BASIC ("ZX Spectrum +3" manual, chapter 8, part 24). Bit 1 of
        /// <c>$1FFD</c> does nothing while bit 0 is clear.
        /// </summary>
        /// <param name="port1FFD">
        /// The value written to port <c>$1FFD</c>.
        /// </param>
        /// <param name="port7FFD">
        /// The value written to port <c>$7FFD</c>.
        /// </param>
        /// <param name="rom">
        /// The ROM expected at <c>$0000</c>.
        /// </param>
        [TestCase((byte)0x00, (byte)0x00, 0)]
        [TestCase((byte)0x00, (byte)0x10, 1)]
        [TestCase((byte)0x04, (byte)0x00, 2)]
        [TestCase((byte)0x04, (byte)0x10, 3)]
        [TestCase((byte)0x02, (byte)0x10, 1)]
        [TestCase((byte)0x06, (byte)0x00, 2)]
        public void TheRomNumber_ComesFromBothPorts(byte port1FFD, byte port7FFD, int rom)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");

            m.Bus.WriteIO(0x1FFD, port1FFD);
            m.Bus.WriteIO(0x7FFD, port7FFD);

            for (int n = 0; n < 4; n++)
            {
                Assert.That(RomIsIn(m, "ROM" + n), Is.EqualTo(n == rom), "ROM " + n);
            }
        }

        /// <summary>
        /// A write to an address of the ROM is lost: it does not reach the RAM bank that a map of RAM only would show
        /// at that address.
        /// </summary>
        [Test]
        public void AWriteToTheRom_ChangesNoRam()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            MarkTheBanks(m);
            byte rom = m.Bus.ReadMemory(0x0000);

            m.Bus.WriteMemory(0x0000, 0x77);

            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo(rom), "the ROM is as it was");
            m.Bus.WriteIO(0x1FFD, 0x01);
            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo(0xA0), "bank 0 under it is as it was");
            m.Bus.WriteIO(0x1FFD, 0x03);
            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo(0xA4), "bank 4 too");
        }

        /// <summary>
        /// Bit 5 of port <c>$7FFD</c>: "once this bit has been set, no further paging operations will work" ("ZX
        /// Spectrum +3" manual, chapter 8, part 24). Neither port changes the memory map after it, until a reset.
        /// </summary>
        [Test]
        public void TheLock_StopsBothPagingPorts_UntilAReset()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            MarkTheBanks(m);

            m.Bus.WriteIO(0x1FFD, 0x04);
            m.Bus.WriteIO(0x7FFD, 0x30);   // ROM 3, bank 0, locked
            m.Bus.WriteIO(0x7FFD, 0x03);
            m.Bus.WriteIO(0x1FFD, 0x01);

            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0xA0), "bank 0 stays at $C000");
            Assert.That(RomIsIn(m, "ROM3"), Is.True, "ROM 3 stays");

            m.Reset();
            Assert.That(RomIsIn(m, "ROM0"), Is.True, "ROM 0 after a reset");
            m.Bus.WriteIO(0x1FFD, 0x01);
            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo(0xA0), "the maps of RAM only work again");
        }

        /// <summary>
        /// The port addresses: <c>$7FFD</c> answers with "bit 1 reset, bit 14 set and bit 15 reset", <c>$1FFD</c> with
        /// "bit 1 reset, bit 12 set and bits 13, 14 and 15 reset" (comp.sys.sinclair FAQ, "128K ZX Spectrum
        /// Reference", section "ZX Spectrum +2A / +3").
        /// </summary>
        [Test]
        public void ThePagingPorts_AnswerAtTheAddressesTheFaqGives()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+2a");
            MarkTheBanks(m);

            m.Bus.WriteIO(0x1001, 0x01);   // bit 12 alone: port $1FFD
            Assert.That(m.Bus.ReadMemory(0x0000), Is.EqualTo(0xA0), "$1001 is port $1FFD");
            m.Bus.WriteIO(0x1FFD, 0x00);

            m.Bus.WriteIO(0x3FFD, 0x01);   // bit 13 set: not port $1FFD
            Assert.That(RomIsIn(m, "ROM0"), Is.True, "$3FFD is not port $1FFD");
            m.Bus.WriteIO(0x1FFF, 0x01);   // bit 1 set: not port $1FFD
            Assert.That(RomIsIn(m, "ROM0"), Is.True, "$1FFF is not port $1FFD");

            m.Bus.WriteIO(0x4001, 0x03);   // bit 14 alone: port $7FFD
            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo(0xA3), "$4001 is port $7FFD");
        }

        /// <summary>
        /// Both paging ports are write only, and "reading from a non-existing port (eg 0xff) will always return 255,
        /// and not give any screen/attribute bytes as it does on the 48K/128K/+2" (the FAQ section named above). Read
        /// in every T-state of a picture line, with a picture memory full of $55.
        /// </summary>
        [Test]
        public void APortWithNothingToRead_Gives255()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            for (uint address = 0x4000; address < 0x5B00; address++) m.Bus.WriteMemory(address, 0x55);

            int frame = m.Ula.TStatesPerFrame;
            int ahead = (14364 + (100 * 228) - m.Ula.FrameTState + frame) % frame;
            m.DeviceScheduler!.ProcessTicks(ahead);
            for (int t = 0; t < 228; t++)
            {
                Assert.That(m.Bus.ReadIO(0x00FF), Is.EqualTo(0xFF), "port $FF");
                Assert.That(m.Bus.ReadIO(0x7FFD), Is.EqualTo(0xFF), "port $7FFD");
                Assert.That(m.Bus.ReadIO(0x1FFD), Is.EqualTo(0xFF), "port $1FFD");
                m.DeviceScheduler.ProcessTicks(1);
            }
        }

        /// <summary>
        /// The printer port with no printer: "If the printer is off line or non-existent, then this bit will be 1"
        /// (bit 0 of a read of <c>$0FFD</c>, "ZX Spectrum +3" manual, chapter 8, part 23).
        /// </summary>
        [Test]
        public void ThePrinterPort_SaysBusy_WithNoPrinter()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+2a");

            m.Bus.WriteIO(0x0FFD, 0x41);
            Assert.That(m.Bus.ReadIO(0x0FFD) & 0x01, Is.EqualTo(0x01));
        }

        /// <summary>
        /// Bit 6 of port <c>$FE</c> "always returns 0 if there is no signal", whatever was written to bit 4 (the FAQ
        /// section named above).
        /// </summary>
        [Test]
        public void Bit6OfPortFE_Is0WithNoTape()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");

            m.Bus.WriteIO(0x00FE, 0x10);
            Assert.That(m.Bus.ReadIO(0x00FE) & 0x40, Is.Zero);
            m.Bus.WriteIO(0x00FE, 0x00);
            Assert.That(m.Bus.ReadIO(0x00FE) & 0x40, Is.Zero);
        }

        /// <summary>
        /// The gate array holds the processor for the banks 4 to 7 and not for the banks 0 to 3 ("Unlike the base 128K
        /// machine, RAM banks 4, 5, 6 and 7 are contended"), by the T-states of the table: a NOP whose fetch starts at
        /// T-state 14365 of the frame waits 1 T-state, at 14366 none, at 14367 seven.
        /// </summary>
        /// <param name="bank">
        /// The bank at <c>$C000</c>, where the NOP is.
        /// </param>
        /// <param name="start">
        /// T-state of the frame at which the instruction starts.
        /// </param>
        /// <param name="tStates">
        /// T-states the NOP must take: its own 4 and the wait.
        /// </param>
        [TestCase(4, 14365, 5)]
        [TestCase(4, 14366, 4)]
        [TestCase(4, 14367, 11)]
        [TestCase(5, 14368, 10)]
        [TestCase(6, 14372, 6)]
        [TestCase(7, 14373, 5)]
        [TestCase(7, 14374, 4)]
        [TestCase(7, 14593, 5)]
        [TestCase(7, 14364, 4)]
        [TestCase(7, 14495, 4)]
        [TestCase(0, 14367, 4)]
        [TestCase(1, 14367, 4)]
        [TestCase(2, 14367, 4)]
        [TestCase(3, 14367, 4)]
        public void TheGateArray_HoldsTheProcessor_ForBanks4To7(int bank, int start, int tStates)
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            m.Bus.WriteIO(0x7FFD, (byte)bank);
            m.Bus.WriteMemory(0xC000, 0x00);   // NOP
            m.Z80.Registers.PC = 0xC000;
            MoveTo(m, start);

            long before = m.Z80.TotalCycles;
            m.Run(1);

            Assert.That(m.Z80.TotalCycles - before, Is.EqualTo(tStates));
            Assert.That(m.Ula.FrameTState, Is.EqualTo(start + tStates), "the chips went as far as the processor");
        }

        /// <summary>
        /// Only the start of a memory cycle is held: "on the +2A/+3, these entries are combined into just one. This
        /// means that, for example, JR becomes pc:4,pc+1:8". A JR in bank 4 that starts at 14367 waits 7 at its fetch
        /// (to 14378), and its second cycle starts at 14378, place 5 of the pattern, and waits 4: 12 + 7 + 4.
        /// </summary>
        [Test]
        public void TheGateArray_HoldsAJrTwice_NotAtEachTState()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            m.Bus.WriteIO(0x7FFD, 0x04);
            m.Bus.WriteMemory(0xC000, 0x18);   // JR +0
            m.Bus.WriteMemory(0xC001, 0x00);
            m.Z80.Registers.PC = 0xC000;
            MoveTo(m, 14367);

            long before = m.Z80.TotalCycles;
            m.Run(1);

            Assert.That(m.Z80.TotalCycles - before, Is.EqualTo(12 + 7 + 4));
        }

        /// <summary>
        /// No port cycle is held: "Port 0xfe is not" contended. An IN A,($FE) in memory that is not held, at a T-state
        /// where the ULA of the 128 would hold it, takes its 11 T-states.
        /// </summary>
        [Test]
        public void TheGateArray_HoldsNoPortCycle()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");
            m.Bus.WriteMemory(0x8000, 0xDB);   // IN A,($FE)
            m.Bus.WriteMemory(0x8001, 0xFE);
            m.Z80.Registers.PC = 0x8000;
            m.Z80.Registers.AF = 0x4000;       // A is the high byte of the port address: $40FE
            MoveTo(m, 14365);

            long before = m.Z80.TotalCycles;
            m.Run(1);

            Assert.That(m.Z80.TotalCycles - before, Is.EqualTo(11));
        }

        /// <summary>
        /// In a map of RAM only the hold follows the bank, wherever it is: with the map 4, 5, 6, 7 a NOP at
        /// <c>$0000</c> (bank 4) is held, and with the map 0, 1, 2, 3 a NOP at <c>$4000</c> (bank 1) is not.
        /// </summary>
        [Test]
        public void TheHold_FollowsTheBank_InAMapOfRamOnly()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine("+3");

            m.Bus.WriteIO(0x1FFD, 0x03);
            m.Bus.WriteMemory(0x0000, 0x00);
            m.Z80.Registers.PC = 0x0000;
            MoveTo(m, 14367);
            long before = m.Z80.TotalCycles;
            m.Run(1);
            Assert.That(m.Z80.TotalCycles - before, Is.EqualTo(11), "bank 4 at $0000");

            m.Bus.WriteIO(0x1FFD, 0x01);
            m.Bus.WriteMemory(0x4000, 0x00);
            m.Z80.Registers.PC = 0x4000;
            MoveTo(m, 14367 + 228);
            before = m.Z80.TotalCycles;
            m.Run(1);
            Assert.That(m.Z80.TotalCycles - before, Is.EqualTo(4), "bank 1 at $4000");
        }

        /// <summary>
        /// The joystick setting has the sockets as its default on both machines.
        /// </summary>
        [Test]
        public void TheJoystickSetting_StartsWithTheSockets()
        {
            Assert.That(JoystickDefault(typeof(ZXSpectrumPlus2AMachine)), Is.EqualTo("sinclair"));
            Assert.That(JoystickDefault(typeof(ZXSpectrumPlus3Machine)), Is.EqualTo("sinclair"));
        }

        /// <summary>
        /// Both machines start in their menu, with the four lines of the manual (chapter 2): Loader, +3 BASIC,
        /// Calculator and 48 BASIC.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [TestCase("+2a")]
        [TestCase("+3")]
        [Timeout(180_000)]
        public void WithItsRoms_TheMachineStartsInItsMenu(string model)
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            string screen = RunToTheMenu(m);
            TestContext.Out.WriteLine(screen);

            Assert.That(screen, Does.Contain("Loader"));
            Assert.That(screen, Does.Contain("+3 BASIC"));
            Assert.That(screen, Does.Contain("Calculator"));
            Assert.That(screen, Does.Contain("48 BASIC"));
        }

        /// <summary>
        /// "48 BASIC" of the menu gives the 48 BASIC of ROM 3, whose line on the screen is "© 1982 Amstrad", and the
        /// paging is then locked: a write to either paging port changes nothing. The values the ROM leaves in the two
        /// ports are the ones a saved game of a 48K gets when it is loaded into this machine.
        /// </summary>
        /// <param name="model">
        /// The machine.
        /// </param>
        [TestCase("+2a")]
        [TestCase("+3")]
        [Timeout(180_000)]
        public void WithItsRoms_48BasicOfTheMenu_LeavesThePagingPortsAt(string model)
        {
            if (!ZXSpectrumRoms.HasPlus3Roms) Assert.Ignore(NoRoms);

            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            RunToTheMenu(m);

            // The fourth line of the menu: cursor down is CAPS SHIFT and 6.
            for (int i = 0; i < 3; i++) ZXTestKeys.CapsKey(m, HostKey.D6);
            ZXTestKeys.Key(m, HostKey.Return, sym: false);
            for (int i = 0; i < 12; i++) m.Run(250_000);

            string screen = string.Join("\n", m.ReadScreenText());
            SpectrumSnapshot state = m.CaptureState();
            TestContext.Out.WriteLine("port $7FFD = $" + state.Port7FFD.ToString("X2") + ", port $1FFD = $" + state.Port1FFD.ToString("X2") + "\n" + screen);
            Assert.That(screen, Does.Contain("1982 Amstrad"));
            Assert.That(state.Port7FFD, Is.EqualTo(0x30), "ROM bit set, locked");
            Assert.That(state.Port1FFD & 0x07, Is.EqualTo(0x04), "ROM 3, the usual memory map");

            byte before = m.Bus.ReadMemory(0xC000);
            m.Bus.WriteMemory(0xC000, (byte)(before ^ 0xFF));
            m.Bus.WriteIO(0x7FFD, 0x01);
            m.Bus.WriteIO(0x1FFD, 0x01);
            Assert.That(m.Bus.ReadMemory(0xC000), Is.EqualTo((byte)(before ^ 0xFF)), "the paging is locked in 48 BASIC");
            Assert.That(RomIsIn(m, "ROM3"), Is.True);
            m.Bus.WriteMemory(0xC000, before);
        }

        // Says whether a ROM overlay of the bus ("ROM0" to "ROM3") is switched in.
        private static bool RomIsIn(ZXSpectrumMachine m, string name)
        {
            return ((RetroCore.SystemBus.SystemBus)m.Bus).IsOverlayEnabled(name);
        }

        // Writes $A0 plus its number at the start of every bank, through port $7FFD.
        private static void MarkTheBanks(ZXSpectrumMachine m)
        {
            for (byte bank = 0; bank < 8; bank++)
            {
                m.Bus.WriteIO(0x7FFD, bank);
                m.Bus.WriteMemory(0xC000, (byte)(0xA0 + bank));
            }
            m.Bus.WriteIO(0x7FFD, 0x00);
        }

        // Moves the chips, and not the processor, forward to a T-state of the frame.
        private static void MoveTo(ZXSpectrumMachine m, int frameTState)
        {
            int frame = m.Ula.TStatesPerFrame;
            int ahead = (frameTState - m.Ula.FrameTState + frame) % frame;
            m.DeviceScheduler!.ProcessTicks(ahead);
            Assert.That(m.Ula.FrameTState, Is.EqualTo(frameTState), "the gate array stands where the instruction starts");
        }

        // The setting "joystick" as the host reads it for a machine class.
        private static string JoystickDefault(System.Type machine)
        {
            IReadOnlyList<MachineOptionAttribute> options = MachineOptionParser.GetOptionAttributes(machine);
            string? found = null;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name != "joystick") continue;
                Assert.That(found, Is.Null, "the setting is listed once");
                found = options[i].Default;
            }
            Assert.That(found, Is.Not.Null, "the machine has the setting");
            return found!;
        }

        // Runs from power-on until the menu is drawn, and gives the screen as text.
        private static string RunToTheMenu(ZXSpectrumMachine m)
        {
            m.Reset();
            for (int i = 0; i < 40; i++) m.Run(250_000);
            return string.Join("\n", m.ReadScreenText());
        }
    }
}
