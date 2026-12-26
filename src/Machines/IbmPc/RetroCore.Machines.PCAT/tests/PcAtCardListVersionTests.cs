//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Buses.Isa;
using RetroCore.Devices.Isa;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// The card list version (Ronny's decision of 2026-11-17): a list written with
    /// <c>--isa-list=3</c> or <c>--isa-list=4</c> (4 is the current version, since the XT display cards; 2 before the video card was a card), or saved with it, keeps any number of disk cards as written,
    /// none included; only a list without the version gets the disk cards back.
    /// </summary>
    [TestFixture]
    public class PcAtCardListVersionTests
    {
        // A whole list with neither disk card: the two slots they had are empty.
        private static readonly string[] s_noDiskCards =
        {
            "--isa1=serial", "--isa2=ne2000,irq=2", "--isa3=parallel", "--isa4=empty", "--isa5=empty",
            "--isa6=empty", "--isa7=serial,port=COM2", "--isa8=empty",
        };

        /// <summary>
        /// With the version first, a whole list with no disk card is fitted with no disk card.
        /// </summary>
        [Test]
        public void VersionedWholeList_WithNoDiskCard_KeepsNone()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(WithVersion(s_noDiskCards));

                for (int slot = 1; slot <= machine.Isa.SlotCount; slot++)
                {
                    Assert.That(machine.Isa.CardIn(slot), Is.Not.InstanceOf<AtFixedDiskDisketteCard>(), "slot " + slot);
                    Assert.That(machine.Isa.CardIn(slot), Is.Not.InstanceOf<SecondIdeChannelCard>(), "slot " + slot);
                }
                Assert.That(machine.CardSetupProblems(), Is.Empty);
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The same list without the version is from before the disk cards could be named, so
        /// both come back in their slots.
        /// </summary>
        [Test]
        public void UnversionedWholeList_WithNoDiskCard_GetsBoth()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(s_noDiskCards);

                Assert.That(machine.Isa.CardIn(6), Is.InstanceOf<AtFixedDiskDisketteCard>());
                Assert.That(machine.Isa.CardIn(8), Is.InstanceOf<SecondIdeChannelCard>());
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// With the version, a change that puts another card in the adapter's slot leaves the
        /// adapter out instead of moving it to a free slot: the list is as written.
        /// </summary>
        [Test]
        public void VersionedChange_OverTheAdapter_TakesItOut()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                machine.ConfigureFromArgs(new[] { IsaCardSetup.ListVersionArg(), "--isa6=gameport" });

                Assert.That(machine.Isa.CardIn(6), Is.InstanceOf<GameControlAdapterCard>());
                Assert.That(machine.Isa.CardIn(4), Is.Null);
                // Slot 5 holds the video card of the default card set (since 2026-11-18).
                Assert.That(machine.Isa.CardIn(5), Is.InstanceOf<VgaDisplayAdapterCard>());
                Assert.That(machine.Isa.CardIn(8), Is.InstanceOf<SecondIdeChannelCard>(), "one disk card stays");
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// A saved list (the IsaSlots section) with version 2 and no disk card reads back with
        /// none; the same entries with no version get both.
        /// </summary>
        [Test]
        public void SavedList_Version2_KeepsNoDiskCard()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<IsaSlotEntry> saved = new List<IsaSlotEntry>
                {
                    new IsaSlotEntry { Slot = 1, Card = "serial" },
                    new IsaSlotEntry { Slot = 7, Card = "serial", Jumpers = new Dictionary<string, string> { { "port", "COM2" } } },
                };
                List<string> problems = new List<string>();

                IsaCardSetup kept = IsaCardSetup.FromEntries(machine, saved, IsaCardSetup.CurrentListVersion, problems);
                IsaCardSetup old = IsaCardSetup.FromEntries(machine, saved, 0, problems);

                Assert.That(problems, Is.Empty);
                Assert.That(kept.IsEmpty(6), Is.True);
                Assert.That(kept.IsEmpty(8), Is.True);
                Assert.That(kept.ListVersion, Is.EqualTo(IsaCardSetup.CurrentListVersion));
                Assert.That(old.CardIn(6), Is.EqualTo("atdisk"));
                Assert.That(old.CardIn(8), Is.EqualTo("ide2"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The arguments a host sends for a saved list start with the version, and give a new
        /// machine the list exactly: here with no disk card.
        /// </summary>
        [Test]
        public void ArgsForSaved_StartWithTheVersion_AndKeepNoDiskCard()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                List<IsaSlotEntry> saved = new List<IsaSlotEntry> { new IsaSlotEntry { Slot = 1, Card = "serial" } };
                List<string> problems = new List<string>();

                string[] args = IsaCardSetup.ArgsForSaved(machine, saved, IsaCardSetup.CurrentListVersion, problems);
                machine.ConfigureFromArgs(args);

                Assert.That(args[0], Is.EqualTo("--isa-list=4"));
                Assert.That(machine.Isa.CardIn(1), Is.InstanceOf<PcSerialCard>());
                for (int slot = 2; slot <= machine.Isa.SlotCount; slot++)
                {
                    Assert.That(machine.Isa.CardIn(slot), Is.Null, "slot " + slot);
                }
            }
            finally
            {
                machine.Dispose();
            }
        }

        /// <summary>
        /// The .ini line starts with the version, and run on a new machine gives the same cards,
        /// no disk card included.
        /// </summary>
        [Test]
        public void IniLine_StartsWithTheVersion_AndRoundTrips()
        {
            PcAt386Machine first = new PcAt386Machine();
            PcAt386Machine second = new PcAt386Machine();
            try
            {
                first.ConfigureFromArgs(WithVersion(s_noDiskCards));
                string ini = first.CurrentCardSetup().ToIniLine("pcat386", first.CardCatalogue);
                Assert.That(ini, Does.StartWith("machine.start pcat386 --args \"--isa-list=4 --isa1=serial "));

                int start = ini.IndexOf('"') + 1;
                string[] args = ini.Substring(start, ini.Length - start - 1).Split(' ');
                second.ConfigureFromArgs(args);

                Assert.That(second.CurrentCardSetup().ToArgs(second.CardCatalogue), Is.EqualTo(first.CurrentCardSetup().ToArgs(first.CardCatalogue)));
                Assert.That(second.Isa.CardIn(6), Is.Null);
            }
            finally
            {
                first.Dispose();
                second.Dispose();
            }
        }

        /// <summary>
        /// A version the machine does not know is refused in plain words.
        /// </summary>
        [Test]
        public void UnknownVersion_IsRefused()
        {
            PcAt386Machine machine = new PcAt386Machine();
            try
            {
                ArgumentException? ex = Assert.Throws<ArgumentException>(() => machine.ConfigureFromArgs(new[] { "--isa-list=9" }));
                Assert.That(ex!.Message, Does.Contain("card list version"));
            }
            finally
            {
                machine.Dispose();
            }
        }

        // The list with the version argument first.
        private static string[] WithVersion(string[] args)
        {
            string[] all = new string[args.Length + 1];
            all[0] = IsaCardSetup.ListVersionArg();
            Array.Copy(args, 0, all, 1, args.Length);
            return all;
        }
    }
}
