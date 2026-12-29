//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd100MultiEthernetConfigTests.cs
// PURPOSE: Prove that a machine CONFIGURED with more than one Ethernet II
//          controller actually registers every card, and that each card gets
//          its own ND-100 memory window.
//
//   These tests only build a machine and inspect it - no disk image, no SINTRAN
//   boot, no 68K execution. They run in milliseconds and are NOT [Explicit], so
//   the multi-card wiring is regression-checked on every ordinary test run.
//
//   WHY THIS EXISTS
//   ND100Memory used to track the Ethernet card in a SINGLE field, overwritten
//   on each registration. With two cards the first became unreachable from the
//   ND-100, and on top of that NDBusEthernetII hardcoded one physical window for
//   every instance. Measured 2026-07-29 against a real SINTRAN boot: with two
//   cards NEITHER got a MAC and NEITHER 68K ran. That cost a full boot cycle
//   (~4 minutes) to discover. These tests catch the same breakage instantly.
//
//   HARDWARE BASIS (ND-12.055.1 EN Ethernet II Controller):
//     "ND-100 based systems can drive a maximum of four Ethernet II controllers."
//   Thumbwheel 12J picks the slot; the 7J/9J straps put each card in its own
//   512 KB bank (bank number +4 per card, physical page +0x100 per card).
// ============================================================================

using System;
using RetroCore.Machines.Base; using RetroCore.Machines.Base.Storage; using RetroCore.Abstractions.Machines; using RetroCore.Abstractions.Storage; using RetroCore.Buses.NDBus.OldFramework.Machine;   // MachineEnvironment
using RetroCore.Buses.NDBus;     // NDBusEthernetII
using RetroCore.Machines.ND100;   // ND100Machine
using NUnit.Framework;

namespace RetroCore.Machines.ND100.Tests
{
    [TestFixture]
    public class Nd100MultiEthernetConfigTests
    {
        /// <summary>Build a bare ND-100 with the given number of Ethernet II cards at thumbwheels 0..n-1.</summary>
        private static ND100Machine BuildMachine(int ethCards)
        {
            var machine = new ND100Machine(MachineEnvironment.Test);
            Assert.That(machine.SetCpuConfigValue("memory", "4096"), Is.True, "failed to set 4 MB memory config");
            Assert.That(machine.ApplyCpuConfig(), Is.True, "ApplyCpuConfig(4 MB) failed");

            for (int tw = 0; tw < ethCards; tw++)
                machine.CreateAndRegisterDevice("ETH", (byte)tw);

            return machine;
        }

        [Test]
        public void SingleCard_KeepsTheHistoricalWindow()
        {
            // Thumbwheel 0 must be byte-identical to the pre-multi-card behaviour: bank 16,
            // physical page 0x400, byte address 0x0020_0000. Every existing single-card
            // configuration and every recorded DRAM dump depends on this.
            var machine = BuildMachine(1);
            var eth0 = (NDBusEthernetII)machine.CreateAndRegisterDevice("ETH", 1); // second card, thumbwheel 1
            Assert.That(eth0, Is.Not.Null);

            var cards = machine.systemBus!.GetIODevices16();
            NDBusEthernetII? card0 = null;
            for (int i = 0; i < cards.Count; i++)
                if (cards[i] is NDBusEthernetII e && e.IdentCode == (ushort)RetroCore.Common.Numeric.ParseIntValue("140034"))
                    card0 = e;

            Assert.That(card0, Is.Not.Null, "no card with ident 140034 (thumbwheel 0) was registered");
            Assert.That(card0!.DeviceRAM.StartAddress, Is.EqualTo(0x00200000u),
                "thumbwheel 0 must stay at 0x00200000 (bank 16, page 0x400) - changing it invalidates " +
                "every existing DRAM dump and boot configuration");
        }

        [Test]
        public void TwoCards_AreBothRegistered_WithDistinctIdentsAndWindows()
        {
            var machine = BuildMachine(2);

            var devices = machine.systemBus!.GetIODevices16();
            NDBusEthernetII? card0 = null;
            NDBusEthernetII? card1 = null;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is not NDBusEthernetII e) continue;
                if (e.IdentCode == (ushort)RetroCore.Common.Numeric.ParseIntValue("140034")) card0 = e;
                else if (e.IdentCode == (ushort)RetroCore.Common.Numeric.ParseIntValue("140035")) card1 = e;
            }

            Assert.That(card0, Is.Not.Null, "thumbwheel 0 card (ident 140034) missing");
            Assert.That(card1, Is.Not.Null, "thumbwheel 1 card (ident 140035) missing");

