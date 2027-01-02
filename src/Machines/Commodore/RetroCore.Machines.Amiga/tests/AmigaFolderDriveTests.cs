//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Machines.Amiga.Folders;

namespace RetroCore.Machines.Amiga.Tests
{
    /// <summary>
    /// The folder drive, asked the way AmigaDOS asks it: with packets in the Amiga's memory whose address is written to
    /// the card. The numbers are those of dos/dosextens.h and dos/dos.h.
    /// </summary>
    [TestFixture]
    public class AmigaFolderDriveTests
    {
        private const uint Slot = 0xE80000;
        private const uint Card = 0xE90000;

        // In chip memory.
        private const uint Packet = 0x101000;
        private const uint NameAt = 0x101100;
        private const uint OtherNameAt = 0x101200;
        private const uint Handle = 0x101300;
        private const uint Info = 0x101400;
        private const uint Buffer = 0x102000;

        private const uint Shared = 0xFFFFFFFE;
        private const uint Exclusive = 0xFFFFFFFF;
        private const uint True = 0xFFFFFFFF;
        private const uint Minus1 = 0xFFFFFFFF;
        private const uint NotAnswered = 0xDEADBEEF;

        private string _home = string.Empty;
        private string _folder = string.Empty;
        private Amiga1200Machine _machine = null!;
        private uint _error;

        /// <summary>
        /// A folder with two files, a drawer and an archive.
        /// </summary>
        [SetUp]
        public void MakeFolder()
        {
            _home = Path.Combine(Path.GetTempPath(), "retrocore-folder-" + Guid.NewGuid().ToString("N"));
            _folder = Path.Combine(_home, "Shown");
            Directory.CreateDirectory(Path.Combine(_folder, "Drawer"));
            File.WriteAllText(Path.Combine(_folder, "one"), "first file");
            File.WriteAllText(Path.Combine(_folder, "two"), "second");
            File.WriteAllText(Path.Combine(_folder, "Drawer", "inside"), "deep");
            File.WriteAllBytes(Path.Combine(_folder, "A title with a very long name_v1.0.lha"), Archive("Title/game", "Title/data/level", "Title.info"));
            Start(false);
        }

        /// <summary>
        /// Takes the files away again.
        /// </summary>
        [TearDown]
        public void RemoveFolder()
        {
            _machine.Storage.Unmount("folder", 0);
            _machine.Reset();
            Directory.Delete(_home, true);
        }

        private void Start(bool readOnly)
        {
            // A second start in one test is the machine switched off and on: the first machine lets go of the
            // folder before the next takes it. It keeps opened archive files open until then, and Windows
            // will not delete an open file when the test cleans up.
            _machine?.Storage.Unmount("folder", 0);
            _machine = new Amiga1200Machine(TestRom.With(0x60FE)) { FolderChangesHome = Path.Combine(_home, "Saves") };
            Assert.That(_machine.Storage.MountFile("folder", 0, _folder, readOnly), Is.True);
            _machine.Reset();
            // What Kickstart does: take the ROM away from address 0 with a write to CIA A, and give the first card its address.
            _machine.Bus.WriteMemory(0xBFE201, 3);
            _machine.Bus.WriteMemory(Slot + 0x48, (byte)(Card >> 16));
            Register(FolderDriveRom.PortRegister, 0x3000);
        }

        // As the processor writes a long word to a 16-bit card.
        private void Register(uint register, uint value)
        {
            _machine.Bus.WriteMemory16(Card + register, (ushort)(value >> 16));
            _machine.Bus.WriteMemory16(Card + register + 2, (ushort)value);
        }

