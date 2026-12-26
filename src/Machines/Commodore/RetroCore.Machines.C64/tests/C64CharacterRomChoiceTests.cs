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

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The character-rom option of the C64: which versions it offers, and that the one picked is
    /// the one the CPU and the VIC read.
    /// </summary>
    /// <remarks>
    /// The second version is the free replacement character set (chargen_openroms.rom). Both
    /// versions, and the BASIC and KERNAL ROMs, are read from the C64 ROM folder of the data folder
    /// in use through the ROM helper for tests (TestRoms); a missing one fails the test. Each test
    /// then makes its own RetroCore root and gives it to RetroCorePaths for the duration, inside
    /// the test body.
    /// </remarks>
    [TestFixture]
    [NonParallelizable]
    public class C64CharacterRomChoiceTests
    {
        private const string StandardSha1 = "adc7c31e18c7c7413d54802ef2f4193da14711aa";
        private const string OpenRomsSha1 = "466e399a5e994b52f6cef6019b32b9f6b504cd14";

        /// <summary>
        /// The option lists the usual file (named by its checksum), then the free replacement found
        /// by its checksum under its own file name.
        /// </summary>
        [Test]
        public void Option_ListsTheUsualFile_AndTheVersionFoundByChecksum()
        {
            using RomFolder folder = RomFolder.Create();

            MachineOptionDescriptor option = Find(MachineOptionParser.GetOptions(typeof(C64Machine)), "character-rom");

            Assert.That(option.Values, Is.EqualTo(new[] { "default", "open-roms" }));
            Assert.That(option.ValueLabels[0], Is.EqualTo("Standard (901225-01)"));
            Assert.That(option.ValueLabels[1], Is.EqualTo("Open ROMs (free replacement)"));
            Assert.That(option.ValueDescriptions[1], Does.Contain("chargen_openroms.rom"));
        }

        /// <summary>
        /// Picking the free replacement changes what the CPU reads in the $D000 character-ROM window
        /// and what the VIC draws; picking default puts the built-in ROM back.
        /// </summary>
        [Test]
        public void ChoosingAVersion_IsWhatTheCpuAndTheVicRead_AndDefaultPutsTheBuiltInOneBack()
        {
            using RomFolder folder = RomFolder.Create();
            C64Machine switched = folder.BuildMachine(folder.Standard);
            C64Machine reference = folder.BuildMachine(folder.OpenRoms);
            C64Machine standard = folder.BuildMachine(folder.Standard);

            switched.ConfigureFromArgs(new[] { "--character-rom=open-roms" });
            Assert.That(ReadCharRomWindow(switched), Is.EqualTo(folder.OpenRoms), "CPU view after choosing open-roms");

            Boot(switched);
            Boot(reference);
            Boot(standard);
            uint[] picked = Frame(switched);
            Assert.That(picked, Is.EqualTo(Frame(reference)), "the VIC must draw what a machine built with that ROM draws");
            Assert.That(picked, Is.Not.EqualTo(Frame(standard)), "and that must differ from the standard ROM's picture");

            switched.ConfigureFromArgs(new[] { "--character-rom=default" });
            Assert.That(ReadCharRomWindow(switched), Is.EqualTo(folder.Standard), "CPU view after choosing default again");
        }

        /// <summary>
        /// A version whose file is not in the ROM folder is refused with a message that names the
        /// file to add, and the machine keeps the ROM it had.
        /// </summary>
        [Test]
        public void ChoosingAVersionWhoseFileIsMissing_SaysWhichFile_AndKeepsTheRom()
        {
            using RomFolder folder = RomFolder.Create();
            C64Machine c64 = folder.BuildMachine(folder.Standard);

            ArgumentException? refused = Assert.Throws<ArgumentException>(
                () => c64.ConfigureFromArgs(new[] { "--character-rom=danish" }));
            Assert.That(refused!.Message, Does.Contain("Danish (901225-01-DK)"));
            Assert.That(refused.Message, Does.Contain("c64-chargen.danish.rom"));
            Assert.That(refused.Message, Does.Contain(folder.Roms));
            Assert.That(ReadCharRomWindow(c64), Is.EqualTo(folder.Standard), "the ROM must not change");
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

        // The CPU's view of $D000-$DFFF with the character ROM banked in (6510 port $01 = $33, the
        // KERNAL's own setting with CHAREN low), then the port put back to $37.
        private static byte[] ReadCharRomWindow(C64Machine c64)
        {
            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, 0x33);
            byte[] seen = new byte[0x1000];
            for (int i = 0; i < seen.Length; i++)
            {
                seen[i] = c64.Peek((uint)(0xD000 + i));
            }
            c64.Poke(0x0001, 0x37);
            return seen;
        }

        private static void Boot(C64Machine c64)
        {
            c64.Reset();
            for (int i = 0; i < 40; i++)
            {
                c64.Run(100_000);
            }
        }

        private static uint[] Frame(C64Machine c64)
        {
            uint[]? frame = c64.Framebuffer;
            Assert.That(frame, Is.Not.Null, "the VIC must produce a picture");
            return (uint[])frame!.Clone();
        }

        /// <summary>
        /// A RetroCore root of its own with a C64 ROM folder: the standard character ROM as
        /// c64-chargen.rom and the free replacement under its own name, chargen_openroms.rom.
        /// RetroCorePaths uses it until disposed (RetroCorePaths.UseFoldersUntilDisposed).
        /// </summary>
        private sealed class RomFolder : IDisposable
        {
            private readonly RetroCorePaths.FoldersScope _savedRoot;
            private readonly string _root;
            private readonly byte[] _basic;
            private readonly byte[] _kernal;

            private RomFolder(string root, RetroCorePaths.FoldersScope savedRoot, byte[] basic, byte[] kernal, byte[] standard, byte[] openRoms)
            {
                _root = root;
                _savedRoot = savedRoot;
                _basic = basic;
                _kernal = kernal;
                Standard = standard;
                OpenRoms = openRoms;
                Roms = RetroCorePaths.GetMachineHome(typeof(C64Machine)) + Path.DirectorySeparatorChar + "ROMs";
            }

            public byte[] Standard { get; }

            public byte[] OpenRoms { get; }

            public string Roms { get; }

            public static RomFolder Create()
            {
                // Read everything from the data folder in use BEFORE the temporary root below
                // takes its place: after that the ROM lookup sees the temporary folder only.
                // Each character ROM version is asked for by name and found by its checksum,
                // whatever its file is called; a missing ROM fails the test here.
                byte[] basic = TestRoms.Bytes(typeof(C64Machine), "basic");
                byte[] kernal = TestRoms.Bytes(typeof(C64Machine), "kernal");
                byte[] standard = TestRoms.VersionBytes(typeof(C64Machine), "chargen", "standard");
                byte[] openRoms = TestRoms.VersionBytes(typeof(C64Machine), "chargen", "open-roms");
                Assert.That(RomVariantCatalogue.ComputeSha1(standard), Is.EqualTo(StandardSha1), "installed standard character ROM");
                Assert.That(RomVariantCatalogue.ComputeSha1(openRoms), Is.EqualTo(OpenRomsSha1), "installed open-roms character set");

                string root = Path.Combine(Path.GetTempPath(), "RetroCoreC64CharRomTest", Guid.NewGuid().ToString("N"));
                RetroCorePaths.FoldersScope saved = RetroCorePaths.UseFoldersUntilDisposed(root, root);
                RomFolder folder = new RomFolder(root, saved, basic, kernal, standard, openRoms);
                Directory.CreateDirectory(folder.Roms);
                File.WriteAllBytes(Path.Combine(folder.Roms, "c64-chargen.rom"), standard);
                File.WriteAllBytes(Path.Combine(folder.Roms, "chargen_openroms.rom"), openRoms);
                return folder;
            }

            public C64Machine BuildMachine(byte[] chargen)
            {
                return new C64Machine(
                    (byte[])_basic.Clone(),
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
