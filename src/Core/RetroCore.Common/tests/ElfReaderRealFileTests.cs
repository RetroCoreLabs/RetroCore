//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Common.Format;
using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    /// <summary>
    /// The ELF reader against two real files: <c>rv32ui-p-simple</c> (ELF32) and
    /// <c>rv64ui-p-simple</c> (ELF64) from riscv-tests.
    /// </summary>
    /// <remarks>
    /// Every expected value was read from the same files with GNU <c>readelf -h -l -s -S</c>
    /// (binutils, the riscv64-unknown-linux-gnu toolchain), not from this reader.
    /// </remarks>
    [TestFixture]
    public class ElfReaderRealFileTests
    {
        private const ushort EmRiscV = 243;

        private static byte[] Asset(string name)
            => File.ReadAllBytes(Path.Combine(TestContext.CurrentContext.TestDirectory, "assets", "elf", name));

        [TestCase("rv32ui-p-simple", true)]
        [TestCase("rv64ui-p-simple", false)]
        public void Header_MatchesReadelf(string file, bool is32)
        {
            ElfReader.ElfInfo info = ElfReader.Parse(Asset(file));

            Assert.That(info.Is32Bit, Is.EqualTo(is32));
            Assert.That(info.IsBigEndian, Is.False);
            Assert.That(info.Type, Is.EqualTo((ushort)2), "ET_EXEC");
            Assert.That(info.Machine, Is.EqualTo(EmRiscV));
            Assert.That(info.EntryPoint, Is.EqualTo(0x80000000ul));
        }

        [TestCase("rv32ui-p-simple")]
        [TestCase("rv64ui-p-simple")]
        public void LoadSegments_MatchReadelf(string file)
        {
            byte[] image = Asset(file);
            ElfReader.ElfInfo info = ElfReader.Parse(image);

            // readelf -l: LOAD 0x001000 0x80000000 filesz 0x1bc memsz 0x1bc; LOAD 0x002000 0x80001000 0x48 0x48.
            Assert.That(info.LoadSegments.Count, Is.EqualTo(2));
            AssertSegment(info.LoadSegments[0], 0x80000000, 0x1BC, 0x1BC);
            AssertSegment(info.LoadSegments[1], 0x80001000, 0x48, 0x48);

            // The bytes are the file content at p_offset.
            Assert.That(info.LoadSegments[0].Bytes, Is.EqualTo(image.AsSpan(0x1000, 0x1BC).ToArray()));
            Assert.That(info.LoadSegments[1].Bytes, Is.EqualTo(image.AsSpan(0x2000, 0x48).ToArray()));
        }

        [TestCase("rv32ui-p-simple")]
        [TestCase("rv64ui-p-simple")]
        public void Symbols_MatchReadelf(string file)
        {
            ElfReader.ElfInfo info = ElfReader.Parse(Asset(file));

            // readelf -s: 17 entries; the reader leaves out the null entry 0.
            Assert.That(info.Symbols.Count, Is.EqualTo(16));

            Assert.That(info.TryGetSymbol("tohost", out ElfReader.Symbol tohost), Is.True);
            Assert.That(tohost.Value, Is.EqualTo(0x80001000ul));
            Assert.That(tohost.Size, Is.EqualTo(8ul));
            Assert.That(tohost.Binding, Is.EqualTo((byte)1), "GLOBAL");
            Assert.That(tohost.Type, Is.EqualTo((byte)0), "NOTYPE");
            Assert.That(tohost.SectionIndex, Is.EqualTo((ushort)2));

            Assert.That(info.TryGetSymbol("fromhost", out ElfReader.Symbol fromhost), Is.True);
            Assert.That(fromhost.Value, Is.EqualTo(0x80001040ul));
            Assert.That(info.TryGetSymbol("_start", out ElfReader.Symbol start), Is.True);
            Assert.That(start.Value, Is.EqualTo(0x80000000ul));
            Assert.That(info.TryGetSymbol("write_tohost", out ElfReader.Symbol wt), Is.True);
            Assert.That(wt.Value, Is.EqualTo(0x8000003Cul));
            Assert.That(wt.Binding, Is.EqualTo((byte)0), "LOCAL");

            Assert.That(info.TryGetSymbol("no_such_symbol", out _), Is.False);
        }

        [TestCase("rv32ui-p-simple")]
        [TestCase("rv64ui-p-simple")]
        public void TruncatedFile_Throws(string file)
        {
            // Cut inside the second segment's file content (it starts at 0x2000).
            byte[] image = Asset(file);
            Array.Resize(ref image, 0x2010);
            Assert.Throws<FormatException>(() => ElfReader.Parse(image));
        }

        [Test]
        public void FileSizeLargerThanMemorySize_Throws()
        {
            // readelf -l: header 0 is RISCV_ATTRIBUTES (filesz 0x50, memsz 0 - legal, it is not loaded),
            // header 1 is the first PT_LOAD, at e_phoff 0x34 + 32. Its p_memsz (at +20) 0x1BC becomes 0x10.
            byte[] image = Asset("rv32ui-p-simple");
            const int load0 = 0x34 + 32;
            Assert.That(BitConverter.ToUInt32(image, load0 + 20), Is.EqualTo(0x1BCu), "test setup: p_memsz");
            BitConverter.GetBytes(0x10u).CopyTo(image, load0 + 20);
            Assert.Throws<FormatException>(() => ElfReader.Parse(image));
        }

        [Test]
        public void SymbolTableOutsideFile_Throws()
        {
            // ELF64 .symtab is section 4 (readelf -S: offset 0x2098). Point its sh_offset past the end.
            byte[] image = Asset("rv64ui-p-simple");
            ulong shoff = BitConverter.ToUInt64(image, 40);
            int symtabHeader = (int)shoff + 4 * 64;
            Assert.That(BitConverter.ToUInt64(image, symtabHeader + 24), Is.EqualTo(0x2098ul), "test setup: sh_offset");
            BitConverter.GetBytes((ulong)image.Length).CopyTo(image, symtabHeader + 24);
            Assert.Throws<FormatException>(() => ElfReader.Parse(image));
        }

        private static void AssertSegment(ElfReader.LoadSegment seg, ulong addr, int filesz, ulong memsz)
        {
            Assert.That(seg.PhysicalAddress, Is.EqualTo(addr), "p_paddr");
            Assert.That(seg.VirtualAddress, Is.EqualTo(addr), "p_vaddr");
            Assert.That(seg.Bytes.Length, Is.EqualTo(filesz), "p_filesz");
            Assert.That(seg.MemorySize, Is.EqualTo(memsz), "p_memsz");
        }
    }
}
