//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Chips.WesternDigital.Floppy.FD179X;
using NUnit.Framework;

namespace RetroCore.Chips.WesternDigital.Tests
{
    /// <summary>
    /// End-to-end tests that mount a REAL on-disk floppy image
    /// (<c>TestData/dragon-demo.dsk</c>) rather than a synthetic in-memory array.
    ///
    /// The fixture is a headerless Dragon DOS / JVC image — standard geometry of
    /// 40 tracks × 1 side × 18 sectors × 256-byte sectors (184320 bytes, a
    /// multiple of 256 so the JVC loader sees no header). It is filled with the
    /// 0xE5 "formatted-but-empty" pattern and carries the ASCII signature
    /// <c>"DRAGONDEMO"</c> at the start of track 0 / sector 1.
    ///
    /// These tests prove the full production path: file bytes → block-read
    /// callback → <see cref="FloppyDisk.AutoidentifyConfig"/> format detection →
    /// Type II Read Sector → Data Register drain, both polled and interrupt-driven.
    /// </summary>
    [TestFixture]
    public class WD17XXRealDiskTests
    {
        /// <summary>Resolve the fixture path next to the test assembly (csproj copies TestData/).</summary>
        private static string FixturePath()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "TestData", "dragon-demo.dsk");
            Assert.That(File.Exists(path), Is.True,
                $"Dragon demo disk fixture missing at '{path}'. Check the csproj <None Include=\"TestData\\**\"> copy rule.");
            return path;
        }

        /// <summary>
        /// Load the real <c>.dsk</c> bytes and wire them into the controller using
        /// the same in-memory backend the other tests use — the difference is the
        /// bytes come from an actual image file on disk and the geometry is
        /// auto-detected, not assumed.
        /// </summary>
        private static WD17XXFDC MountDemoDisk(bool writeProtected = true)
        {
            byte[] image = File.ReadAllBytes(FixturePath());
            Assert.That(image.Length, Is.EqualTo(40 * 1 * 18 * 256),
                "Fixture size must match the standard Dragon DOS geometry.");

            WD17XXFDC fdc = new WD17XXFDC(startPort: 0, length: 4, name: "FDC");
            fdc.SetReady(true);
            fdc.Reset();
            // The .dsk extension routes AutoidentifyConfig down the Dragon/JVC path.
            FloppyTestHarness.WireInMemory(fdc, image, "dragon-demo.dsk", writeProtected);
            return fdc;
        }

        [Test]
        public void RealDisk_Mounts_AndAutoDetectsDragonGeometry()
        {
            // InsertMountedFloppy already asserts true inside the harness; getting
            // here means the real image was recognised and its geometry accepted.
            WD17XXFDC fdc = MountDemoDisk();
            Assert.That(fdc, Is.Not.Null);
        }

        [Test]
        public void RealDisk_PolledReadSector_ReturnsSignatureBytes()
        {
            // Polled flow: command → read status → drain Data Register.
            WD17XXFDC fdc = MountDemoDisk();

            fdc.Write(0, 0x08);     // Restore to track 0
            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0x80);     // Read Sector (Type II)

            byte status = fdc.Read(0);
            Assert.That((status & 0x02), Is.EqualTo(0x02), "DRQ status bit must be set after Read Sector.");

            // "DRAGONDEMO" signature at the very start of the sector.
            byte[] expected = System.Text.Encoding.ASCII.GetBytes("DRAGONDEMO");
            for (int i = 0; i < expected.Length; i++)
            {
                byte b = fdc.Read(3);
                Assert.That(b, Is.EqualTo(expected[i]), $"signature byte {i} mismatch");
            }
        }

        [Test]
        public void RealDisk_ReadSector_LastByteIsSectorMarker()
        {
            // Drain the full 256-byte sector and confirm the last byte is the
            // 0xAA marker we planted at offset 255 — proves sector-length handling
            // off the auto-detected 256-byte geometry, not a hard-coded 512.
            WD17XXFDC fdc = MountDemoDisk();

            fdc.Write(0, 0x08);     // Restore
            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0x80);     // Read Sector
            fdc.Read(0);            // status read (clears INTRQ)

            byte last = 0x00;
            for (int i = 0; i < 256; i++) last = fdc.Read(3);

            Assert.That(last, Is.EqualTo((byte)0xAA),
                "The 256th byte of sector 1 must be the planted 0xAA marker.");
        }

        [Test]
        public void RealDisk_InterruptDrivenRead_RaisesIntrqAndDropsDrqAtEot()
        {
            // The same real disk, driven the interrupt way: assert the /INTRQ rise
            // on completion and the /DRQ drop at end-of-transfer.
            WD17XXFDC fdc = MountDemoDisk();
            FloppyTestHarness.IrqRecorder irq = new FloppyTestHarness.IrqRecorder(fdc);

            fdc.Write(0, 0x08);     // Restore
            fdc.Write(2, 0x01);     // Sector register = 1
            fdc.Write(0, 0x80);     // Read Sector

            Assert.That(irq.SawAssert(InterruptType.Interrupt), Is.True,
                "Read Sector on the real disk must raise /INTRQ.");

            fdc.Read(0);            // clear INTRQ
            for (int i = 0; i < 256; i++) fdc.Read(3);   // drain the sector

            Assert.That(irq.LastLevel(InterruptType.DataRequest), Is.False,
                "/DRQ must be deasserted after the final byte of the real sector is read.");
        }

        [Test]
        public void RealDisk_WriteThenReadBack_RoundTripsThroughBlockCallback()
        {
            // Interrupt-driven WRITE round-trip on the real image: write a sector,
            // then read it back and confirm the bytes landed via the block-write
            // callback. Uses sector 2 so it does not clobber the signature.
            WD17XXFDC fdc = MountDemoDisk(writeProtected: false);

            fdc.Write(0, 0x08);     // Restore
            fdc.Write(2, 0x02);     // Sector register = 2
            fdc.Write(0, 0xA0);     // Write Sector (Type II)

            // Feed a full 256-byte sector of an incrementing pattern.
            for (int i = 0; i < 256; i++) fdc.Write(3, (byte)(i & 0xFF));

            // Now read sector 2 back.
            fdc.Write(2, 0x02);     // Sector register = 2
            fdc.Write(0, 0x80);     // Read Sector
            fdc.Read(0);            // status / clear INTRQ

            for (int i = 0; i < 256; i++)
            {
                byte b = fdc.Read(3);
                Assert.That(b, Is.EqualTo((byte)(i & 0xFF)), $"round-trip byte {i} mismatch");
            }
        }
    }
}