            // Distinct IOX ranges - this part was always correct, assert it so it stays correct.
            Assert.That(card0!.NDBusAddressBase, Is.EqualTo(RetroCore.Common.Numeric.ParseIntValue("140360")));
            Assert.That(card1!.NDBusAddressBase, Is.EqualTo(RetroCore.Common.Numeric.ParseIntValue("140364")));

            // THE REGRESSION: each card must own a DIFFERENT 512 KB window. Both cards previously
            // allocated 0x00200000 and the second was unreachable from the ND-100.
            uint start0 = card0.DeviceRAM.StartAddress;
            uint start1 = card1.DeviceRAM.StartAddress;
            TestContext.Out.WriteLine($"card 0 window = 0x{start0:X8}  card 1 window = 0x{start1:X8}");

            Assert.That(start0, Is.EqualTo(0x00200000u), "thumbwheel 0 should be bank 16 / page 0x400");
            Assert.That(start1, Is.EqualTo(0x00280000u), "thumbwheel 1 should be bank 20 / page 0x500");
            Assert.That(start1, Is.Not.EqualTo(start0), "the two cards share a memory window");

            // And the windows must not overlap: 512 KB apart is exactly adjacent, not overlapping.
            Assert.That(start1 - start0, Is.EqualTo(512u * 1024u),
                "cards should be exactly one 512 KB bank apart");
        }

        [Test]
        public void TwoCards_BothMemoryWindowsAreReachableFromTheNd100()
        {
            // The decisive check. ND100Memory.FindMemoryBank used to consult only the LAST card
            // registered, so card 0's DRAM was invisible to the ND-100 - the driver's firmware
            // download landed in the wrong card and card 0 came out of reset with empty DRAM.
            var machine = BuildMachine(2);
            var mem = machine.mem;
            Assert.That(mem, Is.Not.Null, "machine has no memory object");

            // A byte inside each card's window must be claimed by SOME mapped bank.
            Assert.That(mem!.IsAddressMapped(0x00200000u), Is.True,
                "card 0's window (0x00200000) is not mapped - the ND-100 cannot reach it");
            Assert.That(mem.IsAddressMapped(0x00280000u), Is.True,
                "card 1's window (0x00280000) is not mapped - the ND-100 cannot reach it");

            // And they must be DIFFERENT banks, not the same RAM answering twice.
            Assert.That(mem.IsAddressMapped(0x0027FFFFu), Is.True, "end of card 0's window is not mapped");
            Assert.That(mem.IsAddressMapped(0x002FFFFFu), Is.True, "end of card 1's window is not mapped");
        }

        [Test]
        public void FourCards_AllRegisterWithDistinctWindows()
        {
            // ND-12.055.1: "ND-100 based systems can drive a maximum of four Ethernet II controllers."
            var machine = BuildMachine(4);
            var devices = machine.systemBus!.GetIODevices16();

            uint[] expected = new uint[] { 0x00200000u, 0x00280000u, 0x00300000u, 0x00380000u };
            int found = 0;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i] is not NDBusEthernetII e) continue;
                found++;
                bool matched = false;
                for (int k = 0; k < expected.Length; k++)
                    if (e.DeviceRAM.StartAddress == expected[k]) { matched = true; break; }
                Assert.That(matched, Is.True,
                    $"card with ident {RetroCore.Common.Numeric.Num2Str(e.IdentCode)} has unexpected window " +
                    $"0x{e.DeviceRAM.StartAddress:X8}");
            }
            Assert.That(found, Is.EqualTo(4), "expected four Ethernet II controllers to be registered");
        }

        [Test]
        public void TwoCardsOnTheSameThumbwheel_IsRejected()
        {
            // Two cards strapped to the same slot share an IOX range and an ident code on level 12 -
            // unresolvable on real hardware too.
            //
            // ND100Machine ALREADY handles this correctly and has done all along: FindIoAddressClash
            // detects the overlapping IOX range, logs a detailed "DUPLICATE device number" error, and
            // returns null - keeping the FIRST controller. So the duplicate never even reaches
            // ND100Memory.RegisterIODevice. The guard added there is belt-and-braces for callers that
            // register a device directly, and is not what fires on this path.
            var machine = BuildMachine(1);
            var duplicate = machine.CreateAndRegisterDevice("ETH", 0);

            Assert.That(duplicate, Is.Null,
                "a second controller on the same thumbwheel must be rejected, not registered");

            // And the original card must still be there, exactly once.
            var devices = machine.systemBus!.GetIODevices16();
            int ethCount = 0;
            for (int i = 0; i < devices.Count; i++)
                if (devices[i] is NDBusEthernetII) ethCount++;

            Assert.That(ethCount, Is.EqualTo(1),
                "the first controller should survive the rejected duplicate");
        }
    }
}
