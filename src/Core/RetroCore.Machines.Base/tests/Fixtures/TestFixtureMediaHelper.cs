//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.IO.Compression;

namespace RetroCore.Machines.Base.Tests.Fixtures
{
    /// <summary>
    /// Shared NUnit fixture helper that unpacks a per-package test-fixture zip
    /// containing ROM images (and any first-boot media) into a temporary
    /// directory, returning the unpack path so test code can pass it to
    /// <see cref="MachineBase.TryLoadFirmwareByFilename(System.Type, string, System.Collections.Generic.IReadOnlyList{string}, out byte[], out string, RetroCore.Abstractions.Machines.MachineMediaType)"/>
    /// as <c>romsRoot</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>Convention -- per-package zip layout.</b></para>
    /// <para>
    /// Each NuGet machine package owns a single zip at the conventional path
    /// <c>PACKAGE-ROOT/test-fixtures/MACHINE-NAME-media.zip</c>.
    /// Example: <c>src/Machines/Sun/RetroCore.Machines.Sun3/test-fixtures/sun3-media.zip</c>.
    /// </para>
    /// <para>
    /// The helper locates the zip relative to the running test assembly using
    /// the standard NUnit output-directory layout
    /// <c>PKG/tests/bin/CONFIG/net10.0</c>. Walking up four
    /// levels lands on <c>PKG</c>; from there
    /// <c>test-fixtures/MACHINE-NAME-media.zip</c> is the canonical
    /// fixture location. No CWD assumption -- works from <c>dotnet test</c>,
    /// from the Test Explorer, and from CI runners.
    /// </para>
    /// <para>
    /// Layout inside the zip is flat -- a top-level set of files that the
    /// firmware loader scans by filename. The loader is fed the unpack
    /// directory as the <c>romsRoot</c> argument; the
    /// <c>[MediaDirectory(MachineMediaType.Firmware, "Roms")]</c> attribute on
    /// the concrete machine then resolves to
    /// <c>UNPACK-DIR/Roms/FILENAME</c>. The helper therefore
    /// unpacks the zip's contents under a <c>Roms</c> subdirectory of the
    /// temp dir so the existing
    /// <see cref="RetroCore.Abstractions.Machines.MediaDirectoryAttribute"/>
    /// resolution applies unchanged.
    /// </para>
    /// <para><b>Lifecycle.</b></para>
    /// <para>
    /// Construct the helper in <c>[OneTimeSetUp]</c> via
    /// <see cref="Unpack"/>, hold the resulting <see cref="TestFixtureMediaHelper"/>
    /// instance on the fixture, read <see cref="RomsRoot"/> from individual
    /// tests, and call <see cref="Dispose"/> (or <see cref="Cleanup"/>) from
    /// <c>[OneTimeTearDown]</c>. The instance owns its temp directory and
    /// deletes it on cleanup.
    /// </para>
    /// <example>
    /// <code>
    /// private TestFixtureMediaHelper _media = null!;
    ///
    /// [OneTimeSetUp]
    /// public void OneTimeSetUp()
    /// {
    ///     _media = TestFixtureMediaHelper.Unpack("sun3");
    /// }
    ///
    /// [OneTimeTearDown]
    /// public void OneTimeTearDown()
    /// {
    ///     _media?.Dispose();
    /// }
    ///
    /// [Test]
    /// public void LoadsPromFromZip()
    /// {
    ///     bool ok = MachineBase.TryLoadFirmwareByFilename(
    ///         typeof(Sun3Machine),
    ///         _media.RomsRoot,
    ///         new[] { "sun3_60_v3.0.1.bin" },
    ///         out byte[] data,
    ///         out string foundFilename);
    ///     Assert.That(ok, Is.True);
    /// }
    /// </code>
    /// </example>
    /// </remarks>
    public sealed class TestFixtureMediaHelper : IDisposable
    {
        private const string FixturesSubdir = "test-fixtures";
        private const string RomsSubdir = "Roms";

        private readonly string _tempDir;
        private readonly string _romsRoot;
        private readonly string _zipPath;
        private bool _disposed;

        /// <summary>
        /// Absolute path to the directory the host should pass to
        /// <c>MachineBase.TryLoadFirmwareByFilename</c> as <c>romsRoot</c>.
        /// Equivalent to <c>TEMP-DIR</c>; the zip contents live under
        /// <c>TEMP-DIR/Roms/</c> so the firmware loader's
        /// <c>[MediaDirectory(Firmware, "Roms")]</c> resolution finds them.
        /// </summary>
        public string RomsRoot => _romsRoot;

