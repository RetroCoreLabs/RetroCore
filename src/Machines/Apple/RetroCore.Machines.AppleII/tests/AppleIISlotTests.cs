//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Tests for the Apple II peripheral-slot bus: device I/O ($C0n0), per-slot
    /// ROM ($Cn00), and the shared expansion-ROM window ($C800-$CFFF), routed
    /// through the soft switches + memory map to an installed card.
    /// </summary>
    [TestFixture]
    public class AppleIISlotTests
    {
        // A test card: slot ROM filled with a marker, distinct expansion ROM,
        // and device-I/O registers that echo the register index.
        private sealed class FakeCard : IAppleIICard
        {
            public int ResetCount;
            public byte LastWriteReg = 0xFF;
            public byte LastWriteValue;

            public string Name => "Fake Card";
            public byte[]? SlotRom { get; }
            public byte[]? ExpansionRom { get; }

            public FakeCard()
            {
                byte[] rom = new byte[256];
                for (int i = 0; i < 256; i++) rom[i] = (byte)(0x60 + (i & 0x0F));
                SlotRom = rom;

                byte[] exp = new byte[2048];
                for (int i = 0; i < 2048; i++) exp[i] = (byte)(0x80 + (i & 0x7F));
                ExpansionRom = exp;
            }

            public byte ReadIo(byte reg, byte openBus) => (byte)(0xA0 | reg);
            public byte PeekIo(byte reg) => ReadIo(reg, 0);
            public void WriteIo(byte reg, byte value) { LastWriteReg = reg; LastWriteValue = value; }
            public void Reset() => ResetCount++;
        }

        [Test]
        public void DeviceIo_SlotSix_AtC0E0()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            FakeCard card = new FakeCard();
            m.InstallCard(6, card);   // slot 6 device I/O base = $C0E0

            m.Bus.WriteMemory(0xC0E0, 0x42);
            Assert.That(card.LastWriteReg, Is.EqualTo((byte)0x00));
            Assert.That(card.LastWriteValue, Is.EqualTo((byte)0x42));

            Assert.That(m.Bus.ReadMemory(0xC0E3), Is.EqualTo((byte)(0xA0 | 3)));
        }

        [Test]
        public void DeviceIo_EmptySlot_ReadsZero()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            // Slot 5 ($C0D0) is empty.
            Assert.That(m.Bus.ReadMemory(0xC0D0), Is.EqualTo((byte)0x00));
        }

        [Test]
        public void SlotRom_SlotSix_AtC600()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            FakeCard card = new FakeCard();
            m.InstallCard(6, card);

            // $C600 → slot-6 ROM byte 0; $C60F → byte 15.
            Assert.That(m.Bus.ReadMemory(0xC600), Is.EqualTo(card.SlotRom![0]));
            Assert.That(m.Bus.ReadMemory(0xC60F), Is.EqualTo(card.SlotRom![0x0F]));
        }

        [Test]
        public void ExpansionRom_OwnedByLastSlotRomAccess_ReleasedByCFFF()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            FakeCard card = new FakeCard();
            m.InstallCard(6, card);

            // Touch the slot-6 ROM page to claim the $C800 expansion window…
            m.Bus.ReadMemory(0xC600);
            Assert.That(m.Bus.ReadMemory(0xC800), Is.EqualTo(card.ExpansionRom![0]));
            Assert.That(m.Bus.ReadMemory(0xC8FF), Is.EqualTo(card.ExpansionRom![0xFF]));

            // …then $CFFF releases it (subsequent $C800 reads see no card).
            m.Bus.ReadMemory(0xCFFF);
            Assert.That(m.Bus.ReadMemory(0xC800), Is.EqualTo((byte)0x00));
        }

        /// <summary>The switch of the window is on each card: a card without anything there, or an empty slot, leaves it.</summary>
        [Test]
        public void ExpansionRom_StaysWithItsCard_WhenACardWithoutOneIsUsed()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            FakeCard card = new FakeCard();
            m.InstallCard(3, card);
            m.InstallCard(4, new MockingboardCard());
            m.Bus.ReadMemory(0xC300);
            m.Bus.WriteMemory(0xC400, 0);
            m.Bus.ReadMemory(0xC500);
            Assert.That(m.Bus.ReadMemory(0xC800), Is.EqualTo(card.ExpansionRom![0]));
        }

        [Test]
        public void InstalledCard_ResetByMachineReset()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            FakeCard card = new FakeCard();
            m.InstallCard(6, card);
            int before = card.ResetCount;
            m.Reset();
            Assert.That(card.ResetCount, Is.GreaterThan(before));
        }

        [Test]
        public void Manager_RejectsBadSlot()
        {
            AppleIISlotManager mgr = new AppleIISlotManager();
            Assert.Throws<System.ArgumentOutOfRangeException>(() => mgr.Install(0, new FakeCard()));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => mgr.Install(8, new FakeCard()));
        }

        /// <summary>A ][+ has no ROM of its own at $C300, so a card in slot 3 answers there.</summary>
        [Test]
        public void SlotThree_OnAPlus_IsTheCards()
        {
            AppleIIPlusMachine m = new AppleIIPlusMachine();
            FakeCard card = new FakeCard();
            m.InstallCard(3, card);

            Assert.That(m.Bus.ReadMemory(0xC305), Is.EqualTo(card.SlotRom![5]));
            Assert.That(m.Bus.ReadMemory(0xC805), Is.EqualTo(card.ExpansionRom![5]));
        }

        /// <summary>A write to $CFFF gives the expansion window free, as a read does.</summary>
        [Test]
        public void ExpansionRom_ReleasedByAWriteToCFFF()
        {
            AppleIIeMachine m = new AppleIIeMachine();
            FakeCard card = new FakeCard();
            m.InstallCard(6, card);
            m.Bus.ReadMemory(0xC600);

            m.Bus.WriteMemory(0xCFFF, 0);

            Assert.That(m.Bus.ReadMemory(0xC800), Is.Zero);
        }
    }
}
