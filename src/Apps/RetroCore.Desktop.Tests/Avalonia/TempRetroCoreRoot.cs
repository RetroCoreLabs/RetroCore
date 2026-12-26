//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Abstractions.Paths;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// A temporary RetroCore root for one test: a fresh folder, given to RetroCorePaths as both the
    /// data root and the hidden folder while the scope is open
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>), and the earlier folders put back on
    /// dispose. Until 2026-12-04 this set the <c>RETROCORE_ROOT</c> environment variable; the pointer
    /// file replaced it and nothing reads it any more.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Use it with <c>using</c> at the top of the test body, so the root is put back where it was
    /// opened. Under Avalonia.Headless.NUnit 12.1.3 with NUnit 4.5.1 <c>[SetUp]</c> and
    /// <c>[TearDown]</c> both run under <c>[AvaloniaTest]</c> (measured 2026-12-02: setup, test,
    /// teardown, for each of two tests). Under 11.3.11 with NUnit 3.14 TearDown never ran: the
    /// package replaced NUnit's SetUp and TearDown callbacks with ones that only queued the real
    /// method, and the TearDown was queued after the queue had been run.
    /// Measured 2026-10-31: the picker fixture left 9 temp roots per run and the variable kept
    /// pointing at the last one, so every later test in the process looked for its ROMs and disks
    /// under a picker temp folder and failed. See <c>Nuget/BUGS.md</c>.
    /// </para>
    /// <para>
    /// The earlier folders are put back first thing on dispose, before the folder is deleted, so a folder
    /// that cannot be deleted can never leak the root into the next test. A delete that fails is
    /// reported as the test's failure: it means a worker still holds a file after the window closed.
    /// </para>
    /// </remarks>
    internal sealed class TempRetroCoreRoot : IDisposable
    {
        private readonly RetroCorePaths.FoldersScope _savedRoot;

        private bool _disposed;

        private TempRetroCoreRoot(string path, RetroCorePaths.FoldersScope savedRoot)
        {
            Path = path;
            _savedRoot = savedRoot;
        }

        /// <summary>
        /// The root folder: <c>Machines\...</c> lives under it while the scope is open.
        /// </summary>
        public string Path { get; }

        /// <summary>
        /// Makes a fresh root under the user's temp folder and points RetroCore at it.
        /// </summary>
        /// <param name="prefix">
        /// The folder name that groups this fixture's roots, so a leftover can be told apart.
        /// </param>
        /// <returns>
        /// The open scope.
        /// </returns>
        public static TempRetroCoreRoot Create(string prefix)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            RetroCorePaths.FoldersScope saved = RetroCorePaths.UseFoldersUntilDisposed(path, path);
            return new TempRetroCoreRoot(path, saved);
        }

        /// <summary>
        /// Makes a fresh root like <see cref="Create"/>, with one machine's ROM files copied in
        /// from the user's own data folder first, for a test that needs that machine to run its
        /// firmware. A machine holds no ROM bytes of its own, so in an empty root it only shows
        /// the missing-ROM notice. The test fails with the standard text (which file, which
        /// folders were searched) when a required ROM is not installed.
        /// </summary>
        /// <param name="prefix">
        /// The folder name that groups this fixture's roots, so a leftover can be told apart.
        /// </param>
        /// <param name="machineType">
        /// The machine class whose ROM files the root gets.
        /// </param>
        /// <returns>
        /// The open scope.
        /// </returns>
        public static TempRetroCoreRoot CreateWithRoms(string prefix, Type machineType)
        {
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), prefix, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            try
            {
                // Copied BEFORE the root is pointed at the new folder: the copy reads the ROMs
                // from the data folder in use, which must still be the user's own.
                RetroCore.Testing.TestRoms.CopyInto(path, machineType);
            }
            catch
            {
                // Nothing was started; do not leave the empty folder behind. The failure goes on.
                Directory.Delete(path, recursive: true);
                throw;
            }
            RetroCorePaths.FoldersScope saved = RetroCorePaths.UseFoldersUntilDisposed(path, path);
            return new TempRetroCoreRoot(path, saved);
        }

        /// <summary>
        /// Puts the earlier folders back, then deletes the folder.
        /// </summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _savedRoot.Dispose();
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
