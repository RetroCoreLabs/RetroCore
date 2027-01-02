//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using NUnit.Framework;
using RetroCore.Common;
using RetroCore.CPU.Z80;
using RetroCore.Machines.Base;
using RetroCore.Machines.ZXSpectrum.Rom;
using RetroCore.Machines.ZXSpectrum.Snapshot;

namespace RetroCore.Machines.ZXSpectrum.Tests
{
    /// <summary>
    /// The saved game files <c>.sna</c>, <c>.z80</c> and <c>.szx</c>: each reader against a small file made here byte
    /// by byte from the published layout, each writer read back, files for machines that are not built refused, and a
    /// machine saved and loaded again.
    /// </summary>
    [TestFixture]
    public sealed class ZXSnapshotFileTests
    {
        // ── .sna ────────────────────────────────────────────────────────────

        /// <summary>
        /// A 128K <c>.sna</c>: banks 5, 2 and the paged one first, then PC, port $7FFD, the TR-DOS byte and the other
        /// banks in rising order.
        /// </summary>
        [Test]
        public void Sna128K_Read_PutsEveryBankInItsPlace()
        {
            byte[] file = new byte[SnaFile.Size128K];
            file[25] = 2;                                  // IM 2
            file[26] = 6;                                  // border
            Fill(file, 27, 0x55);                          // bank 5
            Fill(file, 27 + 0x4000, 0x22);                 // bank 2
            Fill(file, 27 + 0x8000, 0x33);                 // the bank at $C000: bank 3
            file[49179] = 0x34; file[49180] = 0x12;        // PC $1234
            file[49181] = 0x13;                            // $7FFD: bank 3, ROM 1
            file[49182] = 0;                               // TR-DOS ROM not paged
            int at = 49183;
            int[] rest = { 0, 1, 4, 6, 7 };
            for (int i = 0; i < rest.Length; i++, at += 0x4000) Fill(file, at, (byte)(0xA0 + rest[i]));

            SpectrumSnapshot s = SnaFile.Read(file);

            Assert.That(s.Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum128K));
            Assert.That(s.PC, Is.EqualTo(0x1234));
            Assert.That(s.Port7FFD, Is.EqualTo(0x13));
            Assert.That(s.InterruptMode, Is.EqualTo(2));
            Assert.That(s.Border, Is.EqualTo(6));
            Assert.That(s.Bank(5)[0], Is.EqualTo(0x55));
            Assert.That(s.Bank(2)[0x3FFF], Is.EqualTo(0x22));
            Assert.That(s.Bank(3)[100], Is.EqualTo(0x33));
            for (int i = 0; i < rest.Length; i++) Assert.That(s.Bank(rest[i])[7], Is.EqualTo(0xA0 + rest[i]), "bank " + rest[i]);
            Assert.That(s.ReadMemory(0xC000), Is.EqualTo(0x33), "$C000 shows the paged bank");
        }

        /// <summary>
        /// When bank 5 or 2 is the one at $C000 it is in the file twice, and the file is 16 KB longer.
        /// </summary>
        [Test]
        public void Sna128K_Bank2Paged_IsTheLongFile()
        {
            SpectrumSnapshot s = Sample128K();
            s.Port7FFD = 0x02;

            byte[] file = SnaFile.Write(s);
            Assert.That(file.Length, Is.EqualTo(147487));

            SpectrumSnapshot back = SnaFile.Read(file);
            AssertSameMemory(s, back);
            Assert.That(back.Port7FFD, Is.EqualTo(0x02));
        }

        /// <summary>
        /// A 128K file whose length does not fit the paged bank is not a <c>.sna</c>.
        /// </summary>
        [Test]
        public void Sna128K_LengthAgainstPagedBank_IsRefused()
        {
            byte[] file = new byte[SnaFile.Size128K];
            file[49181] = 0x05;   // bank 5 paged needs the long file
            Assert.Throws<ArgumentException>(() => SnaFile.Read(file));
        }

