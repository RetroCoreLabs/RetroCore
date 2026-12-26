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

namespace RetroCore.Machines.BBCMicro.Tests
{
    /// <summary>
    /// The <see cref="ICartridgeMachine"/> capability on the BBC Micro: a sideways ROM
    /// (.rom) is inserted into a spare paged socket, reported, and ejected. No OS ROMs
    /// are required — these exercise the slot mechanics directly.
    /// </summary>
    [TestFixture]
    public class BbcCartridgeTests
    {
        /// <summary>Write a throwaway .rom file of the given size with a marker byte at offset 0.</summary>
        private static string WriteTempRom(int size, byte marker)
        {
            byte[] data = new byte[size];
            if (size > 0) data[0] = marker;
            string path = Path.Combine(Path.GetTempPath(), "bbc-cart-" + Guid.NewGuid().ToString("N") + ".rom");
            File.WriteAllBytes(path, data);
            return path;
        }

        /// <summary>Find the highest occupied sideways socket whose first byte equals <paramref name="marker"/>, or -1.</summary>
        private static int FindMarkerSlot(BBCMicroMachine m, byte marker)
        {
            for (int slot = SidewaysRomBank.SlotCount - 1; slot >= 0; slot--)
            {
                if (!m.SidewaysRom.IsSlotOccupied(slot)) continue;
                m.SidewaysRom.SetActiveBank(slot);
                if (m.SidewaysRom.ReadByte(SidewaysRomBank.WindowStart) == marker)
                    return slot;
            }
            return -1;
        }

        [Test]
        public void FreshMachine_EmptySlot_NoBuiltIns_OffersRom()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ICartridgeMachine cart = m;

            Assert.That(cart.CurrentCartridge, Is.Null, "slot should start empty");
            Assert.That(cart.BuiltInCartridges.Count, Is.EqualTo(0), "the BBC bundles no built-in cartridges");
            Assert.That(cart.CartridgeFileExtensions, Does.Contain(".rom"));
            Assert.That(cart.InsertBuiltInCartridge("anything"), Is.False, "there are no built-ins to insert");
            Assert.That(cart.EjectCartridge(), Is.False, "ejecting an empty slot returns false");
        }