        private uint Ask(int type, params uint[] arguments)
        {
            _machine.Bus.WriteMemory32(Packet + 8, (uint)type);
            _machine.Bus.WriteMemory32(Packet + 12, NotAnswered);
            for (int i = 0; i < arguments.Length; i++) _machine.Bus.WriteMemory32(Packet + 20 + (uint)i * 4, arguments[i]);
            Register(FolderDriveRom.PacketRegister, Packet);
            _error = _machine.Bus.ReadMemory32(Packet + 16);
            uint result = _machine.Bus.ReadMemory32(Packet + 12);
            Assert.That(result, Is.Not.EqualTo(NotAnswered), "the card did not answer");
            return result;
        }

        private uint Name(string name, uint at = NameAt)
        {
            _machine.Bus.WriteMemory(at, (byte)name.Length);
            for (int i = 0; i < name.Length; i++) _machine.Bus.WriteMemory(at + 1 + (uint)i, (byte)name[i]);
            return at >> 2;
        }

        private string NameIn(uint at)
        {
            StringBuilder name = new StringBuilder();
            for (uint i = 1; i <= _machine.Bus.ReadMemory(at); i++) name.Append((char)_machine.Bus.ReadMemory(at + i));
            return name.ToString();
        }

        private uint Lock(string name, uint access = Shared, uint from = 0) => Ask(8, from, Name(name), access);

        private uint Open(int mode, string name)
        {
            uint result = Ask(mode, Handle >> 2, 0, Name(name));
            return result == 0 ? 0 : _machine.Bus.ReadMemory32(Handle + 36);
        }

        private string ReadAll(uint file)
        {
            uint bytes = Ask('R', file, Buffer, 1000);
            StringBuilder text = new StringBuilder();
            for (uint i = 0; i < bytes; i++) text.Append((char)_machine.Bus.ReadMemory(Buffer + i));
            return text.ToString();
        }

        private string TextOf(string name)
        {
            uint file = Open(1005, name);
            if (file == 0) return "error " + _error;
            string text = ReadAll(file);
            Ask(1007, file);
            return text;
        }

        private void Write(uint file, string text)
        {
            for (int i = 0; i < text.Length; i++) _machine.Bus.WriteMemory(Buffer + (uint)i, (byte)text[i]);
            Assert.That(Ask('W', file, Buffer, (uint)text.Length), Is.EqualTo(text.Length), "error " + _error);
        }

        private List<string> List(string drawer)
        {
            uint held = Lock(drawer);
            Assert.That(Ask(23, held, Info >> 2), Is.EqualTo(True));
            List<string> names = new List<string>();
            while (Ask(24, held, Info >> 2) == True) names.Add(NameIn(Info + 8));
            Assert.That(_error, Is.EqualTo(232), "no more entries");
            Assert.That(Ask(15, held), Is.EqualTo(True));
            return names;
        }

        private string Saved(string name) => Path.Combine(_home, "Saves", "Shown", "Files", name);

        // Packed with the method "not packed": the header of level 0, a checksum over it, and CRC-16 of the data.
        private static byte[] Archive(params string[] names)
        {
            using MemoryStream archive = new MemoryStream();
            for (int i = 0; i < names.Length; i++)
            {
                byte[] name = Encoding.Latin1.GetBytes(names[i].Replace('/', '\\'));
                byte[] data = Encoding.Latin1.GetBytes("bytes of " + names[i]);
                byte[] header = new byte[24 + name.Length];
                header[0] = (byte)(header.Length - 2);
                Encoding.Latin1.GetBytes("-lh0-").CopyTo(header, 2);
                header[7] = (byte)data.Length;
                header[11] = (byte)data.Length;
                header[17] = 0x21;
                header[19] = 0x20;
                header[21] = (byte)name.Length;
                name.CopyTo(header, 22);
                int crc = 0;
                for (int at = 0; at < data.Length; at++)
                {
                    crc ^= data[at];
                    for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xA001 : crc >> 1;
                }
                header[^2] = (byte)crc;
                header[^1] = (byte)(crc >> 8);
                for (int at = 2; at < header.Length; at++) header[1] += header[at];
                archive.Write(header);
                archive.Write(data);
            }
            archive.WriteByte(0);
            return archive.ToArray();
        }

