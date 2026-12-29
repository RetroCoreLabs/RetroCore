//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Common.Format;

namespace RetroCore.Common.Tests
{
    /// <summary>
    /// The readers that turn a program file of any format into the same description of a program.
    /// </summary>
    [TestFixture]
    public class ProgramFileReaderTests
    {
        // The example of the Wikipedia article "SREC (file format)": three data records, a count, an end.
        private const string PublishedSRecords =
            "S00F000068656C6C6F202020202000003C\r\n" +
            "S11F00007C0802A6900100049421FFF07C6C1B787C8C23783C6000003863000026\r\n" +
            "S11F001C4BFFFFE5398000007D83637880010014382100107C0803A64E800020E9\r\n" +
            "S111003848656C6C6F20776F726C642E0A0042\r\n" +
            "S5030003F9\r\n" +
            "S9030000FC\r\n";

        private static readonly ProgramFileReader[] All =
        {
            new ElfProgramReader(), new IntelHexProgramReader(), new SRecordProgramReader(),
        };

        [Test]
        public void SRecord_PublishedExample_IsOnePartWithItsText()
        {
            ProgramImage image = Read(new SRecordProgramReader(), PublishedSRecords);
            Assert.That(image.Parts, Has.Count.EqualTo(1), "the three records follow each other");
            Assert.That(image.Parts[0].Address, Is.EqualTo(0));
            Assert.That(image.Parts[0].Bytes.Length, Is.EqualTo(0x38 + 14));
            Assert.That(image.Parts[0].Bytes.Span[0], Is.EqualTo(0x7C));
            Assert.That(Encoding.ASCII.GetString(image.Parts[0].Bytes.Span.Slice(0x38, 13)), Is.EqualTo("Hello world.\n"));
            Assert.That(image.EntryPoint, Is.EqualTo(0));
        }

        /// <summary>
        /// The example of Motorola's manual, appendix C, section C.3.
        /// </summary>
        [Test]
        public void SRecord_ExampleOfTheManual()
        {
            ProgramImage image = Read(new SRecordProgramReader(),
                "S00600004844521B\nS1130000285F245F2212226A000424290008237C2A\nS11300100002000800082629001853812341001813\n"
                + "S113002041E900084E42234300182342000824A952\nS107003000144ED492\nS9030000FC\n");
            Assert.That(image.Parts, Has.Count.EqualTo(1));
            Assert.That(image.Parts[0].Bytes.Length, Is.EqualTo(0x34));
            Assert.That(image.Parts[0].Bytes.Span.Slice(0, 4).ToArray(), Is.EqualTo(new byte[] { 0x28, 0x5F, 0x24, 0x5F }));
            Assert.That(image.Parts[0].Bytes.Span.Slice(0x30).ToArray(), Is.EqualTo(new byte[] { 0x00, 0x14, 0x4E, 0xD4 }));
        }

        /// <summary>
        /// Addresses of two, three and four bytes, each with the end record of its kind.
        /// </summary>
        /// <param name="data">
        /// The type and address of the data record.
        /// </param>
        /// <param name="end">
        /// The type and address of the end record.
        /// </param>
        /// <param name="address">
        /// The address of the data.
        /// </param>
        /// <param name="entry">
        /// The start address.
        /// </param>
        [TestCase("1" + "1234", "9" + "1236", 0x1234u, 0x1236u)]
        [TestCase("2" + "123456", "8" + "123458", 0x123456u, 0x123458u)]
        [TestCase("3" + "89ABCDEF", "7" + "89ABCDF0", 0x89ABCDEFu, 0x89ABCDF0u)]
        public void SRecord_AddressSizes(string data, string end, uint address, uint entry)
        {
            ProgramImage image = Read(new SRecordProgramReader(), Record(data[0], data.Substring(1) + "AA55") + "\n" + Record(end[0], end.Substring(1)));
            Assert.That(image.Parts[0].Address, Is.EqualTo(address));
            Assert.That(image.Parts[0].Bytes.ToArray(), Is.EqualTo(new byte[] { 0xAA, 0x55 }));
            Assert.That(image.EntryPoint, Is.EqualTo(entry));
        }

        [TestCase("S1137AF00A0A0D0000000000000000000000000062", "check sum")]
        [TestCase("S1137AF00A0A0D00", "shorter")]
        [TestCase("S1020061", "too short")]
        [TestCase("hello", "not an S-record")]
        [TestCase("S1050000AA5\u00a7FB", "hexadecimal")]
        public void SRecord_DamagedFile_IsRefusedWithTheLineAndTheReason(string line, string reason)
        {
            FormatException? e = Assert.Throws<FormatException>(() => Read(new SRecordProgramReader(), "S00F000068656C6C6F202020202000003C\n" + line));
            Assert.That(e!.Message, Does.Contain("line 2"));
            Assert.That(e.Message, Does.Contain(reason));
        }

