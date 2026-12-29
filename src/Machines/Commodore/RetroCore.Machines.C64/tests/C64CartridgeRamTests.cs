//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using System.Text;
using NUnit.Framework;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The cartridges that have more than ROM banks: Action Replay, Nordic Power, Retro Replay, Nordic Replay,
    /// Pagefox, Super Games and the flash chips of the EasyFlash. What is expected comes from the documents
    /// named in the classes in the folder Cartridges.
    /// </summary>
    [TestFixture]
    public class C64CartridgeRamTests
    {
        private const int TypeActionReplay = 1;
        private const int TypeSuperGames = 8;
        private const int TypeNordicPower = 9;
        private const int TypeEasyFlash = 32;
        private const int TypeRetroReplay = 36;
        private const int TypePagefox = 53;

        // Bank b of every image is filled with this plus b; the second 8 KB of a 16 KB bank with 0x80 more.
        internal const byte Rom = 0x10;

        [Test]
        public void ActionReplay_ShowsTheSameBankTwice_AndItsLastPageInIo2()
        {
            C64Machine c64 = Insert(TypeActionReplay, 0, banks: 4, bankSize: 0x2000);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom), "8 KB mode after RESET");

            c64.Poke(0xDE00, 0x10);     // 8 KB mode, bank 2
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom + 2));
            Assert.That(c64.Peek(0xDF00), Is.EqualTo(Rom + 2));

            c64.Poke(0xDE00, 0x19);     // 16 KB mode, bank 3
            Assert.That(c64.Peek(0xA000), Is.EqualTo(Rom + 3));

            c64.Poke(0xDE00, 0x04);     // off until RESET
            c64.Poke(0x8000, 0x77);
            c64.Poke(0xDE00, 0x00);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(0x77), "the register does not answer any more");
        }

        [Test]
        public void ActionReplay_Ram_TakesTheSameWriteAsTheC64()
        {
            C64Machine c64 = Insert(TypeActionReplay, 0, banks: 4, bankSize: 0x2000);
            c64.Poke(0xDE00, 0x20);
            c64.Poke(0x9F05, 0x5A);
            Assert.That(c64.Peek(0x9F05), Is.EqualTo(0x5A));
            Assert.That(c64.Peek(0xDF05), Is.EqualTo(0x5A), "the last page of the RAM");
            c64.Poke(0xDF05, 0x5B);
            Assert.That(c64.Peek(0x9F05), Is.EqualTo(0x5B));

            c64.Poke(0xDE00, 0x02);     // no line low: the C64's own RAM
            Assert.That(c64.Peek(0x9F05), Is.EqualTo(0x5A));
        }

        [Test]
        public void ActionReplay_RamInUltimaxMode_KeepsTheWriteFromTheC64()
        {
            C64Machine c64 = Insert(TypeActionReplay, 0, banks: 4, bankSize: 0x2000);
            c64.Poke(0xDE00, 0x02);
            c64.Poke(0x8000, 0x11);
            c64.Poke(0xDE00, 0x23);
            c64.Poke(0x8000, 0x22);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(0x22));
            c64.Poke(0xDE00, 0x02);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(0x11));
        }

        [Test]
        public void ActionReplay_Mode22_BothRamsAnswerAt8000()
        {
            C64Machine c64 = Insert(TypeActionReplay, 0, banks: 4, bankSize: 0x2000);
            c64.Poke(0xDE00, 0x23);
            c64.Poke(0x8000, 0x43);
            c64.Poke(0xDE00, 0x02);
            c64.Poke(0x8000, 0x08);
            c64.Poke(0xDE00, 0x22);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(0x4B));
        }

        [TestCase(TypeNordicPower, 0)]
        [TestCase(TypeRetroReplay, 1)]
        public void NordicPowerMode_PutsTheRamAtA000(int type, int subType)
        {
            C64Machine c64 = Insert(type, subType, banks: 4, bankSize: 0x2000);
            c64.Poke(0xDE00, 0x02);
            c64.Poke(0xA000, 0x11);     // into the C64's RAM, below BASIC
            c64.Poke(0xDE00, 0x22);
            c64.Poke(0xA000, 0x5A);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom), "ROM at $8000");
            Assert.That(c64.Peek(0xA000), Is.EqualTo(0x5A));

            c64.Poke(0xDE00, 0x02);
            ShowOnlyRam(c64);
            Assert.That(c64.Peek(0xA000), Is.EqualTo(0x11), "the C64's RAM did not get the write");
        }

        [Test]
        public void RetroReplay_Has8RomBanks_AndTheyReadBack()
        {
            C64Machine c64 = Insert(TypeRetroReplay, 0, banks: 8, bankSize: 0x2000);
            c64.Poke(0xDE00, 0x98);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom + 7));
            Assert.That(c64.Peek(0xDE00), Is.EqualTo(0x98));
            Assert.That(c64.Peek(0xDE01), Is.EqualTo(0x98));

            c64.Poke(0xDE01, 0x08);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom + 1), "$DE01 has the same bank bits");
        }

        // Measured on real ones: readme of the aracidtest programs.
        [TestCase(0, 0x00)]
        [TestCase(1, 0x5A)]
        public void Replay_RamIn8KMode_TakesWritesOnTheNordicOneOnly(int subType, byte expected)
        {
            C64Machine c64 = Insert(TypeRetroReplay, subType, banks: 4, bankSize: 0x2000);
            c64.Poke(0xDE00, 0x20);
            c64.Poke(0x8000, 0x5A);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(expected));
        }

        [Test]
        public void RetroReplay_RamInTheIoPage_IsBank0UntilAllowBank_WhichCanBeSetOnce()
        {
            C64Machine c64 = Insert(TypeRetroReplay, 0, banks: 4, bankSize: 0x2000);
            FillRamBanks(c64);
            c64.Poke(0xDE00, 0x38);     // RAM, bank 3
            Assert.That(c64.Peek(0xDF00), Is.EqualTo(0x40));

            c64.Poke(0xDE01, 0x1A);     // AllowBank, bank 3
            Assert.That(c64.Peek(0xDF00), Is.EqualTo(0x43));
            c64.Poke(0xDE01, 0x58);     // the second write changes the bank bits only
            Assert.That(c64.Peek(0xDF00), Is.EqualTo(0x43));
            Assert.That(c64.Peek(0xDE01), Is.EqualTo(0x1A));
        }

        [Test]
        public void RetroReplay_WithTheRamExpansionMap_HasThePageInIo1()
        {
            C64Machine c64 = Insert(TypeRetroReplay, 0, banks: 4, bankSize: 0x2000);
            c64.Poke(0xDE01, 0x40);
            c64.Poke(0xDE00, 0x20);
            c64.Poke(0xDE80, 0x5A);
            Assert.That(c64.Peek(0xDE80), Is.EqualTo(0x5A));
            Assert.That(c64.Peek(0x9E80), Is.EqualTo(0x5A));
            c64.Poke(0xDF80, 0x66);
            Assert.That(c64.Peek(0x9F80), Is.EqualTo(0x00), "$DF00 is free for the RAM expansion");
        }

        [Test]
        public void Pagefox_SwitchesItsChips_AndItsRamTakesTheSameWriteAsTheC64()
        {
            C64Machine c64 = Insert(TypePagefox, 0, banks: 4, bankSize: 0x4000);
            c64.Poke(0xDE80, 0x06);     // second EPROM, upper half
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom + 3));
            Assert.That(c64.Peek(0xA000), Is.EqualTo(Rom + 3 + 0x80));

            c64.Poke(0xDE80, 0x0A);     // RAM, upper half
            c64.Poke(0xBFFF, 0x5A);
            Assert.That(c64.Peek(0xBFFF), Is.EqualTo(0x5A));
            c64.Poke(0xDE80, 0x08);
            Assert.That(c64.Peek(0xBFFF), Is.EqualTo(0x00), "the lower half is another part of the RAM");

            c64.Poke(0xDE80, 0xFF);     // off
            ShowOnlyRam(c64);
            Assert.That(c64.Peek(0xBFFF), Is.EqualTo(0x5A), "the C64's RAM got the first write too");
        }

        [Test]
        public void SuperGames_SwitchesBanks_AndLocksItsRegister()
        {
            C64Machine c64 = Insert(TypeSuperGames, 0, banks: 4, bankSize: 0x4000);
            c64.Poke(0xDF00, 0x02);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom + 2));
            Assert.That(c64.Peek(0xA000), Is.EqualTo(Rom + 2 + 0x80));

            c64.Poke(0xDF00, 0x09);     // bank 1, and lock
            c64.Poke(0xDF00, 0x03);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom + 1));
        }

        [Test]
        public void EasyFlash_InUltimaxMode_ProgramsAByteThatStays()
        {
            C64Machine c64 = Insert(TypeEasyFlash, 0, banks: 4, bankSize: 0x4000);
            c64.Poke(0xDE00, 0x03);
            FlashCommand(c64, 0xA0);
            c64.Poke(0x9234, 0x01);     // bits can only go from 1 to 0: $13 becomes $01
            Assert.That(c64.Peek(0x9234) & 0x80, Is.EqualTo(0x80), "busy: bit 7 is the opposite");

            RunFor(c64, 20);            // a byte takes 7 microseconds
            Assert.That(c64.Peek(0x9234), Is.EqualTo(0x01));
            Assert.That(c64.Peek(0x9235), Is.EqualTo(Rom + 3), "the byte beside it");

            c64.Poke(0xDE00, 0x00);
            Assert.That(c64.Peek(0x9234), Is.EqualTo(Rom));
            c64.Poke(0xDE00, 0x03);
            Assert.That(c64.Peek(0x9234), Is.EqualTo(0x01), "after switching banks");
        }

        [Test]
        public void EasyFlash_OutsideUltimaxMode_TakesNoCommand()
        {
            C64Machine c64 = Insert(TypeEasyFlash, 0, banks: 4, bankSize: 0x4000);
            c64.Poke(0xDE02, 0x07);     // 16 KB mode
            FlashCommand(c64, 0x90);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom), "no identification");
        }

        [Test]
        public void EasyFlash_Identification_IsSeenWhereTheCartridgeIsSelected()
        {
            C64Machine c64 = Insert(TypeEasyFlash, 0, banks: 4, bankSize: 0x4000);
            FlashCommand(c64, 0x90);
            c64.Poke(0xDE02, 0x07);     // 16 KB mode
            Assert.That(c64.Peek(0x8001), Is.EqualTo(0xA4), "Am29F040");
            Assert.That(c64.Peek(0xA001), Is.EqualTo(Rom + 0x80), "the other chip got no command");

            c64.Poke(0x8001, 0x77);     // into the C64's RAM
            ShowOnlyRam(c64);
            Assert.That(c64.Peek(0x8001), Is.EqualTo(0x77));
        }

        [Test]
        public void EasyFlash_PartsNotInTheFile_AreErased()
        {
            C64Machine c64 = Insert(TypeEasyFlash, 0, banks: 1, bankSize: 0x2000);
            c64.Poke(0xDE02, 0x07);     // 16 KB mode
            Assert.That(c64.Peek(0x8000), Is.EqualTo(Rom));
            Assert.That(c64.Peek(0xA000), Is.EqualTo(0xFF), "the other half of the same bank");
            c64.Poke(0xDE00, 0x05);
            Assert.That(c64.Peek(0x8000), Is.EqualTo(0xFF), "a bank the file does not have");
        }

        /// <summary>What a program writes is there again the next time, and the file it came from is untouched.</summary>
        /// <param name="how">When it is saved.</param>
        [TestCase("taken out")]
        [TestCase("machine closed")]
        [TestCase("put in again")]
        [TestCase("left running")]
        public void EasyFlash_WhatAProgramWrites_IsSavedInACopy(string how)
        {
            string folder = Directory.CreateTempSubdirectory("c64_easyflash_").FullName;
            try
            {
                string path = Path.Combine(folder, "game.crt");
                string copy = Path.Combine(folder, "game.saved.crt");
                byte[] original = BuildCrt(TypeEasyFlash, 0, banks: 4, bankSize: 0x4000);
                File.WriteAllBytes(path, original);

                C64Machine c64 = C64TestSupport.BuildBootMachine();
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
                WriteFlash(c64, bank: 3, address: 0x9234, value: 0x01);
                WriteFlash(c64, bank: 9, address: 0x8000, value: 0x5A);     // a bank the file does not have
                Assert.That(File.Exists(copy), Is.False, "nothing is written in the middle of it");
                switch (how)
                {
                    case "taken out":
                        c64.EjectCartridge();
                        break;
                    case "machine closed":
                        c64.Dispose();
                        break;
                    case "put in again":
                        c64.InsertCartridgeFromFile(path);
                        Assert.That(ReadFlash(c64, 3, 0x9234), Is.EqualTo(0x01));
                        break;
                    default:
                        long end = c64.DeviceScheduler!.CurrentTick + 1_100_000;
                        while (c64.DeviceScheduler.CurrentTick < end)
                        {
                            c64.Run(5000);
                        }
                        break;
                }

                Assert.That(File.ReadAllBytes(path), Is.EqualTo(original), "the file itself");
                Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(2), "the file and its copy");

                C64Machine next = C64TestSupport.BuildBootMachine();
                Assert.That(next.InsertCartridgeFromFile(path), Is.True);
                Assert.That(ReadFlash(next, 3, 0x9234), Is.EqualTo(0x01));
                Assert.That(ReadFlash(next, 3, 0x9235), Is.EqualTo(Rom + 3), "the byte beside it");
                Assert.That(ReadFlash(next, 9, 0x8000), Is.EqualTo(0x5A));
                next.Poke(0xDE02, 0x07);
                Assert.That(ReadFlash(next, 2, 0xA000), Is.EqualTo(Rom + 2 + 0x80), "the other chip");

                // The copy opened by its own name saves into itself.
                Assert.That(next.InsertCartridgeFromFile(copy), Is.True);
                WriteFlash(next, bank: 9, address: 0x8001, value: 0x3C);
                next.Dispose();
                Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(2));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        public void EasyFlash_NothingWritten_MakesNoCopy()
        {
            string folder = Directory.CreateTempSubdirectory("c64_easyflash_").FullName;
            try
            {
                string path = Path.Combine(folder, "game.crt");
                File.WriteAllBytes(path, BuildCrt(TypeEasyFlash, 0, banks: 4, bankSize: 0x4000));
                C64Machine c64 = C64TestSupport.BuildBootMachine();
                c64.InsertCartridgeFromFile(path);
                c64.Run(1000);
                c64.EjectCartridge();
                Assert.That(Directory.GetFiles(folder), Has.Length.EqualTo(1));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        [Test]
        public void EasyFlash_CopyThatCannotBeWritten_IsReported()
        {
            string folder = Directory.CreateTempSubdirectory("c64_easyflash_").FullName;
            string path = Path.Combine(folder, "game.crt");
            File.WriteAllBytes(path, BuildCrt(TypeEasyFlash, 0, banks: 4, bankSize: 0x4000));
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            c64.InsertCartridgeFromFile(path);
            WriteFlash(c64, bank: 3, address: 0x9234, value: 0x01);
            Directory.Delete(folder, recursive: true);

            Assert.That(() => c64.Dispose(), Throws.Nothing);
            IReadOnlyList<CartridgeDetail> details = c64.CurrentCartridge!.Details;
            Assert.That(details[details.Count - 1].Value, Does.StartWith("NOT saved"));
        }

        // Programs one byte at $8000-$9FFF, in the Ultimax mode the cartridge starts in.
        private static void WriteFlash(C64Machine c64, int bank, uint address, byte value)
        {
            c64.Poke(0xDE00, (byte)bank);
            FlashCommand(c64, 0xA0);
            c64.Poke(address, value);
            RunFor(c64, 20);
        }

        private static byte ReadFlash(C64Machine c64, int bank, uint address)
        {
            c64.Poke(0xDE00, (byte)bank);
            return c64.Peek(address);
        }

        // The processor port drives its lines only after they are set as outputs in $0000.
        private static void ShowOnlyRam(C64Machine c64)
        {
            c64.Poke(0x0000, 0x2F);
            c64.Poke(0x0001, 0x34);
        }

        // Writes $40 plus the bank to the first byte of the last page of each of the four RAM banks.
        private static void FillRamBanks(C64Machine c64)
        {
            for (int bank = 0; bank < 4; bank++)
            {
                c64.Poke(0xDE00, (byte)(0x23 | (bank << 3)));
                c64.Poke(0x9F00, (byte)(0x40 + bank));
            }
        }

        private static void FlashCommand(C64Machine c64, byte command)
        {
            c64.Poke(0x8555, 0xAA);
            c64.Poke(0x82AA, 0x55);
            c64.Poke(0x8555, command);
        }

        private static void RunFor(C64Machine c64, long clocks)
        {
            long end = c64.DeviceScheduler!.CurrentTick + clocks;
            while (c64.DeviceScheduler.CurrentTick < end)
            {
                c64.Cpu.ExecuteOne();
            }
        }

        private static C64Machine Insert(int type, int subType, int banks, int bankSize)
        {
            C64Machine c64 = C64TestSupport.BuildBootMachine();
            string path = Path.Combine(Path.GetTempPath(), "c64_" + Path.GetRandomFileName() + ".crt");
            File.WriteAllBytes(path, BuildCrt(type, subType, banks, bankSize));
            try
            {
                Assert.That(c64.InsertCartridgeFromFile(path), Is.True);
            }
            finally
            {
                File.Delete(path);
            }
            return c64;
        }

        internal static byte[] BuildCrt(int type, int subType, int banks, int bankSize)
        {
            using MemoryStream file = new MemoryStream();
            file.Write(Encoding.ASCII.GetBytes("C64 CARTRIDGE   "));
            WriteBigEndian(file, 0x40, 4);
            WriteBigEndian(file, 0x0101, 2);
            WriteBigEndian(file, type, 2);
            file.WriteByte(0);                          // EXROM
            file.WriteByte(0);                          // GAME
            file.WriteByte((byte)subType);
            file.Write(new byte[0x40 - 0x1B]);
            for (int bank = 0; bank < banks; bank++)
            {
                file.Write(Encoding.ASCII.GetBytes("CHIP"));
                WriteBigEndian(file, 0x10 + bankSize, 4);
                WriteBigEndian(file, 0, 2);
                WriteBigEndian(file, bank, 2);
                WriteBigEndian(file, 0x8000, 2);
                WriteBigEndian(file, bankSize, 2);
                for (int i = 0; i < bankSize; i++)
                {
                    file.WriteByte((byte)(Rom + bank + (i < 0x2000 ? 0 : 0x80)));
                }
            }
            return file.ToArray();
        }

        private static void WriteBigEndian(Stream file, int value, int bytes)
        {
            for (int shift = (bytes - 1) * 8; shift >= 0; shift -= 8)
            {
                file.WriteByte((byte)(value >> shift));
            }
        }
    }
}
