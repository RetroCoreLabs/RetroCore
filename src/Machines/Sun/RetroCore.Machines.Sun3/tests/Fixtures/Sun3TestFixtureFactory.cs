//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Threading;
using RetroCore.Machines.Base.Tests.Fixtures;

namespace RetroCore.Machines.Sun3.Tests.Fixtures
{
    /// <summary>
    /// Per-test-process static accessor that unpacks the
    /// <c>src/Machines/Sun/RetroCore.Machines.Sun3/test-fixtures/sun3-media.zip</c>
    /// once via <see cref="TestFixtureMediaHelper"/> and constructs
    /// <see cref="Sun3Machine"/> instances backed by the unpacked PROM bytes.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every Sun-3 test fixture that previously called <c>new Sun3Machine("60")</c>
    /// (or any other configId) now calls <see cref="Create"/>. The unpacked
    /// PROM bytes are loaded once for the test-asm process lifetime; the
    /// <see cref="TestFixtureMediaHelper"/> registers a process-exit hook to
    /// clean up the temp directory.
    /// </para>
    /// <para>
    /// The single-shot byte[] is exposed via <see cref="PromBytes"/> so the
    /// few tests that previously spot-checked
    /// <c>Sun3BootRom.BootRomV3_0_1[N]</c> (the embedded byte[] that no
    /// longer exists) can compare against the bytes unpacked from the zip
    /// instead. The byte SOURCE changed; the ASSERTIONS stay the same.
    /// </para>
    /// </remarks>
    public static class Sun3TestFixtureFactory
    {
        private static readonly object _gate = new object();
        private static TestFixtureMediaHelper? _media;
        private static byte[]? _promBytes;
        private static string _promPath = string.Empty;

        /// <summary>
        /// Bytes of the canonical Sun-3/60 v3.0.1 PROM, unpacked from the
        /// per-package test-fixture zip. Same bytes the <c>Sun3BootRom</c>
        /// embedded byte[] used to expose, now sourced from the zip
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

        /// <summary>Absolute path of the PROM file inside the unpacked fixture directory.</summary>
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
        /// using the unpacked Sun-3/60 v3.0.1 PROM bytes. The PROM image is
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
        /// Resolve the unpacked roms directory for callers that want to use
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
                EnsureUnpacked();
                return _media!.RomsRoot;
            }
        }

        private static void EnsureUnpacked()
        {
            if (_promBytes != null) return;
            lock (_gate)
            {
                if (_promBytes != null) return;
                _media = TestFixtureMediaHelper.Unpack("sun3");
                _promPath = Path.Combine(_media.RomsRoot, "Roms", Sun3Machine.Sun3_60PromFilename);
                if (!File.Exists(_promPath))
                {
                    throw new FileNotFoundException(
                        $"Sun-3 PROM not found in unpacked fixture. Expected: {_promPath}",
                        _promPath);
                }
                _promBytes = File.ReadAllBytes(_promPath);

                // Best-effort cleanup at process exit. Test fixtures could
                // also call _media.Cleanup() explicitly but a single shared
                // unpack across every Sun-3 test fixture is simpler than
                // threading a OneTimeTearDown through each one.
                AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                {
                    Interlocked.Exchange(ref _media, null)?.Cleanup();
                };
            }
        }
    }
}
