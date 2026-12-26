//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

using NUnit.Framework;

using RetroCore.Abstractions.Paths;
using RetroCore.Common;
using RetroCore.Debugger.Abstractions.Symbols;

namespace RetroCore.Machines.MacIIci.Tests
{
    /// <summary>
    /// Where <see cref="MacIIciMachine"/> reads its ROM symbol list from, and what it does when
    /// the file is not there.
    /// </summary>
    /// <remarks>
    /// Every test runs in a temporary data folder
    /// (<see cref="RetroCorePaths.UseFoldersUntilDisposed"/>) with a made-up symbol list, so the
    /// user's own data folder is neither read nor written and Apple's list is not needed. The
    /// machine is built with no ROM file; it is never run.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public sealed class MacIIciSymbolFileTests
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
            _dataRoot = Path.Combine(Path.GetTempPath(), "MacIIciSymbolFileTests_" + Guid.NewGuid().ToString("N"));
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
        /// The symbol list is read from <c>Machines/Macintosh/Symbols/MacintoshIIci.symmap</c>
        /// under the data folder in use.
        /// </summary>
        [Test]
        public void The_symbol_file_path_is_in_the_machines_own_data_folder()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                Assert.That(MacIIciMachine.RomSymbolFilePath,
                    Is.EqualTo(Path.Combine(_dataRoot, "Machines", "Macintosh", "Symbols", "MacintoshIIci.symmap")));
            }
        }

        /// <summary>
        /// With no symbol file the machine is built all the same. Its CPU has a symbol list that
        /// holds no names, and nothing is made in the data folder.
        /// </summary>
        [Test]
        public void Built_with_no_symbol_file_the_machine_has_no_symbol_names()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                MacIIciMachine machine = new MacIIciMachine();

                ISymbolProvider? sp = machine.Cpu68030.SymbolProvider;
                Assert.That(sp, Is.Not.Null, "the CPU always has a symbol list, an empty one here");
                Assert.That(sp!.HasSymbols, Is.False);
                Assert.That(sp.TryResolveName("GOTM", out _), Is.False);
                Assert.That(Directory.Exists(Path.GetDirectoryName(MacIIciMachine.RomSymbolFilePath)!), Is.False,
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
                if (message.LogMessage.Contains(MacIIciMachine.RomSymbolFileName, StringComparison.Ordinal)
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
                    MacIIciMachine machine = new MacIIciMachine();
                    Assert.That(machine.Cpu68030.SymbolProvider!.HasSymbols, Is.False);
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
            Assert.That(lines[0], Does.Contain(Path.Combine(_dataRoot, "Machines", "Macintosh", "Symbols")));
            Assert.That(lines[0], Does.Contain("runs without symbol names"));
        }

        /// <summary>
        /// A symbol file in the machine's Symbols folder is loaded: its names resolve at the ROM
        /// base (0x40000000) plus the offset in the file.
        /// </summary>
        [Test]
        public void A_symbol_file_in_the_Symbols_folder_is_loaded_at_the_rom_base()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string path = MacIIciMachine.RomSymbolFilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, MadeUpSymbolList());

                MacIIciMachine machine = new MacIIciMachine();

                ISymbolProvider sp = machine.Cpu68030.SymbolProvider!;
                Assert.That(sp.HasSymbols, Is.True);
                Assert.That(sp.EnumerateSymbols().Count, Is.EqualTo(2));
                Assert.That(sp.TryResolveName("MADEUPONE", out SymbolEntry one), Is.True);
                Assert.That(one.Address, Is.EqualTo(0x40000100u));
                Assert.That(sp.TryResolveName("MADEUPTWO", out SymbolEntry two), Is.True);
                Assert.That(two.Address, Is.EqualTo(0x40000200u));
                Assert.That(sp.EnumerateModules()[0].Name, Is.EqualTo("MacintoshIIci ROM"));
            }
        }

        /// <summary>
        /// A file that is there but is not a symbol list is an error, not passed over: building
        /// the machine throws, and the text names the file.
        /// </summary>
        [Test]
        public void A_symbol_file_that_is_not_a_symbol_list_is_an_error_that_names_the_file()
        {
            using (RetroCorePaths.UseFoldersUntilDisposed(_dataRoot, _dataRoot))
            {
                string path = MacIIciMachine.RomSymbolFilePath;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, Encoding.ASCII.GetBytes("this is not a symbol list, only some text"));

                InvalidDataException? error = Assert.Throws<InvalidDataException>(() => new MacIIciMachine());

                Assert.That(error!.Message, Does.Contain(path));
            }
        }

        /// <summary>
        /// Builds a made-up symbol list in the file format the machine reads (header 'MSYM',
        /// version 1; two records of address, name offset and kind; then the names): MADEUPONE at
        /// ROM offset 0x100 and MADEUPTWO at ROM offset 0x200.
        /// </summary>
        /// <returns>The bytes of the file.</returns>
        private static byte[] MadeUpSymbolList()
        {
            byte[] names = Encoding.ASCII.GetBytes("MADEUPONE\0MADEUPTWO\0");
            const int headerSize = 16;
            const int recordSize = 9;
            byte[] file = new byte[headerSize + (2 * recordSize) + names.Length];
            Span<byte> span = file;
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(0, 4), 0x4D59534Du);   // 'MSYM'
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(4, 2), 1);             // version
            BinaryPrimitives.WriteUInt16LittleEndian(span.Slice(6, 2), 0);             // machine number, not used
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), 2);             // two symbols
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(12, 4), (uint)names.Length);

            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(headerSize, 4), 0x100u);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(headerSize + 4, 4), 0u);   // name at offset 0
            file[headerSize + 8] = 1;                                                      // an entry point

            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(headerSize + recordSize, 4), 0x200u);
            BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(headerSize + recordSize + 4, 4), 10u); // after "MADEUPONE\0"
            file[headerSize + recordSize + 8] = 1;

            names.CopyTo(span.Slice(headerSize + (2 * recordSize)));
            return file;
        }
    }
}
