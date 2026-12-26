//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common.Format;
using NUnit.Framework;

namespace RetroCore.Common.Tests
{
    [TestFixture]
    public class ElfReaderTests
    {
        // Tiny synthetic ELF32 BE-SPARC executable:
        //   - one PT_LOAD segment at paddr 0xFFD00000
        //   - file content "ABCD" (filesz=4); memsz=8 (4-byte BSS gap)
        //   - entry point 0xFFD00000
        // Encoded by hand per the ELF32 spec.
        private static byte[] BuildSyntheticElf()
        {
            byte[] elf = new byte[52 + 32 + 4];          // header + 1 PHDR + 4 bytes payload

            // e_ident
            elf[0] = 0x7F; elf[1] = (byte)'E'; elf[2] = (byte)'L'; elf[3] = (byte)'F';
            elf[4] = 1;                  // ELFCLASS32
            elf[5] = 2;                  // ELFDATA2MSB (big-endian)
            elf[6] = 1;                  // EV_CURRENT

            // big-endian half / word writers
            void w16(int o, ushort v) { elf[o] = (byte)(v >> 8); elf[o + 1] = (byte)v; }
            void w32(int o, uint v)
            {
                elf[o] = (byte)(v >> 24); elf[o + 1] = (byte)(v >> 16);
                elf[o + 2] = (byte)(v >> 8); elf[o + 3] = (byte)v;
            }

            w16(16, 2);                  // e_type     = ET_EXEC
            w16(18, 2);                  // e_machine  = EM_SPARC
            w32(20, 1);                  // e_version
            w32(24, 0xFFD00000);         // e_entry
            w32(28, 52);                 // e_phoff
            w32(32, 0);                  // e_shoff
            w32(36, 0);                  // e_flags
            w16(40, 52);                 // e_ehsize
            w16(42, 32);                 // e_phentsize
            w16(44, 1);                  // e_phnum
            w16(46, 0);                  // e_shentsize
            w16(48, 0);                  // e_shnum
            w16(50, 0);                  // e_shstrndx

            int ph = 52;
            w32(ph + 0, 1);              // p_type    = PT_LOAD
            w32(ph + 4, 52 + 32);        // p_offset  (right after PHDR)
            w32(ph + 8, 0xFFD00000);     // p_vaddr
            w32(ph + 12, 0xFFD00000);    // p_paddr
            w32(ph + 16, 4);             // p_filesz
            w32(ph + 20, 8);             // p_memsz   (4-byte BSS gap)
            w32(ph + 24, 5);             // p_flags
            w32(ph + 28, 4);             // p_align

            int payload = 52 + 32;
            elf[payload + 0] = (byte)'A';
            elf[payload + 1] = (byte)'B';
            elf[payload + 2] = (byte)'C';
            elf[payload + 3] = (byte)'D';

            return elf;
        }

        [Test]
        public void Parse_ReturnsExpectedMetadataAndOneLoadSegment()
        {
            byte[] elf = BuildSyntheticElf();
            ElfReader.ElfInfo info = ElfReader.Parse(elf);

            Assert.That(info.Is32Bit, Is.True);
            Assert.That(info.IsBigEndian, Is.True);
            Assert.That(info.Type, Is.EqualTo((ushort)2));               // ET_EXEC
            Assert.That(info.Machine, Is.EqualTo((ushort)2));            // EM_SPARC
            Assert.That(info.EntryPoint, Is.EqualTo(0xFFD00000u));

            Assert.That(info.LoadSegments.Count, Is.EqualTo(1));
            ElfReader.LoadSegment seg = info.LoadSegments[0];
            Assert.That(seg.PhysicalAddress, Is.EqualTo(0xFFD00000u));
            Assert.That(seg.VirtualAddress, Is.EqualTo(0xFFD00000u));
            Assert.That(seg.Bytes.Length, Is.EqualTo(4));
            Assert.That(seg.Bytes, Is.EqualTo(new byte[] { (byte)'A', (byte)'B', (byte)'C', (byte)'D' }));
            Assert.That(seg.MemorySize, Is.EqualTo(8u));
        }

        [Test]
        public void IsElf_DetectsMagic()
        {
            Assert.That(ElfReader.IsElf(BuildSyntheticElf()), Is.True);
            Assert.That(ElfReader.IsElf(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }), Is.False);
            Assert.That(ElfReader.IsElf(new byte[] { 0x7F }), Is.False);
            Assert.That(ElfReader.IsElf(null!), Is.False);
        }

        [Test]
        public void Parse_NotElf_Throws()
        {
            byte[] junk = new byte[64];
            for (int i = 0; i < junk.Length; i++) junk[i] = 0xCC;
            Assert.Throws<FormatException>(() => ElfReader.Parse(junk));
        }

        [Test]
        public void Parse_TooShort_Throws()
        {
            Assert.Throws<FormatException>(() => ElfReader.Parse(new byte[10]));
        }

        [Test]
        public void Parse_DamagedElf64Header_Throws()
        {
            // ELF64 is supported (ElfReaderRealFileTests). Marking this ELF32 file as ELFCLASS64
            // makes its header nonsense in the wider ELF64 layout: e_shoff (offset 40) then reads
            // the ELF32 e_ehsize..e_shentsize bytes, 0x0034002000010000, far past the end of the file.
            byte[] elf = BuildSyntheticElf();
            elf[4] = 2;             // ELFCLASS64
            Assert.Throws<FormatException>(() => ElfReader.Parse(elf));
        }
    }
}
