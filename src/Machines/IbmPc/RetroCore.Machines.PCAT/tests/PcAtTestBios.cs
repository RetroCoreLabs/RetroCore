//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Testing;

namespace RetroCore.Machines.PCAT.Tests
{
    /// <summary>
    /// Builds a PC/AT machine for a test with a system BIOS the test NAMES.
    /// </summary>
    /// <remarks>
    /// <para>A machine built with <c>new PcAt286Machine()</c> takes whichever BIOS the
    /// ROM manager finds first, and the user's <c>roms.override.json</c> in the PC/AT
    /// machine folder wins over that. That file is the user's own choice in the desktop
    /// app, so a test that runs BIOS code must not depend on what it says. Found
    /// 2026-11-03: an override naming the Award 286 BIOS made the 486 boot tests run a
    /// 286 BIOS and fail, and the tests that used to WRITE that file and delete it again
    /// could leave it behind or delete the user's own.</para>
    /// <para>Every builder here takes the file name of the BIOS the test needs, checks
    /// that the file is in the PC/AT ROMs folder (the test FAILS with the path when it is
    /// not), and selects it with the machine's own <c>--rom:bios=PATH</c> option. That
    /// option is held by the machine object only, so nothing on disk is written and the
    /// user's override file is neither read for the BIOS nor changed.</para>
    /// <para>The VGA option ROM slot is not pinned here: the machine has no option to
    /// select it, and the override file the desktop app writes names only the BIOS.</para>
    /// </remarks>
    internal static class PcAtTestBios
    {
        /// <summary>The Award 286 BIOS, the 286's default (first file in its ROM list).</summary>
        public const string Award286 = "sweep_award286.rom";

        /// <summary>The DTK 386 BIOS, the 386's default (first file in its ROM list).</summary>
        public const string Dtk386 = "3cto001.bin";

        /// <summary>The LGPL Bochs rombios, the 486's default (first file in its ROM list). It uses CPUID.</summary>
        public const string Bochs = "BIOS-bochs-latest.rom";

        /// <summary>The SysVue / OpenAT diagnostic BIOS. Not in any ROM list; a test selects it by name.</summary>
        public const string SysVue = "atbios.rom";

        /// <summary>The PC/AT ROMs folder in the user's media root.</summary>
        public static string RomsFolder => Path.Combine(RetroCorePaths.GetMachineHome(typeof(PcAt286Machine)), "ROMs");

        /// <summary>Where a BIOS belongs, whether it is there or not.</summary>
        /// <param name="bios">A file name in <see cref="RomsFolder"/>.</param>
        /// <returns>The full path.</returns>
        public static string Wanted(string bios) => Path.Combine(RomsFolder, bios);

        /// <summary>
        /// A system BIOS in a collection of BIOS files that has one folder for each board. The environment
        /// variable PCAT_ROM_LIBRARY names the collection.
        /// </summary>
        /// <param name="board">The board's folder.</param>
        /// <param name="file">The file in it.</param>
        /// <returns>The full path; it does not exist when the variable is not set.</returns>
        public static string InLibrary(string board, string file)
        {
            string? library = Environment.GetEnvironmentVariable("PCAT_ROM_LIBRARY");
            return Path.Combine(string.IsNullOrWhiteSpace(library) ? "PCAT_ROM_LIBRARY-is-not-set" : library, board, file);
        }

        /// <summary>What a test says when a file it needs is not there.</summary>
        /// <param name="path">Where the test looked.</param>
        /// <returns>The text.</returns>
        public static string Missing(string path) => "ROM not installed. Wanted: " + path + ". Put the file there to run this test.";

        /// <summary>Full path of a BIOS the test needs; fails the test when the file is not there.</summary>
        /// <param name="bios">A file name in <see cref="RomsFolder"/>, or a full path.</param>
        /// <returns>The full path.</returns>
        public static string PathOf(string bios)
        {
            string path = Path.IsPathRooted(bios) ? bios : Path.Combine(RomsFolder, bios);
            Assert.That(File.Exists(path), Is.True, "This test needs the BIOS " + Path.GetFileName(path) + " at " + path);
            return path;
        }

        /// <summary>A 286 AT with the named BIOS.</summary>
        /// <param name="bios">A file name in <see cref="RomsFolder"/>, or a full path.</param>
        /// <returns>The machine, BIOS installed, after a reset.</returns>
        public static PcAt286Machine New286(string bios)
        {
            return Use(new PcAt286Machine(), bios);
        }

        /// <summary>A 386 AT with the named BIOS.</summary>
        /// <param name="bios">A file name in <see cref="RomsFolder"/>, or a full path.</param>
        /// <returns>The machine, BIOS installed, after a reset.</returns>
        public static PcAt386Machine New386(string bios)
        {
            return Use(new PcAt386Machine(), bios);
        }

        /// <summary>A 486 AT with the named BIOS.</summary>
        /// <param name="bios">A file name in <see cref="RomsFolder"/>, or a full path.</param>
        /// <returns>The machine, BIOS installed, after a reset.</returns>
        public static PcAt486Machine New486(string bios)
        {
            return Use(new PcAt486Machine(), bios);
        }

        /// <summary>Select the named BIOS on <paramref name="machine"/> and check it is the one installed.</summary>
        /// <typeparam name="T">The PC/AT model.</typeparam>
        /// <param name="machine">A freshly built machine.</param>
        /// <param name="bios">A file name in <see cref="RomsFolder"/>, or a full path.</param>
        /// <returns><paramref name="machine"/>.</returns>
        public static T Use<T>(T machine, string bios) where T : PcAtMachineBase
        {
            string path = PathOf(bios);
            machine.ConfigureFromArgs(new[] { "--rom:bios=" + path });
            IReadOnlyList<RomSlotResult> report = machine.RomReport;
            string? installed = null;
            for (int i = 0; i < report.Count; i++)
            {
                if (report[i].Slot == "bios" && report[i].IsSatisfied) installed = report[i].ResolvedPath;
            }
            Assert.That(installed, Is.Not.Null, "the BIOS " + path + " was not accepted by the machine");
            Assert.That(Path.GetFullPath(installed!), Is.EqualTo(Path.GetFullPath(path)).IgnoreCase, "the BIOS installed is not the one the test named");
            OsTestReport.Current?.Option("Machine class", machine.GetType().Name);
            OsTestReport.Current?.Option("BIOS", Path.GetFileName(path));
            return machine;
        }

        /// <summary>
        /// Give <paramref name="machine"/> <paramref name="kb"/> KiB of RAM above 1 MB (the
        /// <c>--ext-ram=KB</c> setting) and check it took. For an OS that needs more than the
        /// 4 MB default, such as the QNX 4.0 demo floppy (it stops with "Not enough memory"
        /// below 8000 KB).
        /// </summary>
        /// <typeparam name="T">The PC/AT model.</typeparam>
        /// <param name="machine">The machine.</param>
        /// <param name="kb">KiB above 1 MB, 0 to the model's maximum.</param>
        /// <returns><paramref name="machine"/>.</returns>
        public static T WithExtendedRam<T>(T machine, int kb) where T : PcAtMachineBase
        {
            machine.ConfigureFromArgs(new[] { "--ext-ram=" + kb.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            Assert.That(machine.ExtendedRamKb, Is.EqualTo(kb), "the machine did not take --ext-ram=" + kb);
            OsTestReport.Current?.Option("Extended memory", kb.ToString(System.Globalization.CultureInfo.InvariantCulture) + " KB");
            return machine;
        }
    }
}
