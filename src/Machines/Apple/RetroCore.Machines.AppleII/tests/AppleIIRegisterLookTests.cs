//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Motorola.PIA.MC6821;
using RetroCore.Chips.Motorola.Video.MC6845;
using RetroCore.Chips.Ncr.SCSI.Legacy.NCR5380;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The registers of the Apple II and its cards as the chip tools show them: a look works no switch.
    /// </summary>
    [TestFixture]
    public class AppleIIRegisterLookTests
    {
        /// <summary>
        /// The four state bytes stay through a look at every switch, and a real access shows in them.
        /// </summary>
        [Test]
        public void LooksAtTheSwitches_WorkNone()
        {
            AppleIIeMachine machine = new AppleIIeMachine();
            AppleIISoftSwitches switches = machine.SoftSwitches;
            machine.Bus.ReadMemory(0xC050);
            machine.Bus.ReadMemory(0xC083);
            ulong display = Look(switches, "Display");
            ulong memory = Look(switches, "Memory");
            ulong banks = Look(switches, "BankSelect");
            ulong outputs = Look(switches, "Outputs");
            Assert.That((AppleIIBankSwitchBits)banks,
                Is.EqualTo(AppleIIBankSwitchBits.Bank2 | AppleIIBankSwitchBits.ReadRam | AppleIIBankSwitchBits.FirstReadDone
                    | (switches.LcWriteRam ? AppleIIBankSwitchBits.WriteRam : 0)));

            LookAtAll(switches);
            LookAtAll(switches);

            Assert.That(Look(switches, "Display"), Is.EqualTo(display));
            Assert.That(Look(switches, "Memory"), Is.EqualTo(memory));
            Assert.That(Look(switches, "BankSelect"), Is.EqualTo(banks));
            Assert.That(Look(switches, "Outputs"), Is.EqualTo(outputs));

            machine.Bus.ReadMemory(0xC057);
            machine.Bus.WriteMemory(0xC001, 0);
            Assert.That(Look(switches, "Display"), Is.EqualTo(display | (ulong)AppleIIDisplaySwitchBits.HighResolution));
            Assert.That(Look(switches, "Memory"), Is.EqualTo(memory | (ulong)AppleIIMemorySwitchBits.Store80));
        }

        /// <summary>
        /// The key of the keyboard stays unread through looks at the address that clears its strobe.
        /// </summary>
        [Test]
        public void LooksAtTheKeyboard_LeaveTheStrobe()
        {
            AppleIIeMachine machine = new AppleIIeMachine();
            machine.Keyboard.SetKeyboardInput((byte)'A');
            for (int i = 0; i < 3; i++) Look(machine.Keyboard, "ClearStrobe");
            Assert.That(Look(machine.Keyboard, "KeyboardData"), Is.EqualTo(0xC1));
            machine.Bus.ReadMemory(0xC010);
            Assert.That(Look(machine.Keyboard, "KeyboardData"), Is.EqualTo(0x41));
        }

        /// <summary>
        /// Looks at the Disk II card work none of its eight switches and move no head.
        /// </summary>
        [Test]
        public void LooksAtTheDiskCard_WorkNoSwitch()
        {
            DiskIICard card = new DiskIICard(new byte[256]);
            card.ReadIo(0x0A, 0);   // drive 1
            card.ReadIo(0x09, 0);   // on
            card.ReadIo(0x01, 0);   // magnet 0
            card.ReadIo(0x00, 0);
            card.ReadIo(0x03, 0);   // magnet 1 pulls the head a half track in
            card.ReadIo(0x0D, 0);   // Q6
            const DiskIISwitchBits Expected = DiskIISwitchBits.Phase1 | DiskIISwitchBits.DriveOn | DiskIISwitchBits.Q6;

            for (int i = 0; i < 3; i++)
            {
                LookAtAll(card);
                Assert.That((DiskIISwitchBits)Look(card, "Switches"), Is.EqualTo(Expected), "look " + i);
                Assert.That(Look(card, "Drive1QuarterTrack"), Is.EqualTo(2), "look " + i);
                Assert.That(Look(card, "Drive2QuarterTrack"), Is.Zero, "look " + i);
            }
            Assert.That(card.MotorOn, Is.True);
        }

        /// <summary>
        /// The Videoterm shows what the last real access chose, and a look at the 6845 does not choose again.
        /// </summary>
        [Test]
        public void LooksAtTheVideoterm_LeaveItsLatch()
        {
            AppleIIPlusMachine machine = new AppleIIPlusMachine();
            VideotermCard card = new VideotermCard(new byte[VideotermCard.RomSize], new byte[VideotermCard.CharacterRomSize], null);
            machine.InstallCard(3, card);
            machine.Bus.ReadMemory(0xC0BA);     // A3 and A1: page 2, eight dots
            MC6845CRTC crtc = Find<MC6845CRTC>(machine);
            for (int i = 0; i < 3; i++)
            {
                LookAtAll(card);
                LookAtAll(crtc);
                machine.Cpu.ReadByteForDebugger(0xC0B4);
                Assert.That(Look(card, "AddressLatch"), Is.EqualTo(0x0A), "look " + i);
            }
        }

        /// <summary>
        /// The bank register of the SCSI card, which a program can only write, is shown, and its 5380 is found.
        /// </summary>
        [Test]
        public void ScsiCard_ShowsItsBanks()
        {
            AppleIIeMachine machine = new AppleIIeMachine();
            AppleIIScsiCard card = new AppleIIScsiCard(new byte[AppleIIScsiCard.RomSize], machine.Storage, machine.StorageManager);
            machine.InstallCard(5, card);
            machine.Bus.WriteMemory(0xC0DA, 0x53);
            LookAtAll(card);
            Assert.That(Look(card, "BankSelect"), Is.EqualTo(0x53));
            Assert.That(Look(card, "ScsiNumber"), Is.EqualTo(0x80));
            Assert.That(Find<AppleIIScsiCard>(machine), Is.SameAs(card));
            Assert.That(ChipRegisterInspection.HasRegisterMap(Find<NCR5380SCSI>(machine)), Is.True);
        }

        /// <summary>
        /// The switches of the Super Serial Card for a modem at 1200 baud, and the chip on the mouse card.
        /// </summary>
        [Test]
        public void CardsInTheSlots_AreFound()
        {
            AppleIIeMachine machine = new AppleIIeMachine();
            SuperSerialCard card = new SuperSerialCard(new byte[SuperSerialCard.RomSize], machine.SerialPorts);
            machine.InstallCard(1, card);
            Assert.That(Find<SuperSerialCard>(machine), Is.SameAs(card));
            Assert.That(Look(card, "Switches1"), Is.EqualTo(machine.Bus.ReadMemory(0xC091)));
            Assert.That(Look(card, "Switches2"), Is.EqualTo(machine.Bus.ReadMemory(0xC092)));

            Assert.That(Count<MC6821PIA>(machine), Is.Zero);
            machine.InstallCard(4, new MouseCard(new byte[MouseCard.RomSize]));
            Assert.That(Count<MC6821PIA>(machine), Is.EqualTo(1));
        }

        private static int Count<T>(AppleIIMachine machine)
        {
            List<DiscoveredChip> chips = ChipDiscovery.CollectVisible(machine.Bus);
            int count = 0;
            for (int i = 0; i < chips.Count; i++) if (chips[i].Chip is T) count++;
            return count;
        }

        private static T Find<T>(AppleIIMachine machine)
        {
            List<DiscoveredChip> chips = ChipDiscovery.CollectVisible(machine.Bus);
            for (int i = 0; i < chips.Count; i++) if (chips[i].Chip is T found) return found;
            throw new AssertionException(typeof(T).Name + " is not among the chips of the machine");
        }

        private static ulong Look(object chip, string register)
        {
            Assert.That(ChipRegisterInspection.TryResolveRegister(chip, register, out ChipRegisterDescriptor? found), Is.True, register);
            return ChipRegisterInspection.ReadRegister(chip, found!, 0, live: false);
        }

        private static void LookAtAll(object chip)
        {
            ChipRegisterDescriptor[] registers = ChipRegisterInspection.DescribeRegisters(chip);
            for (int i = 0; i < registers.Length; i++)
            {
                if (registers[i].IsReadable) ChipRegisterInspection.ReadRegister(chip, registers[i], 0, live: false);
            }
        }
    }
}
