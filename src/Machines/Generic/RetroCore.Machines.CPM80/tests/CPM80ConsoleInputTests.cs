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
    /// Tests for the console-input BDOS functions — C_READ (1), C_RAWIO (6),
    /// C_READSTR (10) — plus the console-status query (11) and the BDOS
    /// version check (12). These are the second BDOS tier after the initial
    /// output-only set (0, 2, 9); unlocking them lets us run CP/M programs
    /// that prompt the user for input (simple REPLs, text adventures without
    /// file I/O, etc.).
    /// </summary>
    [TestFixture]
    public class CPM80ConsoleInputTests
    {
        [Test]
        public void Bdos_Function1_DequeuesNextKeystroke_EchoesToConsole()
        {
            // MVI C,1 ; CALL 5 ; MVI C,2 ; MOV E,A ; CALL 5 ; MVI C,0 ; CALL 5
            //    Read a char, then write it back, then terminate.
            byte[] com = new byte[]
            {
                0x0E, 0x01,              // MVI C, 1 (C_READ)
                0xCD, 0x05, 0x00,        // CALL 0x0005
                0x0E, 0x02,              // MVI C, 2 (C_WRITE)
                0x5F,                    // MOV E, A — we want to echo the value read
                0xCD, 0x05, 0x00,        // CALL 0x0005
                0x0E, 0x00,              // MVI C, 0 (P_TERMCPM)
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            m.QueueConsoleInput("X");

            m.Run(maxInstructions: 200);

            // Function 1 echoes 'X' once and the MOV E,A + function 2 echoes it again.
            Assert.That(m.ConsoleOutput, Is.EqualTo("XX"));
            Assert.That(m.Terminated, Is.True);
            Assert.That(m.QueuedConsoleInputCount, Is.EqualTo(0), "Input queue fully consumed.");
        }

        [Test]
        public void Bdos_Function1_EmptyQueue_ReturnsZeroInA()
        {
            // MVI C,1 ; CALL 5 ; MVI B,A (stash) ; MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x0E, 0x01,              // MVI C, 1
                0xCD, 0x05, 0x00,        // CALL 0x0005
                0x47,                    // MOV B,A
                0x0E, 0x00,              // MVI C, 0
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            // Queue left empty.

            m.Run(maxInstructions: 100);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00),
                "Function 1 returns 0x00 in A when no input is available (no blocking in the test harness).");
        }

        [Test]
        public void Bdos_Function6_NonBlockingRead_E_IsFF()
        {
            //  MVI C,6 ; MVI E,0xFF ; CALL 5 ; MOV B,A ; MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x0E, 0x06,              // MVI C, 6 (C_RAWIO)
                0x1E, 0xFF,              // MVI E, 0xFF (direct-read mode)
                0xCD, 0x05, 0x00,        // CALL 0x0005
                0x47,                    // MOV B, A
                0x0E, 0x00,              // MVI C, 0
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            m.QueueConsoleInput((byte)0x7A); // 'z'

            m.Run(maxInstructions: 200);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x7A));
            // Function 6 does NOT echo — unlike function 1 — so ConsoleOutput stays empty.
            Assert.That(m.ConsoleOutput, Is.Empty);
        }

        [Test]
        public void Bdos_Function6_Write_E_NotFF_PrintsByte()
        {
            // MVI C,6 ; MVI E,'Q' ; CALL 5 ; MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x0E, 0x06,
                0x1E, 0x51,              // 'Q'
                0xCD, 0x05, 0x00,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            m.Run(maxInstructions: 100);

            Assert.That(m.ConsoleOutput, Is.EqualTo("Q"));
        }

        [Test]
        public void Bdos_Function10_ReadLine_ReadsUntilCR_NotStored()
        {
            // Set up buffer at 0x0200: [maxLen, count, bytes...]. Max = 16.
            // Program: LXI D, 0x0200 ; MVI C, 10 ; CALL 5 ; MVI C, 0 ; CALL 5
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,        // LXI D, 0x0200
                0x0E, 0x0A,              // MVI C, 10 (C_READSTR)
                0xCD, 0x05, 0x00,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            // Pre-write max-len byte to 16 at buffer start.
            m.Ram.Memory[0x0200] = 16;
            // Feed "HELLO\r" — the \r (0x0D) terminates the read.
            m.QueueConsoleInput("HELLO");
            m.QueueConsoleInput((byte)0x0D);

            m.Run(maxInstructions: 400);

            Assert.That(m.Ram.Memory[0x0201], Is.EqualTo((byte)5), "Count byte = length of 'HELLO' (5).");
            // Buffer bytes 0x0202..0x0206 = "HELLO"
            byte[] buf = new byte[5];
            System.Array.Copy(m.Ram.Memory, 0x0202, buf, 0, 5);
            Assert.That(System.Text.Encoding.ASCII.GetString(buf), Is.EqualTo("HELLO"));
            // Console output shows the echo.
            Assert.That(m.ConsoleOutput, Is.EqualTo("HELLO"));
        }

        [Test]
        public void Bdos_Function10_ReadLine_CapsAtMaxLength()
        {
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x0A,
                0xCD, 0x05, 0x00,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            m.Ram.Memory[0x0200] = 4; // max 4 bytes
            m.QueueConsoleInput("OVERFLOW");
            m.QueueConsoleInput((byte)0x0D);

            m.Run(maxInstructions: 400);

            Assert.That(m.Ram.Memory[0x0201], Is.EqualTo((byte)4), "Count capped at max.");
            Assert.That(m.Ram.Memory[0x0202], Is.EqualTo((byte)'O'));
            Assert.That(m.Ram.Memory[0x0203], Is.EqualTo((byte)'V'));
            Assert.That(m.Ram.Memory[0x0204], Is.EqualTo((byte)'E'));
            Assert.That(m.Ram.Memory[0x0205], Is.EqualTo((byte)'R'));
            Assert.That(m.ConsoleOutput, Is.EqualTo("OVER"));
        }

        [Test]
        public void Bdos_Function11_ConsoleStatus_ReportsKeyAvailable()
        {
            byte[] com = new byte[]
            {
                0x0E, 0x0B,              // MVI C, 11 (C_STAT)
                0xCD, 0x05, 0x00,
                0x47,                    // MOV B, A
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            m.QueueConsoleInput("A");

            m.Run(maxInstructions: 100);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0xFF),
                "C_STAT returns 0xFF when input is queued.");
        }

        [Test]
        public void Bdos_Function11_ConsoleStatus_EmptyQueue_ReturnsZero()
        {
            byte[] com = new byte[]
            {
                0x0E, 0x0B,
                0xCD, 0x05, 0x00,
                0x47,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            m.Run(maxInstructions: 100);

            Assert.That(m.Intel8080.Registers.B, Is.EqualTo((byte)0x00));
        }

        [Test]
        public void Bdos_Function12_BdosVersion_ReturnsCpm22()
        {
            // MVI C,12 ; CALL 5 ; MVI C,0 ; CALL 5
            byte[] com = new byte[]
            {
                0x0E, 0x0C,              // MVI C, 12 (S_BDOSVER)
                0xCD, 0x05, 0x00,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            m.Run(maxInstructions: 100);

            // CP/M 2.2 spec: L = version byte (0x22). Also returned in A.
            Assert.That(m.Intel8080.Registers.L, Is.EqualTo((byte)0x22));
            Assert.That(m.Intel8080.Registers.H, Is.EqualTo((byte)0x00));
            Assert.That(m.Intel8080.Registers.A, Is.EqualTo((byte)0x22));
        }
    }
}
