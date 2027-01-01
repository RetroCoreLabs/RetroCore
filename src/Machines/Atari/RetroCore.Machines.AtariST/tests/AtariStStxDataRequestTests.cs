//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Buffers.Binary;
using System.IO;
using NUnit.Framework;

namespace RetroCore.Machines.AtariST.Tests
{
    /// <summary>
    /// A copy-protected disk (a <c>.stx</c> file) has a disk controller of its own in the machine. Its data
    /// request line reaches bit 2 of the DMA chip's status, as the line of the WD1772 does.
    /// </summary>
    /// <remarks>
    /// The disk is made here: the file header, and one track (track 0, side 0) with sector 1 of 512 bytes.
    /// Status of the DMA chip ($FF8606 read; Concise Atari ST 68000 Programmer's Reference Guide, page B.3):
    /// bit 0 is 1 without an error, bit 1 is 1 while sectors are still to be moved, bit 2 is 1 while the
    /// controller asks for a byte.
    /// </remarks>
    [TestFixture]
    public sealed class AtariStStxDataRequestTests
    {
        private const uint Buffer = 0x20000;

        private string _folder = string.Empty;
        private AtariSTMachine? _machine;

        [SetUp]
        public void SetUp()
        {
            _folder = Path.Combine(Path.GetTempPath(), "AtariStStx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        /// <summary>The disk comes out first: Windows does not delete a file that is still in a drive.</summary>
        [TearDown]
        public void TearDown()
        {
            if (_machine != null)
            {
                _machine.Unmount("floppy0", 0);
                _machine = null;
            }
            Directory.Delete(_folder, recursive: true);
        }

        /// <summary>
        /// A sector read the way TOS does it is in the RAM, and afterwards the controller asks for nothing.
        /// </summary>
        [Test]
        public void ASectorReadThroughTheDmaChip_IsInTheRam_AndTheLineIsInactiveAfterwards()
        {
            AtariSTMachine machine = MachineWithTheDisk();

            DmaWord(machine, 0xFF8606, 0x190); // the direction bit goes over and back: the FIFO is empty
            DmaWord(machine, 0xFF8606, 0x090);
            DmaWord(machine, 0xFF8604, 1);     // one sector
            DmaWord(machine, 0xFF8606, 0x084);
            DmaWord(machine, 0xFF8604, 1);     // sector 1
            DmaWord(machine, 0xFF8606, 0x080);
            DmaWord(machine, 0xFF8604, 0x80);  // Read Sector

            Assert.That(Get(machine, Buffer), Is.EqualTo((byte)0xA0), "first byte of the sector");
            Assert.That(Get(machine, Buffer + 511), Is.EqualTo((byte)0x5A), "last byte of the sector");
            Assert.That(machine.DMA.ReadStatus() & 0x07, Is.EqualTo(0x01), "the sector is moved and the controller asks no more");
        }

        /// <summary>
        /// With the DMA chip set to move bytes towards the disk and no sector to move, it takes no byte of a
        /// read: the controller goes on asking, bit 2 shows it, and Force Interrupt takes the line away.
        /// </summary>
        [Test]
        public void ARequestTheDmaChipDoesNotServe_IsShownInBit2_UntilTheCommandIsEnded()
        {
            AtariSTMachine machine = MachineWithTheDisk();

            DmaWord(machine, 0xFF8606, 0x090);
            DmaWord(machine, 0xFF8606, 0x190); // towards the disk
            DmaWord(machine, 0xFF8604, 0);     // no sector to move
            DmaWord(machine, 0xFF8606, 0x184);
            DmaWord(machine, 0xFF8604, 1);     // sector 1
            DmaWord(machine, 0xFF8606, 0x180);
            Assert.That(machine.DMA.ReadStatus() & 0x07, Is.EqualTo(0x01), "nothing asked for yet");
            DmaWord(machine, 0xFF8604, 0x80);  // Read Sector

            Assert.That(machine.DMA.ReadStatus() & 0x07, Is.EqualTo(0x05), "the controller asks for a byte");

            DmaWord(machine, 0xFF8604, 0xD0);  // Force Interrupt

            Assert.That(machine.DMA.ReadStatus() & 0x07, Is.EqualTo(0x01), "the command is ended");
        }

        // The machine with the disk in drive A, drive A and side 0 chosen at the sound chip, and the DMA
        // chip pointed at the buffer.
        private AtariSTMachine MachineWithTheDisk()
        {
            string path = Path.Combine(_folder, "disk.stx");
            File.WriteAllBytes(path, OneSectorDisk());
            AtariSTMachine machine = new AtariSTMachine();
            _machine = machine;
            Assert.That(machine.MountFile("floppy0", 0, path, readOnly: true), Is.True);

            // Port A of the sound chip: drive A (bit 1 low), side 0 (bit 0 high).
            Put(machine, 0xFF8800, 7);
            Put(machine, 0xFF8802, 0xC0);
            Put(machine, 0xFF8800, 14);
            Put(machine, 0xFF8802, 0x05);

            Put(machine, 0xFF860D, unchecked((byte)Buffer));
            Put(machine, 0xFF860B, unchecked((byte)(Buffer >> 8)));
            Put(machine, 0xFF8609, unchecked((byte)(Buffer >> 16)));
            return machine;
        }

        // Past the processor's address translation, as the DMA chip itself reads the RAM.
        private static void Put(AtariSTMachine machine, uint address, byte value)
            => ((SystemBus.SystemBus)machine.Bus).WritePhysical(address, (int)AtariSTSpace.Physical, value);

        private static byte Get(AtariSTMachine machine, uint address)
            => ((SystemBus.SystemBus)machine.Bus).ReadPhysical(address, (int)AtariSTSpace.Physical);

        private static void DmaWord(AtariSTMachine machine, uint address, int value)
        {
            Put(machine, address, (byte)(value >> 8));
            Put(machine, address + 1, (byte)value);
        }

        // The file: 16 bytes of header ("RSY", version 3, one track), then the track: 16 bytes of track
        // header, one sector description of 16 bytes, and the 512 bytes of the sector.
        private static byte[] OneSectorDisk()
        {
            const int sectorBytes = 512;
            const int descriptionAt = 16;
            const int dataAt = descriptionAt + 16;
            byte[] track = new byte[dataAt + sectorBytes];
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(0), (uint)track.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(4), 0);        // no bytes that read differently each time
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(8), 1);        // one sector
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(10), 0x0001);  // the sectors are described
            BinaryPrimitives.WriteUInt16LittleEndian(track.AsSpan(12), 6250);    // bytes in the track
            track[14] = 0x00;                                                    // track 0, side 0
            track[15] = 0xCC;

            BinaryPrimitives.WriteUInt32LittleEndian(track.AsSpan(descriptionAt), 0); // where its bytes are
            track[descriptionAt + 8] = 0;   // track number in the address field
            track[descriptionAt + 9] = 0;   // side
            track[descriptionAt + 10] = 1;  // sector number
            track[descriptionAt + 11] = 2;  // 512 bytes
            track[descriptionAt + 14] = 0;  // read without an error

            track[dataAt] = 0xA0;
            track[dataAt + sectorBytes - 1] = 0x5A;

            byte[] file = new byte[16 + track.Length];
            file[0] = (byte)'R';
            file[1] = (byte)'S';
            file[2] = (byte)'Y';
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), 3);
            file[10] = 1;
            Array.Copy(track, 0, file, 16, track.Length);
            return file;
        }
    }
}
