//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Hosting.Machines.Config;
using RetroCore.Media.Catalogue;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Tests for the shared settings folder of test runs (<see cref="TestSettingsFolder"/>, one
    /// source file compiled into every test project that can use the machine settings).
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class TestSettingsFolderTests
    {
        /// <summary>With no folder named, settings and the media cache are not in the user's folder.</summary>
        [Test]
        public void SettingsAndMediaCache_AreNotInTheUsersFolder()
        {
            Assert.That(RetroCorePaths.HasGivenFolders, Is.False, "no test left its folders in RetroCorePaths");
            string user = RetroCorePaths.ResolveUserDataRoot() + Path.DirectorySeparatorChar;
            Assert.That(MachineConfigStore.ResolveRoot(null), Does.Not.StartWith(user));
            Assert.That(MediaCatalogueRegistry.DefaultCacheDirectory(), Does.Not.StartWith(user));
        }

        /// <summary>Settings in the user's folder are refused.</summary>
        [Test]
        public void SettingsInTheUsersFolder_AreRefused()
        {
            Assert.Throws<InvalidOperationException>(() => MachineConfigStore.ResolveRoot(RetroCorePaths.ResolveUserDataRoot()));
        }

        /// <summary>A fixture's own folder is used until it is put back, and is gone then.</summary>
        [Test]
        public void AFixturesFolder_IsUsed_AndIsGoneAfterwards()
        {
            string before = MachineConfigStore.ResolveRoot(null);
            string folder = TestSettingsFolder.UseNew(nameof(TestSettingsFolderTests));
            string file = Path.Combine(folder, "read-only.img");
            File.WriteAllText(file, "x");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            Assert.That(MachineConfigStore.ResolveRoot(null), Is.EqualTo(folder));

            TestSettingsFolder.PutBack();

            Assert.That(Directory.Exists(folder), Is.False);
            Assert.That(MachineConfigStore.ResolveRoot(null), Is.EqualTo(before));
        }
    }
}
