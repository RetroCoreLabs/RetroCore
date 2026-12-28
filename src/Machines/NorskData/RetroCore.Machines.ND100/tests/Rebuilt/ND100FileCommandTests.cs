//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.Machine;

namespace RetroCore.Machines.ND100.Tests.Rebuilt
{
    /// <summary>
    /// The three file commands of the old ND-100 debugger: <c>prog</c> loads a program file in
    /// SINTRAN's PROG format into memory, <c>dump</c> writes a file as the text SINTRAN's
    /// LOOK-AT MEMORY takes, and <c>dir</c> lists an ND disk image or copies one file out of it.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public sealed class ND100FileCommandTests
    {
        private ND100Machine _machine = null!;
        private SetUpScriptRunner _run = null!;
        private string _folder = string.Empty;

        [SetUp]
        public void SetUp()
        {
            _machine = new ND100Machine(MachineEnvironment.Test);
            _run = new SetUpScriptRunner(_machine);
            _folder = Path.Combine(Path.GetTempPath(), "nd100-file-commands-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(_folder, true);
        }

        private string FileWith(string name, byte[] bytes)
        {
            string path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static void PutWord(byte[] bytes, int at, int word)
        {
            bytes[at] = (byte)(word >> 8);
            bytes[at + 1] = (byte)word;
        }

        // A PROG file: six words at the front (start address, restart address, first and last
        // address of bank 1, first and last address of bank 2), the rest of the first 512 bytes
        // unused, then the words of bank 1. A file with one bank says 177777 (octal) and 0 for
        // bank 2. The words of a bank 2 start at byte 0x20200 of the file.
        private static byte[] ProgFile(int start, int first1, int[] bank1, int first2, int[] bank2)
        {
            int length = 512 + (bank1.Length * 2);
            if (bank2.Length > 0) length = 0x20200 + (bank2.Length * 2);
            byte[] bytes = new byte[length];
            PutWord(bytes, 0, start);
            PutWord(bytes, 2, start + 1);
            PutWord(bytes, 4, first1);
            PutWord(bytes, 6, first1 + bank1.Length - 1);
            PutWord(bytes, 8, bank2.Length > 0 ? first2 : 0xFFFF);
            PutWord(bytes, 10, bank2.Length > 0 ? first2 + bank2.Length - 1 : 0);
            for (int i = 0; i < bank1.Length; i++) PutWord(bytes, 512 + (i * 2), bank1[i]);
            for (int i = 0; i < bank2.Length; i++) PutWord(bytes, 0x20200 + (i * 2), bank2[i]);
            return bytes;
        }

        // ── prog ─────────────────────────────────────────────────

        [Test]
        public void Prog_WithOneBank_PutsTheWordsInMemory_AndSetsTheStartAddress()
        {
            string file = FileWith("ONE.PROG", ProgFile(0x201, 0x200, new[] { 0x1111, 0x2222, 0x3333 }, 0, Array.Empty<int>()));
            _machine.mem.Bus.WriteMemory16(0x1FF * 2, 0x5555);
            _machine.mem.Bus.WriteMemory16(0x203 * 2, 0x5555);

            _run.RunText("prog " + file);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_machine.mem.Bus.ReadMemory16(0x200 * 2), Is.EqualTo(0x1111));
            Assert.That(_machine.mem.Bus.ReadMemory16(0x201 * 2), Is.EqualTo(0x2222));
            Assert.That(_machine.mem.Bus.ReadMemory16(0x202 * 2), Is.EqualTo(0x3333));
            Assert.That(_machine.mem.Bus.ReadMemory16(0x1FF * 2), Is.EqualTo(0x5555), "the word before the program is left alone");
            Assert.That(_machine.mem.Bus.ReadMemory16(0x203 * 2), Is.EqualTo(0x5555), "the word after the program is left alone");
            Assert.That(_machine.cpu.CpuRegisters.PC, Is.EqualTo(0x201u));
            Assert.That(_run.Lines, Does.Contain("PROG load OK"));
            Assert.That(_run.Lines, Does.Contain("Loading bank 1.. 3 words"));
            Assert.That(_run.Lines, Has.None.StartsWith("Loading bank 2"));
        }

        // Turns paging on with two page tables that point at different memory: table 0 puts
        // every page where its number says (page 0 is memory page 0), table 1 puts it eight
        // pages further up (page 0 is memory page 8). The normal page table is table 0 and
        // the alternative one is table 1. A page is 1024 words. The sixteen tables of 64
        // entries, two words each, start at word 174000 (octal) of the shadow memory; the
        // first word of an entry holds "may be written" (bit 15), "may be read" (bit 14) and
        // the ring (bits 9 and 10), the second the memory page. The alternative table is only
        // used while the status bit "page table mode" is on; a program turns it on itself
        // (monitor call ALTON), here the test does.
        private void TurnPagingOnWithTwoDifferentTables()
        {
            RetroCore.CPU.ND100.Registers regs = (RetroCore.CPU.ND100.Registers)_machine.cpu.CpuRegisters;
            regs.PONI = true;
            regs.SEXI = true;
            regs.currentRegisters.STS.PTM = true;

            const ushort mayReadAndWriteRing3 = (1 << 15) | (1 << 14) | (3 << 9);
            for (uint table = 0; table < 2; table++)
            {
                uint entry = 0xF800 + (table * 128);
                for (ushort page = 0; page < 64; page++)
                {
                    regs.pagingTables.Write(entry++, mayReadAndWriteRing3, regs.SEXI);
                    regs.pagingTables.Write(entry++, (ushort)(page + (table * 8)), regs.SEXI);
                }
            }

            // Ring 3, sixteen tables (bit 2), alternative table 1 (bits 7 to 10), normal table 0 (bits 11 to 14).
            regs.PCR[regs.PIL] = (ushort)(3 | (1 << 2) | (1 << 7) | (0 << 11));
        }

        [Test]
        public void Prog_WithTwoBanks_PutsTheSecondBankThroughTheOtherPageTable()
        {
            string file = FileWith("TWO.PROG", ProgFile(0x100, 0x100, new[] { 0x0101 }, 0x300, new[] { 0x0A0A, 0x0B0B }));
            TurnPagingOnWithTwoDifferentTables();
            CpuND100 cpu = (CpuND100)_machine.cpu;
            Assert.That(cpu.mapVirtualToPhysical(0x300, CpuND100.AccessMode.READ, CpuND100.PageTable.StandardPageTable), Is.EqualTo(0x300), "the normal table");
            Assert.That(cpu.mapVirtualToPhysical(0x300, CpuND100.AccessMode.READ, CpuND100.PageTable.AlternativePageTable), Is.EqualTo((8 * 1024) + 0x300), "the alternative table");
            _machine.mem.Bus.WriteMemory16(0x300 * 2, 0x5555);
            _machine.mem.Bus.WriteMemory16(0x301 * 2, 0x5555);

            _run.RunText("prog " + file);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Does.Contain("Loading bank 2.. 2 words"));
            Assert.That(_machine.mem.Bus.ReadMemory16(0x100 * 2), Is.EqualTo(0x0101), "bank 1 goes where the normal table points");
            Assert.That(_machine.mem.Bus.ReadMemory16(((8 * 1024) + 0x300) * 2), Is.EqualTo(0x0A0A), "bank 2 goes where the alternative table points");
            Assert.That(_machine.mem.Bus.ReadMemory16(((8 * 1024) + 0x301) * 2), Is.EqualTo(0x0B0B));
            Assert.That(_machine.mem.Bus.ReadMemory16(0x300 * 2), Is.EqualTo(0x5555), "and not where the normal table points");
            Assert.That(_machine.mem.Bus.ReadMemory16(0x301 * 2), Is.EqualTo(0x5555));
        }

        [Test]
        public void Prog_OfAFileCutShort_IsAnError()
        {
            byte[] whole = ProgFile(0x200, 0x200, new[] { 0x1111, 0x2222, 0x3333 }, 0, Array.Empty<int>());
            byte[] cut = new byte[whole.Length - 3];
            Array.Copy(whole, cut, cut.Length);
            string file = FileWith("CUT.PROG", cut);

            _run.RunText("prog " + file);

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.Contain("Unexpected EOF"));
        }

