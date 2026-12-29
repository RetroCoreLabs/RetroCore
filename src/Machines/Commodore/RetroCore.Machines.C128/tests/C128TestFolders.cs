//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.Abstractions.Paths;
using RetroCore.Testing;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// Gives every test of this project the user's own data folder for reading and a temporary
    /// hidden settings folder, once, before the first test runs.
    /// </summary>
    /// <remarks>
    /// <para>The data folder is the one the programs use
    /// (<see cref="RetroCorePaths.ResolveUserDataRoot()"/>), which is also what
    /// <see cref="RetroCorePaths.GetRoot"/> gives by itself in a test process; it is given here
    /// by name because the hidden settings folder can only be set together with it. A machine
    /// built by a test (<c>new C128Machine()</c>) and a real-ROM drive attached by kind read
    /// their ROMs from that folder. The long tests' reports and pictures go to the computer's
    /// temporary folder (<see cref="OsTestReport.FolderFor(string)"/>).</para>
    /// <para>The hidden settings folder is a temporary one that is never made, so no test
    /// reads or changes the user's settings. A test that needs its own data folder still gets
    /// it with <see cref="RetroCorePaths.UseFoldersUntilDisposed"/>; this one comes back when
    /// that scope ends.</para>
    /// </remarks>
    [SetUpFixture]
    public sealed class C128TestFolders
    {
        private RetroCorePaths.FoldersScope? _scope;

        /// <summary>Gives the user's data folder to <see cref="RetroCorePaths"/>.</summary>
        [OneTimeSetUp]
        public void UseTheUsersDataFolder()
        {
            string hidden = Path.Combine(Path.GetTempPath(), "rc-c128-tests-hidden-" + Guid.NewGuid().ToString("N"));
            _scope = RetroCorePaths.UseFoldersUntilDisposed(RetroCorePaths.ResolveUserDataRoot(), hidden);
        }

        /// <summary>Puts back the folders that were in use before.</summary>
        [OneTimeTearDown]
        public void PutTheFoldersBack()
        {
            _scope?.Dispose();
            _scope = null;
        }
    }
}
