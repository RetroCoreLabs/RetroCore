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
    /// Tests for the stage-3 BDOS functions — F_USERNUM (32), F_READRAND (33),
    /// F_WRITERAND (34), F_RENAME (23). These unlock database-style programs
    /// (MBASIC with RANDOM files, Turbo Pascal) that jump around large files
    /// rather than streaming them sequentially, plus user-area and rename
    /// capability.
    /// </summary>
    [TestFixture]
    public class CPM80RandomAccessTests
    {
        [Test]
        public void Bdos_Function32_UserNum_GetAndSet()
        {
            // MVI C,32 ; MVI E,5 ; CALL 5       (set user 5)
            // MVI C,32 ; MVI E,0xFF ; CALL 5   (read — returns in A)
            // MOV B,A
            // MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x0E, 0x20,              // MVI C, 32
                0x1E, 0x05,              // MVI E, 5
                0xCD, 0x05, 0x00,
                0x0E, 0x20,
                0x1E, 0xFF,              // MVI E, 0xFF (read)
                0xCD, 0x05, 0x00,
                0x47,                    // MOV B, A
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            m.Run(maxInstructions: 200);
            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)5));
            Assert.That(m.CurrentUser, Is.EqualTo((byte)5));
        }

        [Test]
        public void Bdos_Function33_ReadRand_JumpsToArbitraryRecord()
        {
            // Seed a 3-record file where each record has a distinct signature byte.
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            byte[] data = new byte[128 * 3];
            for (int i = 0; i < 128; i++) data[i] = 0x11;
            for (int i = 128; i < 256; i++) data[i] = 0x22;
            for (int i = 256; i < 384; i++) data[i] = 0x33;
            fs.SeedFile("BIG.DAT", data);

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("BIG.DAT");
            fcb.RandomRecord = 2;  // jump to record 2 (all 0x33)

            // Open then F_READRAND.
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x0F, 0xCD, 0x05, 0x00,  // F_OPEN
                0x11, 0x00, 0x02,
                0x0E, 0x21, 0xCD, 0x05, 0x00,  // F_READRAND
                0x47,                          // MOV B, A
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 400);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00), "F_READRAND returned OK.");
            ushort dma = CPM80Machine.DefaultDmaAddress;
            Assert.That(m.Ram.Memory[dma + 0], Is.EqualTo((byte)0x33));
            Assert.That(m.Ram.Memory[dma + 127], Is.EqualTo((byte)0x33));
        }

        [Test]
        public void Bdos_Function33_ReadRand_PastEOF_ReturnsOne()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.SeedFile("SMALL.DAT", new byte[] { 1, 2, 3 }); // 1 short record

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("SMALL.DAT");
            fcb.RandomRecord = 10; // well past EOF

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x0F, 0xCD, 0x05, 0x00,
                0x11, 0x00, 0x02,
                0x0E, 0x21, 0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 400);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x01), "Read past EOF returns 1.");
        }

        [Test]
        public void Bdos_Function34_WriteRand_WritesToArbitraryRecord()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.SeedFile("BIG.DAT", new byte[128 * 4]);  // 4 empty records

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("BIG.DAT");
            fcb.RandomRecord = 3;  // write record 3 (last one)

            // Fill DMA with 0x77.
            for (int i = 0; i < 128; i++) m.Ram.Memory[CPM80Machine.DefaultDmaAddress + i] = 0x77;

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x0F, 0xCD, 0x05, 0x00,  // Open
                0x11, 0x00, 0x02,
                0x0E, 0x22, 0xCD, 0x05, 0x00,  // F_WRITERAND
                0x47,                          // MOV B, A
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 400);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00), "F_WRITERAND OK.");
            byte[] content = fs.GetFileContents("BIG.DAT");
            Assert.That(content.Length, Is.EqualTo(512));
            // Records 0-2 still zero, record 3 (offset 384) now 0x77.
            Assert.That(content[0], Is.EqualTo((byte)0x00));
            Assert.That(content[384], Is.EqualTo((byte)0x77));
            Assert.That(content[511], Is.EqualTo((byte)0x77));
        }

        [Test]
        public void Bdos_Function34_WriteRand_ExtendsFile()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.Make("NEW.DAT");

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fcb = new CpmFcb(m.Ram.Memory, 0x200);
            fcb.SetFilename("NEW.DAT");
            fcb.RandomRecord = 5;  // way past end of empty file

            for (int i = 0; i < 128; i++) m.Ram.Memory[CPM80Machine.DefaultDmaAddress + i] = 0xCC;

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x22, 0xCD, 0x05, 0x00,  // F_WRITERAND
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00));
            byte[] content = fs.GetFileContents("NEW.DAT");
            Assert.That(content.Length, Is.EqualTo(768), "File extended to hold record 5 (6 records × 128 = 768).");
            Assert.That(content[640], Is.EqualTo((byte)0xCC), "Record 5 at offset 640 holds the written bytes.");
        }

        [Test]
        public void Bdos_Function23_Rename_RenamesExistingFile()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.SeedFile("OLD.TXT", new byte[] { 1, 2, 3 });

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            // F_RENAME FCB layout: old name at +0, new name at +16.
            CpmFcb fromFcb = new CpmFcb(m.Ram.Memory, 0x200);
            fromFcb.SetFilename("OLD.TXT");
            CpmFcb toFcb = new CpmFcb(m.Ram.Memory, 0x210);  // FCB+16
            toFcb.SetFilename("NEW.TXT");

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x17, 0xCD, 0x05, 0x00,  // MVI C,23 (F_RENAME)
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00));
            Assert.That(fs.Exists("OLD.TXT"), Is.False);
            Assert.That(fs.Exists("NEW.TXT"), Is.True);
            byte[] content = fs.GetFileContents("NEW.TXT");
            Assert.That(content[0], Is.EqualTo((byte)1));
        }

        [Test]
        public void Bdos_Function23_Rename_MissingSource_Returns0xFF()
        {
            CPM80Machine m = new CPM80Machine();
            m.Reset();

            CpmFcb fromFcb = new CpmFcb(m.Ram.Memory, 0x200);
            fromFcb.SetFilename("NOPE.TXT");
            CpmFcb toFcb = new CpmFcb(m.Ram.Memory, 0x210);
            toFcb.SetFilename("X.TXT");

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x17, 0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0xFF));
        }

        [Test]
        public void Bdos_Function23_Rename_TargetExists_Returns0xFF()
        {
            InMemoryCpmFileSystem fs = new InMemoryCpmFileSystem();
            fs.SeedFile("A.TXT", new byte[] { 1 });
            fs.SeedFile("B.TXT", new byte[] { 2 });

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.FileSystem = fs;

            CpmFcb fromFcb = new CpmFcb(m.Ram.Memory, 0x200);
            fromFcb.SetFilename("A.TXT");
            CpmFcb toFcb = new CpmFcb(m.Ram.Memory, 0x210);
            toFcb.SetFilename("B.TXT");

            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x17, 0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00, 0xCD, 0x05, 0x00,
            };
            m.LoadCom(com);
            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0xFF),
                "Rename must refuse when the target already exists.");
            Assert.That(fs.Exists("A.TXT"), Is.True);
            Assert.That(fs.Exists("B.TXT"), Is.True);
        }
    }
}
