//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// This file is compiled into every test project that can run a machine (see
// eng/build/TestDataFolderGuard.targets), so there is one copy of the code and a new test project
// gets it without doing anything.

#nullable enable

using System;
using System.Runtime.CompilerServices;
using RetroCore.Machines.Base;
using NUnit.Framework;
using NUnit.Framework.Interfaces;

[assembly: global::RetroCore.Testing.TestBatteryFiles]

namespace RetroCore.Testing
{
    /// <summary>
    /// Keeps the machines of a test run away from the battery-backed memory files (Mac PRAM, PC
    /// CMOS, Sun NVRAM ...) the user's own machines keep in the data folder: a test reads ROMs and
    /// disks there, and writes no settings there.
    /// </summary>
    /// <remarks>
    /// <para>The machines run with no battery (<see cref="MachineBase.NoBatteryInThisProcess"/>),
    /// so every test starts from the machine's own defaults, whatever ran before it and whatever
    /// the user has saved. Before this file most test projects did not say so, and on 2026-12-28
    /// the Mac IIci tests were seen to write <c>Machines/Macintosh/Nvram/pram.bin</c> in the
    /// user's data folder.</para>
    /// <para>A test of the saving gives its machine a folder of the test's own
    /// (<see cref="MachineBase.NvramDirectoryOverride"/>); that works with no battery too.</para>
    /// <para>The check: when a test puts the battery back, a machine that would use the user's
    /// folder throws, and a test that ends with nothing in the way of that folder is failed. Both
    /// look at two static values only; no file is read, so the check costs nothing and a program
    /// the user runs at the same time cannot make a test red.</para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Assembly)]
    internal sealed class TestBatteryFilesAttribute : Attribute, ITestAction
    {
        // ── Properties ──

        /// <summary>
        /// Gets the targets: every test.
        /// </summary>
        public ActionTargets Targets => ActionTargets.Test;

        // ── Public methods ──

        /// <summary>
        /// Takes the battery out when the test program is loaded: a machine can be built before the
        /// first set-up runs, for example by the source of a test's cases.
        /// </summary>
#pragma warning disable CA2255 // This is a test program, not a library others load.
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void NoBattery()
        {
            MachineBase.NoBatteryInThisProcess = true;
            MachineBase.NvramDirectoryForProgram = Refuse;
        }

        /// <summary>
        /// Nothing: what a fixture set for its tests stays.
        /// </summary>
        /// <param name="test">
        /// The test about to run.
        /// </param>
        public void BeforeTest(ITest test)
        {
        }

        /// <summary>
        /// Fails a test that ended with its machines free to use the user's battery files, and
        /// closes the way for the tests after it.
        /// </summary>
        /// <param name="test">
        /// The test that has run, its tear-down included.
        /// </param>
        public void AfterTest(ITest test)
        {
            if (MachineBase.NvramDirectoryForProgram != null) return;

            MachineBase.NvramDirectoryForProgram = Refuse;
            if (MachineBase.NoBatteryInThisProcess) return;

            MachineBase.NoBatteryInThisProcess = true;
            Assert.Fail("The test " + test.FullName + " left MachineBase.NoBatteryInThisProcess false and no "
                + "NvramDirectoryForProgram: every machine built then reads and writes the battery files in the user's data folder. "
                + "Put back the values that were there before the test.");
        }

        // ── Private methods ──

        /// <summary>
        /// The answer to a machine that asks where its battery files are: not in a test run.
        /// </summary>
        /// <param name="machine">
        /// The machine asking.
        /// </param>
        /// <returns>
        /// Never returns.
        /// </returns>
        /// <exception cref="InvalidOperationException">
        /// Always.
        /// </exception>
        private static string? Refuse(MachineBase machine)
        {
            throw new InvalidOperationException("The machine " + machine.GetType().Name + " would use the battery files in the user's data folder, in a test run. "
                + "Leave MachineBase.NoBatteryInThisProcess true, or give the machine a folder of the test's own (NvramDirectoryOverride).");
        }
    }
}
