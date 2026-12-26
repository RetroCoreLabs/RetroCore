//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

namespace RetroCore.Machines.TDV2215.Tests
{
    /// <summary>
    /// Builds a TDV-2215 for tests with the CPU's real-time pacing switched off.
    /// </summary>
    /// <remarks>
    /// The machine sets <c>ClockSpeed</c> to 2.4576 MHz in its constructor so the live terminal
    /// runs at the speed of the real one; <c>Run</c> then sleeps between batches to hold that
    /// pace. Tests only care about what the firmware does, not how long it takes, and the
    /// setup-menu diagnostics run minutes of emulated time: paced, the suite took 17 minutes.
    /// <c>ClockSpeed = 0</c> disables the sleep (see <c>CpuBase.DelayClockSpeedTicks</c>); every
    /// chip still ticks at its own emulated rate through the device scheduler.
    /// </remarks>
    internal static class TestMachine
    {
        /// <summary>
        /// Where a test machine's setup-memory image is written. One folder per test run, under the
        /// system temp directory.
        /// </summary>
        /// <remarks>
        /// A TDV-2215 built with no override reads and writes the real machine home
        /// (<c>&lt;media root&gt;/TDV2215/Nvram/er3400.bin</c>) — the owner's saved setup. The suite runs
        /// minutes of emulated time through the setup menus, so the periodic autosave (and now the flush
        /// on reset and on stop) would write whatever a test left in the chip straight over that file.
        /// Pointing every test machine at a scratch folder keeps the suite off the owner's settings.
        /// </remarks>
        private static readonly string NvramScratchDirectory =
            Path.Combine(Path.GetTempPath(), "RetroCore.TDV2215.Tests", Guid.NewGuid().ToString("N"));

        /// <summary>
        /// A machine with the default clocks, unpaced.
        /// </summary>
        /// <returns>
        /// The machine; the caller resets it.
        /// </returns>
        public static TDV2215Machine New()
        {
            // The machine holds no firmware bytes of its own: fail the test with the standard text
            // when a required ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2215Machine));
            TDV2215Machine machine = new TDV2215Machine();
            Isolate(machine);
            machine.Cpu.ClockSpeed = 0;
            return machine;
        }

        /// <summary>
        /// A machine with a chosen 8253 input clock, unpaced.
        /// </summary>
        /// <param name="pitClockHz">
        /// The 8253 input clock in Hz.
        /// </param>
        /// <returns>
        /// The machine; the caller resets it.
        /// </returns>
        public static TDV2215Machine New(double pitClockHz)
        {
            // The machine holds no firmware bytes of its own: fail the test with the standard text
            // when a required ROM file is not installed.
            RetroCore.Testing.TestRoms.Require(typeof(TDV2215Machine));
            TDV2215Machine machine = new TDV2215Machine(pitClockHz);
            Isolate(machine);
            machine.Cpu.ClockSpeed = 0;
            return machine;
        }

        /// <summary>
        /// Cuts a test machine off from the owner's saved setup memory: sends every save to the scratch
        /// folder and puts the factory contents back in the chip, so the test starts from a known image
        /// whatever this box has on disk.
        /// </summary>
        /// <param name="machine">
        /// The machine to isolate, straight out of its constructor.
        /// </param>
        private static void Isolate(TDV2215Machine machine)
        {
            machine.NvramDirectoryOverride = NvramScratchDirectory;
            // The constructor already loaded the owner's image (it ran before this override existed),
            // so put the factory contents back. Tests that want a particular setup program it themselves.
            machine.ProgramFactorySetupMemory();
        }
    }
}
