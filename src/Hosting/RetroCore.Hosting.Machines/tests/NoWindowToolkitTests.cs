//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Reflection;

using RetroCore.Hosting.Machines.Config;

using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// RetroCore.Hosting.Machines is shared by retrocore-cli, which has no windows. It gets its
    /// folder code (AppFolders) from RetroFrame.Storage, which holds no Avalonia, so it must not
    /// reference Avalonia or RetroFrame.Avalonia. Until 2026-12-04 it took AppFolders from
    /// RetroFrame.Avalonia and so pulled the whole window toolkit into retrocore-cli.
    /// </summary>
    [TestFixture]
    public sealed class NoWindowToolkitTests
    {
        /// <summary>
        /// The library's compiled references name no Avalonia assembly, and its folder code
        /// comes from RetroFrame.Storage.
        /// </summary>
        [Test]
        public void CliHosts_References_No_Avalonia_Assembly()
        {
            Assembly hosts = typeof(RetroCoreHome).Assembly;
            AssemblyName[] references = hosts.GetReferencedAssemblies();
            bool storageFound = false;
            for (int i = 0; i < references.Length; i++)
            {
                string name = references[i].Name ?? string.Empty;
                Assert.That(name.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase), Is.False,
                    "RetroCore.Hosting.Machines references " + name + "; retrocore-cli would pull in the window toolkit");
                Assert.That(string.Equals(name, "RetroFrame.Avalonia", StringComparison.OrdinalIgnoreCase), Is.False,
                    "RetroCore.Hosting.Machines references RetroFrame.Avalonia; use RetroFrame.Storage for the folders");
                if (string.Equals(name, "RetroFrame.Storage", StringComparison.OrdinalIgnoreCase))
                {
                    storageFound = true;
                }
            }

            Assert.That(storageFound, Is.True, "RetroCore.Hosting.Machines gets AppFolders from RetroFrame.Storage");
        }
    }
}
