//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Testing;
using NUnit.Framework;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// The character-rom option: which character ROM versions it offers, and that the one picked
    /// is the one the machine reads.
    /// </summary>
    /// <remarks>
    /// <para>Asked for 2026-11-17: the machine configuration window gets a dropdown of the C128
    /// character ROMs (standard 390059-01, Norwegian, and any other version present). Ronny's
    /// ROM folder holds the standard one as characters.bin with the Norwegian one beside it as
    /// characters.norwegian.bin.bak; the test folder below is laid out the same way, so the
    /// Norwegian file is only found by its checksum.</para>
    /// <para>Both versions, and the BASIC and KERNAL ROMs, are read from the C128 ROM folder of
    /// the data folder in use through the ROM helper for tests (TestRoms), each character ROM
    /// version by its name; a missing one fails the test.</para>
    /// <para>Each test makes its own RetroCore root and gives it to RetroCorePaths for the
    /// duration, inside the test body.</para>
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class C128CharacterRomChoiceTests
    {
        private const string NorwegianSha1 = "8875db19c12da68cfb14709bd9ab524e140b3197";
        private const string StandardSha1 = "29ed066d513f2d5c09ff26d9166ba23c2afb2b3f";

        /// <summary>
        /// The option lists the usual file first (named by its checksum), then the Norwegian ROM
        /// found by checksum under a name that does not follow the rule, then a user's own file found
        /// by the name rule; a text file and an 8 KB copy of the usual ROM are not listed.
        /// </summary>
        [Test]
        public void Option_ListsTheUsualFile_TheVersionsFoundByChecksum_AndFilesNamedByTheRule()
        {
            using RomFolder folder = RomFolder.Create();
            byte[] mine = (byte[])folder.Standard.Clone();
            mine[0x100] ^= 0xFF;
            File.WriteAllBytes(Path.Combine(folder.Roms, "characters.mine.bin"), mine);
            File.WriteAllBytes(Path.Combine(folder.Roms, "characters.copy.bin"), folder.Standard);
            File.WriteAllText(Path.Combine(folder.Roms, "notes.txt"), "not a ROM");

            MachineOptionDescriptor option = Find(MachineOptionParser.GetOptions(typeof(C128Machine)), "character-rom");

            Assert.That(option.Values, Is.EqualTo(new[] { "default", "norwegian", "mine" }));
            Assert.That(option.ValueLabels[0], Is.EqualTo("Standard (390059-01)"));
            Assert.That(option.ValueLabels[1], Is.EqualTo("Norwegian (325078-02)"));
            Assert.That(option.ValueLabels[2], Does.Contain("mine").And.Contain("not a version this machine knows"));
            Assert.That(option.ValueDescriptions[1], Does.Contain("characters.norwegian.bin.bak"));
            Assert.That(option.Default, Is.EqualTo("default"));
            Assert.That(option.ValuesAreSuggestions, Is.True, "shown as a plain dropdown; the machine checks the value");
        }

        /// <summary>
        /// Picking Norwegian puts its bytes in the CPU's $D000 character-ROM window (the bytes the
        /// KERNAL copies into the VDC); picking default puts the built-in ROM back.
        /// </summary>
        [Test]
        public void ChoosingNorwegian_PutsItsBytesInTheCharacterRomWindow_AndDefaultPutsTheBuiltInOneBack()
        {
            using RomFolder folder = RomFolder.Create();
            C128Machine c128 = folder.BuildMachine(folder.Standard);
            Assert.That(ReadCharRomWindow(c128), Is.EqualTo(Low4K(folder.Standard)), "before: the ROM the machine was built with");

            c128.ConfigureFromArgs(new[] { "--character-rom=norwegian" });
            Assert.That(ReadCharRomWindow(c128), Is.EqualTo(Low4K(folder.Norwegian)), "after choosing Norwegian");

            c128.ConfigureFromArgs(new[] { "--character-rom=default" });
            Assert.That(ReadCharRomWindow(c128), Is.EqualTo(Low4K(folder.Standard)), "after choosing default again");
        }

        /// <summary>
        /// A machine built with the standard ROM and switched to Norwegian boots exactly like a
        /// machine built with the Norwegian ROM: the VDC's font RAM holds the Norwegian glyphs and
        /// the VIC draws the same picture, which is not the picture of the standard ROM.
        /// </summary>
        [Test]
        public void ChoosingNorwegian_IsWhatTheVdcAndTheVicReadAfterBoot()
        {
            using RomFolder folder = RomFolder.Create();
            C128Machine switched = folder.BuildMachine(folder.Standard);
            C128Machine norwegian = folder.BuildMachine(folder.Norwegian);
            C128Machine standard = folder.BuildMachine(folder.Standard);
            switched.ConfigureFromArgs(new[] { "--character-rom=norwegian" });
            Boot(switched);
            Boot(norwegian);
            Boot(standard);

            // The KERNAL copies the font out of the $D000 window into VDC RAM at $2000, sixteen
            // bytes per character with the glyph's eight rows first.
            ReadOnlySpan<byte> vdc = switched.Vdc.VideoRam;
            int mismatches = 0;
            for (int c = 0; c < 256; c++)
            {
                for (int r = 0; r < 8; r++)
                {
                    if (vdc[0x2000 + (c * 16) + r] != folder.Norwegian[(c * 8) + r]) mismatches++;
                }
            }
            Assert.That(mismatches, Is.EqualTo(0), "VDC font RAM must hold the Norwegian glyphs");

            uint[] picked = Frame(switched);
            Assert.That(picked, Is.EqualTo(Frame(norwegian)), "the VIC must draw what a machine built with the Norwegian ROM draws");
            Assert.That(picked, Is.Not.EqualTo(Frame(standard)), "and that must differ from the standard ROM's picture");
        }

        /// <summary>
        /// A version whose file is not in the ROM folder is refused with a message that names the
        /// file to add and the folder, and the machine keeps the ROM it had: no quiet fallback.
        /// </summary>
        [Test]
        public void ChoosingAVersionWhoseFileIsMissing_SaysWhichFile_AndKeepsTheRom()
        {
            using RomFolder folder = RomFolder.Create();
            C128Machine c128 = folder.BuildMachine(folder.Standard);
            ArgumentException? refused = Assert.Throws<ArgumentException>(
                () => c128.ConfigureFromArgs(new[] { "--character-rom=swedish" }));
            Assert.That(refused!.Message, Does.Contain("Swedish (325181-01)"));
            Assert.That(refused.Message, Does.Contain("characters.swedish.bin"));
            Assert.That(refused.Message, Does.Contain(folder.Roms));
            Assert.That(ReadCharRomWindow(c128), Is.EqualTo(Low4K(folder.Standard)), "the ROM must not change");
        }

        private static MachineOptionDescriptor Find(IReadOnlyList<MachineOptionDescriptor> options, string name)
        {
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Name == name)
                {
                    return options[i];
                }
            }
            Assert.Fail("no option " + name);
            return null!;
        }

        // The CPU's view of $D000-$DFFF with the I/O block switched out and the system ROMs in:
        // the character ROM window (MMU configuration register $FF00 = $01).
        private static byte[] ReadCharRomWindow(C128Machine c128)
        {
            c128.Poke(0xFF00, 0x01);
            byte[] seen = new byte[0x1000];
            for (int i = 0; i < seen.Length; i++)
            {
                seen[i] = c128.Peek((uint)(0xD000 + i));
            }
            c128.Poke(0xFF00, 0x00);
            return seen;
        }

        private static byte[] Low4K(byte[] rom)
        {
            byte[] low = new byte[0x1000];
            Array.Copy(rom, low, low.Length);
            return low;
        }

        private static void Boot(C128Machine c128)
        {
            c128.Reset();
            for (int i = 0; i < 200; i++)
            {
                c128.Run(20_000);
            }
        }

        private static uint[] Frame(C128Machine c128)
        {
            uint[]? frame = c128.Framebuffer;
            Assert.That(frame, Is.Not.Null, "the VIC must produce a picture");
            return (uint[])frame!.Clone();
        }

        /// <summary>
        /// A RetroCore root of its own with a C128 ROM folder laid out like Ronny's: the standard
        /// character ROM as characters.bin and the Norwegian one as characters.norwegian.bin.bak.
        /// RetroCorePaths uses it until disposed (RetroCorePaths.UseFoldersUntilDisposed).
        /// </summary>
        private sealed class RomFolder : IDisposable
        {
            private readonly RetroCorePaths.FoldersScope _savedRoot;
            private readonly string _root;
            private readonly byte[] _basicLo;
            private readonly byte[] _basicHi;
            private readonly byte[] _kernal;

            private RomFolder(string root, RetroCorePaths.FoldersScope savedRoot, byte[] basicLo, byte[] basicHi, byte[] kernal, byte[] standard, byte[] norwegian)
            {
                _root = root;
                _savedRoot = savedRoot;
                _basicLo = basicLo;
                _basicHi = basicHi;
                _kernal = kernal;
                Standard = standard;
                Norwegian = norwegian;
                Roms = RetroCorePaths.GetMachineHome(typeof(C128Machine)) + Path.DirectorySeparatorChar + "ROMs";
            }

            public byte[] Standard { get; }

            public byte[] Norwegian { get; }

            public string Roms { get; }

            public static RomFolder Create()
            {
                // Read everything from the data folder in use BEFORE the temporary root below
                // takes its place: after that the ROM lookup sees the temporary folder only.
                // Each character ROM version is asked for by name and found by its checksum,
                // whatever its file is called (characters.bin holds the standard version on one
                // PC and the Norwegian one on another); a missing ROM fails the test here.
                byte[] basicLo = TestRoms.Bytes(typeof(C128Machine), "basic-lo");
                byte[] basicHi = TestRoms.Bytes(typeof(C128Machine), "basic-hi");
                byte[] kernal = TestRoms.Bytes(typeof(C128Machine), "kernal");
                byte[] standard = TestRoms.VersionBytes(typeof(C128Machine), "chargen", "standard");
                byte[] norwegian = TestRoms.VersionBytes(typeof(C128Machine), "chargen", "norwegian");
                Assert.That(RomVariantCatalogue.ComputeSha1(standard), Is.EqualTo(StandardSha1), "installed standard character ROM");
                Assert.That(RomVariantCatalogue.ComputeSha1(norwegian), Is.EqualTo(NorwegianSha1), "installed Norwegian character ROM");

                string root = Path.Combine(Path.GetTempPath(), "RetroCoreC128CharRomTest", Guid.NewGuid().ToString("N"));
                RetroCorePaths.FoldersScope saved = RetroCorePaths.UseFoldersUntilDisposed(root, root);
                RomFolder folder = new RomFolder(root, saved, basicLo, basicHi, kernal, standard, norwegian);
                Directory.CreateDirectory(folder.Roms);
                File.WriteAllBytes(Path.Combine(folder.Roms, "characters.bin"), standard);
                File.WriteAllBytes(Path.Combine(folder.Roms, "characters.norwegian.bin.bak"), norwegian);
                return folder;
            }

            public C128Machine BuildMachine(byte[] chargen)
            {
                return new C128Machine(
                    (byte[])_basicLo.Clone(),
                    (byte[])_basicHi.Clone(),
                    (byte[])_kernal.Clone(),
                    (byte[])chargen.Clone());
            }

            public void Dispose()
            {
                // The earlier folders first, so a folder that cannot be deleted never leaks the root.
                _savedRoot.Dispose();
                Directory.Delete(_root, true);
            }
        }
    }
}
