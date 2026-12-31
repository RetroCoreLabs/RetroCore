//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// On the Apple II a read of the I/O page works a switch. A look from the debugger's memory window
    /// must work none of them, or opening the window at $C000 changes the picture, the memory map and
    /// the disk.
    /// </summary>
    [TestFixture]
    public class AppleIIPeekTests
    {
        /// <summary>
        /// A card that counts the reads and the looks it gets.
        /// </summary>
        private sealed class CountingCard : IAppleIICard
        {
            public int Reads;

            public string Name => "counting card";
            public byte[]? SlotRom { get; } = new byte[256];
            public byte[]? ExpansionRom { get; } = new byte[2048];
            public byte ReadIo(byte reg, byte openBus) { Reads++; return 0xAA; }
            public byte PeekIo(byte reg) => 0x55;
            public void WriteIo(byte reg, byte value) { }
            public void Reset() { }
        }

        private static byte Look(AppleIIMachine machine, uint address) => machine.Cpu.ReadByteForDebugger(address);

        /// <summary>
        /// Looking at the whole I/O page, twice, leaves every video and memory switch, the keyboard
        /// strobe, the paddle timers and the card as they were.
        /// </summary>
        /// <param name="disassembly">
        /// True for the disassembly window, false for the memory and watch windows, which both read
        /// through <see cref="CpuBase.ReadByteForDebugger"/>.
        /// </param>
        [TestCase(false)]
        [TestCase(true)]
        public void LookingAtTheWholeIoPage_WorksNoSwitch(bool disassembly)
        {
            AppleIIeMachine machine = new AppleIIeMachine();
            CountingCard card = new CountingCard();
            machine.InstallCard(5, card);
            machine.Keyboard.SetKeyboardInput((byte)'A');
            AppleIISoftSwitches switches = machine.SoftSwitches;
            machine.Bus.ReadMemory(0xC050);              // graphics
            machine.Bus.ReadMemory(0xC054);              // page 1
            machine.Bus.ReadMemory(0xC082);              // language card: no writing
            machine.Bus.ReadMemory(0xC083);              // language card: read RAM, first read of the pair

            for (int pass = 0; pass < 2; pass++)
            {
                for (uint address = 0xC000; address <= 0xC0FF; address++)
                {
                    if (disassembly) DisassemblyWindow.Build(machine.Cpu, address, 2, 2, 0);
                    else Look(machine, address);
                }
            }

            Assert.Multiple(() =>
            {
                Assert.That(switches.TextMode, Is.False, "text switch");
                Assert.That(switches.MixedMode, Is.False, "mixed switch");
                Assert.That(switches.Page2, Is.False, "page switch");
                Assert.That(switches.HiRes, Is.False, "hi-res switch");
                Assert.That(switches.An2, Is.False, "annunciator 2");
                Assert.That(switches.An3, Is.False, "annunciator 3");
                Assert.That(switches.LcReadRam, Is.True, "language card reads RAM");
                Assert.That(switches.LcWriteRam, Is.False, "one read of the pair does not open the RAM for writing");
                Assert.That(switches.PaddleTimer.IsRunning(0), Is.False, "paddle timer");
                Assert.That(machine.Keyboard.KeyboardRegister, Is.EqualTo((byte)('A' | 0x80)), "the key still waits");
                Assert.That(card.Reads, Is.Zero, "the card was not read");
            });
            Assert.That(Look(machine, 0xC000), Is.EqualTo((byte)('A' | 0x80)), "a look shows the key");
            Assert.That(Look(machine, 0xC0D0), Is.EqualTo(0x55), "a look asks the card for its look");
        }

        /// <summary>
        /// Which card's ROM answers at $C800-$CFFF changes when the processor reads a $Cn00 page or
        /// $CFFF, and not when the debugger looks there.
        /// </summary>
        [Test]
        public void LookingAtTheSlotRoms_LeavesTheExpansionRomWithItsCard()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            CountingCard card = new CountingCard();
            card.ExpansionRom![0] = 0x77;
            machine.InstallCard(5, card);
            machine.InstallCard(4, new CountingCard());
            machine.Bus.ReadMemory(0xC500);

            Look(machine, 0xC400);
            Assert.That(machine.Bus.ReadMemory(0xC800), Is.EqualTo(0x77), "after a look at another card's ROM");
            Look(machine, 0xCFFF);
            Assert.That(machine.Bus.ReadMemory(0xC800), Is.EqualTo(0x77), "after a look at $CFFF");
        }
    }
}