        [Test]
        public void Prog_OfAFileCutShortInTheSecondBank_IsAnError_AndPutsNoMadeUpWordInMemory()
        {
            byte[] whole = ProgFile(0x100, 0x100, new[] { 0x0101 }, 0x300, new[] { 0x0A0A, 0x0B0B });
            byte[] cut = new byte[whole.Length - 2];
            Array.Copy(whole, cut, cut.Length);
            string file = FileWith("CUT2.PROG", cut);
            ((CpuND100)_machine.cpu).WriteVirtualMemory(0x301, 0x5555, CpuND100.PageTable.AlternativePageTable);

            _run.RunText("prog " + file);

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.Contain("Unexpected EOF"));
            Assert.That(((CpuND100)_machine.cpu).ReadVirtualMemory(0x301, CpuND100.PageTable.AlternativePageTable), Is.EqualTo(0x5555));
        }

        [Test]
        public void Prog_OfAFileThatIsNotThere_IsAnError_AndLeavesTheCpuAlone()
        {
            _machine.cpu.CpuRegisters.PC = 0x1234;

            _run.RunText("prog " + Path.Combine(_folder, "NOT-THERE.PROG"));

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.StartWith("PROG load failed"));
            Assert.That(_machine.cpu.CpuRegisters.PC, Is.EqualTo(0x1234u));
        }

        [Test]
        public void Prog_OfAFileTooSmallToHoldTheFront_IsAnError()
        {
            string file = FileWith("SMALL.PROG", new byte[100]);

            _run.RunText("prog " + file);

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.StartWith("PROG load failed"));
        }

        // ── dump ─────────────────────────────────────────────────

        // Five bytes: two whole words (1 and 177777 octal) and one odd byte, which is no word.
        private static readonly byte[] FiveBytes = { 0x00, 0x01, 0xFF, 0xFF, 0x12 };

        [Test]
        public void Dump_WithoutAFileToWrite_PrintsTheTextForLookAtMemory()
        {
            string file = FileWith("FIVE.BIN", FiveBytes);

            _run.RunText("nd100.file.lookat " + file);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines, Is.EqualTo(new[]
            {
                "MEMORY 0 5",
                "LOOK MEMORY 0/1",
                "177777",
                ".",
                string.Empty,
                "@DUMP \"FIVE:BIN\" 0 1",
                "Dumped 2 words",
            }));
        }

        [Test]
        public void Dump_WithAFileToWrite_WritesTheSameTextThere()
        {
            string file = FileWith("FIVE.BIN", FiveBytes);
            string text = Path.Combine(_folder, "five.txt");
            File.WriteAllText(text, new string('x', 500));

            _run.RunText("nd100.file.lookat " + file + " " + text);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(File.ReadAllText(text), Is.EqualTo("MEMORY 0 5\r\nLOOK MEMORY 0/1\r\n177777\r\n.\r\n\r\n@DUMP \"FIVE:BIN\" 0 1"));
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Opening stream write " + text, "Dumped 2 words" }));
        }

        [Test]
        public void Dump_OfAFileThatIsNotThere_IsAnError()
        {
            _run.RunText("nd100.file.lookat " + Path.Combine(_folder, "NOT-THERE.BIN"));

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Does.StartWith("Failed: "));
        }

        // ── dir ──────────────────────────────────────────────────

        [Test]
        public void Dir_OfAFileThatIsNoDiskImage_IsAnError()
        {
            string file = FileWith("NOT-A-DISK.IMG", new byte[4096]);

            _run.RunText("dir " + file);

            Assert.That(_run.Errors, Has.Count.EqualTo(1));
            Assert.That(_run.Errors[0], Is.EqualTo("Failed to initialize NordFileSystem from " + file));
        }

        // The TPE test floppy of the test data folder. Its name is in its file name, and its
        // first file is the TPE monitor, 56182 bytes long.
        private const string FloppyImageName = "Nd-210523I01-XX-01D.img";

        [Test]
        public void Dir_ShowsWhatIsOnTheImage()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName);

            _run.RunText("dir " + image);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[0], Is.EqualTo("Directory name            : 210523I01-XX-01D"));
            Assert.That(_run.Lines, Has.Some.StartsWith("[000] (FLOPPY-USER)TPE-MON-100-B01:BPUN").And.EndsWith("(56182 bytes)"));
            Assert.That(_run.Lines, Has.Some.StartsWith("[033] (FLOPPY-USER)UNIVERS-DMA-C02:TEST"));
        }

        [Test]
        public void Dir_OfAnImageThatMayOnlyBeRead_StillShowsIt()
        {
            string image = Path.Combine(_folder, "READ-ONLY.IMG");
            File.Copy(RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName), image);
            File.SetAttributes(image, FileAttributes.ReadOnly);
            try
            {
                _run.RunText("dir " + image);
            }
            finally
            {
                File.SetAttributes(image, FileAttributes.Normal);
            }

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(_run.Lines[0], Is.EqualTo("Directory name            : 210523I01-XX-01D"));
        }

        [Test]
        public void Dir_WithAFileName_CopiesThatFileOutOfTheImage()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName);
            string copy = Path.Combine(_folder, "tpe-mon.bpun");

            _run.RunText("dir " + image + " TPE-MON-100-B01 " + copy);

            Assert.That(_run.Errors, Is.Empty);
            Assert.That(new FileInfo(copy).Length, Is.EqualTo(56182));
            Assert.That(_run.Lines, Is.EqualTo(new[] { "Creating file [" + copy + "]", "Exported 56182 bytes!" }));
        }

        [Test]
        public void Dir_WithAFileNameThatIsNotOnTheImage_IsAnError_AndWritesNoFile()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName);
            string copy = Path.Combine(_folder, "nothing.bin");

            _run.RunText("dir " + image + " NO-SUCH-FILE " + copy);

            Assert.That(_run.Errors, Is.EqualTo(new[] { "Unable to export NO-SUCH-FILE" }));
            Assert.That(File.Exists(copy), Is.False);
        }

        [Test]
        public void Dir_WithAFileNameButNoFileToWrite_IsAnError()
        {
            string image = RetroCore.Testing.TestDataFiles.Require("NdFloppies", FloppyImageName);

            _run.RunText("dir " + image + " TPE-MON-100-B01");

            Assert.That(_run.Errors, Is.EqualTo(new[] { "dir: give the file to write the copy to: dir IMAGE NDFILE OUTFILE" }));
        }
    }
}
