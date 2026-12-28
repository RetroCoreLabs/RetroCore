//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;

using RetroCore.Machines.Base;
using NUnit.Framework;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;
using RetroCore.Chips.MOS.Video.VICII;
using RetroCore.Testing;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// Validation of the C64 <c>.crt</c> cartridge parser (<see cref="C64CrtImage"/>)
    /// and the machine-level insert/eject path (ROML/ROMH overlays + GAME/EXROM lines).
    /// </summary>
    [TestFixture]
    public class C64CartridgeTests
    {
        // ── Synthetic .crt builders ──

        private static void WriteBE16(byte[] d, int off, int value)
        {
            d[off] = (byte)(value >> 8);
            d[off + 1] = (byte)value;
        }

        private static void WriteBE32(byte[] d, int off, int value)
        {
            d[off] = (byte)(value >> 24);
            d[off + 1] = (byte)(value >> 16);
            d[off + 2] = (byte)(value >> 8);
            d[off + 3] = (byte)value;
        }

        // Build a .crt with one CHIP packet (bank 0). exromByte/gameByte follow the
        // CRT convention: 0 = line asserted (low), 1 = inactive (high).
        private static byte[] BuildCrt(int exromByte, int gameByte, string name, int loadAddr, byte[] chipData)
        {
            byte[] sig = System.Text.Encoding.ASCII.GetBytes("C64 CARTRIDGE");
            int total = 0x40 + 0x10 + chipData.Length;
            byte[] d = new byte[total];

            for (int i = 0; i < sig.Length; i++)
            {
                d[i] = sig[i];
            }
            WriteBE32(d, 0x10, 0x40);   // header length
            WriteBE16(d, 0x14, 0x0100); // version
            WriteBE16(d, 0x16, 0);      // hardware type 0 = normal
            d[0x18] = (byte)exromByte;
            d[0x19] = (byte)gameByte;
            byte[] nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
            for (int i = 0; i < nameBytes.Length && i < 32; i++)
            {
                d[0x20 + i] = nameBytes[i];
            }

            // CHIP packet at $40.
            int p = 0x40;
            byte[] chipSig = System.Text.Encoding.ASCII.GetBytes("CHIP");
            for (int i = 0; i < chipSig.Length; i++)
            {
                d[p + i] = chipSig[i];
            }
            WriteBE32(d, p + 0x04, 0x10 + chipData.Length); // packet length
            WriteBE16(d, p + 0x08, 0);                      // chip type ROM
            WriteBE16(d, p + 0x0A, 0);                      // bank 0
            WriteBE16(d, p + 0x0C, loadAddr);               // load address
            WriteBE16(d, p + 0x0E, chipData.Length);        // image size
            for (int i = 0; i < chipData.Length; i++)
            {
                d[p + 0x10 + i] = chipData[i];
            }
            return d;
        }

        private static byte[] Fill(int length, byte value)
        {
            byte[] b = new byte[length];
            for (int i = 0; i < length; i++)
            {
                b[i] = value;
            }
            return b;
        }

        // Build a bank-switched .crt: one CHIP packet per bank, each an 8 KB ROML image
        // loaded at $8000 with the packet's bank number.
        private static byte[] BuildBankedCrt(int exromByte, int gameByte, int hwType, string name, byte[][] banks)
        {
            byte[] sig = System.Text.Encoding.ASCII.GetBytes("C64 CARTRIDGE");
            int total = 0x40;
            for (int b = 0; b < banks.Length; b++)
            {
                total += 0x10 + banks[b].Length;
            }
            byte[] d = new byte[total];

            for (int i = 0; i < sig.Length; i++)
            {
                d[i] = sig[i];
            }
            WriteBE32(d, 0x10, 0x40);
            WriteBE16(d, 0x14, 0x0100);
            WriteBE16(d, 0x16, hwType);
            d[0x18] = (byte)exromByte;
            d[0x19] = (byte)gameByte;
            byte[] nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
            for (int i = 0; i < nameBytes.Length && i < 32; i++)
            {
                d[0x20 + i] = nameBytes[i];
            }

            int p = 0x40;
            byte[] chipSig = System.Text.Encoding.ASCII.GetBytes("CHIP");
            for (int b = 0; b < banks.Length; b++)
            {
                for (int i = 0; i < chipSig.Length; i++)
                {
                    d[p + i] = chipSig[i];
                }
                WriteBE32(d, p + 0x04, 0x10 + banks[b].Length);
                WriteBE16(d, p + 0x08, 0);     // chip type ROM
                WriteBE16(d, p + 0x0A, b);     // bank number
                WriteBE16(d, p + 0x0C, 0x8000); // load address (8 KB bank at $8000)
                WriteBE16(d, p + 0x0E, banks[b].Length);
                for (int i = 0; i < banks[b].Length; i++)
                {
                    d[p + 0x10 + i] = banks[b][i];
                }
                p += 0x10 + banks[b].Length;
            }
            return d;
        }

        // Build an EasyFlash .crt: TWO CHIP packets per bank — an 8 KB ROML at $8000
        // and an 8 KB ROMH at $A000 — so both halves can be checked per bank. The
        // first byte of each half is a distinct sentinel (lowBase+bank / highBase+bank).
        private static byte[] BuildEasyFlashCrt(int exromByte, int gameByte, string name,
            int bankCount, byte lowBase, byte highBase)
        {
            byte[] sig = System.Text.Encoding.ASCII.GetBytes("C64 CARTRIDGE");
            const int chipBytes = 0x2000;
            int total = 0x40 + bankCount * 2 * (0x10 + chipBytes);
            byte[] d = new byte[total];

            for (int i = 0; i < sig.Length; i++)
            {
                d[i] = sig[i];
            }
            WriteBE32(d, 0x10, 0x40);
            WriteBE16(d, 0x14, 0x0100);
            WriteBE16(d, 0x16, 32);          // hardware type 32 = EasyFlash
            d[0x18] = (byte)exromByte;
            d[0x19] = (byte)gameByte;
            byte[] nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
            for (int i = 0; i < nameBytes.Length && i < 32; i++)
            {
                d[0x20 + i] = nameBytes[i];
            }

            byte[] chipSig = System.Text.Encoding.ASCII.GetBytes("CHIP");
            int p = 0x40;
            for (int b = 0; b < bankCount; b++)
            {
                // ROML chip ($8000) then ROMH chip ($A000) for this bank.
                p = WriteEasyFlashChip(d, p, chipSig, b, 0x8000, (byte)(lowBase + b), chipBytes);
                p = WriteEasyFlashChip(d, p, chipSig, b, 0xA000, (byte)(highBase + b), chipBytes);
            }
            return d;
        }

        private static int WriteEasyFlashChip(byte[] d, int p, byte[] chipSig, int bank,
            int loadAddr, byte firstByte, int chipBytes)
        {
            for (int i = 0; i < chipSig.Length; i++)
            {
                d[p + i] = chipSig[i];
            }
            WriteBE32(d, p + 0x04, 0x10 + chipBytes);
            WriteBE16(d, p + 0x08, 2);          // chip type 2 = Flash (EasyFlash)
            WriteBE16(d, p + 0x0A, bank);       // bank number
            WriteBE16(d, p + 0x0C, loadAddr);   // load address ($8000 or $A000)
            WriteBE16(d, p + 0x0E, chipBytes);  // image size
            d[p + 0x10] = firstByte;            // distinct sentinel; rest zero
            return p + 0x10 + chipBytes;
        }

        // Eight 8 KB banks whose first byte is 0xB0 + bank index (distinct per bank).
        private static byte[][] MakeBanks(int count, byte firstByteBase)
        {
            byte[][] banks = new byte[count][];
            for (int b = 0; b < count; b++)
            {
                banks[b] = new byte[0x2000];
                banks[b][0] = (byte)(firstByteBase + b);
            }
            return banks;
        }

        // ── Parser ──

        /// <summary>An 8 KB cartridge sets EXROM low / GAME high and fills ROML only.</summary>
        [Test]
        public void Crt_8k_ParsesRomLowAndLines()
        {
            byte[] rom = Fill(0x2000, 0x42);
            rom[0] = 0x09; // distinct first byte
            C64CrtImage crt = new C64CrtImage(BuildCrt(exromByte: 0, gameByte: 1, "TEST CART", 0x8000, rom));

            Assert.That(crt.Exrom, Is.False, "EXROM asserted (low)");
            Assert.That(crt.Game, Is.True, "GAME inactive (high)");
            Assert.That(crt.Name, Is.EqualTo("TEST CART"));
            Assert.That(crt.RomLow[0], Is.EqualTo(0x09));
            Assert.That(crt.RomLow[0x1FFF], Is.EqualTo(0x42));
        }

        /// <summary>A single 16 KB CHIP at $8000 splits into ROML and ROMH.</summary>
        [Test]
        public void Crt_16k_SingleChip_SplitsRomLowAndHigh()
        {
            byte[] rom = new byte[0x4000];
            rom[0x0000] = 0xA1;        // first ROML byte
            rom[0x2000] = 0xB2;        // first ROMH byte
            C64CrtImage crt = new C64CrtImage(BuildCrt(exromByte: 0, gameByte: 0, "16K", 0x8000, rom));

            Assert.That(crt.Game, Is.False);
            Assert.That(crt.Exrom, Is.False);
            Assert.That(crt.RomLow[0], Is.EqualTo(0xA1));
            Assert.That(crt.RomHigh[0], Is.EqualTo(0xB2));
        }

        /// <summary>A non-C64 image is rejected.</summary>
        [Test]
        public void Crt_BadSignature_Throws()
        {
            Assert.That(() => new C64CrtImage(new byte[0x80]), Throws.ArgumentException);
        }

        // ── Machine insert / eject ──

        /// <summary>Inserting an 8 KB cartridge maps its ROML at $8000 after the cold reboot.</summary>
        [Test]
        public void Insert_8k_MapsRomLowAt8000()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            byte[] rom = Fill(0x2000, 0xEA); // NOP fill, distinct sentinel first byte
            rom[0] = 0x4C;
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(exromByte: 0, gameByte: 1, "ROMLO CART", 0x8000, rom));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.CurrentCartridge, Is.Not.Null);
                Assert.That(c64.CurrentCartridge!.Name, Is.EqualTo("ROMLO CART"));
                // After ColdReset the 6510 port is $37 (LORAM/HIRAM high) so an 8K cart
                // maps ROML at $8000.
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x4C));
                Assert.That(c64.Peek(0x9FFF), Is.EqualTo(0xEA));

                // Ejecting releases the lines; $8000 reverts to (cleared) RAM.
                Assert.That(c64.EjectCartridge(), Is.True);
                Assert.That(c64.CurrentCartridge, Is.Null);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x00));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A 16 KB cartridge maps ROMH at $A000 (over BASIC).</summary>
        [Test]
        public void Insert_16k_MapsRomHighAtA000()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            byte[] rom = new byte[0x4000];
            rom[0x0000] = 0x11;
            rom[0x2000] = 0x22;
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(exromByte: 0, gameByte: 0, "16K CART", 0x8000, rom));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x11), "ROML at $8000");
                Assert.That(c64.Peek(0xA000), Is.EqualTo(0x22), "ROMH at $A000 over BASIC");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// The expansion port holds one thing: with a cartridge in it, <c>--expansion=reu1750</c>
        /// is refused with a message that says why, and the cartridge stays.
        /// </summary>
        [Test]
        public void ExpansionOption_WithACartridgeInThePort_IsRefused()
        {
            C64Machine c64 = new C64Machine(basicRom: null);
            byte[] rom = new byte[0x2000];
            rom[0x0000] = 0x11;
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(exromByte: 0, gameByte: 1, "8K CART", 0x8000, rom));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                System.ArgumentException? refused = Assert.Throws<System.ArgumentException>(
                    () => c64.ConfigureFromArgs(new[] { "--expansion=reu1750" }));
                Assert.That(refused!.Message, Does.Contain("cartridge"));
                Assert.That(c64.ExpansionDevice, Is.Null);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x11), "the cartridge is still there");
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ── Bank-switched mappers ──

        /// <summary>A multi-bank .crt parses every bank's ROML.</summary>
        [Test]
        public void Crt_Banked_ParsesAllBanks()
        {
            C64CrtImage crt = new C64CrtImage(BuildBankedCrt(0, 1, 5, "OCEAN", MakeBanks(8, 0xB0)));
            Assert.That(crt.BankCount, Is.EqualTo(8));
            Assert.That(crt.RomLowBank(0)[0], Is.EqualTo(0xB0));
            Assert.That(crt.RomLowBank(7)[0], Is.EqualTo(0xB7));
        }

        /// <summary>An Ocean cartridge maps the bank selected by a $DE00 write at $8000.</summary>
        [Test]
        public void Insert_Ocean_BankSwitchMapsSelectedBank()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildBankedCrt(exromByte: 0, gameByte: 1, hwType: 5, "OCEAN", MakeBanks(8, 0xB0)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xB0), "bank 0 mapped on insert");

                // Ocean bank register at $DE00: select bank 3, then bank 6.
                c64.Poke(0xDE00, 3);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xB3), "bank 3 after $DE00=3");
                c64.Poke(0xDE00, 6);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xB6), "bank 6 after $DE00=6");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A MagicDesk cartridge banks at $8000 and hides itself when bit 7 is set.</summary>
        [Test]
        public void Insert_MagicDesk_BankAndDisable()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildBankedCrt(exromByte: 0, gameByte: 1, hwType: 19, "MAGICDESK", MakeBanks(4, 0x40)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x40), "bank 0 mapped on insert");

                c64.Poke(0xDE00, 2);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x42), "bank 2 after $DE00=2");

                // Bit 7 set hides the cartridge → $8000 reverts to (cold-cleared) RAM.
                c64.Poke(0xDE00, 0x80);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x00), "cartridge disabled → RAM at $8000");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>An Ultimax cartridge maps ROMH at $E000.</summary>
        [Test]
        public void Insert_Ultimax_MapsRomHighAtE000()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            // Ultimax = EXROM high (1), GAME low (0). ROMH loads at $E000.
            byte[] rom = Fill(0x2000, 0x77);
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(exromByte: 1, gameByte: 0, "ULTIMAX", 0xE000, rom));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.Peek(0xE000), Is.EqualTo(0x77), "ROMH at $E000 in Ultimax mode");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// Ultimax mode switches off the RAM from $1000 up: a read there gives the byte the VIC read last,
        /// a write is lost, and a write to the cartridge does not reach the RAM below it. The VIC still
        /// sees that RAM, and finds the upper half of ROMH at $3000 in place of its character ROM at $1000
        /// ("The C64 PLA Dissected", terms p6, p7, p20 and p22 to p28).
        /// </summary>
        [Test]
        public void Insert_Ultimax_SwitchesOffTheRamForTheCpuOnly()
        {
            // The character ROM holds the screen code of U, ROMH that of A and, in its upper half, B.
            C64Machine c64 = new C64Machine(new byte[0x2000], Fill(0x2000, 0xEA), Fill(0x1000, 0x15));
            byte[] rom = Fill(0x2000, 0x01);
            Array.Fill(rom, (byte)0x02, 0x1000, 0x1000);
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(exromByte: 1, gameByte: 0, "ULTIMAX", 0xE000, rom));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);   // the RAM holds its power-on pattern
                c64.Poke(0xD018, 0x40);
                Assert.That(c64.ReadScreenText()[0], Does.StartWith("@@????@@"), "VIC at $1000: RAM");
                c64.Poke(0xD018, 0xC0);
                Assert.That(c64.ReadScreenText()[0], Does.StartWith("BBBB"), "VIC at $3000: upper half of ROMH");
                c64.Cpu.ExecuteOne();       // the reset; its clocks make the VIC read at $33F8 or $3F00-$3FFF

                for (uint address = 0x1000; address < 0x2000; address++)
                {
                    c64.Poke(address, 0x05);
                }
                c64.Poke(0xD018, 0x40);
                Assert.That(c64.ReadScreenText()[0], Does.StartWith("@@????@@"), "the writes to $1000 are lost");
                Assert.That(c64.Peek(0x1000), Is.EqualTo(c64.Peek(0xA000)), "both read the open bus");
                Assert.That(c64.Peek(0x1000), Is.EqualTo(0x02), "the byte the VIC read last");

                c64.Poke(0x0800, 0x55);
                Assert.That(c64.Peek(0x0800), Is.EqualTo(0x55), "$0000-$0FFF stays RAM");

                c64.Poke(0xE000, 0x05);
                c64.Poke(0xDD02, 0x03);
                c64.Poke(0xDD00, 0x00);     // VIC bank $C000
                c64.Poke(0xD018, 0x80);     // screen at $E000
                Assert.That(c64.ReadScreenText()[0], Does.StartWith("??@@@@??"), "a write to ROMH does not reach the RAM");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// Switched off and on with an Ultimax cartridge in place, all RAM gets its power-on contents,
        /// also where the processor cannot reach it. The VIC sees that RAM.
        /// </summary>
        [Test]
        public void ColdReset_WithAnUltimaxCartridge_FillsAllOfTheRam()
        {
            C64Machine c64 = new C64Machine(new byte[0x2000], Fill(0x2000, 0xEA), Fill(0x1000, 0x15));
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(exromByte: 1, gameByte: 0, "ULTIMAX", 0xE000, Fill(0x2000, 0x01)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                c64.ColdReset();
                c64.Poke(0xD018, 0x40);     // screen at $1000
                Assert.That(c64.ReadScreenText()[0], Does.StartWith("@@????@@"));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// A cartridge put in the place of another leaves nothing of the old one behind: with a normal
        /// cartridge nothing answers at $DE00, so a read gives the byte the VIC read last.
        /// </summary>
        [Test]
        public void Insert_InPlaceOfABankedCartridge_LeavesNothingOfTheOldOne()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            string banked = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            string normal = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(banked, BuildBankedCrt(exromByte: 0, gameByte: 1, hwType: 15, "C64GS", MakeBanks(16, 0xC0)));
            File.WriteAllBytes(normal, BuildCrt(exromByte: 0, gameByte: 1, "NORMAL", 0x8000, Fill(0x2000, 0x33)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(banked), Is.True);
                Assert.That(c64.InsertCartridgeFromFile(normal), Is.True);
                c64.Cpu.ExecuteOne();       // the reset; its clocks make the VIC read
                Assert.That(c64.Peek(0xDE00), Is.EqualTo(((Vic2Base)((IGraphicsMachine)c64).Display).FirstHalfByte()));
            }
            finally
            {
                File.Delete(banked);
                File.Delete(normal);
            }
        }

        /// <summary>
        /// The bus has one place for an object that sees every memory access, and two users: the
        /// listener for writes to $FF00 of a device on the expansion port, and the Ultimax memory
        /// map. A banking change must leave the listener in place, and an Ultimax cartridge
        /// (which pulls the device out of the port) must get its memory map.
        /// </summary>
        [Test]
        public void BankingChange_KeepsTheFF00Listener_AndAnUltimaxCartridgeGetsItsMemoryMap()
        {
            C64Machine c64 = new C64Machine(new byte[0x2000], Fill(0x2000, 0xEA), Fill(0x1000, 0x15));
            FakeCommodoreExpansionDevice device = new FakeCommodoreExpansionDevice();
            Assert.That(c64.AttachExpansionDevice(device), Is.True);

            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, 0x35);     // banking change: ROMs out
            c64.Poke(0x0001, 0x37);     // and in again
            c64.Poke(0xFF00, 0x5A);
            Assert.That(device.FF00WriteCount, Is.EqualTo(1), "the listener is still on the bus after a banking change");
            Assert.That(device.LastFF00Value, Is.EqualTo(0x5A));

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(exromByte: 1, gameByte: 0, "ULTIMAX", 0xE000, Fill(0x2000, 0x01)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.ExpansionDevice, Is.Null, "the cartridge took the port");
                c64.Cpu.ExecuteOne();       // the reset; its clocks give the VIC a byte to leave on the bus

                c64.Poke(0x1000, 0x05);
                c64.Poke(0x1000, 0x06);
                Assert.That(c64.Peek(0x1000), Is.EqualTo(c64.Peek(0xA000)), "Ultimax: $1000 and $A000 both read the open bus");
                Assert.That(c64.Peek(0x1000), Is.Not.EqualTo(0x06), "Ultimax: the write to $1000 is lost");
                c64.Poke(0xFF00, 0x11);
                Assert.That(device.FF00WriteCount, Is.EqualTo(1), "the pulled-out device hears nothing more");
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ── C64GS (type 15) ──

        /// <summary>
        /// A C64GS cartridge banks by the low 6 bits of the I/O1 ADDRESS (value ignored);
        /// a WRITE to $DE00+n selects bank n. ROML stays at $8000 in the 8K config.
        /// </summary>
        [Test]
        public void Insert_C64Gs_AddressSelectsBank_OnWrite()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            // 8K game config: EXROM low (0), GAME high (1). 16 distinct banks.
            File.WriteAllBytes(path, BuildBankedCrt(exromByte: 0, gameByte: 1, hwType: 15, "C64GS", MakeBanks(16, 0xC0)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xC0), "bank 0 mapped on insert");

                // The ADDRESS picks the bank; the value is irrelevant (write 0 both times).
                c64.Poke(0xDE05, 0);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xC5), "bank 5 after write to $DE05");
                c64.Poke(0xDE0A, 0xFF);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xCA), "bank 10 after write to $DE0A (value ignored)");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>A C64GS cartridge also banks on a READ of $DE00+n (any I/O1 access selects).</summary>
        [Test]
        public void Insert_C64Gs_AddressSelectsBank_OnRead()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildBankedCrt(exromByte: 0, gameByte: 1, hwType: 15, "C64GS", MakeBanks(16, 0xC0)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);

                // A read of $DE07 latches bank 7.
                byte _ = c64.Peek(0xDE07);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xC7), "bank 7 after read of $DE07");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// A debugger's look at the I/O pages of a cartridge that switches banks on a read (types 15 and 17) leaves
        /// the bank; the read of the processor switches it.
        /// </summary>
        /// <param name="hwType">
        /// The type number of the cartridge.
        /// </param>
        [TestCase(15)]
        [TestCase(17)]
        public void ALookAtTheIoPage_LeavesTheBank(int hwType)
        {
            const uint romLow = 0x8000, bankThree = 0xDE03;
            string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, "look-" + hwType + ".crt");
            File.WriteAllBytes(path, BuildBankedCrt(exromByte: 0, gameByte: 1, hwType, "LOOK", MakeBanks(16, 0xD0)));
            using C64Machine c64 = C64TestSupport.BuildBootMachine();
            Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
            byte bankZero = c64.Peek(romLow);

            c64.Bus.ReadMemory(bankThree, ReadFlags.Debugger);
            Assert.That(c64.Peek(romLow), Is.EqualTo(bankZero), "after a look");
            c64.Peek(bankThree);
            Assert.That(c64.Peek(romLow), Is.Not.EqualTo(bankZero), "after a read");
        }

        // ── Dinamic (type 17) ──

        /// <summary>
        /// A Dinamic cartridge banks by a READ of $DE00+n (n = $00-$0F); reads of
        /// $DE10-$DEFF do nothing. ROML stays at $8000 in the 8K config.
        /// </summary>
        [Test]
        public void Insert_Dinamic_ReadSelectsBank()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            // 8K game config: EXROM low (0), GAME high (1). 16 banks.
            File.WriteAllBytes(path, BuildBankedCrt(exromByte: 0, gameByte: 1, hwType: 17, "DINAMIC", MakeBanks(16, 0xD0)));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xD0), "bank 0 mapped on insert");

                byte _ = c64.Peek(0xDE04);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xD4), "bank 4 after read of $DE04");
                _ = c64.Peek(0xDE0F);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xDF), "bank 15 after read of $DE0F");

                // A read above $DE0F is not a bank select — the bank stays put.
                _ = c64.Peek(0xDE20);
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0xDF), "bank unchanged after read of $DE20");
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ── EasyFlash (type 32) ──

        /// <summary>
        /// An EasyFlash cartridge banks both ROML ($8000) and ROMH ($A000) by the
        /// $DE00 bank register; $DE02 drives GAME/EXROM live. Here we put it in the 16K
        /// config (mode 1, EXROM low, GAME low) and check both halves follow the bank.
        /// </summary>
        [Test]
        public void Insert_EasyFlash_BankSelectsRomLowAndHigh()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildEasyFlashCrt(exromByte: 1, gameByte: 0, "EASYFLASH",
                bankCount: 4, lowBase: 0x10, highBase: 0x90));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);

                // Put it in the 16K config so both $8000 (ROML) and $A000 (ROMH) are
                // cartridge ROM. The EasyFlash hardware decode table (not a naive bit
                // map) yields config 1 (16K) for mode-register bits 0b111 with the
                // jumper off — see EasyFlashMemConfig index 7.
                c64.Poke(0xDE02, 0b0000_0111); // → config 1 (16K: EXROM low, GAME low)
                c64.Poke(0xDE00, 0);           // bank 0
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x10), "ROML bank 0 at $8000");
                Assert.That(c64.Peek(0xA000), Is.EqualTo(0x90), "ROMH bank 0 at $A000");

                c64.Poke(0xDE00, 3);           // bank 3
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x13), "ROML bank 3 at $8000");
                Assert.That(c64.Peek(0xA000), Is.EqualTo(0x93), "ROMH bank 3 at $A000");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// EasyFlash $DE02 drives EXROM/GAME live: the "RAM" config (mode 1, EXROM high,
        /// GAME high) hides the cartridge so $8000 reverts to RAM, and Ultimax (EXROM
        /// high, GAME low) maps ROMH at $E000.
        /// </summary>
        [Test]
        public void Insert_EasyFlash_ModeRegisterFlipsLines()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildEasyFlashCrt(exromByte: 1, gameByte: 0, "EASYFLASH",
                bankCount: 2, lowBase: 0x10, highBase: 0x90));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                c64.Poke(0xDE00, 0); // bank 0

                // Config codes come from the EasyFlash hardware decode table
                // (EasyFlashMemConfig, jumper off): index 6 → 8K, index 4 → RAM/off,
                // index 5 → Ultimax. The mode-register low 3 bits are the index minus
                // the (zero) jumper offset.

                // 8K config: index 6 = mode-reg 0b110. ROML visible at $8000.
                c64.Poke(0xDE02, 0b0000_0110); // → config 0 (8K: EXROM low, GAME high)
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x10), "ROML at $8000 in 8K config");

                // RAM/off config: index 4 = mode-reg 0b100. Cartridge hidden → $8000
                // reverts to (cold-cleared) RAM.
                c64.Poke(0xDE02, 0b0000_0100); // → config 2 (RAM/off: EXROM high, GAME high)
                Assert.That(c64.Peek(0x8000), Is.EqualTo(0x00), "cartridge off → RAM at $8000");

                // Ultimax config: index 5 = mode-reg 0b101. ROMH maps at $E000.
                c64.Poke(0xDE02, 0b0000_0101); // → config 3 (Ultimax: EXROM high, GAME low)
                Assert.That(c64.Peek(0xE000), Is.EqualTo(0x90), "ROMH at $E000 in Ultimax");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>EasyFlash $DF00-$DFFF is 256 bytes of readable/writable cartridge RAM.</summary>
        [Test]
        public void Insert_EasyFlash_CartridgeRamReadBack()
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildEasyFlashCrt(exromByte: 1, gameByte: 0, "EASYFLASH",
                bankCount: 1, lowBase: 0x10, highBase: 0x90));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);

                c64.Poke(0xDF00, 0x5A);
                c64.Poke(0xDFFF, 0xA5);
                Assert.That(c64.Peek(0xDF00), Is.EqualTo(0x5A), "cart RAM read-back at $DF00");
                Assert.That(c64.Peek(0xDFFF), Is.EqualTo(0xA5), "cart RAM read-back at $DFFF");

                // Without a cartridge nothing answers at $DF00, and the CPU gets what the VIC-II read
                // in the first half of the cycle (general/openio of the C64 test programs checks this).
                Assert.That(c64.EjectCartridge(), Is.True);
                Assert.That(c64.Peek(0xDF00), Is.Not.EqualTo(0x5A), "the cartridge RAM is gone");
                Assert.That(c64.Peek(0xDF00), Is.EqualTo(((RetroCore.Chips.MOS.Video.VICII.Vic2Base)((IGraphicsMachine)c64).Display).FirstHalfByte()), "open bus after eject");
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ── Cartridge details the host shows ──

        [Test]
        public void Details_NormalCartridge_ReportsTypeLinesAndMode()
        {
            CartridgeDetailsFor(BuildCrt(exromByte: 0, gameByte: 1, "EIGHTK", 0x8000, new byte[0x2000]), info =>
            {
                Assert.That(info.GetDetail("Hardware type"), Is.EqualTo("0 (Normal)"));
                Assert.That(info.GetDetail("Banking"), Is.EqualTo("none"));
                Assert.That(info.GetDetail("Banks"), Is.EqualTo("1, bank 0 mapped"));
                Assert.That(info.GetDetail("EXROM / GAME"), Is.EqualTo("low / high"));
                Assert.That(info.GetDetail("Memory mode"), Is.EqualTo("8K game"));
            });
        }

        [Test]
        public void Details_OceanCartridge_ReportsEmulatedBanking()
        {
            byte[][] banks = { new byte[0x2000], new byte[0x2000], new byte[0x2000], new byte[0x2000] };
            CartridgeDetailsFor(BuildBankedCrt(exromByte: 0, gameByte: 0, hwType: 5, "OCEAN", banks), info =>
            {
                Assert.That(info.GetDetail("Hardware type"), Is.EqualTo("5 (Ocean)"));
                Assert.That(info.GetDetail("Banking"), Is.EqualTo("switched through the $DE00 register"));
                Assert.That(info.GetDetail("Banks"), Is.EqualTo("4, bank 0 mapped"));
                Assert.That(info.GetDetail("Memory mode"), Is.EqualTo("16K game"));
            });
        }

        [Test]
        public void Details_UnmodelledBankedType_SaysOnlyBankZeroIsMapped()
        {
            // Type 3 has no constant in the machine, so it is shown by number and its banking
            // is reported as not emulated rather than hidden.
            byte[][] banks = { new byte[0x2000], new byte[0x2000] };
            CartridgeDetailsFor(BuildBankedCrt(exromByte: 0, gameByte: 1, hwType: 3, "OTHER", banks), info =>
            {
                Assert.That(info.GetDetail("Hardware type"), Is.EqualTo("3"));
                Assert.That(info.GetDetail("Banking"), Is.EqualTo("not emulated for this type, only bank 0 is mapped"));
            });
        }

        // Inserts a .crt into a booted machine and hands the reported cartridge to the checks.
        private static void CartridgeDetailsFor(byte[] crt, CartridgeCheck check)
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();

            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, crt);
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                CartridgeInfo? info = c64.CurrentCartridge;
                Assert.That(info, Is.Not.Null);
                check(info!);
            }
            finally
            {
                File.Delete(path);
            }
        }

        // The checks one details test runs against the reported cartridge.
        private delegate void CartridgeCheck(CartridgeInfo info);
    }
}
