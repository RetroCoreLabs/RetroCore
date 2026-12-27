//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500ServicerS1Tests.cs
// PURPOSE: S1 servicer features, command-shaped like the rest of the nd500if
//          suite (test code = SINTRAN driver, emulator = 3022 + microcode):
//   - message-CHAIN walk (MSG_NEXTL: link word @0, -1 sentinel) [V flow,
//     link-as-ND-100-word-address INFERRED - see Nd500MicrocodeServicer]
//   - 3RMICV two-halfword answer (version -> HW 7, CPU-param -> HW 10B)
//     [V microcode 015332-015334]
//   - generation dispatch table: 05/20B/21B/27B are MSG_ILLEG on the ND-5000
//     (B30/A30 listings) but live codes on ND500 (SINTRAN sender authority,
//     S0 review F1)
//   - 21B 3WREG register-image capture + 20B 3RREG serve-back (catalog 7c/7d,
//     the LOAD-SWAPPER blocker; image width 2 words/reg INFERRED)
//   - 13B/14B byte-count rounds UP to 32-bit words (octobus review flag (d))
//
// Sources: ND500-MAILBOX-MESSAGE-CATALOG.md 7c/7d, MAILBOX-MICROCODE-PSEUDOCODE.md
//   §3.2/§3.10, ND500-MICROCODE-INTEGRATION-ARCHITECTURE-2026-07-16.md §7.3/§9,
//   S0-SERVICER-REVIEW-FROM-BUS-SESSION-2026-07-17.md.
// ============================================================================

