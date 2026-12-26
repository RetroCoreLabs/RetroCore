//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Chips.NationalSemi;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.Sun2.Tests.Fixtures
{
    /// <summary>
    /// Per-test-process static accessor that reads the Sun-2 boot PROMs once
    /// through the ROM lookup (<see cref="TestRoms"/>) from the machine's ROMs
    /// folder in the data folder in use, and constructs
    /// <see cref="Sun2Machine"/> instances backed by those PROM bytes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No PROM bytes are in the repository. The three PROM images -- the Multibus
    /// Rev 1.0F (64 KB), the alternate Multibus Rev R (32 KB), and the VMEbus
    /// Rev Q (32 KB), verbatim copies of the legacy
    /// <c>Emulated.Machines/Sun/Sun2/ROMChips/*.cs</c> byte[] literals -- are
    /// files the user puts in that folder. When one is not there, the test that
    /// asks for it FAILS with the standard text (which file, which folders
    /// were searched); it is never skipped.
    /// </para>
    /// <para>
    /// <see cref="Create"/> picks the per-variant PROM (Multibus 1.0F for
    /// the Sun-2/120, VMEbus Q for the Sun-2/50) so existing tests that
    /// were written against the embedded byte[] arrays see the same bytes.
    /// </para>
    /// </remarks>
    public static class Sun2TestFixtureFactory
    {
        private static readonly object _gate = new object();
        private static byte[]? _multibusPromBytes;
        private static byte[]? _multibusAltPromBytes;
        private static byte[]? _vmePromBytes;

        /// <summary>
        /// Bytes of the canonical Sun-2/120 Multibus Rev 1.0F PROM
        /// (64 KB), read from the machine's ROMs folder through the ROM lookup.
        /// Equivalent to the legacy embedded
        /// <c>Sun2BootRomMulti.Image</c> byte[].
        /// </summary>
        public static byte[] MultibusPromBytes
        {
            get
            {
                if (_multibusPromBytes == null)
                {
                    lock (_gate)
                    {
                        _multibusPromBytes ??= OneFile(typeof(Sun2Machine), Sun2Machine.MultibusPromFilename, 65536, "04b2f4a8ca50b7eb470cade5f8febf78");
                    }
                }
                return _multibusPromBytes;
            }
        }

        /// <summary>
        /// Bytes of the alternate Sun-2/120 Multibus Rev R PROM (32 KB).
        /// Carried for completeness -- the running machine prefers the
        /// 1.0F image, but the byte source must round-trip the legacy
        /// alternate carried by <c>Emulated.Machines/Sun/Sun2/ROMChips/
        /// Sun2_multi_bootrom_R.cs</c>.
        /// </summary>
        public static byte[] MultibusAltPromBytes
        {
            get
            {
                if (_multibusAltPromBytes == null)
                {
                    lock (_gate)
                    {
                        _multibusAltPromBytes ??= OneFile(typeof(Sun2Machine), Sun2Machine.MultibusPromAltFilename, 32768, "ff07ea27859ea275e0789edc1cfa057f");
                    }
                }
                return _multibusAltPromBytes;
            }
        }

        /// <summary>
        /// Bytes of the canonical Sun-2/50 VMEbus Rev Q PROM (32 KB),
        /// read from the machine's ROMs folder through the ROM lookup. Equivalent
        /// to the legacy embedded <c>Sun2BootRomVme.Image</c> byte[].
        /// </summary>
        public static byte[] VmePromBytes
        {
            get
            {
                if (_vmePromBytes == null)
                {
                    lock (_gate)
                    {
                        _vmePromBytes ??= OneFile(typeof(Sun2Model50Machine), Sun2Machine.VmePromFilename, 32768, "7c3c88f21e215bb41c88abd8b70e2d9e");
                    }
                }
                return _vmePromBytes;
            }
        }

        /// <summary>
        /// The folder passed to
        /// <see cref="Sun2Machine.FromRomDirectory"/>: the Sun-2 machine folder in the
        /// data folder in use -- the ROM lookup
        /// resolves PROMs under ROMSROOT/ROMs/. Tests only read it.
        /// </summary>
        public static string RomsRoot
        {
            get
            {
                return RetroCorePaths.GetMachineHome(typeof(Sun2Machine));
            }
        }

        /// <summary>
        /// Construct a <see cref="Sun2Machine"/> for <paramref name="configId"/>
        /// using the looked-up per-variant PROM bytes. Multibus configIds
        /// ("120") get the 1.0F PROM; VMEbus configIds ("50") get the Q PROM.
        /// </summary>
        /// <param name="configId">Sun-2 configId (see <see cref="Sun2Machine(string,byte[])"/>).</param>
        /// <returns>Constructed <see cref="Sun2Machine"/>.</returns>
        /// <remarks>
        /// The time-of-day clock runs on <see cref="TestClock"/>, not the host's wall clock, so a
        /// test sees the same times on every run.
        /// </remarks>
        public static Sun2Machine Create(string configId)
        {
            return Create(configId, TestClock);
        }

        /// <summary>
        /// Construct a <see cref="Sun2Machine"/> for <paramref name="configId"/> with the given
        /// time-of-day clock source.
        /// </summary>
        /// <param name="configId">Sun-2 configId (see <see cref="Sun2Machine(string,byte[],MM58167BClockSource)"/>).</param>
        /// <param name="clock">
        /// Where the MM58167B takes its time; <see cref="MM58167BClockSource.Host"/> for the host's
        /// wall clock, as the app uses.
        /// </param>
        /// <returns>Constructed <see cref="Sun2Machine"/>.</returns>
        public static Sun2Machine Create(string configId, MM58167BClockSource clock)
        {
            Sun2MachineConfig cfg = Sun2MachineConfig.ForVariant(Sun2MachineConfig.ParseConfigId(configId));
            byte[] image = cfg.BusType == Sun2BusType.Multibus ? MultibusPromBytes : VmePromBytes;
            return new Sun2Machine(configId, image, clock);
        }

        /// <summary>
        /// The time-of-day clock every test machine gets: noon on 1 June 1989, moving one second
        /// per million machine clocks.
        /// </summary>
        /// <remarks>
        /// The Sun-2 clocks the MM58167B once per CPU instruction. One million per second is a
        /// round number chosen for the tests, not a measured 68010 instruction rate; what matters
        /// is that the SunOS tod0 probe (two reads about 3000 instructions apart) sees the
        /// millisecond counter move, and 3000 clocks is 3 ms at this rate.
        /// </remarks>
        public static readonly MM58167BClockSource TestClock =
            MM58167BClockSource.Machine(new DateTime(1989, 6, 1, 12, 0, 0), 1_000_000);

        /// <summary>
        /// Construct a default Sun-2/120 via <see cref="Create"/> -- the
        /// drop-in replacement for the legacy <c>new Sun2Machine()</c>.
        /// </summary>
        /// <returns>Constructed <see cref="Sun2Machine"/> wired for the Sun-2/120 variant.</returns>
        public static Sun2Machine CreateDefault()
        {
            return Create("120");
        }

        /// <summary>
        /// Gives the bytes of one named PROM file from the Sun-2 ROMs folder, through the ROM
        /// lookup, and fails the test with the standard text when it is not there or is not the
        /// known image.
        /// </summary>
        /// <remarks>
        /// The Sun-2/120's own slot takes Rev 1.0F or else Rev R, so asking the slot would give
        /// whichever is found first. A test that names one revision must get that revision: the
        /// same lookup is run here for the one file, with its size and MD5.
        /// </remarks>
        /// <param name="machineType">The model's class (it names the ROM folders).</param>
        /// <param name="fileName">The PROM file's name.</param>
        /// <param name="size">The file's size in bytes.</param>
        /// <param name="md5">The file's MD5, lower case.</param>
        /// <returns>The PROM bytes.</returns>
        private static byte[] OneFile(Type machineType, string fileName, int size, string md5)
        {
            MachineRomAttribute slot = new MachineRomAttribute(Sun2Machine.PromSlot)
            {
                Required = true,
                Description = "Sun-2 boot PROM " + fileName,
                Files = new[] { fileName },
                Sizes = new[] { size },
                Md5 = new[] { md5 },
            };
            RomSlotResult result = RomManager.ResolveSlot(machineType, slot, null, null, searchSubfolders: false);
            return TestRoms.Bytes(machineType, result);
        }
    }
}
