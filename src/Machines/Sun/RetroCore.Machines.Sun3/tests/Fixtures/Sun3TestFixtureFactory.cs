//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun3.Tests.Fixtures
{
    /// <summary>
    /// Per-test-process static accessor that reads the Sun-3/60 boot PROM once
    /// through the ROM lookup (<see cref="TestRoms"/>) from the machine's ROMs
    /// folder in the data folder in use, and constructs
    /// <see cref="Sun3Machine"/> instances backed by those PROM bytes. No PROM
    /// bytes are in the repository; when the file is not there the test FAILS
    /// with the standard text (which file, which folders were searched).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every Sun-3 test fixture that previously called <c>new Sun3Machine("60")</c>
    /// (or any other configId) now calls <see cref="Create"/>. The
    /// PROM bytes are loaded once for the test-asm process lifetime.
    /// </para>
    /// <para>
    /// The single-shot byte[] is exposed via <see cref="PromBytes"/> so the
    /// few tests that previously spot-checked
    /// <c>Sun3BootRom.BootRomV3_0_1[N]</c> (the embedded byte[] that no
    /// longer exists) can compare against the bytes of the installed file
    /// instead. The byte SOURCE changed; the ASSERTIONS stay the same.
    /// </para>
    /// </remarks>
    public static class Sun3TestFixtureFactory
    {
        private static readonly object _gate = new object();
        private static byte[]? _promBytes;
        private static string _promPath = string.Empty;

        /// <summary>
        /// Bytes of the canonical Sun-3/60 v3.0.1 PROM, read from the
        /// machine's ROMs folder through the ROM lookup. Same bytes the <c>Sun3BootRom</c>
        /// embedded byte[] used to expose, now sourced from the installed file
        /// instead of a literal.
        /// </summary>
        public static byte[] PromBytes
        {
            get
            {
                EnsureUnpacked();
                return _promBytes!;
            }
        }

        /// <summary>Absolute path of the PROM file the ROM lookup found.</summary>
        public static string PromPath
        {
            get
            {
                EnsureUnpacked();
                return _promPath;
            }
        }

        /// <summary>
        /// Construct a <see cref="Sun3Machine"/> for <paramref name="configId"/>
        /// using the looked-up Sun-3/60 v3.0.1 PROM bytes. The PROM image is
        /// the same on every Sun-3 within-family variant -- the legacy
        /// emulator shares the same image across 3/50, 3/60, 3/75, ...
        /// </summary>
        /// <param name="configId">Sun-3 configId (see <see cref="Sun3Machine(string,byte[])"/>).</param>
        /// <returns>Constructed <see cref="Sun3Machine"/> with PROM bytes installed.</returns>
        public static Sun3Machine Create(string configId)
        {
            EnsureUnpacked();
            return new Sun3Machine(configId, _promBytes!);
        }

        /// <summary>
        /// Construct a default Sun-3/60 via <see cref="Create"/> -- the
        /// drop-in replacement for the legacy <c>new Sun3Machine()</c>.
        /// </summary>
        /// <returns>Constructed <see cref="Sun3Machine"/> wired for the Sun-3/60 variant.</returns>
        public static Sun3Machine CreateDefault()
        {
            return Create("60");
        }

        /// <summary>
        /// The Sun-3 machine folder in the data folder in use (it holds the ROMs
        /// folder; tests only read it), for callers that want to use
        /// <see cref="Sun3Machine.FromRomDirectory"/> directly (factory path)
        /// rather than going through <see cref="Create"/> (pre-loaded bytes
        /// path). Both produce identical machines -- the factory path also
        /// exercises the firmware-loader directory walk, which is what the
        /// PromLoad fixture asserts.
        /// </summary>
        public static string RomsRoot
        {
            get
            {
                return RetroCorePaths.GetMachineHome(typeof(Sun3Machine));
            }
        }

        // Reads the PROM once through the ROM lookup. The name is kept from when the bytes came
        // out of a zip: every accessor above calls it.
        private static void EnsureUnpacked()
        {
            if (_promBytes != null) return;
            lock (_gate)
            {
                if (_promBytes != null) return;
                IReadOnlyList<RomSlotResult> report = RomManager.Resolve(typeof(Sun3Machine));
                RomSlotResult? prom = null;
                for (int i = 0; i < report.Count; i++)
                {
                    if (string.Equals(report[i].Slot, Sun3Machine.PromSlot, StringComparison.OrdinalIgnoreCase))
                    {
                        prom = report[i];
                    }
                }
                if (prom == null)
                {
                    throw new InvalidOperationException("Sun3Machine declares no ROM slot named '" + Sun3Machine.PromSlot + "'.");
                }

                // Fails the test with the standard text when the file is not installed.
                byte[] bytes = TestRoms.Bytes(typeof(Sun3Machine), prom);
                _promPath = prom.ResolvedPath ?? string.Empty;
                _promBytes = bytes;
            }
        }
    }
}