        // The same for .lzx, method 0: "LZX" and seven bytes, then for each file a header of 31 bytes with its name behind
        // it, and the data. CRC-32 over the data, and over the header with its own four bytes at 0.
        private static byte[] LzxArchive(params string[] names)
        {
            using MemoryStream archive = new MemoryStream();
            archive.Write(new byte[] { (byte)'L', (byte)'Z', (byte)'X', 0, 0, 0, 0, 0, 0, 0 });
            for (int i = 0; i < names.Length; i++)
            {
                byte[] name = Encoding.Latin1.GetBytes(names[i]);
                byte[] data = Encoding.Latin1.GetBytes("bytes of " + names[i]);
                byte[] header = new byte[31 + name.Length];
                header[0] = 0x0F;                                            // may be read, written, run and deleted
                header[2] = (byte)data.Length;
                header[6] = (byte)data.Length;
                header[10] = 10;                                             // packed on an Amiga
                header[30] = (byte)name.Length;
                name.CopyTo(header, 31);
                BitConverter.TryWriteBytes(header.AsSpan(22), Crc32(data));
                BitConverter.TryWriteBytes(header.AsSpan(26), Crc32(header));
                archive.Write(header);
                archive.Write(data);
            }
            return archive.ToArray();
        }

        private static uint Crc32(byte[] bytes)
        {
            uint crc = 0xFFFF_FFFF;
            for (int at = 0; at < bytes.Length; at++)
            {
                crc ^= bytes[at];
                for (int bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB8_8320 : crc >> 1;
            }
            return ~crc;
        }

        /// <summary>
        /// Kickstart reads this to find the driver: Zorro II with a ROM, 64 KB, and where the ROM starts.
        /// </summary>
        [Test]
        public void Card_TellsWhatItIs_AndEndsAfter64KB()
        {
            _machine.Reset();
            Assert.That(_machine.Bus.ReadMemory(Slot) & 0xF0, Is.EqualTo(0xD0));
            Assert.That(_machine.Bus.ReadMemory(Slot + 2) & 0xF0, Is.EqualTo(0x10));
            _machine.Bus.WriteMemory(Slot + 0x48, (byte)(Card >> 16));
            Assert.That(_machine.Bus.ReadMemory16(Card + FolderDriveRom.Start), Is.EqualTo(0x9000), "da_Config");
            Assert.That(_machine.Bus.ReadMemory16(Card + 0xFFFF), Is.Not.EqualTo(0xFFFF), "the last byte, read as a word");
            Assert.That(_machine.Bus.ReadMemory16(Card + 0x10000 + FolderDriveRom.Start), Is.Not.EqualTo(0x9000), "behind the card");
        }

        /// <summary>
        /// Every drawer has an icon, so that Workbench shows it, and an archive is a drawer with a name that fits.
        /// </summary>
        [Test]
        public void Top_ShowsFilesDrawersAndArchives()
        {
            Assert.That(List(string.Empty), Is.EqualTo(new[]
            {
                "one", "two", "Drawer", "Drawer.info", "A title with a very long ", "A title with a very long .info",
            }));
        }

        /// <summary>
        /// The one drawer in the archive is not shown as a drawer in a drawer.
        /// </summary>
        [Test]
        public void Archive_IsReadAsADrawer()
        {
            Assert.That(List("A title with a very long "), Is.EquivalentTo(new[] { "game", "data" }));
            Assert.That(TextOf("a TITLE with a very long /data/level"), Is.EqualTo("bytes of Title/data/level"));
            Assert.That(TextOf("A title with a very long .info"), Is.EqualTo("bytes of Title.info"), "the icon that is in the archive");
        }

        /// <summary>
        /// An .lzx archive is a drawer as well, with the protection bits of its files.
        /// </summary>
        [Test]
        public void LzxArchive_IsReadAsADrawer()
        {
            File.WriteAllBytes(Path.Combine(_folder, "Packed.LZX"), LzxArchive("Title/game", "Title/data/level"));
            Start(false);
            Assert.That(List("Packed"), Is.EquivalentTo(new[] { "game", "data" }));
            Assert.That(TextOf("Packed/data/level"), Is.EqualTo("bytes of Title/data/level"));
            _machine.Bus.WriteMemory32(Info + 116, 0x12345678);
            Assert.That(Ask(23, Lock("Packed/game"), Info >> 2), Is.EqualTo(True));
            Assert.That(_machine.Bus.ReadMemory32(Info + 116), Is.EqualTo(0), "everything is allowed");
        }

        /// <summary>
        /// The layout of a FileInfoBlock.
        /// </summary>
        [Test]
        public void Examine_TellsAboutAFile()
        {
            File.SetLastWriteTime(Path.Combine(_folder, "one"), new DateTime(1978, 1, 3, 2, 5, 4));
            _machine.Bus.WriteMemory32(Info, 0x12345678);
            Assert.That(Ask(23, Lock("ONE"), Info >> 2), Is.EqualTo(True));
            Assert.That(NameIn(Info + 8), Is.EqualTo("one"));
            Assert.That(_machine.Bus.ReadMemory32(Info + 4), Is.EqualTo(0xFFFFFFFD), "a file");
            Assert.That(_machine.Bus.ReadMemory32(Info + 124), Is.EqualTo(10), "bytes");
            Assert.That(_machine.Bus.ReadMemory32(Info + 128), Is.EqualTo(1), "blocks");
        }

        /// <summary>
        /// Days from 1 January 1978, minutes of the day, fiftieths of a second of the minute.
        /// </summary>
        [Test]
        public void Dates_GoThereAndBack()
        {
            uint stamp = 0x101600;
            _machine.Bus.WriteMemory32(stamp, 6208);
            _machine.Bus.WriteMemory32(stamp + 4, 12 * 60 + 34);
            _machine.Bus.WriteMemory32(stamp + 8, 56 * 50);
            Assert.That(Ask(34, 0, 0, Name("one"), stamp), Is.EqualTo(True));
            Ask(23, Lock("one"), Info >> 2);
            Assert.That(_machine.Bus.ReadMemory32(Info + 132), Is.EqualTo(6208));
            Assert.That(_machine.Bus.ReadMemory32(Info + 136), Is.EqualTo(12 * 60 + 34));
            Assert.That(_machine.Bus.ReadMemory32(Info + 140), Is.EqualTo(56 * 50));
            Assert.That(File.ReadAllText(Path.Combine(_home, "Saves", "Shown", "Changes.txt")), Does.Contain("1994-12-31T12:34:56"));
        }

        /// <summary>
        /// The words a path is made of: a '/' goes up, all before ':' is the disk.
        /// </summary>
        [TestCase("Drawer/inside", "deep")]
        [TestCase("Shown:drawer/INSIDE", "deep")]
        [TestCase(":Drawer//one", "first file")]
        [TestCase("Drawer/none", "error 205")]
        [TestCase("none/inside", "error 205")]
        [TestCase("/one", "error 205")]
        [TestCase("one/inside", "error 212")]
        [TestCase("Drawer", "error 212")]
        public void Paths(string path, string expected) => Assert.That(TextOf(path), Is.EqualTo(expected));

        /// <summary>
        /// A path starts at the drawer of the lock, and the parent of the top is nothing, without an error.
        /// </summary>
        [Test]
        public void Locks_KnowTheirDrawer()
        {
            uint drawer = Lock("Drawer");
            uint inside = Lock("inside", Shared, drawer);
            Assert.That(inside, Is.Not.Zero);
            uint parent = Ask(29, inside);
            Assert.That(Ask(40, parent, drawer), Is.EqualTo(True), "the same drawer");
            Assert.That(Ask(40, inside, drawer), Is.Zero);
            uint top = Ask(29, drawer);
            Assert.That(top, Is.Not.Zero);
            Assert.That(Ask(29, top), Is.Zero);
            Assert.That(_error, Is.Zero);
            Assert.That(Ask(29, inside + 1), Is.Zero);
            Assert.That(_error, Is.EqualTo(211), "not a lock");
        }

        /// <summary>
        /// One program can have a file for itself.
        /// </summary>
        [Test]
        public void ExclusiveLock_KeepsOthersOut()
        {
            uint mine = Lock("one", Exclusive);
            Assert.That(Lock("one"), Is.Zero);
            Assert.That(_error, Is.EqualTo(202));
            Assert.That(TextOf("one"), Is.EqualTo("error 202"));
            Ask(15, mine);
            uint shared = Lock("one");
            Assert.That(Lock("one"), Is.Not.Zero, "two can look");
            Assert.That(Lock("one", Exclusive), Is.Zero);
            Assert.That(Ask(16, 0, Name("one")), Is.Zero);
            Assert.That(_error, Is.EqualTo(202));
            Assert.That(shared, Is.Not.Zero);
        }

        /// <summary>
        /// The first write makes a copy; the file in the folder stays as it is, and the change is there after a restart.
        /// </summary>
        [Test]
        public void Write_ChangesACopy()
        {
            uint file = Open(1005, "one");
            Assert.That(Ask(1008, file, 6, Minus1), Is.Zero, "the place before");
            Write(file, "FILE and more");
            Assert.That(Ask(1008, file, 0, Minus1), Is.EqualTo(19));
            Assert.That(ReadAll(file), Is.EqualTo("first FILE and more"));
            Assert.That(Ask(1007, file), Is.EqualTo(True));
            Assert.That(File.ReadAllText(Path.Combine(_folder, "one")), Is.EqualTo("first file"));
            Assert.That(File.ReadAllText(Saved("one")), Is.EqualTo("first FILE and more"));
            Start(false);
            Assert.That(TextOf("one"), Is.EqualTo("first FILE and more"));
        }

        /// <summary>
        /// What a game does when it saves, in a drawer that is an archive.
        /// </summary>
        [Test]
        public void NewFile_InAnArchive()
        {
            uint file = Open(1006, "A title with a very long /data/score");
            Assert.That(file, Is.Not.Zero, "error " + _error);
            Write(file, "123");
            Ask(1007, file);
            Start(false);
            Assert.That(TextOf("A title with a very long /data/score"), Is.EqualTo("123"));
            Assert.That(List("A title with a very long /data"), Is.EquivalentTo(new[] { "level", "score" }));
        }

        /// <summary>
        /// Outside the file is an error, and the place stays.
        /// </summary>
        [Test]
        public void Seek_StaysInTheFile()
        {
            uint file = Open(1005, "one");
            Assert.That(Ask(1008, file, 4, 0), Is.Zero);
            Assert.That(Ask(1008, file, 7, 0), Is.EqualTo(Minus1));
            Assert.That(_error, Is.EqualTo(219));
            Assert.That(Ask(1008, file, unchecked((uint)-4), 1), Is.EqualTo(4));
            Assert.That(ReadAll(file), Is.EqualTo("file"));
            Assert.That(Ask('R', file, Buffer, 10), Is.Zero, "the end");
            Assert.That(Ask(1022, file, 5, Minus1), Is.EqualTo(5), "cut to five bytes");
            Ask(1007, file);
            Assert.That(TextOf("one"), Is.EqualTo("first"));
        }

        /// <summary>
        /// A deleted file is gone after a restart too, but not from the folder.
        /// </summary>
        [Test]
        public void Delete_OnlyHidesTheFile()
        {
            Assert.That(Ask(16, 0, Name("one")), Is.EqualTo(True));
            Assert.That(Ask(16, 0, Name("Drawer")), Is.Zero);
            Assert.That(_error, Is.EqualTo(216), "not empty");
            Start(false);
            Assert.That(TextOf("one"), Is.EqualTo("error 205"));
            Assert.That(File.Exists(Path.Combine(_folder, "one")), Is.True);
            uint file = Open(1006, "One");
            Write(file, "new");
            Ask(1007, file);
            Start(false);
            Assert.That(TextOf("one"), Is.EqualTo("new"), "a new file with the old name");
        }

        /// <summary>
        /// A program that empties a drawer deletes while it goes through the list.
        /// </summary>
        [Test]
        public void Delete_WhileListing_LeavesNothingOut()
        {
            uint top = Lock(string.Empty);
            Ask(23, top, Info >> 2);
            int files = 0;
            while (Ask(24, top, Info >> 2) == True)
            {
                if (_machine.Bus.ReadMemory32(Info + 4) != 0xFFFFFFFD) continue;
                Assert.That(Ask(16, top, Name(NameIn(Info + 8))), Is.EqualTo(True));
                files++;
            }
            Assert.That(files, Is.EqualTo(4));
            Ask(15, top);
            Assert.That(List(string.Empty), Has.Count.EqualTo(2));
        }

        /// <summary>
        /// Files get a new name anywhere, drawers only when the Amiga made them.
        /// </summary>
        [Test]
        public void Rename()
        {
            Assert.That(Ask(17, 0, Name("one"), 0, Name("Drawer/moved", OtherNameAt)), Is.EqualTo(True));
            Assert.That(Ask(17, 0, Name("Drawer"), 0, Name("Other", OtherNameAt)), Is.Zero);
            Assert.That(_error, Is.EqualTo(223));
            Assert.That(Ask(17, 0, Name("two"), 0, Name("Drawer/inside", OtherNameAt)), Is.Zero);
            Assert.That(_error, Is.EqualTo(203));

            uint made = Ask(22, 0, Name("Made"));
            Assert.That(made, Is.Not.Zero);
            Ask(15, made);
            Ask(17, 0, Name("Drawer/moved"), 0, Name("Made/again", OtherNameAt));
            Assert.That(Ask(28, 0, 0, Name("Made/again"), Name("a remark", OtherNameAt)), Is.EqualTo(True));
            Assert.That(Ask(17, 0, Name("Made"), 0, Name("Drawer/Kept", OtherNameAt)), Is.EqualTo(True), "error " + _error);
            Start(false);
            Assert.That(TextOf("Drawer/Kept/again"), Is.EqualTo("first file"));
            Ask(23, Lock("Drawer/Kept/again"), Info >> 2);
            Assert.That(NameIn(Info + 144), Is.EqualTo("a remark"));
            Assert.That(List(string.Empty), Does.Not.Contain("one").And.Not.Contain("Made"));
        }

        /// <summary>
        /// The lowest four bits are set for what is NOT allowed: 1 delete, 4 write, 8 read.
        /// </summary>
        [Test]
        public void Protection_IsKept()
        {
            Assert.That(Ask(21, 0, 0, Name("one"), 1 | 4), Is.EqualTo(True));
            Start(false);
            Assert.That(Ask(16, 0, Name("one")), Is.Zero);
            Assert.That(_error, Is.EqualTo(222));
            uint file = Open(1005, "one");
            Assert.That(Ask('W', file, Buffer, 1), Is.EqualTo(Minus1));
            Assert.That(_error, Is.EqualTo(223));
        }

        /// <summary>
        /// Names that Windows does not allow, and a path out of the folder.
        /// </summary>
        [TestCase("what?*<>|", "what%3F%2A%3C%3E%7C")]
        [TestCase("..", "%2E%2E")]
        [TestCase("nul.txt", "%6Eul.txt")]
        [TestCase("100%41", "100%2541")]
        [TestCase("dot.", "dot%2E")]
        [TestCase("a\\b", "a%5Cb")]
        public void NewFile_WithANameThePcDoesNotTake(string name, string onThePc)
        {
            uint file = Open(1006, name);
            Write(file, "x");
            Ask(1007, file);
            Assert.That(File.Exists(Saved(onThePc)), Is.True);
            Start(false);
            Assert.That(List(string.Empty), Does.Contain(name));
        }

        /// <summary>
        /// Nothing is written when the folder was mounted read-only.
        /// </summary>
        [Test]
        public void ReadOnly_ChangesNothing()
        {
            Start(true);
            Assert.That(Open(1006, "new"), Is.Zero);
            Assert.That(_error, Is.EqualTo(214));
            Assert.That(Ask(16, 0, Name("one")), Is.Zero);
            Assert.That(_error, Is.EqualTo(214));
            Ask(25, Info >> 2);
            Assert.That(_machine.Bus.ReadMemory32(Info + 8), Is.EqualTo(80), "write protected");
            Assert.That(Directory.Exists(Path.Combine(_home, "Saves")), Is.False);
        }

        /// <summary>
        /// Two folders with one name keep their changes apart; a folder that was moved finds its own again.
        /// </summary>
        [Test]
        public void ChangesOfTwoFoldersWithOneName()
        {
            Ask(16, 0, Name("one"));
            string other = Path.Combine(_home, "Elsewhere", "Shown");
            Directory.CreateDirectory(other);
            string home = Path.Combine(_home, "Saves");
            Assert.That(SavedChanges.FolderFor(home, _folder), Is.EqualTo(Path.Combine(home, "Shown")));
            Assert.That(SavedChanges.FolderFor(home, other), Is.EqualTo(Path.Combine(home, "Shown 2")));
            string moved = _folder + "-moved";
            Directory.Move(_folder, moved);
            Assert.That(SavedChanges.FolderFor(home, other), Is.EqualTo(Path.Combine(home, "Shown")));
            Directory.Move(moved, _folder);
        }

        /// <summary>
        /// The disks of a saved setup are mounted after the reset and before the first instruction.
        /// </summary>
        [Test]
        public void Mount_BeforeTheStart_NeedsNoReset()
        {
            Amiga1200Machine machine = new Amiga1200Machine(TestRom.With(0x60FE)) { FolderChangesHome = Path.Combine(_home, "Saves") };
            machine.Storage.MountFile("folder", 0, _folder, false);
            Assert.That(machine.Bus.ReadMemory(Slot) & 0xF0, Is.EqualTo(0xD0));
            Assert.That(machine.Storage.MountNote("folder", 0), Is.Null);
            machine.Storage.Unmount("folder", 0);
            machine.Run(10);
            machine.Storage.MountFile("folder", 0, _folder, false);
            Assert.That(machine.Bus.ReadMemory(Slot) & 0xF0, Is.Not.EqualTo(0xD0));
            Assert.That(machine.Storage.MountNote("folder", 0), Does.Contain("reset"));
        }

        /// <summary>
        /// A card cannot come or go while the Amiga runs.
        /// </summary>
        [Test]
        public void Unmount_WaitsForTheReset()
        {
            _machine.Run(10);
            Assert.That(_machine.Storage.Unmount("folder", 0), Is.True);
            Assert.That(TextOf("two"), Is.EqualTo("second"));
            _machine.Reset();
            Assert.That(_machine.Bus.ReadMemory16(Card + FolderDriveRom.Start), Is.Not.EqualTo(0x9000));
        }

        /// <summary>
        /// A request the drive does not know gets the answer that lets dos.library do it another way.
        /// </summary>
        [Test]
        public void UnknownRequest()
        {
            Assert.That(Ask(1033, 0, Buffer, 100, 1, 0), Is.Zero);
            Assert.That(_error, Is.EqualTo(209));
        }
    }
}
