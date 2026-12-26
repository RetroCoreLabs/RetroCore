//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using RetroCore.Chips.NationalSemi;
using RetroCore.Machines.Base.Tests.Fixtures;

namespace RetroCore.Machines.Sun2.Tests.Fixtures
{
    /// <summary>
    /// Per-test-process static accessor that unpacks the
    /// <c>src/Machines/Sun/RetroCore.Machines.Sun2/test-fixtures/sun2-media.zip</c>
    /// once via <see cref="TestFixtureMediaHelper"/> and constructs
    /// <see cref="Sun2Machine"/> instances backed by the unpacked PROM bytes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The zip ships three PROM images -- the Multibus Rev 1.0F (64 KB), the
    /// alternate Multibus Rev R (32 KB), and the VMEbus Rev Q (32 KB) --
    /// verbatim copies of the legacy
    /// <c>Emulated.Machines/Sun/Sun2/ROMChips/*.cs</c> byte[] literals.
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
        private static TestFixtureMediaHelper? _media;
        private static byte[]? _multibusPromBytes;
        private static byte[]? _multibusAltPromBytes;
        private static byte[]? _vmePromBytes;
        private static string _romsRoot = string.Empty;

        /// <summary>
        /// Bytes of the canonical Sun-2/120 Multibus Rev 1.0F PROM
        /// (64 KB), unpacked from the per-package test-fixture zip.
        /// Equivalent to the legacy embedded
        /// <c>Sun2BootRomMulti.Image</c> byte[].
        /// </summary>
        public static byte[] MultibusPromBytes
        {
            get
            {
                EnsureUnpacked();
                return _multibusPromBytes!;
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
                EnsureUnpacked();
                return _multibusAltPromBytes!;
            }
        }

        /// <summary>
        /// Bytes of the canonical Sun-2/50 VMEbus Rev Q PROM (32 KB),
        /// unpacked from the per-package test-fixture zip. Equivalent
        /// to the legacy embedded <c>Sun2BootRomVme.Image</c> byte[].
        /// </summary>
        public static byte[] VmePromBytes
        {
            get
            {
                EnsureUnpacked();
                return _vmePromBytes!;
            }
        }

        /// <summary>
        /// Unpack-directory root passed to
        /// <see cref="Sun2Machine.FromRomDirectory"/> -- the firmware loader
        /// resolves PROMs under ROMSROOT/Roms/.
        /// </summary>
        public static string RomsRoot
        {
            get
            {
                EnsureUnpacked();
                return _romsRoot;
            }
        }

        /// <summary>
        /// Construct a <see cref="Sun2Machine"/> for <paramref name="configId"/>
        /// using the unpacked per-variant PROM bytes. Multibus configIds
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
            EnsureUnpacked();
            Sun2MachineConfig cfg = Sun2MachineConfig.ForVariant(Sun2MachineConfig.ParseConfigId(configId));
            byte[] image = cfg.BusType == Sun2BusType.Multibus ? _multibusPromBytes! : _vmePromBytes!;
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

        private static void EnsureUnpacked()
        {
            if (_multibusPromBytes != null) return;
            lock (_gate)
            {
                if (_multibusPromBytes != null) return;
                _media = TestFixtureMediaHelper.Unpack("sun2");
                _romsRoot = _media.RomsRoot;
                _multibusPromBytes = ReadOrThrow(Sun2Machine.MultibusPromFilename);
                _multibusAltPromBytes = ReadOrThrow(Sun2Machine.MultibusPromAltFilename);
                _vmePromBytes = ReadOrThrow(Sun2Machine.VmePromFilename);

                AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                {
                    Interlocked.Exchange(ref _media, null)?.Cleanup();
                };
            }
        }

        private static byte[] ReadOrThrow(string filename)
        {
            string path = Path.Combine(_media!.RomsRoot, "Roms", filename);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    $"Sun-2 PROM not found in unpacked fixture. Expected: {path}",
                    path);
            }
            return File.ReadAllBytes(path);
        }
    }
}
