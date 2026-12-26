//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;
using RetroCore.Common;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Machines.Sun3.Tests
{
    /// <summary>
    /// Where <see cref="Sun3Machine"/> reads its SunOS kernel symbol list from, and what it does
    /// when the file is not there.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with a made-up symbol list, so the
    /// user's own data folder is neither read nor written and Sun's list is not needed. The
    /// machine is built with no PROM file; it is never run.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class Sun3SymbolFileTests
    {
        /// <summary>A temporary data folder per test.</summary>
        private string _dataRoot = string.Empty;

        /// <summary>
        /// Makes a fresh, empty temporary data folder. It is not put in use here: each test does
        /// that itself.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _dataRoot = Path.Combine(Path.GetTempPath(), "Sun3SymbolFileTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dataRoot);
        }

        /// <summary>
        /// Removes the temporary data folder.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dataRoot))
            {
                Directory.Delete(_dataRoot, recursive: true);
            }
        }

        /// <summary>
        /// The symbol list is read from <c>Machines/Sun3/Symbols/sun3-sunos4.1.1.nm</c> under the
        /// data folder in use.
        /// </summary>
        [Test]
        public void The_symbol_file_path_is_in_the_machines_own_data_folder()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Assert.That(Sun3Machine.KernelSymbolFilePath,
                    Is.EqualTo(Path.Combine(_dataRoot, "Machines", "Sun3", "Symbols", "sun3-sunos4.1.1.nm")));
            }
        }

        /// <summary>
        /// With no symbol file the machine is built all the same. Its CPU has a symbol list that
        /// holds no names, and the machine does not make the Symbols folder.
        /// </summary>
        [Test]
        public void Built_with_no_symbol_file_the_machine_has_no_symbol_names()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                using Sun3Machine machine = new Sun3Machine();

                ISymbolProvider? sp = machine.M68K.SymbolProvider;
                Assert.That(sp, Is.Not.Null, "the CPU always has a symbol list, an empty one here");
                Assert.That(sp!.HasSymbols, Is.False);
                Assert.That(sp.TryResolveName("_start", out _), Is.False);
                Assert.That(Directory.Exists(Path.GetDirectoryName(Sun3Machine.KernelSymbolFilePath)!), Is.False,
                    "the machine does not make the Symbols folder");
            }
        }

        /// <summary>
        /// With no symbol file the machine says so in ONE log line, which names the file and the
        /// folder it was looked for in.
        /// </summary>
        [Test]
        public void Built_with_no_symbol_file_the_machine_says_so_once_in_the_log()
        {
            // Only lines about this test's own temporary folder count, so a machine built by
            // another test at the same moment cannot add a line here.
            List<string> lines = new List<string>();
            Logger.LogMessage listener = message =>
            {
                if (message.LogMessage.Contains(Sun3Machine.KernelSymbolFileName, StringComparison.Ordinal)
                    && message.LogMessage.Contains(_dataRoot, StringComparison.Ordinal))
                {
                    lines.Add(message.LogMessage);
                }
            };
            Logger.LogDestination before = Logger.GetDestination();
            Logger.LogLevel levelBefore = Logger.GetLogLevel();
            Logger.OnLogDebugMessage += listener;
            try
            {
                Logger.SetDestination(Logger.LogDestination.Event);
                Logger.SetLogLevel(Logger.LogLevel.Warning);
                using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
                {
                    using Sun3Machine machine = new Sun3Machine();
                    Assert.That(machine.M68K.SymbolProvider!.HasSymbols, Is.False);
                }
            }
            finally
            {
                Logger.OnLogDebugMessage -= listener;
                Logger.SetDestination(before);
                Logger.SetLogLevel(levelBefore);
            }

            Assert.That(lines.Count, Is.EqualTo(1), "one log line about the missing symbol list");
            Assert.That(lines[0], Does.Contain("not installed"));
            Assert.That(lines[0], Does.Contain(Path.Combine(_dataRoot, "Machines", "Sun3", "Symbols")));
            Assert.That(lines[0], Does.Contain("runs without symbol names"));
        }

        /// <summary>
        /// A symbol file in the machine's Symbols folder is loaded: its names resolve at the
        /// addresses in the file, with no offset added.
        /// </summary>
        [Test]
        public void A_symbol_file_in_the_Symbols_folder_is_loaded()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string path = Sun3Machine.KernelSymbolFilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // A made-up list in the format of nm: address, kind letter, name.
                File.WriteAllText(path, "0e004000 T _madeup_start\n0e004100 T _madeup_next\n");

                using Sun3Machine machine = new Sun3Machine();

                ISymbolProvider sp = machine.M68K.SymbolProvider!;
                Assert.That(sp.HasSymbols, Is.True);
                Assert.That(sp.EnumerateSymbols().Count, Is.EqualTo(2));
                Assert.That(sp.TryResolveName("_madeup_start", out SymbolEntry start), Is.True);
                Assert.That(start.Address, Is.EqualTo(0x0e004000u));
                Assert.That(sp.TryResolveAddress(0x0e004104u, out SymbolEntry near), Is.True);
                Assert.That(near.Name, Is.EqualTo("_madeup_next"));
                Assert.That(sp.EnumerateModules()[0].Name, Is.EqualTo("SunOS 4.1.1 vmunix (Sun-3)"));
            }
        }
    }
}
