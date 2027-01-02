//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Cassette;
using RetroCore.Machines.Base;

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// The Apple II cassette port is a storage slot in the shared registry. Before 2026-10-31 the
    /// machine had a working cassette (<see cref="AppleCassette"/>) and a Tapes folder, but no slot,
    /// so the Storage window showed only the Disk II drive and a tape went in only through the
    /// <c>--tape</c> flag or a dropped <c>.wav</c>.
    /// </summary>
    [TestFixture]
    public sealed class AppleIITapeSlotTests
    {
        private const string TapeSlot = "tape";

        [Test]
        public void TapeSlot_IsListed_BesideTheDiskDrive()
        {
            MachineBase machine = new AppleIIPlusMachine();

            IReadOnlyList<StorageSlotDescriptor> slots = machine.GetStorageSlots();

            int tapes = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].SlotId == TapeSlot)
                {
                    tapes++;
                    Assert.That(slots[i].MediaCategory, Is.EqualTo(MachineMediaType.Tapes));
                    Assert.That(slots[i].FileExtensions, Is.EqualTo(new[] { ".wav", ".cas" }));
                }
            }
            Assert.That(tapes, Is.EqualTo(1));
        }

        [Test]
        public void MountFile_RawPayload_PutsATapeIn_UnmountTakesItOut()
        {
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreA2TapeSlot-" + Guid.NewGuid().ToString("N") + ".cas");
            File.WriteAllBytes(path, new byte[] { 0xA9, 0x01, 0x60 });
            try
            {
                AppleIIMachine apple = new AppleIIPlusMachine();
                MachineBase machine = apple;

                Assert.That(machine.IsMounted(TapeSlot, 0), Is.False, "no tape at power-on");
                Assert.That(machine.MountFile(TapeSlot, 0, path, false, null), Is.True);
                Assert.That(apple.Cassette.IsMounted, Is.True);
                Assert.That(apple.Cassette.IsPlaying, Is.True, "a payload tape starts playing, as with --tape");

                Assert.That(machine.Unmount(TapeSlot, 0), Is.True);
                Assert.That(apple.Cassette.IsMounted, Is.False);
                Assert.That(machine.IsMounted(TapeSlot, 0), Is.False);
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// SAVE on a blank tape, then LOAD from it (Apple II Reference Manual, 1979, page 22: the cassette
        /// interface; Applesoft SAVE and LOAD).
        /// </summary>
        [Test]
        public void AProgramSavedOnABlankTape_LoadsAgain()
        {
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreA2TapeSlot-" + Guid.NewGuid().ToString("N") + ".wav");
            try
            {
                AppleIIMachine machine = AppleIIBasic.Start(typeof(AppleIIPlusMachine));
                Assert.That(machine.Storage.MountFile(TapeSlot, 0, path, false), Is.True);
                AppleIIBasic.Type(machine, "10 PRINT 6*7\rSAVE\r");
                machine.Run(12_000_000);
                Assert.That(new FileInfo(path).Length, Is.GreaterThan(10 * 44_100), "SAVE begins with ten seconds of leader");

                AppleIIBasic.Type(machine, "NEW\rRUN\rLOAD\r");
                Assert.That(machine.Storage.MountFile(TapeSlot, 0, path, false), Is.True);
                machine.Run(12_000_000);
                AppleIIBasic.Type(machine, "RUN\r");
                Assert.That(string.Join("\n", machine.ReadScreenText()), Does.Contain("\n42"));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>Bytes cannot be recorded, only sound.</summary>
        /// <summary>
        /// The cassette row's deck through the machine: a payload tape plays in the machine's time, the stop key
        /// holds it, and the deck says that it only plays.
        /// </summary>
        [Test]
        public void Player_PlaysInTheMachinesTime_AndStopHoldsIt()
        {
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreA2TapeSlot-" + Guid.NewGuid().ToString("N") + ".cas");
            File.WriteAllBytes(path, new byte[] { 0xA9, 0x01, 0x60 });
            try
            {
                AppleIIMachine apple = new AppleIIPlusMachine();
                ITapeDeckMachine decks = apple;
                Assert.That(decks.GetTapeDeck(TapeSlot, 0), Is.Null, "this deck has no byte counter");
                ITapeTransport deck = decks.GetTapeTransport(TapeSlot, 0)!;
                Assert.That(deck, Is.SameAs(apple.Cassette));
                Assert.That(decks.GetTapeTransport(TapeSlot, 1), Is.Null);
                Assert.That(decks.GetTapeTransport("disk", 0), Is.Null);
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.NoTape));

                Assert.That(((MachineBase)apple).MountFile(TapeSlot, 0, path, false, null), Is.True);
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
                Assert.That(deck.MotorControlled, Is.False);
                Assert.That(deck.RecordMode, Is.EqualTo(TapeRecordMode.None));
                Assert.That(deck.Note, Does.Contain("only played"));
                Assert.That(deck.LengthSeconds, Is.GreaterThan(2.0), "the leader alone is 4000 half-cycles of 665 cycles");
                Assert.That(deck.BlockCount, Is.EqualTo(0));

                double before = deck.PositionSeconds;
                apple.Run(20_000);
                double after = deck.PositionSeconds;
                Assert.That(after, Is.GreaterThan(before), "the tape runs with the machine");

                deck.Stop();
                double held = deck.PositionSeconds;
                apple.Run(50_000);
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Stopped));
                Assert.That(deck.PositionSeconds, Is.EqualTo(held));

                deck.Play();
                apple.Run(20_000);
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
                Assert.That(deck.PositionSeconds, Is.GreaterThan(held));

                deck.SeekSeconds(1.0);
                Assert.That(deck.PositionSeconds, Is.EqualTo(1.0).Within(1e-5));
                deck.WindToEnd();
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.AtEnd));
                deck.Rewind();
                Assert.That(deck.PositionSeconds, Is.EqualTo(0.0).Within(1e-5));
                Assert.That(deck.State, Is.EqualTo(TapeDeckState.Playing));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void ANewTape_MustBeSound()
        {
            AppleIIMachine machine = new AppleIIPlusMachine();
            string path = Path.Combine(Path.GetTempPath(), "RetroCoreA2TapeSlot-" + Guid.NewGuid().ToString("N") + ".cas");
            Assert.That(machine.Storage.MountFile(TapeSlot, 0, path, false), Is.False);
            Assert.That(File.Exists(path), Is.False);
        }

        [Test]
        public void Eject_KeepsWhatTheGuestRecorded()
        {
            AppleCassette cassette = new AppleCassette(1_022_727);
            long cycles = 0;
            cassette.SetCpuCycleSource(() => cycles);
            cassette.MountPayload(new byte[] { 0x00 });
            cycles = 100;
            cassette.ToggleOutput();
            cycles = 400;
            cassette.ToggleOutput();
            int recorded = cassette.RecordedHalfCycles.Count;
            Assert.That(recorded, Is.GreaterThan(0), "the TAPEOUT toggles were recorded");

            Assert.That(cassette.Eject(), Is.True);
            Assert.That(cassette.IsMounted, Is.False);
            Assert.That(cassette.RecordedHalfCycles.Count, Is.EqualTo(recorded), "ejecting the tape does not wipe the record side");
            Assert.That(cassette.Eject(), Is.False, "nothing left to eject");
        }
    }
}
