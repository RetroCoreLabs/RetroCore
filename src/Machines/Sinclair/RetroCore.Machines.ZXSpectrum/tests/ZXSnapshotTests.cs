//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Z80;
using RetroCore.Machines.ZXSpectrum.Snapshot;
using NUnit.Framework;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    [TestFixture]
    public class ZXSnapshotTests
    {
        // Build a synthetic 48K .sna with known register values and a PC stashed on the stack.
        private static byte[] BuildSna(ushort sp, ushort pc, byte border, byte fillByte)
        {
            byte[] d = new byte[SnaFile.Size48K];
            d[0] = 0x3F;                  // I
            Put(d, 9, 0x1234);            // HL
            Put(d, 11, 0x5678);           // DE
            Put(d, 13, 0x9ABC);           // BC
            Put(d, 15, 0xCAFE);           // IY
            Put(d, 17, 0xBEEF);           // IX
            d[19] = 0x04;                 // IFF2 set
            d[20] = 0x7E;                 // R
            Put(d, 21, 0x0F5A);           // AF
            Put(d, 23, sp);               // SP
            d[25] = 1;                    // IM 1
            d[26] = border;               // border

            // Fill 48 KB RAM image with a marker so we can verify the copy.
            for (int i = 27; i < d.Length; i++) d[i] = fillByte;

            // Stash PC on the stack: RAM index = sp - 0x4000.
            int ramIdx = 27 + (sp - 0x4000);
            d[ramIdx] = (byte)(pc & 0xFF);
            d[ramIdx + 1] = (byte)(pc >> 8);
            return d;
        }

        private static void Put(byte[] d, int off, ushort v) { d[off] = (byte)(v & 0xFF); d[off + 1] = (byte)(v >> 8); }

        [Test]
        public void Sna_Parse_RestoresRegistersAndPopsPc()
        {
            byte[] sna = BuildSna(sp: 0x8000, pc: 0xABCD, border: 5, fillByte: 0xAA);
            SpectrumSnapshot s = SnaFile.Read(sna);

            Assert.That(s.I, Is.EqualTo(0x3F));
            Assert.That(s.HL, Is.EqualTo(0x1234));
            Assert.That(s.IX, Is.EqualTo(0xBEEF));
            Assert.That(s.IY, Is.EqualTo(0xCAFE));
            Assert.That(s.AF, Is.EqualTo(0x0F5A));
            Assert.That(s.InterruptMode, Is.EqualTo(1));
            Assert.That(s.IFF2, Is.True);
            Assert.That(s.Border, Is.EqualTo(5));
            Assert.That(s.PC, Is.EqualTo(0xABCD), "PC popped from the stack");
            Assert.That(s.SP, Is.EqualTo(0x8002), "SP incremented by 2 after the pop");
        }

        [Test]
        public void Sna_WrongSize_Throws()
        {
            Assert.Throws<ArgumentException>(() => SnaFile.Read(new byte[100]));
        }

        [Test]
        public void Sna_Apply_RestoresRamAndRegistersToMachine()
        {
            byte[] sna = BuildSna(sp: 0x8000, pc: 0xABCD, border: 3, fillByte: 0x5A);
            // Overwrite a known RAM cell ($6000) with a sentinel.
            sna[27 + (0x6000 - 0x4000)] = 0x99;

            SpectrumSnapshot s = SnaFile.Read(sna);
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            m.RestoreState(s);

            Assert.That(m.Bus.ReadMemory(0x6000), Is.EqualTo(0x99), "RAM image restored to the bus");
            Assert.That(((Z80Registers)m.Z80.Registers).PC, Is.EqualTo(0xABCD));
            Assert.That(((Z80Registers)m.Z80.Registers).IX, Is.EqualTo(0xBEEF));
            Assert.That(m.Ula.BorderColour, Is.EqualTo(3));
        }

        [Test]
        public void Z80V1_Raw_ParsesRegistersAndMemory()
        {
            byte[] d = new byte[30 + (3 * SpectrumSnapshot.BankSize)];
            d[0] = 0x12;                 // A
            d[1] = 0x34;                 // F
            d[6] = 0x00; d[7] = 0x40;    // PC = 0x4000 (nonzero → v1)
            d[8] = 0x00; d[9] = 0x80;    // SP = 0x8000
            d[12] = 0x00;                // flags1: not compressed, border 0
            d[29] = 0x01;                // IM 1
            // RAM: sentinel at $C000.
            d[30 + (0xC000 - 0x4000)] = 0x77;

            SpectrumSnapshot s = Z80File.Read(d);
            Assert.That(s.AF, Is.EqualTo(0x1234));
            Assert.That(s.PC, Is.EqualTo(0x4000));
            Assert.That(s.SP, Is.EqualTo(0x8000));
            Assert.That(s.ReadMemory(0x4000 + 0xC000 - 0x4000), Is.EqualTo(0x77));
        }

        [Test]
        public void Z80V1_Compressed_DecompressesRleRuns()
        {
            // flags1 bit5 set → compressed. Encode: literal 0x01, run ED ED 04 0xAA, then end marker.
            byte[] d = new byte[30 + 8];
            d[6] = 0x00; d[7] = 0x40;    // PC nonzero → v1
            d[12] = 0x20;                // compressed
            int o = 30;
            d[o++] = 0x01;               // literal
            d[o++] = 0xED; d[o++] = 0xED; d[o++] = 0x04; d[o++] = 0xAA;   // 4 × 0xAA
            d[o++] = 0x00; d[o++] = 0xED; // start of end marker (00 ED ED 00) — only need to stop
            // (the decompressor stops at 00 ED ED 00; provide it fully)
            byte[] full = new byte[30 + 9];
            Array.Copy(d, full, 30 + 5);
            full[6] = 0x00; full[7] = 0x40; full[12] = 0x20;
            int p = 30;
            full[p++] = 0x01;
            full[p++] = 0xED; full[p++] = 0xED; full[p++] = 0x04; full[p++] = 0xAA;
            full[p++] = 0x00; full[p++] = 0xED; full[p++] = 0xED; full[p++] = 0x00;

            SpectrumSnapshot s = Z80File.Read(full);
            Assert.That(s.ReadMemory(0x4000 + 0), Is.EqualTo(0x01), "literal byte");
            Assert.That(s.ReadMemory(0x4000 + 1), Is.EqualTo(0xAA));
            Assert.That(s.ReadMemory(0x4000 + 4), Is.EqualTo(0xAA), "4-byte run expanded");
            Assert.That(s.ReadMemory(0x4000 + 5), Is.EqualTo(0x00), "stops after the run");
        }

        [Test]
        public void IProgramLoadable_AdvertisesSnapshotExtensions()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            string[] exts = ((RetroCore.Machines.Base.IProgramLoadable)m).ProgramFileExtensions;
            Assert.That(exts, Does.Contain(".sna"));
            Assert.That(exts, Does.Contain(".z80"));
        }

        [Test]
        public void IProgramLoadable_LoadProgram_AppliesSnaByContentSniff()
        {
            // The Avalonia DropRouter calls LoadProgram(bytes) — verify content
            // sniffing (no path) still recognises and applies an .sna image.
            byte[] sna = BuildSna(sp: 0x8000, pc: 0xABCD, border: 2, fillByte: 0x5A);
            sna[27 + (0x7000 - 0x4000)] = 0xC3;

            ZXSpectrumMachine m = new ZXSpectrumMachine();
            bool ok = ((RetroCore.Machines.Base.IProgramLoadable)m).LoadProgram(sna, autoRun: true);

            Assert.That(ok, Is.True);
            Assert.That(m.Bus.ReadMemory(0x7000), Is.EqualTo(0xC3), "RAM image applied");
            Assert.That(((Z80Registers)m.Z80.Registers).PC, Is.EqualTo(0xABCD));
            Assert.That(m.Ula.BorderColour, Is.EqualTo(2));
        }

        [Test]
        public void IProgramLoadable_LoadProgram_RejectsGarbage()
        {
            ZXSpectrumMachine m = new ZXSpectrumMachine();
            bool ok = ((RetroCore.Machines.Base.IProgramLoadable)m).LoadProgram(new byte[10], autoRun: true);
            Assert.That(ok, Is.False, "a 10-byte blob is neither a .sna nor a v1 .z80");
        }

        // Build a 48K v2 .z80: 30-byte base header (PC=0) + 23-byte additional
        // header + one memory block.
        private static byte[] BuildZ80V2(ushort realPc, byte hwMode, byte page, int blockLen, byte[] blockData)
        {
            int o = 55;                                  // 30 base + 2 len + 23 additional
            byte[] d = new byte[o + 3 + blockData.Length];
            d[0] = 0x12; d[1] = 0x34;                    // AF
            d[6] = 0; d[7] = 0;                          // PC = 0 → v2/3
            d[8] = 0x00; d[9] = 0x80;                    // SP
            d[12] = 0x00;                                // flags1: border 0
            d[29] = 0x01;                                // IM 1
            d[30] = 23; d[31] = 0;                       // additional-header length = 23 (v2)
            d[32] = (byte)(realPc & 0xFF); d[33] = (byte)(realPc >> 8);
            d[34] = hwMode;
            d[o] = (byte)(blockLen & 0xFF); d[o + 1] = (byte)(blockLen >> 8);
            d[o + 2] = page;
            Array.Copy(blockData, 0, d, o + 3, blockData.Length);
            return d;
        }

        [Test]
        public void Z80V2_48k_UncompressedPage5_LoadsToC000()
        {
            byte[] page = new byte[0x4000];
            page[0] = 0x99;                              // first byte of $C000
            byte[] d = BuildZ80V2(realPc: 0x6000, hwMode: 0, page: 5, blockLen: 0xFFFF, blockData: page);

            SpectrumSnapshot s = Z80File.Read(d);
            Assert.That(s.PC, Is.EqualTo(0x6000), "PC comes from the v2 additional header");
            Assert.That(s.InterruptMode, Is.EqualTo(1));
            Assert.That(s.ReadMemory(0x4000 + 0x8000), Is.EqualTo(0x99), "page 5 → $C000 (RAM offset 0x8000)");
        }

        [Test]
        public void Z80V2_48k_CompressedBlock_DecompressesRuns()
        {
            // page 8 → $4000 (offset 0). Block: literal 0x01, then 4×0xAA.
            byte[] block = { 0x01, 0xED, 0xED, 0x04, 0xAA };
            byte[] d = BuildZ80V2(realPc: 0x4000, hwMode: 0, page: 8, blockLen: block.Length, blockData: block);

            SpectrumSnapshot s = Z80File.Read(d);
            Assert.That(s.ReadMemory(0x4000 + 0), Is.EqualTo(0x01), "literal");
            Assert.That(s.ReadMemory(0x4000 + 1), Is.EqualTo(0xAA));
            Assert.That(s.ReadMemory(0x4000 + 4), Is.EqualTo(0xAA), "4-byte run expanded");
            Assert.That(s.ReadMemory(0x4000 + 5), Is.EqualTo(0x00), "stops at block end");
        }

        [Test]
        public void Z80V2_128kMode_Declines()
        {
            // Hardware 4 in a version 2 file is a 128K with the ZX Interface 1. Until Ronny's decision "load, with a
            // warning" the reader refused the file for the interface; now it reads it as a 128K game without the
            // interface, and the 48K machine is the one that declines it.
            byte[] d = BuildZ80V2(realPc: 0x6000, hwMode: 4, page: 5, blockLen: 0xFFFF, blockData: new byte[0x4000]);
            SpectrumSnapshot s = Z80File.Read(d);
            Assert.That(s.Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum128K));
            Assert.That(s.DroppedAddOn, Does.Contain("Interface 1"));

            ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
            Assert.That(m.WhyNotRestorable(s), Does.Contain("ZX Spectrum 128"), "128K-mode .z80 needs the 128K machine");
            Assert.Throws<InvalidOperationException>(() => m.RestoreState(s));
        }

        [Test]
        public void IProgramLoadable_LoadsV2Z80ByContentSniff()
        {
            byte[] page = new byte[0x4000];
            page[0x100] = 0x42;
            byte[] d = BuildZ80V2(realPc: 0x6000, hwMode: 0, page: 5, blockLen: 0xFFFF, blockData: page);

            ZXSpectrumMachine m = new ZXSpectrumMachine();
            bool ok = ((RetroCore.Machines.Base.IProgramLoadable)m).LoadProgram(d, autoRun: true);
            Assert.That(ok, Is.True, "v2 .z80 recognised + applied via the drop path");
            Assert.That(m.Bus.ReadMemory(0xC100), Is.EqualTo(0x42));
            Assert.That(((Z80Registers)m.Z80.Registers).PC, Is.EqualTo(0x6000));
        }
    }
}