using RetroCore.CPU.ND500;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus.SharedMemory;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Servicer")]
    public class Nd500ServicerS1Tests
    {
        // Two message blocks + a data area, all inside the MPM window so the
        // engine and the test see the same RAM (same layout idea as
        // Nd500CommandShapedTests).
        private const uint MSG_A_OFFSET = 0x1000;   // first message
        private const uint MSG_B_OFFSET = 0x1200;   // chained second message
        private const uint DATA_OFFSET = 0x2000;    // register image / copy source
        private const uint DATA2_OFFSET = 0x2400;   // copy destination
        private const uint MPM_BASE = 0x00420000;   // window start (default config)

        private NDSharedMemory sharedMemory;
        private SimulatedND500 simND500;
        private NDBusND500IF nd500IF;

        [SetUp]
        public void Setup()
        {
            sharedMemory = new NDSharedMemory(NDSharedMemory.TEST_SEG_SIZE, NDSharedMemory.TEST_SEG_SIZE);
            simND500 = new SimulatedND500(sharedMemory);
            nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.AttachCpu(simND500);
        }

        [TearDown]
        public void TearDown()
        {
            nd500IF = null;
            simND500 = null;
            sharedMemory = null;
        }

        private void WriteMsgWord(uint msgOffset, int wordOffset, ushort value)
        {
            nd500IF.WriteSharedMemoryWord(msgOffset + (uint)(wordOffset * 2), value);
        }

        private ushort ReadMsgWord(uint msgOffset, int wordOffset)
        {
            return nd500IF.ReadSharedMemoryWord(msgOffset + (uint)(wordOffset * 2));
        }

        /// <summary>Build a message block; LINK (words 0-1) defaults to -1 = end of chain.</summary>
        private void BuildMessage(uint msgOffset, ushort micfu)
        {
            WriteMsgWord(msgOffset, 0, 0xFFFF); // LINK hi = -1 (end of chain)
            WriteMsgWord(msgOffset, 1, 0xFFFF); // LINK lo
            WriteMsgWord(msgOffset, N5MessageOffsets.N5STA, (ushort)N5MessageStatus.ToNd500);
            WriteMsgWord(msgOffset, N5MessageOffsets.SENDE, 0xFFFF);
            WriteMsgWord(msgOffset, N5MessageOffsets.X5CPU, 1);
            WriteMsgWord(msgOffset, N5MessageOffsets.X5ACT, 0);
            WriteMsgWord(msgOffset, N5MessageOffsets.MICFU, micfu);
        }

        /// <summary>Link message at <paramref name="fromOffset"/> to the one at <paramref name="toOffset"/> (ND-100 WORD address).</summary>
        private void LinkMessages(uint fromOffset, uint toOffset)
        {
            uint wordAddr = (MPM_BASE + toOffset) >> 1;
            WriteMsgWord(fromOffset, 0, (ushort)(wordAddr >> 16));    // LINK hi
            WriteMsgWord(fromOffset, 1, (ushort)(wordAddr & 0xFFFF)); // LINK lo
        }

        /// <summary>
        /// Byte-verified ACT50 activation (MAR MS-first, then CONTROL) followed by
        /// the driver's XTER500 epilogue — activation LOCKS the interface (STATUS
        /// bit 5 = "ND-500 running") and the real driver terminates to get the lock
        /// back before the next command; without it every second LCON5 is correctly
        /// ignored (locked + not-test). Processing is synchronous inline, so
        /// terminating right after LCON5 matches the driver's post-answer order.
        ///
        /// TERM5 facts (bus-session trace/byte findings, 2026-07-17):
        ///  - TERM5 is MODE-GATED: it terminates only while LOCKED + not-test; in
        ///    unlocked+test mode offset 7 re-decodes to "load DATA high" (silent
        ///    data-register corruption, not a terminate). Terminate FIRST, while
        ///    the activation lock is still held.
        ///  - TERM5 raises its own SECOND level-12 pulse (clears lock+busy+activate,
        ///    sets Finished, CheckTriggerInterrupt): the ND500 per-message shape
        ///    is TWO interrupts — answer-completion, then termination.
        ///  - Live-trace status oracle asserted here: $29 (int-enable+finished+lock)
        ///    before TERM5, $09 (int-enable+finished, lock cleared) after — replaying
        ///    the real epilogue guards the lock/finished bit plumbing, not just the
        ///    lock. (Idle polling between commands shows $21.)
        /// </summary>
        private void Act50(uint msgOffset, ushort control = 5)
        {
            uint wordAddr = (MPM_BASE + msgOffset) >> 1;
            nd500IF.Write(1, (ushort)((wordAddr >> 16) & 0xFF)); // LMAR5: MS part
            nd500IF.Write(1, (ushort)(wordAddr & 0xFFFF));       // LMAR5: LS part
            nd500IF.Write(5, control);                           // LCON5 (activate + lock)

            if (control == 5)
            {
                // Every message in this fixture is addressed to the ND-500, so the
                // engine answers and completion fires: live-trace value $29.
                Assert.That(nd500IF.Read(2), Is.EqualTo((ushort)0x29),
                    "pre-TERM5 STATUS must be $29 = int-enable + finished + lock (live XTER500 oracle)");
            }

            nd500IF.Write(7, 0);                                 // TERM5 (locked + not-test)

            if (control == 5)
            {
                Assert.That(nd500IF.Read(2), Is.EqualTo((ushort)0x09),
                    "post-TERM5 STATUS must be $09 = int-enable + finished, lock cleared (live XTER500 oracle)");
            }
        }

        private ushort Status(uint msgOffset) => (ushort)(ReadMsgWord(msgOffset, N5MessageOffsets.N5STA) & 0x1FFF);

        // ═══════════════════════════════════════════════════════
        // Message-chain walk (MSG_NEXTL)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Chain_TwoMessages_BothAnswered_SentinelStopsWalk()
        {
            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.ReadMicroVersion);
            BuildMessage(MSG_B_OFFSET, (ushort)N5MicroFunction.CacheControl);
            LinkMessages(MSG_A_OFFSET, MSG_B_OFFSET); // A -> B, B keeps LINK = -1

            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "first message in the chain must be answered");
            Assert.That(Status(MSG_B_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "the walk must follow LINK to the second message (MSG_NEXTL)");
        }

        [Test]
        public void Chain_SingleMessage_SentinelMinusOne_BehavesAsBefore()
        {
            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.ReadMicroVersion);

            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer));
        }

        [Test]
        public void Chain_ZeroLink_EmulatorGuardStopsWalk()
        {
            // LINK = 0 is NOT the microcode sentinel (-1); the servicer's guard must
            // stop rather than chase word address 0. Negative case.
            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.ReadMicroVersion);
            WriteMsgWord(MSG_A_OFFSET, 0, 0);
            WriteMsgWord(MSG_A_OFFSET, 1, 0);

            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "the first message itself must still be answered");
        }

        // ═══════════════════════════════════════════════════════
        // 3RMICV two-halfword answer
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ReadMicroVersion_WritesVersionAndCpuParam_IntoMessage()
        {
            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.ReadMicroVersion);

            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer));
            Assert.That(ReadMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A), Is.EqualTo(0x2E9A),
                "version halfword (027232B default) lands at message HW 7 [V 015332-334]");
            Assert.That(ReadMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A_LO), Is.EqualTo(0),
                "CPU-parameter halfword (default 0) lands at message HW 10B");
        }

        [Test]
        public void ReadMicroVersion_UsesHostUpdatedVersion()
        {
            // The host updates the servicer's version at CS load/micro-start
            // (S0 review F3); the answer must follow.
            nd500IF.Servicer.MicroVersion = 0x290D;  // 10509 = an ND500 self-report value
            nd500IF.Servicer.CpuParameter = 0x0042;
            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.ReadMicroVersion);

            Act50(MSG_A_OFFSET);

            Assert.That(ReadMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A), Is.EqualTo(0x290D));
            Assert.That(ReadMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A_LO), Is.EqualTo(0x0042));
        }

        // ═══════════════════════════════════════════════════════
        // Generation dispatch table
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Classic_Accepts_SwapperMessage_And_FileTransfer()
        {
            // ND500 keeps the pre-S1 accepting behaviour: the SINTRAN sender is
            // the authority while no ND500 CS image exists (S0 review F1).
            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.MessageToSwapper);
            Act50(MSG_A_OFFSET);
            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer), "05 3SWMESS on ND500");

            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.FileTransfer);
            Act50(MSG_A_OFFSET);
            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer), "27B 3FITRNSF on ND500");
        }

        [Test]
        public void Nd5000_Rejects_DroppedCodes_LikeMsgIlleg()
        {
            // MSG_ILLEG in both 5800 listings: 05, 20B, 21B, 27B.
            nd500IF.Servicer.Generation = Nd500Generation.ND5000;

            ushort[] dropped =
            {
                (ushort)N5MicroFunction.MessageToSwapper, // 05
                (ushort)N5MicroFunction.RegisterRead,     // 20B
                (ushort)N5MicroFunction.RegisterWrite,    // 21B
                (ushort)N5MicroFunction.FileTransfer      // 27B
            };
            for (int i = 0; i < dropped.Length; i++)
            {
                BuildMessage(MSG_A_OFFSET, dropped[i]);
                Act50(MSG_A_OFFSET);
                Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer),
                    $"MICFU {System.Convert.ToString(dropped[i], 8)}B must answer 5ERANSWER on the ND-5000 (MSG_ILLEG)");
            }
        }

        [Test]
        public void GenerationDefault_On3022Host_IsClassic_NeverAutoDerived()
        {
            // S0 review F1: the live oracle runs a 5800 IMAGE behind an ND500 3022
            // and its SINTRAN REQUIRES 21B - so the 3022 host defaults to ND500
            // and nothing may auto-switch it from CS content.
            Assert.That(nd500IF.Servicer.Generation, Is.EqualTo(Nd500Generation.ND500));
        }

        // ═══════════════════════════════════════════════════════
        // 21B 3WREG / 20B 3RREG (the LOAD-SWAPPER blocker)
        // ═══════════════════════════════════════════════════════

        /// <summary>Build the 21B/20B message per Micro Program Guide 13.13 layout.</summary>
        private void BuildRegisterMessage(ushort micfu, ushort firstReg, ushort count, uint dataOffset)
        {
            BuildMessage(MSG_A_OFFSET, micfu);
            uint wordAddr = (MPM_BASE + dataOffset) >> 1;
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A, firstReg);              // word 7
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A_LO, count);              // 10B
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.STOPR, (ushort)(wordAddr >> 16));     // 11B
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.NUMPA, (ushort)(wordAddr & 0xFFFF));  // 12B
        }

        [Test]
        public void RegisterWrite_21B_CapturesImage_AnswersOk()
        {
            // Register image: 3 registers x 2 words (hi/lo), recognizable values.
            // Register 0 = P: the swapper entry point in the real LDSWA flow.
            ushort[] image = { 0x0000, 0x4321, 0x0012, 0x3456, 0xDEAD, 0xBEEF };
            for (int i = 0; i < image.Length; i++)
                nd500IF.WriteSharedMemoryWord(DATA_OFFSET + (uint)(i * 2), image[i]);

            BuildRegisterMessage((ushort)N5MicroFunction.RegisterWrite, firstReg: 0, count: 3, DATA_OFFSET);
            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "21B must answer ANSWER(3) - the answer carries no data (catalog 7c)");
            Assert.That(nd500IF.Servicer.ProcessZeroFirstRegister, Is.EqualTo((ushort)0));
            Assert.That(nd500IF.Servicer.ProcessZeroRegisterImage, Is.Not.Null);
            Assert.That(nd500IF.Servicer.ProcessZeroRegisterImage.Length, Is.EqualTo(6));
            for (int i = 0; i < image.Length; i++)
            {
                Assert.That(nd500IF.Servicer.ProcessZeroRegisterImage[i], Is.EqualTo(image[i]),
                    $"stashed image word {i} must match the source (raw capture)");
            }
        }

        [Test]
        public void RegisterRead_20B_ServesBackStashedImage()
        {
            // Round-trip: 21B stashes, 20B serves back (pre-CPU behaviour; R1
            // replaces the source with live CpuND500 registers).
            ushort[] image = { 0x0011, 0x2233, 0x4455, 0x6677 };
            for (int i = 0; i < image.Length; i++)
                nd500IF.WriteSharedMemoryWord(DATA_OFFSET + (uint)(i * 2), image[i]);
            BuildRegisterMessage((ushort)N5MicroFunction.RegisterWrite, firstReg: 2, count: 2, DATA_OFFSET);
            Act50(MSG_A_OFFSET);
            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer), "precondition: 21B accepted");

            BuildRegisterMessage((ushort)N5MicroFunction.RegisterRead, firstReg: 2, count: 2, DATA2_OFFSET);
            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer));
            for (int i = 0; i < image.Length; i++)
            {
                Assert.That(nd500IF.ReadSharedMemoryWord(DATA2_OFFSET + (uint)(i * 2)), Is.EqualTo(image[i]),
                    $"20B must serve back stashed image word {i}");
            }
        }

        [Test]
        public void RegisterWrite_21B_BogusCount_AnswersError()
        {
            // Negative case: a corrupt count must not copy megabytes - 5ERANSWER.
            BuildRegisterMessage((ushort)N5MicroFunction.RegisterWrite, firstReg: 0, count: 1000, DATA_OFFSET);
            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.ErrorAnswer));
            Assert.That(nd500IF.Servicer.ProcessZeroRegisterImage, Is.Null, "nothing may be stashed on reject");
        }

        // ═══════════════════════════════════════════════════════
        // 13B/14B byte count rounds UP to 32-bit words
        // ═══════════════════════════════════════════════════════

        [Test]
        public void ResidentWrite_14B_RoundsCountUpToFull32BitWords()
        {
            // nrbyt = 6 -> the microcode copies (6+3)>>2 = 2 x 32-bit words = 8 bytes.
            // The pre-S1 floor(6/2)=3-halfword loop dropped the 4th halfword.
            ushort[] src = { 0x1111, 0x2222, 0x3333, 0x4444 };
            for (int i = 0; i < src.Length; i++)
                nd500IF.WriteSharedMemoryWord(DATA_OFFSET + (uint)(i * 2), src[i]);

            BuildMessage(MSG_A_OFFSET, (ushort)N5MicroFunction.ResidentWrite);
            // dest = ND-500 address of DATA2 (window-relative), src = ND-100 word addr
            uint destNd500 = DATA2_OFFSET;                      // ND-500 addr 0 = window start
            uint srcWordAddr = (MPM_BASE + DATA_OFFSET) >> 1;
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A, (ushort)(destNd500 >> 16));
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.N500A_LO, (ushort)(destNd500 & 0xFFFF));
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.STOPR, (ushort)(srcWordAddr >> 16));
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.NUMPA, (ushort)(srcWordAddr & 0xFFFF));
            WriteMsgWord(MSG_A_OFFSET, N5MessageOffsets.MCNO, 6); // NRBYT = 6 bytes

            Act50(MSG_A_OFFSET);

            Assert.That(Status(MSG_A_OFFSET), Is.EqualTo((ushort)N5MessageStatus.Answer));
            Assert.That(nd500IF.ReadSharedMemoryWord(DATA2_OFFSET + 0), Is.EqualTo(0x1111));
            Assert.That(nd500IF.ReadSharedMemoryWord(DATA2_OFFSET + 2), Is.EqualTo(0x2222));
            Assert.That(nd500IF.ReadSharedMemoryWord(DATA2_OFFSET + 4), Is.EqualTo(0x3333));
            Assert.That(nd500IF.ReadSharedMemoryWord(DATA2_OFFSET + 6), Is.EqualTo(0x4444),
                "the 4th halfword is inside the rounded-up 32-bit word and MUST be copied " +
                "(microcode rounds (nrbyt+3)>>2 - the old floor loop dropped it)");
        }
    }
}