        [Test]
        public void SRecord_WrongCountOfRecords_IsRefused()
        {
            string text = PublishedSRecords.Replace("S111003848656C6C6F20776F726C642E0A0042\r\n", "");
            Assert.Throws<FormatException>(() => Read(new SRecordProgramReader(), text));
        }

        /// <summary>
        /// Two records with a gap between them are two parts, and nothing is made up for the gap.
        /// </summary>
        [Test]
        public void IntelHex_GapMakesASecondPart_AndBothStartRecordsAreRead()
        {
            string data = ":01000000AA55\n:01001000BB34\n";
            ProgramImage linear = Read(new IntelHexProgramReader(), data + ":04000005000000CD2A\n:00000001FF");
            Assert.That(linear.Parts, Has.Count.EqualTo(2));
            Assert.That(linear.Parts[1].Address, Is.EqualTo(0x10));
            Assert.That(linear.Parts[1].Bytes.ToArray(), Is.EqualTo(new byte[] { 0xBB }));
            Assert.That(linear.EntryPoint, Is.EqualTo(0xCD));

            ProgramImage segment = Read(new IntelHexProgramReader(), data + ":0400000300003800C1\n:00000001FF");
            Assert.That(segment.EntryPoint, Is.EqualTo(0x3800));
            Assert.That(Read(new IntelHexProgramReader(), data).EntryPoint, Is.Null);
        }

        /// <summary>
        /// A byte that the file gives twice has the later value, also in the flat block for a ROM.
        /// </summary>
        [Test]
        public void IntelHex_ByteGivenTwice_HasTheLaterValue()
        {
            byte[] flat = IntelHexReader.ConvertToBinary(":0400000011223344" + "52\n:01000100AA54\n:00000001FF");
            Assert.That(flat, Is.EqualTo(new byte[] { 0x11, 0xAA, 0x33, 0x44 }));
        }

        [Test]
        public void Elf_RealFile_GivesTheSameSegmentsAsTheElfReader()
        {
            byte[] file = File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "elf", "rv32ui-p-simple"));
            ElfReader.ElfInfo elf = ElfReader.Parse(file);
            ProgramImage image = new ElfProgramReader().Read(file);
            Assert.That(image.EntryPoint, Is.EqualTo(elf.EntryPoint));
            Assert.That(image.Processor, Does.StartWith("RISC-V"));
            Assert.That(image.Parts, Has.Count.EqualTo(elf.LoadSegments.Count));
            for (int i = 0; i < image.Parts.Count; i++)
            {
                Assert.That(image.Parts[i].Address, Is.EqualTo(elf.LoadSegments[i].PhysicalAddress));
                Assert.That(image.Parts[i].MemorySize, Is.EqualTo(elf.LoadSegments[i].MemorySize));
                Assert.That(image.Parts[i].Bytes.ToArray(), Is.EqualTo(elf.LoadSegments[i].Bytes));
            }
        }

        [Test]
        public void Find_GoesByContent()
        {
            Assert.That(ProgramFileReader.Find(All, Encoding.ASCII.GetBytes("\r\n" + PublishedSRecords)), Is.SameAs(All[2]));
            Assert.That(ProgramFileReader.Find(All, Encoding.ASCII.GetBytes(":00000001FF")), Is.SameAs(All[1]));
            Assert.That(ProgramFileReader.Find(All, new byte[] { 0x7F, (byte)'E', (byte)'L', (byte)'F', 1 }), Is.SameAs(All[0]));
            Assert.That(ProgramFileReader.Find(All, Encoding.ASCII.GetBytes("START: this is text")), Is.Null);
            Assert.That(ProgramFileReader.Find(All, ReadOnlySpan<byte>.Empty), Is.Null);
        }

        [Test]
        public void EveryReader_NamesItsFormat()
        {
            for (int i = 0; i < All.Length; i++)
            {
                Assert.That(All[i].Format.Name, Is.Not.Empty);
                Assert.That(All[i].Format.Extensions, Is.Not.Empty);
                Assert.That(All[i].Format.Processors, Is.Not.Empty);
            }
        }

        private static ProgramImage Read(ProgramFileReader reader, string text) => reader.Read(Encoding.Latin1.GetBytes(text));

        // An S-record with its length and check sum: the inverse of the low byte of the sum of all bytes.
        private static string Record(char type, string hex)
        {
            int count = hex.Length / 2 + 1;
            int sum = count;
            for (int i = 0; i < hex.Length; i += 2) sum += Convert.ToByte(hex.Substring(i, 2), 16);
            return "S" + type + count.ToString("X2") + hex + ((byte)~sum).ToString("X2");
        }
    }
}