        [Test]
        public void InsertRomFromFile_LoadsIntoSidewaysSocket_ThenEject()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ICartridgeMachine cart = m;
            const byte Marker = 0xA5;
            string path = WriteTempRom(SidewaysRomBank.BankSize, Marker);
            try
            {
                Assert.That(cart.InsertCartridgeFromFile(path), Is.True, "insert should succeed");

                CartridgeInfo? info = cart.CurrentCartridge;
                Assert.That(info, Is.Not.Null, "no cartridge reported after insert");
                Assert.That(info!.IsBuiltIn, Is.False, "a file cartridge is not a built-in");
                Assert.That(info.Name, Is.EqualTo(Path.GetFileName(path)));
                Assert.That(FindMarkerSlot(m, Marker), Is.GreaterThanOrEqualTo(0),
                    "the cartridge bytes must be readable through a sideways socket");

                Assert.That(cart.EjectCartridge(), Is.True, "eject should succeed");
                Assert.That(cart.CurrentCartridge, Is.Null, "slot must be empty after eject");
                Assert.That(FindMarkerSlot(m, Marker), Is.LessThan(0), "the socket must be cleared after eject");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void Insert8KbRom_IsMirroredIntoBothHalvesOfTheWindow()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ICartridgeMachine cart = m;
            const byte Marker = 0x5A;
            string path = WriteTempRom(SidewaysRomBank.BankSize / 2, Marker);
            try
            {
                Assert.That(cart.InsertCartridgeFromFile(path), Is.True);

                int slot = FindMarkerSlot(m, Marker);
                Assert.That(slot, Is.GreaterThanOrEqualTo(0));
                m.SidewaysRom.SetActiveBank(slot);
                Assert.That(m.SidewaysRom.ReadByte(0x8000), Is.EqualTo(Marker), "lower half holds the 8 KB image");
                Assert.That(m.SidewaysRom.ReadByte(0xA000), Is.EqualTo(Marker), "upper half mirrors it");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void InsertWrongSizeRom_IsRejected()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ICartridgeMachine cart = m;
            string path = WriteTempRom(1234, 0x11);   // neither 8 KB nor 16 KB
            try
            {
                Assert.That(cart.InsertCartridgeFromFile(path), Is.False);
                Assert.That(cart.CurrentCartridge, Is.Null);
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void InsertMissingFile_ReturnsFalse()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ICartridgeMachine cart = m;
            Assert.That(cart.InsertCartridgeFromFile(Path.Combine(Path.GetTempPath(), "does-not-exist.rom")), Is.False);
            Assert.That(cart.CurrentCartridge, Is.Null);
        }

        /// <summary>
        /// Build a minimal but VALID 16 KB BBC sideways service ROM: the header carries a
        /// service entry (an immediate RTS — it claims nothing), the service ROM-type
        /// byte <c>&amp;82</c>, a title, and a <c>(C)</c> copyright string the MOS scan
        /// validates. A ROM with this header is recognised by the OS paged-ROM scan.
        /// </summary>
        private static byte[] BuildServiceRom()
        {
            byte[] rom = new byte[SidewaysRomBank.BankSize];
            // &8000-&8002 language entry (unused for a service-only ROM).
            // &8003 service entry: RTS so a service call returns without claiming.
            rom[3] = 0x60;                 // RTS
            rom[6] = 0x82;                 // ROM type: service entry present + 6502
            rom[7] = 0x10;                 // copyright offset (relative to &8000)
            rom[8] = 0x01;                 // binary version
            // &8009 title string "CART"\0
            rom[9] = (byte)'C'; rom[10] = (byte)'A'; rom[11] = (byte)'R'; rom[12] = (byte)'T'; rom[13] = 0x00;
            // Copyright block at offset &10: &00 "(C)1985" \0 — the MOS validates the
            // &00 followed by "(C)" here to accept the ROM.
            rom[0x10] = 0x00;
            rom[0x11] = (byte)'('; rom[0x12] = (byte)'C'; rom[0x13] = (byte)')';
            rom[0x14] = (byte)'1'; rom[0x15] = (byte)'9'; rom[0x16] = (byte)'8'; rom[0x17] = (byte)'5';
            rom[0x18] = 0x00;
            return rom;
        }

        /// <summary>
        /// End-to-end: an inserted sideways service ROM must be DETECTED by the real OS
        /// paged-ROM scan — the MOS records its type byte in the ROM-type table at
        /// <c>&amp;02A1 + slot</c>. Needs the real OS ROM; auto-skips otherwise.
        /// </summary>
        [Test]
        [Timeout(60_000)]
        public void RealRom_InsertServiceRom_IsDetectedByOsRomScan()
        {
            BBCMicroMachine m = new BBCMicroMachine("b");
            if (m.HasMissingRequiredRoms)
            {
                Assert.Ignore("BBC OS ROM not present — drop the real ROMs in to run the cartridge-detection gate.");
                return;
            }

            // The cartridge goes into the highest free socket; predict it so we know
            // which ROM-type-table entry to check after the scan.
            int expectedSlot = -1;
            for (int s = SidewaysRomBank.SlotCount - 1; s >= 0; s--)
            {
                if (!m.SidewaysRom.IsSlotOccupied(s)) { expectedSlot = s; break; }
            }
            Assert.That(expectedSlot, Is.GreaterThanOrEqualTo(0), "expected a free sideways socket");

            string path = Path.Combine(Path.GetTempPath(), "bbc-svc-" + Guid.NewGuid().ToString("N") + ".rom");
            File.WriteAllBytes(path, BuildServiceRom());
            try
            {
                ICartridgeMachine cart = m;
                Assert.That(cart.InsertCartridgeFromFile(path), Is.True, "insert should succeed");

                // InsertCartridgeFromFile cold-reboots; run the OS far enough to scan ROMs.
                for (int frame = 0; frame < 60; frame++)
                    m.Run(40_000);

                byte romType = m.Bus.ReadMemory((uint)(0x02A1 + expectedSlot));
                Assert.That(romType, Is.EqualTo(0x82),
                    "the OS ROM scan must record the inserted service ROM's type at &02A1+slot");
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// The header reader takes the fields the Advanced User Guide lists: type, version,
        /// title and the copyright message after the zero byte and "(C)" marker.
        /// </summary>
        [Test]
        public void Header_ReadsTheGuideFields()
        {
            SidewaysRomHeader? header = SidewaysRomHeader.Read(BuildServiceRom());

            Assert.That(header, Is.Not.Null);
            Assert.That(header!.Type, Is.EqualTo(0x82));
            Assert.That(header.HasServiceEntry, Is.True, "bit 7 of &82");
            Assert.That(header.HasLanguageEntry, Is.False, "bit 6 of &82");
            Assert.That(header.HasTubeRelocation, Is.False, "bit 5 of &82");
            Assert.That(header.Version, Is.EqualTo(1));
            Assert.That(header.Title, Is.EqualTo("CART"));
            Assert.That(header.VersionText, Is.Empty, "the title's zero sits right before the copyright marker");
            Assert.That(header.HasCopyrightMarker, Is.True);
            Assert.That(header.Copyright, Is.EqualTo("(C)1985"));
        }

        /// <summary>
        /// An optional version string between the title and the copyright marker is read.
        /// </summary>
        [Test]
        public void Header_ReadsTheOptionalVersionString()
        {
            // Keep "CART" and its zero at 9..13, put "1.2" at 14..16, and move the copyright block
            // so its leading zero (offset &11) also ends the version string, as the guide lays out.
            byte[] rom = BuildServiceRom();
            Array.Clear(rom, 0x10, 9);
            rom[14] = (byte)'1'; rom[15] = (byte)'.'; rom[16] = (byte)'2';
            rom[7] = 0x11;
            byte[] copyright = { 0x00, (byte)'(', (byte)'C', (byte)')', (byte)'X', 0x00 };
            Array.Copy(copyright, 0, rom, 0x11, copyright.Length);

            SidewaysRomHeader? header = SidewaysRomHeader.Read(rom);

            Assert.That(header, Is.Not.Null);
            Assert.That(header!.VersionText, Is.EqualTo("1.2"));
            Assert.That(header.Copyright, Is.EqualTo("(C)X"));
        }

        /// <summary>
        /// A ROM without the "(C)" marker is flagged, since the OS ignores such a ROM.
        /// </summary>
        [Test]
        public void Header_FlagsAMissingCopyrightMarker()
        {
            byte[] rom = BuildServiceRom();
            rom[0x12] = (byte)'X';   // break "(C)"

            SidewaysRomHeader? header = SidewaysRomHeader.Read(rom);

            Assert.That(header, Is.Not.Null);
            Assert.That(header!.HasCopyrightMarker, Is.False);
            Assert.That(header.Copyright, Is.Empty);
            Assert.That(SidewaysRomHeader.Read(new byte[4]), Is.Null, "too short to hold a header");
        }

        /// <summary>
        /// The inserted cartridge reports its socket, size and header to the host.
        /// </summary>
        [Test]
        public void InsertedRom_ReportsSocketSizeAndHeader()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ICartridgeMachine cart = m;
            string path = Path.Combine(Path.GetTempPath(), "bbc-svc-" + Guid.NewGuid().ToString("N") + ".rom");
            File.WriteAllBytes(path, BuildServiceRom());
            try
            {
                Assert.That(cart.InsertCartridgeFromFile(path), Is.True);
                CartridgeInfo? info = cart.CurrentCartridge;
                Assert.That(info, Is.Not.Null);

                Assert.That(info!.GetDetail("Socket"), Is.Not.Null);
                Assert.That(info!.GetDetail("Size"), Is.EqualTo("16 KB"));
                Assert.That(info!.GetDetail("Title"), Is.EqualTo("CART"));
                Assert.That(info!.GetDetail("Version"), Is.EqualTo("binary 1"));
                Assert.That(info!.GetDetail("Copyright"), Is.EqualTo("(C)1985"));
                Assert.That(info!.GetDetail("ROM type"), Is.EqualTo("&82: service entry yes, language no, second processor relocation no"));
            }
            finally
            {
                File.Delete(path);
            }
        }

        /// <summary>
        /// An 8 KB file says it was mirrored, so the size is not mistaken for the socket size.
        /// </summary>
        [Test]
        public void Inserted8KbRom_ReportsTheMirroring()
        {
            BBCMicroMachine m = new BBCMicroMachine();
            ICartridgeMachine cart = m;
            string path = WriteTempRom(SidewaysRomBank.BankSize / 2, 0x33);
            try
            {
                Assert.That(cart.InsertCartridgeFromFile(path), Is.True);
                Assert.That(cart.CurrentCartridge!.GetDetail("Size"), Is.EqualTo("8 KB (mirrored to fill the 16 KB socket)"));
                Assert.That(cart.CurrentCartridge!.GetDetail("Copyright"), Is.EqualTo("missing, so the operating system will ignore this ROM"));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
