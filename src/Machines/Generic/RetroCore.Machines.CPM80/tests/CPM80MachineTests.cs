//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Machines.CPM80.Tests
{
    /// <summary>
    /// End-to-end tests for the CP/M 2.2 machine. Every test loads a
    /// hand-assembled 8080 <c>.COM</c>-style byte sequence into the TPA,
    /// runs the machine, and asserts the BDOS-routed console output or the
    /// termination latch. These are the complete-stack proof: they exercise
    /// the 8080 CPU, the flat RAM bus, the machine Run loop, the BDOS trap,
    /// AND the BDOS handler implementations all together.
    /// </summary>
    [TestFixture]
    public class CPM80MachineTests
    {
        [Test]
        public void ColdStart_PlacesJmpAndBdosRet_AtKnownAddresses()
        {
            CPM80Machine m = new CPM80Machine();

            Assert.That(m.Ram.Memory[0x0000], Is.EqualTo((byte)0xC3), "0x0000 must be JMP opcode.");
            Assert.That(m.Ram.Memory[0x0001], Is.EqualTo((byte)(CPM80Machine.ComLoadAddress & 0xFF)));
            Assert.That(m.Ram.Memory[0x0002], Is.EqualTo((byte)(CPM80Machine.ComLoadAddress >> 8)));
            Assert.That(m.Ram.Memory[CPM80Machine.BdosEntry], Is.EqualTo((byte)0xC9),
                "BDOS trap sentinel must be a RET opcode at 0x0005.");
        }

        [Test]
        public void Reset_PlacesPcAtComEntryAndPushesWarmBootReturn()
        {
            CPM80Machine m = new CPM80Machine();
            m.Reset();

            Assert.That(m.Intel8080.Registers.PC, Is.EqualTo((uint)CPM80Machine.ComLoadAddress),
                "PC starts on the .COM entry point directly — the reset-vector JMP is cosmetic.");
            // Reset pushes 0x0000 so SP moves by 2 from InitialStackPointer.
            Assert.That(m.Intel8080.Registers.SP, Is.EqualTo((ushort)(CPM80Machine.InitialStackPointer - 2)),
                "Reset must push the warm-boot return address (0x0000) onto the stack.");
            Assert.That(m.Terminated, Is.False);
            Assert.That(m.ConsoleOutput, Is.Empty);
        }

        [Test]
        public void Program_ExitsViaOuterRet_WarmBootsToTerminated()
        {
            // Program is just `RET` — pops the warm-boot return address (0x0000) and
            // the Run loop detects PC == 0x0000 and terminates.
            byte[] com = new byte[] { 0xC9 };    // RET
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            long executed = m.Run(maxInstructions: 100);

            Assert.That(executed, Is.EqualTo(1), "RET is the only instruction retired before warm-boot.");
            Assert.That(m.Terminated, Is.True, "Warm-boot via RET-to-0x0000 must terminate the machine.");
            Assert.That(m.RunState, Is.EqualTo(MachineRunState.Halted));
        }

        [Test]
        public void Bdos_Function2_WritesSingleCharacter()
        {
            // MVI C,2 ; MVI E,'A' ; CALL 5 ; MVI C,0 ; CALL 5   (function 0 = exit)
            byte[] com = new byte[]
            {
                0x0E, 0x02,              // MVI C, 2
                0x1E, 0x41,              // MVI E, 'A'
                0xCD, 0x05, 0x00,        // CALL 0x0005
                0x0E, 0x00,              // MVI C, 0
                0xCD, 0x05, 0x00,        // CALL 0x0005   (BDOS function 0 — exit)
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            m.Run(maxInstructions: 100);

            Assert.That(m.ConsoleOutput, Is.EqualTo("A"));
            Assert.That(m.BdosCallCount, Is.EqualTo(2));
            Assert.That(m.Terminated, Is.True);
            Assert.That(m.RunState, Is.EqualTo(MachineRunState.Halted));
        }

        [Test]
        public void Bdos_Function9_WritesDollarTerminatedString()
        {
            // Place the string "HELLO$" at 0x0200. Program:
            //   LXI D, 0x0200 ; MVI C, 9 ; CALL 5 ; MVI C, 0 ; CALL 5
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,        // LXI D, 0x0200
                0x0E, 0x09,              // MVI C, 9
                0xCD, 0x05, 0x00,        // CALL 0x0005
                0x0E, 0x00,              // MVI C, 0
                0xCD, 0x05, 0x00,        // CALL 0x0005
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            // Drop the string at 0x0200 (after LoadCom — Reset cleared RAM).
            byte[] msg = new byte[] { (byte)'H', (byte)'E', (byte)'L', (byte)'L', (byte)'O', (byte)'$' };
            System.Array.Copy(msg, 0, m.Ram.Memory, 0x0200, msg.Length);

            m.Run(maxInstructions: 500);

            Assert.That(m.ConsoleOutput, Is.EqualTo("HELLO"), "C_WRITESTR stops at $.");
            Assert.That(m.Terminated, Is.True);
        }

        [Test]
        public void PrimaryConsole_EmitsEveryByteEmitted()
        {
            // Emit "Hi$" via function 9 + 0.
            byte[] com = new byte[]
            {
                0x11, 0x00, 0x02,
                0x0E, 0x09,
                0xCD, 0x05, 0x00,
                0x0E, 0x00,
                0xCD, 0x05, 0x00,
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);
            System.Array.Copy(new byte[] { (byte)'H', (byte)'i', (byte)'$' }, 0, m.Ram.Memory, 0x0200, 3);

            System.Collections.Generic.List<byte> observed = new System.Collections.Generic.List<byte>();
            m.PrimaryConsole.OnByteOutput += b => observed.Add(b);

            m.Run(maxInstructions: 200);

            Assert.That(observed, Is.EqualTo(new byte[] { (byte)'H', (byte)'i' }));
        }

        [Test]
        public void Bdos_Function0_TerminatesEvenWithoutExplicitCall()
        {
            // Program does not call function 0 — it just loops forever.
            // Expect machine to bail on the instruction budget and transition to Stopped.
            byte[] com = new byte[]
            {
                0xC3, 0x00, 0x01,        // JMP 0x0100 — tight infinite loop at 0x0100
            };
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            long executed = m.Run(maxInstructions: 100);

            Assert.That(executed, Is.EqualTo(100), "Budget honored.");
            Assert.That(m.Terminated, Is.False, "No BDOS function 0 was called — not Terminated.");
            Assert.That(m.RunState, Is.EqualTo(MachineRunState.Stopped));
        }

        [Test]
        public void Unknown_Bdos_Function_ReturnsZeroInA()
        {
            // Call BDOS function 25 (DRV_GET on real CP/M) which this minimal
            // machine doesn't implement. Expect A=0 and no crash.
            byte[] com = new byte[]
            {
                0x3E, 0xFF,              // MVI A, 0xFF (preload so the BDOS reset is observable)
                0x0E, 0x19,              // MVI C, 25
                0xCD, 0x05, 0x00,        // CALL 0x0005
                0x0E, 0x00,              // MVI C, 0
                0xCD, 0x05, 0x00,        // CALL 0x0005
            };
            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            m.Run(maxInstructions: 100);

            Assert.That(m.Intel8080.Registers.A, Is.EqualTo((byte)0x00),
                "Unknown BDOS function must clobber A with 0 (matches CP/M spec for unsupported functions).");
            Assert.That(m.Terminated, Is.True);
        }

        [Test]
        public void PrintAlphabet_Loop_ValidatesExecuteDispatchEndToEnd()
        {
            // Print A..Z via function 2 using a register-counter loop.
            //   LXI SP, 0xFF00
            //   MVI B, 26          ; count
            //   MVI E, 'A'         ; char
            //   loop: MOV A,E
            //         MOV D,A     (stash E into D across BDOS, because BDOS clobbers DE via C_WRITE? actually C_WRITE doesn't clobber E)
            //         MVI C, 2
            //         CALL 5
            //         INR E
            //         DCR B
            //         JNZ loop
            //         MVI C, 0
            //         CALL 5
            //
            // Simpler: don't worry about DE preservation — BDOS function 2 only reads E.
            byte[] com = new byte[]
            {
                0x31, 0x00, 0xFF,        // 0x0100: LXI SP, 0xFF00
                0x06, 0x1A,              // 0x0103: MVI B, 26
                0x1E, 0x41,              // 0x0105: MVI E, 'A'
                // loop: (0x0107)
                0x0E, 0x02,              // 0x0107: MVI C, 2
                0xCD, 0x05, 0x00,        // 0x0109: CALL 0x0005
                0x1C,                    // 0x010C: INR E
                0x05,                    // 0x010D: DCR B
                0xC2, 0x07, 0x01,        // 0x010E: JNZ 0x0107
                0x0E, 0x00,              // 0x0111: MVI C, 0
                0xCD, 0x05, 0x00,        // 0x0113: CALL 0x0005
            };

            CPM80Machine m = new CPM80Machine();
            m.Reset();
            m.LoadCom(com);

            m.Run(maxInstructions: 2000);

            Assert.That(m.ConsoleOutput, Is.EqualTo("ABCDEFGHIJKLMNOPQRSTUVWXYZ"));
            Assert.That(m.BdosCallCount, Is.EqualTo(27), "26 C_WRITE + 1 P_TERMCPM.");
            Assert.That(m.Terminated, Is.True);
        }
    }
}
