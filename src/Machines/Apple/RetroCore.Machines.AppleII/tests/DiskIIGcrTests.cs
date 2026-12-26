//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.AppleII.Tests
{
    /// <summary>
    /// Round-trip correctness tests for the Disk II 5.25" GCR codec. These prove
    /// the 4-and-4 and 6-and-2 math (encode → decode → original) independent of
    /// any disk booting.
    /// </summary>
    [TestFixture]
    public class DiskIIGcrTests
    {
        [Test]
        public void Encode44_RoundTrips_AllBytes()
        {
            for (int b = 0; b < 256; b++)
            {
                DiskIIGcr.Encode44((byte)b, out byte hi, out byte lo);
                Assert.That(DiskIIGcr.Decode44(hi, lo), Is.EqualTo((byte)b), $"4-and-4 round trip failed for {b}");
            }
        }

        [Test]
        public void EncodeSector_RoundTrips()
        {
            byte[] sector = new byte[256];
            for (int i = 0; i < 256; i++) sector[i] = (byte)(i * 7 + 3);

            byte[] field = new byte[343];
            DiskIIGcr.EncodeSector(sector, field);

            byte[] outp = new byte[256];
            Assert.That(DiskIIGcr.TryDecodeSector(field, outp), Is.True);
            Assert.That(outp, Is.EqualTo(sector));
        }

        [Test]
        public void EncodeSector_AllZero_And_AllFF_RoundTrip()
        {
            foreach (byte fill in new byte[] { 0x00, 0xFF, 0xA5 })
            {
                byte[] sector = new byte[256];
                for (int i = 0; i < 256; i++) sector[i] = fill;
                byte[] field = new byte[343];
                DiskIIGcr.EncodeSector(sector, field);
                byte[] outp = new byte[256];
                Assert.That(DiskIIGcr.TryDecodeSector(field, outp), Is.True);
                Assert.That(outp, Is.EqualTo(sector), $"fill {fill:X2}");
            }
        }

        [Test]
        public void DecodeSector_CorruptChecksum_Fails()
        {
            byte[] sector = new byte[256];
            for (int i = 0; i < 256; i++) sector[i] = (byte)i;
            byte[] field = new byte[343];
            DiskIIGcr.EncodeSector(sector, field);

            field[342] ^= 0xFF;   // wreck the checksum nibble (still maybe-legal GCR or not)
            byte[] outp = new byte[256];
            Assert.That(DiskIIGcr.TryDecodeSector(field, outp), Is.False);
        }

        [Test]
        public void DecodeSector_IllegalNibble_Fails()
        {
            byte[] sector = new byte[256];
            byte[] field = new byte[343];
            DiskIIGcr.EncodeSector(sector, field);
            field[10] = 0x00;     // $00 is not a legal GCR byte
            byte[] outp = new byte[256];
            Assert.That(DiskIIGcr.TryDecodeSector(field, outp), Is.False);
        }

        [Test]
        public void EncodeTrack_Has16AddressAndDataFields_AndDecodesBack()
        {
            // Build a track where each logical sector is filled with its own number.
            byte[] track = new byte[DiskIIGcr.TrackImageSize];
            for (int s = 0; s < 16; s++)
                for (int i = 0; i < 256; i++)
                    track[s * 256 + i] = (byte)s;

            byte[] gcr = DiskIIGcr.EncodeTrack(track, track: 0, volume: 254, DiskIIGcr.Dos33Interleave);

            // Count the address ($D5 AA 96) and data ($D5 AA AD) prologues.
            int addr = 0, data = 0;
            for (int i = 0; i + 2 < gcr.Length; i++)
            {
                if (gcr[i] == 0xD5 && gcr[i + 1] == 0xAA)
                {
                    if (gcr[i + 2] == 0x96) addr++;
                    else if (gcr[i + 2] == 0xAD) data++;
                }
            }
            Assert.That(addr, Is.EqualTo(16));
            Assert.That(data, Is.EqualTo(16));

            // Decode the first physical sector's data field; it must equal the
            // logical sector the DOS 3.3 interleave maps physical 0 → (logical 0).
            int p = 0;
            // skip to first $D5 AA AD
            while (!(gcr[p] == 0xD5 && gcr[p + 1] == 0xAA && gcr[p + 2] == 0xAD)) p++;
            p += 3;
            byte[] outp = new byte[256];
            Assert.That(DiskIIGcr.TryDecodeSector(new System.ReadOnlySpan<byte>(gcr, p, 343), outp), Is.True);
            // physical 0 → logical Dos33Interleave[0] = 0, which was filled with 0.
            Assert.That(outp[0], Is.EqualTo((byte)0));
            Assert.That(outp[255], Is.EqualTo((byte)0));
        }
    }
}
