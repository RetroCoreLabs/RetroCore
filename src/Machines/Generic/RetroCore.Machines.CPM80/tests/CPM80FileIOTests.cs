//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.Machines.CPM80.Tests
{
    /// <summary>
    /// Tests for the BDOS file-I/O functions — F_OPEN (15), F_CLOSE (16),
    /// F_DELETE (19), F_READ (20), F_WRITE (21), F_MAKE (22), plus the
    /// ancillary DRV_SET (14), DRV_GET (25), and F_DMAOFF (26). These unlock
    /// programs that read an input file and write an output file — roughly
    /// the capability-set of ASM, LOAD, PIP, STAT.
    /// </summary>
    [TestFixture]
    public class CPM80FileIOTests
    {
        [Test]
        public void DefaultFileSystem_IsInMemory_AndEmpty()
        {
            CPM80Machine m = new CPM80Machine();
            Assert.That(m.FileSystem, Is.InstanceOf<InMemoryCpmFileSystem>());
            Assert.That(((InMemoryCpmFileSystem)m.FileSystem).Count, Is.EqualTo(0));
        }

        [Test]
        public void Reset_ResetsDmaAddress_And_DefaultDrive()
        {
            CPM80Machine m = new CPM80Machine();
            m.DmaAddress = 0x4000;
            m.DefaultDrive = 3;
            m.Reset();
            Assert.That(m.DmaAddress, Is.EqualTo((ushort)CPM80Machine.DefaultDmaAddress));
            Assert.That(m.DefaultDrive, Is.EqualTo((byte)0));
        }

        [Test]
        public void Bdos_Function14_DrvSet_And_Function25_DrvGet()
        {
            // MVI C,14 ; MVI E,2 ; CALL 5 ; MVI C,25 ; CALL 5 ; MOV B,A ; MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x0E, 0x0E,              // MVI C, 14
                0x1E, 0x02,              // MVI E, 2 (drive C:)
                0xCD, 0x05, 0x00,
                0x0E, 0x19,              // MVI C, 25 (DRV_GET)
                0xCD, 0x05, 0x00,
                0x47,                    // MOV B, A
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            m.Run(maxInstructions: 200);
            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)2));
            Assert.That(m.DefaultDrive, Is.EqualTo((byte)2));
        }

        [Test]
        public void Bdos_Function26_DmaOff_SetsDmaAddress()
        {
            // MVI C,26 ; LXI D,0x1234 ; CALL 5 ; MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x0E, 0x1A,              // MVI C, 26
                0x11, 0x34, 0x12,        // LXI D, 0x1234
                0xCD, 0x05, 0x00,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            m.Run(maxInstructions: 100);
            Assert.That(m.DmaAddress, Is.EqualTo((ushort)0x1234));
        }

        [Test]
        public void Bdos_Function15_Open_ExistingFile_Returns0()
        {
            // Set up: filesystem has TEST.DAT. Program opens it via FCB at 0x200.
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.SeedFile("TEST.DAT", new byte[] { 0x01, 0x02, 0x03 });

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            // Put filename in FCB at 0x200: drive=0, name="TEST    ", ext="DAT"
            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.Drive = 0;
            fcb.SetFilename("TEST.DAT");

            // Program: LXI D,0x200 ; MVI C,15 ; CALL 5 ; MOV B,A ; MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,        // LXI D, 0x0200
                0x0E, 0x0F,              // MVI C, 15
                0xCD, 0x05, 0x00,
                0x47,                    // MOV B, A
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00), "F_OPEN success returns A=0 in B.");
        }

        [Test]
        public void Bdos_Function15_Open_MissingFile_Returns0xFF()
        {
            CPM80Machine m = new CPM80Machine();
            m.Reset();

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("NOPE.TXT");

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x0F,
                0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 100);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Bdos_Function20_Read_ReturnsOneRecordOfFile()
        {
            // File: 200 bytes of 0xAA followed by 56 bytes of 0xBB — 2 records total.
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            byte[] data = new byte[256];
            for (int i = 0; i < 128; i++) data[i] = 0xAA;
            for (int i = 128; i < 256; i++) data[i] = 0xBB;
            fs.SeedFile("DATA.BIN", data);

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("DATA.BIN");

            // Open, then Read into default DMA buffer at 0x0080.
            //   LXI D, FCB
            //   MVI C, 15 ; CALL 5    (open)
            //   LXI D, FCB
            //   MVI C, 20 ; CALL 5    (read)
            //   MOV B, A              (save read result)
            //   MVI C, 0 ; CALL 5
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x0F, 0xCD, 0x05, 0x00,
                0x11, 0x00, 0x02,
                0x0E, 0x14, 0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 400);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00), "F_READ OK.");
            // First 128 bytes of DMA buffer should all be 0xAA.
            for (int i = 0; i < 128; i++)
            {
                Assert.That(m.Ram.Memory[CPM80Machine.DefaultDmaAddress + i], Is.EqualTo((byte)0xAA),
                    $"DMA[{i}] should hold the first record of data.bin (0xAA).");
            }
            // FCB advanced to next record.
            Assert.That(fcb.CurrentRecord, Is.EqualTo((byte)1));
        }

        [Test]
        public void Bdos_Function20_Read_PastEOF_ReturnsOne()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.SeedFile("TINY.BIN", new byte[] { 1, 2, 3 }); // single short record

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("TINY.BIN");

            byte[] com = new byte[]
            {
                // Open
                0x11, 0x00, 0x02,
                0x0E, 0x0F, 0xCD, 0x05, 0x00,
                // Read 1st record (ok)
                0x11, 0x00, 0x02,
                0x0E, 0x14, 0xCD, 0x05, 0x00,
                // Read 2nd record (EOF)
                0x11, 0x00, 0x02,
                0x0E, 0x14, 0xCD, 0x05, 0x00,
                0x47,                    // MOV B, A (EOF result)
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 400);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x01), "Second F_READ hits EOF — A=1.");
        }

        [Test]
        public void Bdos_Function20_Read_PadsShortLastRecord_WithCtrlZ()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            // 3-byte file — one short record.
            fs.SeedFile("TINY.BIN", new byte[] { 0x41, 0x42, 0x43 }); // "ABC"

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("TINY.BIN");

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x0F, 0xCD, 0x05, 0x00,
                0x11, 0x00, 0x02,
                0x0E, 0x14, 0xCD, 0x05, 0x00,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 400);

            ushort dma = CPM80Machine.DefaultDmaAddress;
            Assert.That(m.Ram.Memory[dma + 0], Is.EqualTo((byte)0x41));
            Assert.That(m.Ram.Memory[dma + 1], Is.EqualTo((byte)0x42));
            Assert.That(m.Ram.Memory[dma + 2], Is.EqualTo((byte)0x43));
            Assert.That(m.Ram.Memory[dma + 3], Is.EqualTo((byte)0x1A),
                "Bytes past the end of a short record are filled with 0x1A (Ctrl-Z).");
            Assert.That(m.Ram.Memory[dma + 127], Is.EqualTo((byte)0x1A));
        }

        [Test]
        public void Bdos_Function22_Make_And_Function21_Write_CreatesFileInFilesystem()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            // FCB at 0x200 naming OUT.TXT. Fill DMA at 0x80 with "HELLO" + zeros.
            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("OUT.TXT");
            byte[] msg = new byte[] { (byte)'H', (byte)'E', (byte)'L', (byte)'L', (byte)'O' };
            System.Array.Copy(msg, 0, m.Ram.Memory, CPM80Machine.DefaultDmaAddress, msg.Length);

            // Program:
            //   LXI D, FCB ; MVI C,22 ; CALL 5   (make)
            //   LXI D, FCB ; MVI C,21 ; CALL 5   (write)
            //   LXI D, FCB ; MVI C,16 ; CALL 5   (close)
            //   MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x16, 0xCD, 0x05, 0x00,
                0x11, 0x00, 0x02,
                0x0E, 0x15, 0xCD, 0x05, 0x00,
                0x11, 0x00, 0x02,
                0x0E, 0x10, 0xCD, 0x05, 0x00,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 400);

            Assert.That(fs.Exists("OUT.TXT"), Is.True);
            byte[] content = fs.GetFileContents("OUT.TXT");
            Assert.That(content.Length, Is.EqualTo(128), "Write produces exactly one 128-byte record.");
            Assert.That(content[0], Is.EqualTo((byte)'H'));
            Assert.That(content[4], Is.EqualTo((byte)'O'));
        }

        [Test]
        public void Bdos_Function21_Write_BeforeMake_ReturnsError()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("NEW.TXT");

            // Write without Make — should fail.
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x15,              // MVI C, 21 (F_WRITE)
                0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0xFF));
            Assert.That(fs.Exists("NEW.TXT"), Is.False);
        }

        [Test]
        public void Bdos_Function19_Delete_RemovesFile()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.SeedFile("TOGONE.TXT", new byte[] { 0x01 });
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("TOGONE.TXT");

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x13,              // MVI C, 19 (F_DELETE)
                0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00));
            Assert.That(fs.Exists("TOGONE.TXT"), Is.False);
        }

        [Test]
        public void Fcb_Filename_EncodeDecode_RoundTrip()
        {
            byte[] mem = new byte[0x10000];
            CpmFcb fcb = new CpmFcb(mem, 0x100);
            fcb.SetFilename("pip.com");
            Assert.That(fcb.GetFilename(), Is.EqualTo("PIP.COM"), "Names normalise to uppercase.");

            fcb.SetFilename("NOEXT");
            Assert.That(fcb.GetFilename(), Is.EqualTo("NOEXT"), "No dot when extension is empty.");

            fcb.SetFilename("FILENAME.EXT");
            Assert.That(fcb.GetFilename(), Is.EqualTo("FILENAME.EXT"));
        }
    }
}