        /// <summary>
        /// Absolute path to the temporary unpack directory. Same as
        /// <see cref="RomsRoot"/> -- exposed separately so tests that
        /// expect a different <c>SubPath</c> (e.g. <c>Disks</c>) can pass
        /// <c>TempDir</c> instead and look up their own media.
        /// </summary>
        public string TempDir => _tempDir;

        /// <summary>
        /// Absolute path to the zip file the helper unpacked. Useful for
        /// diagnostic messages and for the smoke test that verifies the
        /// helper is reading from the conventional location.
        /// </summary>
        public string ZipPath => _zipPath;

        private TestFixtureMediaHelper(string tempDir, string romsRoot, string zipPath)
        {
            _tempDir = tempDir;
            _romsRoot = romsRoot;
            _zipPath = zipPath;
        }

        /// <summary>
        /// Locate <c>MACHINE-NAME-media.zip</c> via the package
        /// convention, unpack it into a fresh temp directory under
        /// <c>Roms/</c>, and return a helper that owns the lifetime of
        /// that temp dir.
        /// </summary>
        /// <param name="machineName">Lower-case machine short name -- the file <c>MACHINE-NAME-media.zip</c> must exist under the package's <c>test-fixtures/</c> folder.</param>
        /// <returns>Helper exposing <see cref="RomsRoot"/> for the firmware loader.</returns>
        /// <exception cref="FileNotFoundException">When the conventional zip is not found relative to the test assembly.</exception>
        /// <exception cref="ArgumentException">When <paramref name="machineName"/> is null or empty.</exception>
        public static TestFixtureMediaHelper Unpack(string machineName)
        {
            if (string.IsNullOrEmpty(machineName))
            {
                throw new ArgumentException("machineName must not be null or empty.", nameof(machineName));
            }

            string zipPath = ResolveZipPath(machineName);
            if (!File.Exists(zipPath))
            {
                throw new FileNotFoundException(
                    $"Test-fixture zip not found at the conventional path. Expected: {zipPath}",
                    zipPath);
            }

            string tempDir = Path.Combine(
                Path.GetTempPath(),
                "RetroCore-TestFixture-" + machineName + "-" + Guid.NewGuid().ToString("N"));
            string romsRoot = tempDir; // [MediaDirectory(Firmware, "Roms")] resolves <romsRoot>/Roms/
            string unpackDir = Path.Combine(romsRoot, RomsSubdir);
            Directory.CreateDirectory(unpackDir);

            ZipFile.ExtractToDirectory(zipPath, unpackDir, overwriteFiles: true);

            return new TestFixtureMediaHelper(tempDir, romsRoot, zipPath);
        }

        /// <summary>
        /// Locate <c>MACHINE-NAME-media.zip</c> via the package
        /// convention -- without unpacking -- and return the absolute path
        /// that the helper would unpack. Useful for diagnostic messages
        /// when a test wants to report the expected location.
        /// </summary>
        /// <param name="machineName">Lower-case machine short name.</param>
        /// <returns>Absolute path to the conventional zip location (file may or may not exist).</returns>
        public static string ResolveZipPath(string machineName)
        {
            if (string.IsNullOrEmpty(machineName))
            {
                throw new ArgumentException("machineName must not be null or empty.", nameof(machineName));
            }

            // Resolve the package root using the test-assembly location.
            // Standard NUnit layout: <pkg>/tests/bin/<Config>/net10.0/<asm>.dll
            // Walking up four levels lands on <pkg>.
            string asmDir = Path.GetDirectoryName(typeof(TestFixtureMediaHelper).Assembly.Location) ?? string.Empty;
            string packageRoot = Path.GetFullPath(Path.Combine(asmDir, "..", "..", "..", ".."));
            return Path.Combine(packageRoot, FixturesSubdir, machineName + "-media.zip");
        }

        /// <summary>
        /// Delete the temp directory and any unpacked files. Safe to call
        /// multiple times. Errors during cleanup are swallowed so they
        /// can't mask a real test failure.
        /// </summary>
        public void Cleanup()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (Directory.Exists(_tempDir))
                {
                    Directory.Delete(_tempDir, recursive: true);
                }
            }
            catch (Exception)
            {
                // Swallow -- temp-dir cleanup failure must not fail tests.
            }
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Cleanup();
        }
    }
}
