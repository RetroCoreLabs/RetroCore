//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using NUnit.Framework;

namespace RetroCore.Devices.SCSI.Tests
{
    /// <summary>
    /// A tape kept as a folder whose <c>index.tape</c> gives the order of its files.
    /// </summary>
    [TestFixture]
    [Category("SCSI")]
    public class SCSITapeIndexTests
    {
        private string _folder = null!;

        [SetUp]
        public void MakeFolder()
        {
            _folder = Path.Combine(Path.GetTempPath(), "RetroCoreTapeIndex-" + Path.GetRandomFileName());
            Directory.CreateDirectory(_folder);
            File.WriteAllText(Path.Combine(_folder, "core.cpio"), "second");
            File.WriteAllText(Path.Combine(_folder, "list.cpio"), "first");
            File.WriteAllText(Path.Combine(_folder, "01.txt"), "not on the tape");
        }

        [TearDown]
        public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

        [TestCase(true)]
        [TestCase(false)]
        public void TheFiles_ComeInTheOrderOfTheIndex_WithAMarkBetween(bool mountTheIndex)
        {
            string index = WriteIndex("list.cpio\r\n\ncore.cpio\n");
            using tape_file tape = new tape_file();
            Assert.That(tape.Load(mountTheIndex ? index : _folder), Is.True);
            Assert.That(tape.SegmentCount, Is.EqualTo(2));
            byte[] block = new byte[512];
            Assert.That(Text(tape, block), Is.EqualTo("first"));
            Assert.That(tape.read_block(block, 512).status, Is.EqualTo(tape_status.FILEMARK));
            Assert.That(Text(tape, block), Is.EqualTo("second"));
        }

        [TestCase("list.cpio\nmissing.cpio\n")]
        [TestCase("../list.cpio\n")]
        [TestCase("")]
        public void AnIndexThatCannotBeFollowed_IsRefused(string text)
        {
            string index = WriteIndex(text);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "list.cpio"), "outside");
            try
            {
                using tape_file tape = new tape_file();
                Assert.That(tape.Load(index), Is.False);
                Assert.That(tape.IsLoaded, Is.False);
            }
            finally
            {
                File.Delete(Path.Combine(Path.GetTempPath(), "list.cpio"));
            }
        }

        private string WriteIndex(string text)
        {
            string index = Path.Combine(_folder, tape_file.IndexFileName);
            File.WriteAllText(index, text);
            return index;
        }

        private static string Text(tape_file tape, byte[] block)
        {
            (tape_status status, uint count) = tape.read_block(block, (uint)block.Length);
            Assert.That(status, Is.EqualTo(tape_status.OK));
            return Encoding.ASCII.GetString(block, 0, (int)count);
        }
    }
}
