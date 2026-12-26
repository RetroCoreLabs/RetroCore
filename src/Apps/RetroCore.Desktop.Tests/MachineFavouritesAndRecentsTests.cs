//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System;
using System.IO;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests
{
    /// <summary>
    /// Starred machines and the recent list must survive a restart.
    /// </summary>
    /// <remarks>
    /// The gallery's Favourites and Recent filters and the Machine menu's shortcuts all read these
    /// two lists. If they did not persist, every one of those would quietly reset on relaunch —
    /// which looks like the star "not working" rather than like a storage bug.
    /// </remarks>
    [TestFixture]
    public class MachineFavouritesAndRecentsTests
    {
        /// <summary>Throwaway config root, so a test never touches the real one.</summary>
        private string _root = string.Empty;

        /// <summary>Creates a fresh config directory for each test.</summary>
        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "retrocore-favtests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
        }

        /// <summary>Removes the throwaway directory.</summary>
        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
            catch (IOException) { }
        }

        /// <summary>
        /// Starring a machine adds it; starring again removes it.
        /// </summary>
        [Test]
        public void TogglingAFavouriteAddsThenRemovesIt()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);

            Assert.That(config.IsFavouriteMachine("c64"), Is.False, "nothing is starred to begin with");

            bool nowOn = config.ToggleFavouriteMachine("c64");
            Assert.That(nowOn, Is.True, "the first toggle must star it");
            Assert.That(config.IsFavouriteMachine("c64"), Is.True);

            bool nowOff = config.ToggleFavouriteMachine("c64");
            Assert.That(nowOff, Is.False, "the second toggle must unstar it");
            Assert.That(config.IsFavouriteMachine("c64"), Is.False);
        }

        /// <summary>
        /// A star written by one run is visible to the next.
        /// </summary>
        [Test]
        public void FavouritesSurviveAReload()
        {
            RetroCoreConfigService first = new RetroCoreConfigService(_root);
            first.ToggleFavouriteMachine("macclassic");
            first.ToggleFavouriteMachine("zxspectrum");

            RetroCoreConfigService second = new RetroCoreConfigService(_root);

            Assert.That(second.IsFavouriteMachine("macclassic"), Is.True);
            Assert.That(second.IsFavouriteMachine("zxspectrum"), Is.True);
            Assert.That(second.IsFavouriteMachine("c64"), Is.False, "only what was starred");
        }

        /// <summary>
        /// The recent list is newest first.
        /// </summary>
        [Test]
        public void RecentMachinesAreNewestFirst()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);

            config.RecordMachineUsed("c64");
            config.RecordMachineUsed("dragon32");
            config.RecordMachineUsed("macclassic");

            string[] recent = config.GetRecentMachines();

            Assert.That(recent.Length, Is.EqualTo(3));
            Assert.That(recent[0], Is.EqualTo("macclassic"), "the machine booted last comes first");
            Assert.That(recent[1], Is.EqualTo("dragon32"));
            Assert.That(recent[2], Is.EqualTo("c64"));
        }

        /// <summary>
        /// Re-booting a machine promotes it instead of listing it twice.
        /// </summary>
        /// <remarks>
        /// Without this the list fills with repeats of whatever is being worked on, and stops
        /// being a history of distinct machines — which is the only thing it is useful for.
        /// </remarks>
        [Test]
        public void RebootingAMachinePromotesItRatherThanDuplicating()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);

            config.RecordMachineUsed("c64");
            config.RecordMachineUsed("dragon32");
            config.RecordMachineUsed("c64");

            string[] recent = config.GetRecentMachines();

            Assert.That(recent.Length, Is.EqualTo(2), "c64 must move, not appear twice");
            Assert.That(recent[0], Is.EqualTo("c64"));
            Assert.That(recent[1], Is.EqualTo("dragon32"));
        }

        /// <summary>
        /// The recent list stays a shortlist.
        /// </summary>
        [Test]
        public void RecentListIsCapped()
        {
            RetroCoreConfigService config = new RetroCoreConfigService(_root);

            for (int i = 0; i < 40; i++)
            {
                config.RecordMachineUsed("machine" + i);
            }

            string[] recent = config.GetRecentMachines();

            Assert.That(recent.Length, Is.LessThanOrEqualTo(12),
                "a recent list as long as the catalogue would defeat its own purpose");
            Assert.That(recent[0], Is.EqualTo("machine39"), "and the newest is still first");
        }

        /// <summary>
        /// The recent list survives a reload too.
        /// </summary>
        [Test]
        public void RecentMachinesSurviveAReload()
        {
            RetroCoreConfigService first = new RetroCoreConfigService(_root);
            first.RecordMachineUsed("bbcmicro");

            RetroCoreConfigService second = new RetroCoreConfigService(_root);

            string[] recent = second.GetRecentMachines();
            Assert.That(recent.Length, Is.EqualTo(1));
            Assert.That(recent[0], Is.EqualTo("bbcmicro"));
        }
    }
}