        /// <summary>
        /// A 128K <c>.sna</c> saved with the TR-DOS ROM switched in needs a Beta Disk interface.
        /// </summary>
        [Test]
        public void Sna128K_TrDosPaged_IsRefusedWithTheName()
        {
            byte[] file = new byte[SnaFile.Size128K];
            file[49182] = 1;
            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => SnaFile.Read(file));
            Assert.That(ex!.Message, Does.Contain("Beta Disk"));
        }

        /// <summary>
        /// Written and read again, a 48K <c>.sna</c> gives the same registers and memory; the program counter goes
        /// by way of the stack and the stack memory of the state itself is not changed by writing.
        /// </summary>
        [Test]
        public void Sna48K_WriteThenRead_GivesTheSameState()
        {
            SpectrumSnapshot s = Sample48K();
            byte before = s.ReadMemory(s.SP - 1);

            byte[] file = SnaFile.Write(s);
            Assert.That(file.Length, Is.EqualTo(49179));
            Assert.That(s.ReadMemory(s.SP - 1), Is.EqualTo(before), "writing does not change the state");

            SpectrumSnapshot back = SnaFile.Read(file);
            AssertSameProcessor(s, back, iff2IsIff1: true);
            Assert.That(back.Border, Is.EqualTo(s.Border));
            // The two bytes below the stack pointer hold the program counter in the file; all other memory is the same.
            for (int address = 0x4000; address < 0x10000; address++)
            {
                if (address == s.SP - 1 || address == s.SP - 2) continue;
                if (back.ReadMemory(address) != s.ReadMemory(address)) Assert.Fail("memory differs at $" + address.ToString("X4"));
            }
        }

        /// <summary>
        /// A 48K <c>.sna</c> cannot hold a state whose stack is in the ROM, and says so.
        /// </summary>
        [Test]
        public void Sna48K_StackInRom_IsNotWritten()
        {
            SpectrumSnapshot s = Sample48K();
            s.SP = 0x4001;
            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => SnaFile.Write(s));
            Assert.That(ex!.Message, Does.Contain(".z80 or .szx"));
        }

        // ── .z80 ────────────────────────────────────────────────────────────

        /// <summary>
        /// The packing of "Z80 File Format": runs of five or more, two or more ED bytes always, and the byte after
        /// a single ED never starts a run.
        /// </summary>
        [Test]
        public void Z80_Pack_FollowsTheRulesOfTheFormat()
        {
            Assert.That(Z80File.Pack(new byte[] { 7, 7, 7, 7 }), Is.EqualTo(new byte[] { 7, 7, 7, 7 }), "four equal bytes are not packed");
            Assert.That(Z80File.Pack(new byte[] { 7, 7, 7, 7, 7 }), Is.EqualTo(new byte[] { 0xED, 0xED, 5, 7 }), "five are");
            Assert.That(Z80File.Pack(new byte[] { 0xED, 0xED }), Is.EqualTo(new byte[] { 0xED, 0xED, 2, 0xED }), "two ED bytes are always packed");
            Assert.That(
                Z80File.Pack(new byte[] { 0xED, 0, 0, 0, 0, 0, 0 }),
                Is.EqualTo(new byte[] { 0xED, 0, 0xED, 0xED, 5, 0 }),
                "the example of the format: ED and six zeros");

            byte[] long300 = new byte[300];
            Assert.That(Z80File.Pack(long300), Is.EqualTo(new byte[] { 0xED, 0xED, 255, 0, 0xED, 0xED, 45, 0 }), "a run is 255 long at most");
        }

        /// <summary>
        /// Packed and unpacked again, every byte pattern comes back.
        /// </summary>
        [Test]
        public void Z80_PackThenUnpack_GivesTheSameBytes()
        {
            byte[] plain = new byte[0x4000];
            Random random = new Random(1982);
            int at = 0;
            while (at < plain.Length)
            {
                byte value = random.Next(4) == 0 ? (byte)0xED : (byte)random.Next(256);
                int run = random.Next(3) == 0 ? random.Next(1, 600) : 1;
                for (int i = 0; i < run && at < plain.Length; i++) plain[at++] = value;
            }

            byte[] packed = Z80File.Pack(plain);
            byte[] back = new byte[plain.Length];
            int count = Z80File.Unpack(packed, back);

            Assert.That(count, Is.EqualTo(plain.Length));
            Assert.That(back, Is.EqualTo(plain));
        }

        /// <summary>
        /// A version 3 file of a 128K: the hardware byte 4, port $7FFD, the sound registers and pages 3 to 10 for
        /// banks 0 to 7.
        /// </summary>
        [Test]
        public void Z80V3_128K_Read_TakesPagingSoundAndBanks()
        {
            using MemoryStream file = new MemoryStream();
            byte[] header = new byte[30 + 2 + 54];
            header[0] = 0xAA; header[1] = 0x55;            // A, F
            header[11] = 0x7F;                             // R, low seven bits
            header[12] = 0x01 | (4 << 1);                  // bit 7 of R, border 4
            header[27] = 1;                                // IFF1
            header[29] = 2;                                // IM 2
            header[30] = 54;                               // version 3
            header[32] = 0xCD; header[33] = 0xAB;          // PC
            header[34] = 4;                                // 128K in version 3
            header[35] = 0x17;                             // $7FFD
            header[38] = 9;                                // selected sound register
            for (int i = 0; i < 16; i++) header[39 + i] = (byte)(0x10 + i);
            header[55] = 0x3F; header[56] = 0x45;          // low T counter 17727 - 1 = $453E ... one below the top
            header[57] = 3;                                // high T counter: just after the interrupt
            file.Write(header);
            for (int bank = 0; bank < 8; bank++)
            {
                // One packed block for each bank: 16384 times the bank number + $40, as runs of 255.
                byte[] packed = Z80File.Pack(Filled((byte)(0x40 + bank)));
                file.WriteByte((byte)packed.Length);
                file.WriteByte((byte)(packed.Length >> 8));
                file.WriteByte((byte)(bank + 3));
                file.Write(packed);
            }

            SpectrumSnapshot s = Z80File.Read(file.ToArray());

            Assert.That(s.Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum128K));
            Assert.That(s.AF, Is.EqualTo(0xAA55));
            Assert.That(s.R, Is.EqualTo(0xFF), "bit 7 of R comes from byte 12");
            Assert.That(s.Border, Is.EqualTo(4));
            Assert.That(s.PC, Is.EqualTo(0xABCD));
            Assert.That(s.Port7FFD, Is.EqualTo(0x17));
            Assert.That(s.HasSoundRegisters, Is.True);
            Assert.That(s.SoundRegisterSelected, Is.EqualTo(9));
            Assert.That(s.SoundRegisters[15], Is.EqualTo(0x1F));
            for (int bank = 0; bank < 8; bank++) Assert.That(s.Bank(bank)[0x2000], Is.EqualTo(0x40 + bank), "bank " + bank);
            // High counter 3 is the first quarter of the frame; the low counter counts down from 17726, and $453F is 17727.
            Assert.That(s.FrameTState, Is.EqualTo(SpectrumSnapshot.FrameTStateUnknown), "a low counter of 17727 is outside 0 to 17726");
        }

        /// <summary>
        /// The two T-state counters of version 3 give the T-state in the frame: the high one is 3 just after the
        /// interrupt and the low one counts down from 17471.
        /// </summary>
        [TestCase(3, 17471, 0)]
        [TestCase(3, 0, 17471)]
        [TestCase(0, 17471, 17472)]
        [TestCase(2, 0, 69887)]
        public void Z80V3_48K_TStateCounters_GiveTheFrameTState(int high, int low, int expected)
        {
            SpectrumSnapshot s = Sample48K();
            byte[] file = Z80File.Write(s);
            file[55] = (byte)low;
            file[56] = (byte)(low >> 8);
            file[57] = (byte)high;

            Assert.That(Z80File.Read(file).FrameTState, Is.EqualTo(expected));
        }

        /// <summary>
        /// Files for machines and add-ons that are not built are refused, and the message names what is missing.
        /// </summary>
        [TestCase(23, 2, 0, "SamRam")]
        [TestCase(54, 3, 0, "M.G.T.")]
        [TestCase(54, 6, 0, "M.G.T.")]
        [TestCase(54, 7, 0, "+3")]
        [TestCase(54, 7, 0x80, "+2A")]
        [TestCase(54, 9, 0, "Pentagon")]
        [TestCase(54, 10, 0, "Scorpion")]
        [TestCase(54, 13, 0, "+2A")]
        [TestCase(54, 14, 0, "TC2048")]
        public void Z80_HardwareNotBuilt_IsRefusedWithItsName(int extraLength, int hardware, int options, string named)
        {
            byte[] file = new byte[30 + 2 + extraLength + 3 + 0x4000];
            file[30] = (byte)extraLength;
            file[34] = (byte)hardware;
            file[37] = (byte)options;
            int block = 30 + 2 + extraLength;
            file[block] = 0xFF; file[block + 1] = 0xFF; file[block + 2] = 8;

            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => Z80File.Read(file));
            Assert.That(ex!.Message, Does.Contain(named));
        }

        /// <summary>
        /// A file of a machine with the ZX Interface 1 plugged in is loaded as that machine without the interface,
        /// and the state names what was left out (decided by Ronny: load, with a warning).
        /// </summary>
        [TestCase(23, 1, SpectrumSnapshotModel.Spectrum48K)]
        [TestCase(23, 4, SpectrumSnapshotModel.Spectrum128K)]
        [TestCase(54, 1, SpectrumSnapshotModel.Spectrum48K)]
        [TestCase(54, 5, SpectrumSnapshotModel.Spectrum128K)]
        public void Z80_WithInterface1_IsLoadedWithoutIt(int extraLength, int hardware, SpectrumSnapshotModel model)
        {
            int pages = model == SpectrumSnapshotModel.Spectrum128K ? 8 : 3;
            byte[] file = new byte[30 + 2 + extraLength + (pages * (3 + 0x4000))];
            file[30] = (byte)extraLength;
            file[34] = (byte)hardware;
            int block = 30 + 2 + extraLength;
            for (int i = 0; i < pages; i++)
            {
                // Length $FFFF: the page is not packed. 128K pages are 3 to 10; 48K pages are 4, 5 and 8.
                file[block] = 0xFF; file[block + 1] = 0xFF;
                file[block + 2] = (byte)(pages == 8 ? 3 + i : (i == 0 ? 4 : i == 1 ? 5 : 8));
                block += 3 + 0x4000;
            }

            SpectrumSnapshot state = Z80File.Read(file);

            Assert.That(state.Model, Is.EqualTo(model));
            Assert.That(state.DroppedAddOn, Does.Contain("Interface 1"));
            Assert.That(Z80File.Read(Z80File.Write(Sample48K())).DroppedAddOn, Is.Null, "a file without an add-on names none");
        }

        /// <summary>
        /// A file saved with the ROM of an add-on switched in is refused.
        /// </summary>
        [TestCase(36, "Interface 1")]
        [TestCase(59, "M.G.T.")]
        [TestCase(60, "Multiface")]
        public void Z80V3_AddOnRomPaged_IsRefused(int offset, string named)
        {
            byte[] file = Z80File.Write(Sample48K());
            file[offset] = 0xFF;
            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => Z80File.Read(file));
            Assert.That(ex!.Message, Does.Contain(named));
        }

        /// <summary>
        /// A second header of a length that no version has is not a <c>.z80</c> file.
        /// </summary>
        [Test]
        public void Z80_UnknownHeaderLength_IsRefused()
        {
            byte[] file = new byte[200];
            file[30] = 40;
            Assert.Throws<ArgumentException>(() => Z80File.Read(file));
            Assert.That(Z80File.HasZ80Shape(file), Is.False);
        }

        /// <summary>
        /// Written as version 3 and read again, a 48K and a 128K state come back the same.
        /// </summary>
        [Test]
        public void Z80V3_WriteThenRead_GivesTheSameState([Values(false, true)] bool is128K)
        {
            SpectrumSnapshot s = is128K ? Sample128K() : Sample48K();
            s.FrameTState = 40000;

            byte[] file = Z80File.Write(s);
            Assert.That(file[30], Is.EqualTo(54), "version 3");
            Assert.That(file[34], Is.EqualTo(is128K ? 4 : 0), "hardware byte");
            Assert.That(Z80File.HasZ80Shape(file), Is.True);

            SpectrumSnapshot back = Z80File.Read(file);
            Assert.That(back.Model, Is.EqualTo(s.Model));
            AssertSameProcessor(s, back, iff2IsIff1: false);
            AssertSameMemory(s, back);
            Assert.That(back.Border, Is.EqualTo(s.Border));
            Assert.That(back.Port7FFD, Is.EqualTo(s.Port7FFD));
            Assert.That(back.FrameTState, Is.EqualTo(40000));
            if (is128K)
            {
                Assert.That(back.SoundRegisterSelected, Is.EqualTo(s.SoundRegisterSelected));
                Assert.That(back.SoundRegisters, Is.EqualTo(s.SoundRegisters));
            }
        }

        // ── .szx ────────────────────────────────────────────────────────────

        /// <summary>
        /// A zx-state file made here block by block: header, Z80R, SPCR, three RAMP blocks (one packed with zlib, two
        /// not), and a block of an unknown kind that must be passed over.
        /// </summary>
        [Test]
        public void Szx48K_Read_TakesRegistersBorderAndPages()
        {
            using MemoryStream file = new MemoryStream();
            file.Write(new byte[] { (byte)'Z', (byte)'X', (byte)'S', (byte)'T', 1, 4, 1, 0 });   // version 1.4, machine 1 = 48K

            byte[] processor = new byte[37];
            Put(processor, 0, 0x1122);      // AF
            Put(processor, 2, 0x3344);      // BC
            Put(processor, 6, 0x5566);      // HL
            Put(processor, 8, 0x7788);      // AF'
            Put(processor, 16, 0x99AA);     // IX
            Put(processor, 20, 0xFF00);     // SP
            Put(processor, 22, 0x8123);     // PC
            processor[24] = 0x3F;           // I
            processor[25] = 0x81;           // R
            processor[26] = 1;              // IFF1
            processor[28] = 2;              // IM
            processor[29] = 0x10; processor[30] = 0x27;   // dwCyclesStart = 10000
            processor[34] = 1;              // ZXSTZF_SUPPRESS_INTS: the last instruction was EI
            Block(file, "Z80R", processor);

            Block(file, "XXXX", new byte[] { 1, 2, 3 });   // not known: passed over

            Block(file, "SPCR", new byte[] { 5, 0, 0, 0, 0, 0, 0, 0 });   // border 5

            Block(file, "RAMP", Join(new byte[] { 0, 0, 5 }, Filled(0x51)));             // page 5, not packed
            Block(file, "RAMP", Join(new byte[] { 1, 0, 2 }, ZLib(Filled(0x22))));       // page 2, packed
            Block(file, "RAMP", Join(new byte[] { 0, 0, 0 }, Filled(0x0C)));             // page 0, not packed

            SpectrumSnapshot s = SzxFile.Read(file.ToArray());

            Assert.That(s.Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum48K));
            Assert.That(s.AF, Is.EqualTo(0x1122));
            Assert.That(s.BC, Is.EqualTo(0x3344));
            Assert.That(s.HL, Is.EqualTo(0x5566));
            Assert.That(s.AltAF, Is.EqualTo(0x7788));
            Assert.That(s.IX, Is.EqualTo(0x99AA));
            Assert.That(s.SP, Is.EqualTo(0xFF00));
            Assert.That(s.PC, Is.EqualTo(0x8123));
            Assert.That(s.I, Is.EqualTo(0x3F));
            Assert.That(s.R, Is.EqualTo(0x81));
            Assert.That(s.IFF1, Is.True);
            Assert.That(s.IFF2, Is.False);
            Assert.That(s.InterruptMode, Is.EqualTo(2));
            Assert.That(s.FrameTState, Is.EqualTo(10000));
            Assert.That(s.InterruptHeldOff, Is.True);
            Assert.That(s.Border, Is.EqualTo(5));
            Assert.That(s.ReadMemory(0x4000), Is.EqualTo(0x51));
            Assert.That(s.ReadMemory(0xBFFF), Is.EqualTo(0x22));
            Assert.That(s.ReadMemory(0xC000), Is.EqualTo(0x0C));
        }

        /// <summary>
        /// A zx-state file without one of the pages of its machine is not whole, and is refused.
        /// </summary>
        [Test]
        public void Szx48K_PageMissing_IsRefused()
        {
            using MemoryStream file = new MemoryStream();
            file.Write(new byte[] { (byte)'Z', (byte)'X', (byte)'S', (byte)'T', 1, 4, 1, 0 });
            Block(file, "Z80R", new byte[37]);
            Block(file, "SPCR", new byte[8]);
            Block(file, "RAMP", Join(new byte[] { 0, 0, 5 }, Filled(0)));
            Block(file, "RAMP", Join(new byte[] { 0, 0, 2 }, Filled(0)));

            ArgumentException? ex = Assert.Throws<ArgumentException>(() => SzxFile.Read(file.ToArray()));
            Assert.That(ex!.Message, Does.Contain("memory bank 0"));
        }

        /// <summary>
        /// Machines that are not built are refused by the machine number of the header, with their name.
        /// </summary>
        [TestCase(4, "+2A")]
        [TestCase(5, "+3")]
        [TestCase(7, "Pentagon")]
        [TestCase(10, "Scorpion")]
        [TestCase(9, "TC2068")]
        [TestCase(200, "200")]
        public void Szx_MachineNotBuilt_IsRefusedWithItsName(int machine, string named)
        {
            byte[] file = { (byte)'Z', (byte)'X', (byte)'S', (byte)'T', 1, 4, (byte)machine, 0 };
            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => SzxFile.Read(file));
            Assert.That(ex!.Message, Does.Contain(named));
        }

        /// <summary>
        /// Blocks of add-ons that are not built stop the load; the same blocks with the add-on switched off do not.
        /// </summary>
        [TestCase("IF1\0", new byte[] { 5, 0 }, "ROM of the ZX Interface 1")]
        [TestCase("MFCE", new byte[] { 0, 0 }, "Multiface")]
        [TestCase("B128", new byte[] { 1, 0, 0, 0 }, "Beta 128")]
        [TestCase("PLSD", new byte[] { 0 }, "Plus D")]
        [TestCase("OPUS", new byte[] { 0 }, "Opus")]
        [TestCase("ROM\0", new byte[] { 0 }, "ROM")]
        [TestCase("IF2R", new byte[] { 0 }, "cartridge")]
        public void Szx_AddOnNotBuilt_IsRefusedWithItsName(string id, byte[] body, string named)
        {
            byte[] good = SzxFile.Write(Sample48K());
            using MemoryStream file = new MemoryStream();
            file.Write(good);
            Block(file, id, body);

            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => SzxFile.Read(file.ToArray()));
            Assert.That(ex!.Message, Does.Contain(named));
        }

        /// <summary>
        /// An Interface 1 that is plugged in with its ROM switched out is left out: the file loads, and the state
        /// names the interface (decided by Ronny: load, with a warning).
        /// </summary>
        [Test]
        public void Szx_WithInterface1_IsLoadedWithoutIt()
        {
            byte[] good = SzxFile.Write(Sample48K());
            using MemoryStream file = new MemoryStream();
            file.Write(good);
            Block(file, "IF1\0", new byte[] { 1, 0 });

            SpectrumSnapshot state = SzxFile.Read(file.ToArray());

            Assert.That(state.DroppedAddOn, Does.Contain("Interface 1"));
            Assert.That(state.ReadMemory(0x8000), Is.EqualTo(Sample48K().ReadMemory(0x8000)), "the game itself is there");
            Assert.That(SzxFile.Read(good).DroppedAddOn, Is.Null, "a file without an add-on names none");
        }

        /// <summary>
        /// An Interface 1 that is not enabled, a Multiface that is disabled and a Beta interface that is not
        /// connected do not stop the load.
        /// </summary>
        [TestCase("IF1\0", new byte[] { 0, 0 })]
        [TestCase("MFCE", new byte[] { 0, 0x10 })]
        [TestCase("B128", new byte[] { 0, 0, 0, 0 })]
        [TestCase("KEYB", new byte[] { 0, 0, 0, 0, 0 })]
        [TestCase("JOY\0", new byte[] { 0, 0, 0, 0, 0, 0 })]
        public void Szx_AddOnSwitchedOff_IsLoaded(string id, byte[] body)
        {
            byte[] good = SzxFile.Write(Sample48K());
            using MemoryStream file = new MemoryStream();
            file.Write(good);
            Block(file, id, body);

            Assert.DoesNotThrow(() => SzxFile.Read(file.ToArray()));
        }

        /// <summary>
        /// Written and read again, a 48K and a 128K state come back the same; the file starts with ZXST and its
        /// memory pages are packed.
        /// </summary>
        [Test]
        public void Szx_WriteThenRead_GivesTheSameState([Values(false, true)] bool is128K)
        {
            SpectrumSnapshot s = is128K ? Sample128K() : Sample48K();
            s.FrameTState = 12345;
            s.InterruptHeldOff = true;

            byte[] file = SzxFile.Write(s);
            Assert.That(SzxFile.HasSzxMark(file), Is.True);
            Assert.That(file[6], Is.EqualTo(is128K ? 2 : 1), "machine number");
            Assert.That(file.Length, Is.LessThan((is128K ? 8 : 3) * 0x4000), "the pages are packed");

            SpectrumSnapshot back = SzxFile.Read(file);
            Assert.That(back.Model, Is.EqualTo(s.Model));
            AssertSameProcessor(s, back, iff2IsIff1: false);
            AssertSameMemory(s, back);
            Assert.That(back.Border, Is.EqualTo(s.Border));
            Assert.That(back.Port7FFD, Is.EqualTo(s.Port7FFD));
            Assert.That(back.FrameTState, Is.EqualTo(12345));
            Assert.That(back.InterruptHeldOff, Is.True);
            Assert.That(back.HasSoundRegisters, Is.EqualTo(is128K));
            if (is128K) Assert.That(back.SoundRegisters, Is.EqualTo(s.SoundRegisters));
        }

        // ── Choosing the reader ─────────────────────────────────────────────

        /// <summary>
        /// Without a name the kind is found from the content; with a name its ending decides.
        /// </summary>
        [Test]
        public void SnapshotFiles_PickTheReader()
        {
            SpectrumSnapshot s = Sample48K();

            Assert.That(SnapshotFiles.Read(null, SnaFile.Write(s)).HL, Is.EqualTo(s.HL), ".sna by its length");
            Assert.That(SnapshotFiles.Read(null, Z80File.Write(s)).HL, Is.EqualTo(s.HL), ".z80 by its lengths");
            Assert.That(SnapshotFiles.Read(null, SzxFile.Write(s)).HL, Is.EqualTo(s.HL), ".szx by its mark");
            Assert.That(SnapshotFiles.Read("GAME.SZX", SzxFile.Write(s)).HL, Is.EqualTo(s.HL), "endings in capitals");
            Assert.Throws<ArgumentException>(() => SnapshotFiles.Read("game.szx", SnaFile.Write(s)), "a .sna under the name of a .szx");
            Assert.Throws<ArgumentException>(() => SnapshotFiles.Read(null, new byte[10]));
            Assert.Throws<ArgumentException>(() => SnapshotFiles.Write("game.sp", s), ".sp is not written");
        }

        // ── The machine ─────────────────────────────────────────────────────

        /// <summary>
        /// A 48K machine saved to each kind of file and loaded into a second machine: registers, memory and border
        /// are the same.
        /// </summary>
        [Test]
        public void Machine48K_SaveThenLoad_GivesTheSameState([Values(".sna", ".z80", ".szx")] string extension)
        {
            ZXSpectrumMachine first = new ZXSpectrumMachine("48k");
            first.RestoreState(Sample48K());
            SpectrumSnapshot saved = first.CaptureState();
            byte[] file = SnapshotFiles.Write("game" + extension, saved);

            ZXSpectrumMachine second = new ZXSpectrumMachine("48k");
            Assert.That(((IProgramLoadable)second).LoadProgram(file, autoRun: false), Is.True);
            SpectrumSnapshot loaded = second.CaptureState();

            AssertSameProcessor(saved, loaded, iff2IsIff1: extension == ".sna");
            Assert.That(loaded.Border, Is.EqualTo(saved.Border));
            Assert.That(second.Ula.BorderColour, Is.EqualTo(3));
            if (extension == ".sna")
            {
                // The .sna keeps the program counter in the two bytes below the stack pointer.
                for (int address = 0x4000; address < 0x10000; address++)
                {
                    if (address == saved.SP - 1 || address == saved.SP - 2) continue;
                    if (loaded.ReadMemory(address) != saved.ReadMemory(address)) Assert.Fail("memory differs at $" + address.ToString("X4"));
                }
            }
            else
            {
                AssertSameMemory(saved, loaded);
            }
            Assert.That(second.Bus.ReadMemory(0x6000), Is.EqualTo(saved.ReadMemory(0x6000)), "the memory is in the machine, read over the bus");
        }

        /// <summary>
        /// A 128 saved to each kind of file and loaded into a second 128: registers, all eight banks, the paging
        /// port with its lock, the border and the sound chip are the same.
        /// </summary>
        [Test]
        public void Machine128K_SaveThenLoad_GivesTheSameState(
            [Values(".sna", ".z80", ".szx")] string extension, [Values(0x13, 0x3F, 0x02)] int port7FFD)
        {
            SpectrumSnapshot sample = Sample128K();
            sample.Port7FFD = (byte)port7FFD;

            ZXSpectrumMachine first = new ZXSpectrumMachine("128k");
            first.RestoreState(sample);
            SpectrumSnapshot saved = first.CaptureState();
            Assert.That(saved.Port7FFD, Is.EqualTo(port7FFD), "the paging port keeps its value through the save");
            AssertSameMemory(sample, saved);
            // The save put every bank at $C000 in turn; afterwards the machine is as it was.
            Assert.That(first.Bus.ReadMemory(0xC000), Is.EqualTo(sample.Bank(port7FFD & 7)[0]), "the bank at $C000 is back");
            first.Bus.WriteIO(0x7FFD, 0x00);
            Assert.That(
                first.Bus.ReadMemory(0xC000), Is.EqualTo(sample.Bank((port7FFD & 0x20) != 0 ? port7FFD & 7 : 0)[0]),
                "a locked paging port is locked again after the save");

            byte[] file = SnapshotFiles.Write("game" + extension, saved);
            ZXSpectrumMachine second = new ZXSpectrumMachine("128k");
            Assert.That(((IProgramLoadable)second).LoadProgram(file, autoRun: false), Is.True);
            SpectrumSnapshot loaded = second.CaptureState();

            AssertSameProcessor(saved, loaded, iff2IsIff1: extension == ".sna");
            AssertSameMemory(saved, loaded);
            Assert.That(loaded.Port7FFD, Is.EqualTo(port7FFD));
            Assert.That(loaded.Border, Is.EqualTo(saved.Border));
            if (extension != ".sna")
            {
                // The .sna format has no place for the sound chip.
                Assert.That(loaded.SoundRegisters, Is.EqualTo(saved.SoundRegisters));
                Assert.That(loaded.SoundRegisterSelected, Is.EqualTo(saved.SoundRegisterSelected));
            }
        }

        /// <summary>
        /// A saved game of a 128 is refused by a 48K machine with a message that says which machine to start, and
        /// the 48K is left as it was.
        /// </summary>
        [Test]
        public void Machine48K_RefusesA128KFile_AndIsLeftAlone()
        {
            string path = TempFile(".szx");
            File.WriteAllBytes(path, SzxFile.Write(Sample128K()));
            try
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
                m.Bus.WriteMemory(0x8000, 0x77);
                ushort pc = (ushort)m.Z80.Registers.PC;

                bool ok = ((IProgramLoadable)m).TryLoadProgramFile(path, false, out string problem);

                Assert.That(ok, Is.False);
                Assert.That(problem, Does.Contain("ZX Spectrum 128"));
                Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(0x77), "nothing was loaded");
                Assert.That((ushort)m.Z80.Registers.PC, Is.EqualTo(pc));
                Assert.That(((IProgramLoadable)m).LoadProgramFile(path, false), Is.False, "the plain call answers false and does not throw");
                InvalidDataException? ex = Assert.Throws<InvalidDataException>(() => m.TryLoadFile(path));
                Assert.That(ex!.Message, Does.Contain("ZX Spectrum 128"), "machine.load and a dropped file get the reason");
            }
            finally
            {
                File.Delete(path);
            }
        }

        // ── The 16K and the +2 ──────────────────────────────────────────────

        /// <summary>
        /// The <c>.z80</c> numbers of the two machines (comp.sys.sinclair FAQ, "Z80 File Format"): hardware 12 is
        /// "Spectrum +2", and "If bit 7 of byte 37 is set ... any 48K machine becomes a 16K machine, any 128K machines
        /// becomes a +2".
        /// </summary>
        /// <param name="extraLength">
        /// Length of the second header: 23 for version 2, 54 for version 3.
        /// </param>
        /// <param name="hardware">
        /// Byte 34.
        /// </param>
        /// <param name="options">
        /// Byte 37.
        /// </param>
        /// <param name="model">
        /// The model the file is read as.
        /// </param>
        [TestCase(54, 12, 0, SpectrumSnapshotModel.SpectrumPlus2)]
        [TestCase(54, 4, 0x80, SpectrumSnapshotModel.SpectrumPlus2)]
        [TestCase(23, 3, 0x80, SpectrumSnapshotModel.SpectrumPlus2)]
        [TestCase(54, 0, 0x80, SpectrumSnapshotModel.Spectrum16K)]
        [TestCase(23, 0, 0x80, SpectrumSnapshotModel.Spectrum16K)]
        [TestCase(54, 4, 0, SpectrumSnapshotModel.Spectrum128K)]
        [TestCase(54, 0, 0, SpectrumSnapshotModel.Spectrum48K)]
        public void Z80_HardwareNumbers_NameThe16KAndThePlus2(int extraLength, int hardware, int options, SpectrumSnapshotModel model)
        {
            byte[] file = new byte[30 + 2 + extraLength + 3 + 0x4000];
            file[30] = (byte)extraLength;
            file[34] = (byte)hardware;
            file[37] = (byte)options;
            int block = 30 + 2 + extraLength;
            file[block] = 0xFF; file[block + 1] = 0xFF; file[block + 2] = 8;

            Assert.That(Z80File.Read(file).Model, Is.EqualTo(model));
        }

        /// <summary>
        /// The zx-state machine numbers (the zx-state File Format 1.5, "zx-state header"): ZXSTMID_16K is 0 and
        /// ZXSTMID_PLUS2 is 3. A 16K file holds page 5 only (ZXSTRAMPAGE).
        /// </summary>
        [Test]
        public void Szx_MachineNumbers_NameThe16KAndThePlus2()
        {
            byte[] small = SzxFile.Write(Sample16K());
            byte[] plus2 = SzxFile.Write(SamplePlus2());

            Assert.That(small[6], Is.EqualTo(0));
            Assert.That(plus2[6], Is.EqualTo(3));
            Assert.That(SzxFile.Read(small).Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum16K));
            Assert.That(SzxFile.Read(plus2).Model, Is.EqualTo(SpectrumSnapshotModel.SpectrumPlus2));

            int pages = 0;
            for (int i = 8; i + 4 <= small.Length; i++)
            {
                if (small[i] == 'R' && small[i + 1] == 'A' && small[i + 2] == 'M' && small[i + 3] == 'P') pages++;
            }
            Assert.That(pages, Is.EqualTo(1), "one RAMP block");
            Assert.That(SzxFile.Read(small).HasBank(2), Is.False);
        }

        /// <summary>
        /// A <c>.z80</c> of a +2 is written as a 128 (hardware 4) with bit 7 of byte 37, and one of a 16K as a 48K
        /// (hardware 0) with the same bit and the three pages of a 48K file.
        /// </summary>
        [Test]
        public void Z80_WritesTheModifyBit_ForThe16KAndThePlus2()
        {
            byte[] small = Z80File.Write(Sample16K());
            byte[] plus2 = Z80File.Write(SamplePlus2());

            Assert.That(small[34], Is.EqualTo(0));
            Assert.That(small[37] & 0x80, Is.EqualTo(0x80));
            Assert.That(plus2[34], Is.EqualTo(4));
            Assert.That(plus2[37] & 0x80, Is.EqualTo(0x80));
            Assert.That(Z80File.Write(Sample48K())[37] & 0x80, Is.Zero, "a 48K file has the bit clear");
            Assert.That(Z80File.Write(Sample128K())[37] & 0x80, Is.Zero, "a 128 file has the bit clear");

            // Read as a 48K file by a reader that does not know the bit: the pages 4 and 5 are there, full of $FF.
            small[37] &= 0x7F;
            SpectrumSnapshot as48K = Z80File.Read(small);
            Assert.That(as48K.Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum48K));
            Assert.That(as48K.ReadMemory(0x8000), Is.EqualTo(0xFF));
            Assert.That(as48K.ReadMemory(0xFFFF), Is.EqualTo(0xFF));
            Assert.That(as48K.ReadMemory(0x6000), Is.EqualTo(Sample16K().ReadMemory(0x6000)));
        }

        /// <summary>
        /// A <c>.sna</c> has no place for the model, so a 16K is not written as one; the message names the two kinds
        /// that can hold it.
        /// </summary>
        [Test]
        public void Sna_OfA16K_IsNotWritten()
        {
            NotSupportedException? ex = Assert.Throws<NotSupportedException>(() => SnaFile.Write(Sample16K()));
            Assert.That(ex!.Message, Does.Contain("16K").And.Contain(".z80 or .szx"));
        }

        /// <summary>
        /// A +2 saved as <c>.z80</c> and as <c>.szx</c> and loaded into a second +2: the file names the +2, and
        /// registers, all eight banks, the paging port, the border and the sound chip are the same.
        /// </summary>
        [Test]
        public void MachinePlus2_SaveThenLoad_GivesTheSameState([Values(".z80", ".szx")] string extension, [Values(0x13, 0x3F)] int port7FFD)
        {
            SpectrumSnapshot sample = SamplePlus2();
            sample.Port7FFD = (byte)port7FFD;

            ZXSpectrumMachine first = new ZXSpectrumMachine("+2");
            first.RestoreState(sample);
            SpectrumSnapshot saved = first.CaptureState();
            Assert.That(saved.Model, Is.EqualTo(SpectrumSnapshotModel.SpectrumPlus2));
            AssertSameMemory(sample, saved);

            byte[] file = SnapshotFiles.Write("game" + extension, saved);
            Assert.That(SnapshotFiles.Read("game" + extension, file).Model, Is.EqualTo(SpectrumSnapshotModel.SpectrumPlus2));
            ZXSpectrumMachine second = new ZXSpectrumMachine("+2");
            Assert.That(((IProgramLoadable)second).LoadProgram(file, autoRun: false), Is.True);
            SpectrumSnapshot loaded = second.CaptureState();

            Assert.That(loaded.Model, Is.EqualTo(SpectrumSnapshotModel.SpectrumPlus2));
            AssertSameProcessor(saved, loaded, iff2IsIff1: false);
            AssertSameMemory(saved, loaded);
            Assert.That(loaded.Port7FFD, Is.EqualTo(port7FFD));
            Assert.That(loaded.Border, Is.EqualTo(saved.Border));
            Assert.That(loaded.SoundRegisters, Is.EqualTo(saved.SoundRegisters));
            Assert.That(loaded.SoundRegisterSelected, Is.EqualTo(saved.SoundRegisterSelected));
        }

        /// <summary>
        /// A +2 saved as <c>.sna</c> is a 128K file, which has no place for the model, and it loads back into the +2.
        /// </summary>
        [Test]
        public void MachinePlus2_SnaIsA128KFile_ThatLoadsBack()
        {
            ZXSpectrumMachine first = new ZXSpectrumMachine("+2");
            first.RestoreState(SamplePlus2());
            SpectrumSnapshot saved = first.CaptureState();
            byte[] file = SnapshotFiles.Write("game.sna", saved);

            Assert.That(SnaFile.Read(file).Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum128K));
            ZXSpectrumMachine second = new ZXSpectrumMachine("+2");
            Assert.That(((IProgramLoadable)second).LoadProgram(file, autoRun: false), Is.True);
            AssertSameMemory(saved, second.CaptureState());
        }

        /// <summary>
        /// The 128 and the +2 have the same memory, paging port and sound chip: a saved game of one loads into the
        /// other. A 48K and a 16K refuse a game of the +2 with a message that names it.
        /// </summary>
        [Test]
        public void SavedGamesOfThe128AndThePlus2_LoadIntoEachOther_AndNotIntoASmallerMachine()
        {
            byte[] of128 = SzxFile.Write(Sample128K());
            byte[] ofPlus2 = SzxFile.Write(SamplePlus2());

            ZXSpectrumMachine plus2 = new ZXSpectrumMachine("+2");
            Assert.That(((IProgramLoadable)plus2).LoadProgram(of128, autoRun: false), Is.True);
            AssertSameMemory(Sample128K(), plus2.CaptureState());

            ZXSpectrumMachine m128 = new ZXSpectrumMachine("128k");
            Assert.That(((IProgramLoadable)m128).LoadProgram(ofPlus2, autoRun: false), Is.True);
            AssertSameMemory(SamplePlus2(), m128.CaptureState());
            Assert.That(m128.CaptureState().Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum128K), "saved again, it is a game of the 128");

            string[] small = { "48k", "16k" };
            for (int i = 0; i < small.Length; i++)
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine(small[i]);
                string? why = m.WhyNotRestorable(SzxFile.Read(ofPlus2));
                Assert.That(why, Does.Contain("ZX Spectrum +2").And.Contain("Start the ZX Spectrum +2"), small[i]);
                Assert.That(((IProgramLoadable)m).LoadProgram(ofPlus2, autoRun: false), Is.False, small[i]);
            }
        }

        /// <summary>
        /// A 16K saved as <c>.z80</c> and as <c>.szx</c> and loaded into a second 16K: the file names the 16K, and
        /// registers, memory and border are the same.
        /// </summary>
        [Test]
        public void Machine16K_SaveThenLoad_GivesTheSameState([Values(".z80", ".szx")] string extension)
        {
            ZXSpectrumMachine first = new ZXSpectrumMachine("16k");
            first.RestoreState(Sample16K());
            SpectrumSnapshot saved = first.CaptureState();
            Assert.That(saved.Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum16K));
            Assert.That(saved.HasBank(2), Is.False, "no memory at $8000");
            Assert.That(saved.HasBank(0), Is.False, "no memory at $C000");
            AssertSameMemory(Sample16K(), saved);

            byte[] file = SnapshotFiles.Write("game" + extension, saved);
            ZXSpectrumMachine second = new ZXSpectrumMachine("16k");
            Assert.That(((IProgramLoadable)second).LoadProgram(file, autoRun: false), Is.True);
            SpectrumSnapshot loaded = second.CaptureState();

            Assert.That(loaded.Model, Is.EqualTo(SpectrumSnapshotModel.Spectrum16K));
            AssertSameProcessor(saved, loaded, iff2IsIff1: false);
            AssertSameMemory(saved, loaded);
            Assert.That(loaded.Border, Is.EqualTo(saved.Border));

            string path = TempFile(".sna");
            Assert.That(first.SaveSnapshotFile(path, out _, out string problem), Is.False, "a .sna cannot name the 16K");
            Assert.That(problem, Does.Contain(".z80 or .szx"));
            Assert.That(File.Exists(path), Is.False);
        }

        /// <summary>
        /// A saved game of a 48K is refused by the 16K with a message that says why and which machine to start, and
        /// the 16K is left as it was.
        /// </summary>
        [Test]
        public void Machine16K_RefusesA48KFile_AndIsLeftAlone([Values(".sna", ".z80", ".szx")] string extension)
        {
            string path = TempFile(extension);
            File.WriteAllBytes(path, SnapshotFiles.Write(path, Sample48K()));
            try
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine("16k");
                m.Bus.WriteMemory(0x6000, 0x77);
                ushort pc = (ushort)m.Z80.Registers.PC;

                bool ok = ((IProgramLoadable)m).TryLoadProgramFile(path, false, out string problem);

                Assert.That(ok, Is.False);
                Assert.That(problem, Does.Contain("ZX Spectrum 48K").And.Contain("ZX Spectrum 16K").And.Contain("no memory above address 32767"));
                Assert.That(m.Bus.ReadMemory(0x6000), Is.EqualTo(0x77), "nothing was loaded");
                Assert.That((ushort)m.Z80.Registers.PC, Is.EqualTo(pc));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// A saved game of a 16K loads into the 48K, and into the 128 and the +2 in 48K mode: its one bank is at
        /// <c>$4000</c> and the memory above is left as it was.
        /// </summary>
        [Test]
        public void SavedGameOfA16K_LoadsIntoTheBiggerMachines([Values("48k", "+", "128k", "+2")] string model)
        {
            SpectrumSnapshot s = Sample16K();
            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            m.Bus.WriteMemory(0x9000, 0x5A);

            Assert.That(((IProgramLoadable)m).LoadProgram(Z80File.Write(s), false), Is.True);

            Assert.That(m.Bus.ReadMemory(0x4000), Is.EqualTo(s.ReadMemory(0x4000)));
            Assert.That(m.Bus.ReadMemory(0x7FFF), Is.EqualTo(s.ReadMemory(0x7FFF)));
            Assert.That(m.Bus.ReadMemory(0x9000), Is.EqualTo(0x5A), "the memory above is as it was");
            Assert.That((ushort)m.Z80.Registers.PC, Is.EqualTo(s.PC));
            if (m.Config.IsAtLeast128K) Assert.That(m.CaptureState().Port7FFD, Is.EqualTo(0x30), "48K mode");
        }

        /// <summary>
        /// A 48K game that uses an AY sound chip loads into the 48K machine, which has none: the sound values are
        /// left out, one line of the log says so, and the loader gives the same sentence back (decided by Ronny:
        /// load, with a warning). It loads into the 128 with its sound registers and without a warning.
        /// </summary>
        [Test]
        public void SavedGameOf48KWithSoundChip_LoadsOnA48KWithAWarning()
        {
            SpectrumSnapshot s = Sample48K();
            s.HasSoundRegisters = true;
            s.SoundRegisters[8] = 0x0F;
            byte[] file = Z80File.Write(s);
            Assert.That(file[37] & 0x04, Is.EqualTo(0x04), "bit 2 of byte 37: AY in use in 48K mode");

            string path = TempFile(".z80");
            File.WriteAllBytes(path, file);
            List<string> log = new List<string>();
            Logger.LogMessage keep = message =>
            {
                if (message.LogMessage.Contains("[ZXSpectrum] Saved game", StringComparison.Ordinal)) log.Add(message.LogMessage);
            };
            bool wasOn = Logger.IsDestinationEnabled(Logger.LogDestination.Event);
            Logger.EnableDestination(Logger.LogDestination.Event);
            Logger.OnLogDebugMessage += keep;
            try
            {
                ZXSpectrumMachine small = new ZXSpectrumMachine("48k");
                Assert.That(small.WhyNotRestorable(Z80File.Read(file)), Is.Null);
                Assert.That(((IProgramLoadable)small).TryLoadProgramFile(path, false, out string note), Is.True);
                Assert.That(note, Does.Contain("without the values of the AY sound chip"));
                Assert.That(small.Bus.ReadMemory(0x8000), Is.EqualTo(s.ReadMemory(0x8000)), "the game itself is loaded");
                Assert.That(log, Has.Count.EqualTo(1), "one line of the log");
                Assert.That(log[0], Does.Contain("AY sound chip"));

                log.Clear();
                ZXSpectrumMachine large = new ZXSpectrumMachine("128k");
                Assert.That(((IProgramLoadable)large).TryLoadProgramFile(path, false, out note), Is.True);
                Assert.That(note, Is.Empty, "nothing is left out on the 128");
                Assert.That(large.CaptureState().SoundRegisters[8], Is.EqualTo(0x0F));
                Assert.That(log, Has.Count.EqualTo(1));
                Assert.That(log[0], Does.Not.Contain("without"));
            }
            finally
            {
                Logger.OnLogDebugMessage -= keep;
                if (!wasOn) Logger.DisableDestination(Logger.LogDestination.Event);
                File.Delete(path);
            }
        }

        /// <summary>
        /// A saved game made with the ZX Interface 1 plugged in loads, and the loader says that the interface was
        /// left out (decided by Ronny: load, with a warning).
        /// </summary>
        [Test]
        public void SavedGameWithInterface1_LoadsWithAWarning()
        {
            SpectrumSnapshot s = Sample48K();
            byte[] file = Z80File.Write(s);
            file[34] = 1;   // byte 34, hardware: 1 is "48k + If.1"
            string path = TempFile(".z80");
            File.WriteAllBytes(path, file);
            try
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
                Assert.That(((IProgramLoadable)m).TryLoadProgramFile(path, false, out string note), Is.True);
                Assert.That(note, Does.Contain("Loaded without the ZX Interface 1"));
                Assert.That(m.Bus.ReadMemory(0x8000), Is.EqualTo(s.ReadMemory(0x8000)));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// The same warning reaches the two callers that show it to the user: the loader behind
        /// <c>machine.load</c> and a dropped file (<see cref="MachineBase.TryLoadFile(string, out string)"/>), and the
        /// shared program loader behind a file dropped on the window (<see cref="ProgramFileLoader"/>), which gives it
        /// as the note and not as a problem. A saved game without an add-on gives no note.
        /// </summary>
        [Test]
        public void SavedGameWithInterface1_GivesItsWarningAsTheNoteOfTheLoad()
        {
            SpectrumSnapshot s = Sample48K();
            byte[] file = Z80File.Write(s);
            string plain = TempFile(".z80");
            File.WriteAllBytes(plain, file);
            file[34] = 1;   // byte 34, hardware: 1 is "48k + If.1"
            string path = TempFile(".z80");
            File.WriteAllBytes(path, file);
            try
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
                Assert.That(m.TryLoadFile(path, out string note), Is.True);
                Assert.That(note, Does.Contain("Loaded without the ZX Interface 1"));
                Assert.That(m.TryLoadFile(path), Is.True, "the call without a note still loads");

                Assert.That(ProgramFileLoader.TryLoad(m, path, autoRun: true, out string problem, out string loaderNote), Is.True);
                Assert.That(problem, Is.Empty, "a file that loaded has no problem");
                Assert.That(loaderNote, Is.EqualTo(note));
                Assert.That(ProgramFileLoader.TryLoad(m, path, autoRun: true, out problem), Is.True);
                Assert.That(problem, Is.Empty);

                Assert.That(m.TryLoadFile(plain, out note), Is.True);
                Assert.That(note, Is.Empty, "nothing was left out");
                Assert.That(ProgramFileLoader.TryLoad(m, plain, autoRun: true, out problem, out loaderNote), Is.True);
                Assert.That(loaderNote, Is.Empty);

                string missing = Path.Combine(Path.GetTempPath(), "no-such-saved-game-" + Guid.NewGuid().ToString("N") + ".z80");
                Assert.That(m.TryLoadFile(missing, out note), Is.False);
                Assert.That(note, Is.Empty);
                Assert.That(ProgramFileLoader.TryLoad(m, missing, autoRun: true, out problem, out loaderNote), Is.False);
                Assert.That(problem, Is.Not.Empty);
                Assert.That(loaderNote, Is.Empty, "a file that did not load has a problem and no note");
            }
            finally
            {
                File.Delete(path);
                File.Delete(plain);
            }
        }

        /// <summary>
        /// A 48K game loads into the 128: its three banks are at the 48K addresses, and the paging port has the
        /// value of 48K mode, $30 - ROM 1 and the lock.
        /// </summary>
        [Test]
        public void Machine128K_LoadsA48KFile_In48KMode()
        {
            SpectrumSnapshot s = Sample48K();
            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");

            Assert.That(((IProgramLoadable)m).LoadProgram(SzxFile.Write(s), false), Is.True);

            Assert.That(m.Bus.ReadMemory(0x4000), Is.EqualTo(s.ReadMemory(0x4000)));
            Assert.That(m.Bus.ReadMemory(0x9000), Is.EqualTo(s.ReadMemory(0x9000)));
            Assert.That(m.Bus.ReadMemory(0xFFFF), Is.EqualTo(s.ReadMemory(0xFFFF)));
            Assert.That(m.CaptureState().Port7FFD, Is.EqualTo(0x30));
            m.Bus.WriteIO(0x7FFD, 0x07);
            Assert.That(m.Bus.ReadMemory(0xFFFF), Is.EqualTo(s.ReadMemory(0xFFFF)), "the paging is locked, as in 48K mode");
        }

        /// <summary>
        /// The value used for 48K mode is the one the 128 itself leaves in its paging port after "48 BASIC" is chosen
        /// in the menu.
        /// </summary>
        [Test]
        [Timeout(120_000)]
        public void Spectrum128_48Basic_LeavesPagingAt30()
        {
            if (!ZXSpectrumRoms.Has128kRoms || !ZXSpectrumRoms.Has128kRom1)
            {
                Assert.Ignore("128 ROMs (128-0.rom + 128-1.rom) not present in ROOT/Machines/ZXSpectrum/ROMs.");
            }

            ZXSpectrumMachine m = new ZXSpectrumMachine("128k");
            m.Reset();
            for (int i = 0; i < 24; i++) m.Run(250_000);   // the menu

            // The menu: Tape Loader, 128 BASIC, Calculator, 48 BASIC, Tape Tester. Cursor down is CAPS SHIFT and 6.
            for (int i = 0; i < 3; i++) ZXTestKeys.CapsKey(m, RetroCore.Abstractions.Input.HostKey.D6);
            ZXTestKeys.Key(m, RetroCore.Abstractions.Input.HostKey.Return, sym: false);
            for (int i = 0; i < 12; i++) m.Run(250_000);

            string screen = string.Join("\n", m.ReadScreenText());
            TestContext.Out.WriteLine("port $7FFD = $" + m.CaptureState().Port7FFD.ToString("X2") + "\n" + screen);
            Assert.That(screen, Does.Contain("1982 Sinclair Research Ltd"), "48 BASIC shows the copyright line of the 48K");
            Assert.That(m.CaptureState().Port7FFD, Is.EqualTo(0x30));
        }

        /// <summary>
        /// The save to a file: the kind by the ending, the file read back, and a file that is there never written over.
        /// </summary>
        [Test]
        public void SaveSnapshotFile_WritesOnce_AndNeverOverAFile()
        {
            string folder = Path.Combine(Path.GetTempPath(), "RetroCoreZxSave-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                ZXSpectrumMachine m = new ZXSpectrumMachine("48k");
                m.RestoreState(Sample48K());
                string path = Path.Combine(folder, "game.z80");

                Assert.That(m.SaveSnapshotFile(path, out string saved, out string problem), Is.True, problem);
                Assert.That(saved, Is.EqualTo(path));
                Assert.That(Z80File.Read(File.ReadAllBytes(path)).HL, Is.EqualTo(0x5678));

                byte[] first = File.ReadAllBytes(path);
                Assert.That(m.SaveSnapshotFile(path, out _, out problem), Is.False);
                Assert.That(problem, Does.Contain("not written over"));
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(first));

                Assert.That(m.SaveSnapshotFile(Path.Combine(folder, "game.sp"), out _, out problem), Is.False);
                Assert.That(problem, Does.Contain(".sna, .z80 or .szx"));
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        /// <summary>
        /// A saved game of Ronny's own, named in the environment variable RETROCORE_ZX_SNAPSHOT, loads into the machine
        /// named in RETROCORE_ZX_MODEL (48k when not set). Run by hand only.
        /// </summary>
        [Test]
        [Explicit("Needs a saved game file named in the environment variable RETROCORE_ZX_SNAPSHOT.")]
        public void OwnSavedGame_Loads()
        {
            string? path = Environment.GetEnvironmentVariable("RETROCORE_ZX_SNAPSHOT");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) Assert.Ignore("RETROCORE_ZX_SNAPSHOT names no file.");
            string model = Environment.GetEnvironmentVariable("RETROCORE_ZX_MODEL") ?? "48k";

            ZXSpectrumMachine m = new ZXSpectrumMachine(model);
            bool ok = ((IProgramLoadable)m).TryLoadProgramFile(path!, false, out string problem);
            Assert.That(ok, Is.True, problem);
            for (int i = 0; i < 20; i++) m.Run(250_000);
            TestContext.Out.WriteLine(string.Join("\n", m.ReadScreenText()));
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        // A 48K state with a different value in every register and a pattern in memory that differs from bank to bank.
        private static SpectrumSnapshot Sample48K()
        {
            SpectrumSnapshot s = new SpectrumSnapshot(SpectrumSnapshotModel.Spectrum48K);
            SetProcessor(s);
            Pattern(s.Bank(5), 5);
            Pattern(s.Bank(2), 2);
            Pattern(s.Bank(0), 0);
            return s;
        }

        // A 16K state: one bank, and the stack and the program counter inside it.
        private static SpectrumSnapshot Sample16K()
        {
            SpectrumSnapshot s = new SpectrumSnapshot(SpectrumSnapshotModel.Spectrum16K);
            SetProcessor(s);
            s.SP = 0x7F40;
            s.PC = 0x6765;
            Pattern(s.Bank(5), 5);
            return s;
        }

        // The 128K state as one of a +2.
        private static SpectrumSnapshot SamplePlus2()
        {
            return Sample128K(SpectrumSnapshotModel.SpectrumPlus2);
        }

        // A 128K state: all eight banks, bank 3 at $C000 with ROM 1, and the sound chip with a value in each register.
        private static SpectrumSnapshot Sample128K(SpectrumSnapshotModel model = SpectrumSnapshotModel.Spectrum128K)
        {
            SpectrumSnapshot s = new SpectrumSnapshot(model);
            SetProcessor(s);
            for (int bank = 0; bank < 8; bank++) Pattern(s.Bank(bank), bank);
            s.Port7FFD = 0x13;
            s.HasSoundRegisters = true;
            s.SoundRegisterSelected = 7;
            // Values that every register keeps: the chip has fewer than eight bits in some registers.
            byte[] values = { 0x12, 0x03, 0x45, 0x06, 0x78, 0x09, 0x1A, 0x38, 0x0B, 0x0C, 0x0D, 0xEE, 0xF0, 0x0A, 0x00, 0x00 };
            values.CopyTo(s.SoundRegisters, 0);
            return s;
        }

        private static void SetProcessor(SpectrumSnapshot s)
        {
            s.AF = 0x12D7;
            s.BC = 0x3456;
            s.DE = 0x789A;
            s.HL = 0x5678;
            s.AltAF = 0xBC41;
            s.AltBC = 0xDEF0;
            s.AltDE = 0x1357;
            s.AltHL = 0x2468;
            s.IX = 0xABCD;
            s.IY = 0x5C3A;
            s.SP = 0xFF40;
            s.PC = 0x8765;
            s.I = 0x3F;
            s.R = 0xA5;
            s.IFF1 = true;
            s.IFF2 = true;
            s.InterruptMode = 2;
            s.Border = 3;
        }

        private static void Pattern(byte[] bank, int number)
        {
            for (int i = 0; i < bank.Length; i++) bank[i] = (byte)((i * 7) + (i >> 8) + (number * 31));
            // Some long runs and ED bytes, so that the packing of the .z80 has work to do.
            for (int i = 0x1000; i < 0x1400; i++) bank[i] = (byte)number;
            bank[0x2000] = 0xED; bank[0x2001] = 0xED; bank[0x2002] = 0xED; bank[0x2004] = 0xED;
        }

        private static void AssertSameProcessor(SpectrumSnapshot a, SpectrumSnapshot b, bool iff2IsIff1)
        {
            Assert.That(b.AF, Is.EqualTo(a.AF), "AF");
            Assert.That(b.BC, Is.EqualTo(a.BC), "BC");
            Assert.That(b.DE, Is.EqualTo(a.DE), "DE");
            Assert.That(b.HL, Is.EqualTo(a.HL), "HL");
            Assert.That(b.AltAF, Is.EqualTo(a.AltAF), "AF'");
            Assert.That(b.AltBC, Is.EqualTo(a.AltBC), "BC'");
            Assert.That(b.AltDE, Is.EqualTo(a.AltDE), "DE'");
            Assert.That(b.AltHL, Is.EqualTo(a.AltHL), "HL'");
            Assert.That(b.IX, Is.EqualTo(a.IX), "IX");
            Assert.That(b.IY, Is.EqualTo(a.IY), "IY");
            Assert.That(b.SP, Is.EqualTo(a.SP), "SP");
            Assert.That(b.PC, Is.EqualTo(a.PC), "PC");
            Assert.That(b.I, Is.EqualTo(a.I), "I");
            Assert.That(b.R, Is.EqualTo(a.R), "R");
            Assert.That(b.IFF1, Is.EqualTo(a.IFF1), "IFF1");
            // A .sna has one flag only, which is read into both flip-flops.
            Assert.That(b.IFF2, Is.EqualTo(iff2IsIff1 ? a.IFF1 : a.IFF2), "IFF2");
            Assert.That(b.InterruptMode, Is.EqualTo(a.InterruptMode), "IM");
        }

        private static void AssertSameMemory(SpectrumSnapshot a, SpectrumSnapshot b)
        {
            for (int bank = 0; bank < SpectrumSnapshot.BankCount; bank++)
            {
                Assert.That(b.HasBank(bank), Is.EqualTo(a.HasBank(bank)), "bank " + bank + " is there");
                if (a.HasBank(bank)) Assert.That(b.Bank(bank), Is.EqualTo(a.Bank(bank)), "bank " + bank);
            }
        }

        private static string TempFile(string extension)
        {
            return Path.Combine(Path.GetTempPath(), "RetroCoreZxSnapshot-" + Guid.NewGuid().ToString("N") + extension);
        }

        private static byte[] Filled(byte value)
        {
            byte[] bank = new byte[0x4000];
            Array.Fill(bank, value);
            return bank;
        }

        private static void Fill(byte[] file, int at, byte value)
        {
            Array.Fill(file, value, at, 0x4000);
        }

        private static void Put(byte[] data, int offset, ushort value)
        {
            data[offset] = (byte)value;
            data[offset + 1] = (byte)(value >> 8);
        }

        private static byte[] Join(byte[] a, byte[] b)
        {
            byte[] all = new byte[a.Length + b.Length];
            a.CopyTo(all, 0);
            b.CopyTo(all, a.Length);
            return all;
        }

        private static byte[] ZLib(byte[] plain)
        {
            using MemoryStream packed = new MemoryStream();
            using (ZLibStream pack = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            {
                pack.Write(plain, 0, plain.Length);
            }
            return packed.ToArray();
        }

        // One block of a zx-state file: four letters, the length in four bytes, the body.
        private static void Block(MemoryStream file, string id, byte[] body)
        {
            for (int i = 0; i < 4; i++) file.WriteByte((byte)id[i]);
            file.WriteByte((byte)body.Length);
            file.WriteByte((byte)(body.Length >> 8));
            file.WriteByte((byte)(body.Length >> 16));
            file.WriteByte((byte)(body.Length >> 24));
            file.Write(body);
        }
    }
}
