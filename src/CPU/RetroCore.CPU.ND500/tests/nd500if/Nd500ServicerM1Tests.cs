//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: Nd500ServicerM1Tests.cs
// PURPOSE: M1 servicer side - ANSWER-AT-STOP semantics and the MON-call stop
//          record (the microcode's answer-in-place model, pseudocode §3.8 with
//          offsets byte-verified in §3.10):
//   - a start-class MICFU taken by a ProcessHost leaves the message WAITING(2)
//     and answers NOTHING until the process stops
//   - AnswerMonitorCallStop writes the MOCALL record (saved P -> HW 7-8,
//     STOPR=1, NUMPA, MCNO, addresses @0o40+2k, 32-bit values @0o100+2k as
//     TWO STRIDED ARRAYS) and answers N5STA=3 in place
//   - on the ND500 3022, the asynchronous stop answer fires completion
//     (finished + level-12 gate) - the sync activate does not
// ============================================================================

using System.Collections.Generic;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.CPU.ND500.Tests
{
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    [Category("Servicer")]
    public class Nd500ServicerM1Tests
    {
        /// <summary>
        /// Pure-engine host: a word-addressable memory dictionary + call records.
        /// Lets the M1 semantics be asserted without any bus hardware.
        /// </summary>
        private sealed class FakeHost : IServicerHost
        {
            public readonly Dictionary<uint, ushort> Memory = new Dictionary<uint, ushort>();
            public readonly List<uint> AnswerWrittenCalls = new List<uint>();

            public ushort ReadNd100Word(uint byteAddress)
                => Memory.TryGetValue(byteAddress, out ushort v) ? v : (ushort)0;

            public void WriteNd100Word(uint byteAddress, ushort value)
                => Memory[byteAddress] = value;

            public uint Nd500AddressBase => 0;
            public uint MailboxHeaderBase => 0;   // ND500 shape: no ring/semaphore
            public uint CpuExtensionBlockBase => 0;

            public bool TryTakeSemaphore(uint byteAddress) => true;
            public void ReleaseSemaphore(uint byteAddress) { }

            public void AnswerWritten(uint messageByteAddress) => AnswerWrittenCalls.Add(messageByteAddress);
            public void ServicerLog(string message) { }
        }

        private sealed class TakingProcessHost : INd500ProcessHost
        {
            public bool Take = true;
            public readonly List<(uint msg, ushort micfu)> Starts = new List<(uint, ushort)>();

            public bool OnStartProcess(uint msgByteAddress, ushort micfu)
            {
                Starts.Add((msgByteAddress, micfu));
                return Take;
            }
        }

        private const uint MSG = 0x2000;

        private FakeHost hostMem;
        private Nd500MicrocodeServicer servicer;
        private TakingProcessHost processHost;

        [SetUp]
        public void Setup()
        {
            hostMem = new FakeHost();
            servicer = new Nd500MicrocodeServicer(hostMem, Nd500Generation.ND500);
            processHost = new TakingProcessHost();
        }

        private void BuildStartMessage(ushort micfu)
        {
            hostMem.WriteNd100Word(MSG + 0, 0xFFFF); // LINK = -1
            hostMem.WriteNd100Word(MSG + 2, 0xFFFF);
            hostMem.WriteNd100Word(MSG + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            hostMem.WriteNd100Word(MSG + (uint)(N5MessageOffsets.MICFU * 2), micfu);
        }

        private ushort MsgStatus() => (ushort)(hostMem.ReadNd100Word(MSG + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        // ═══════════════════════════════════════════════════════
        // Answer-at-stop: the taken start
        // ═══════════════════════════════════════════════════════

        [Test]
        public void TakenStart_StaysWaiting_NothingAnswered_ActiveMessageTracked()
        {
            servicer.ProcessHost = processHost;
            BuildStartMessage((ushort)N5MicroFunction.StartProcess);

            bool answered = servicer.ProcessChain(MSG);

            Assert.That(answered, Is.False, "a taken start ANSWERS nothing - no completion may fire");
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "the activation message stays WAITING while the process runs [V MSG_START]");
            Assert.That(hostMem.AnswerWrittenCalls, Is.Empty, "no AnswerWritten before the stop");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(MSG),
                "the message is remembered as the answer-in-place target");
            Assert.That(processHost.Starts.Count, Is.EqualTo(1));
        }

        [Test]
        public void TrapContinue_25B_SharesTheStartPath()
        {
            // 23B and 25B share MSG_START in the microcode [V].
            servicer.ProcessHost = processHost;
            BuildStartMessage((ushort)N5MicroFunction.TrapContinue);

            servicer.ProcessChain(MSG);

            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Waiting));
            Assert.That(processHost.Starts.Count, Is.EqualTo(1));
        }

        [Test]
        public void UntakenStart_HostDeclines_AnswersImmediately_PreM1Placeholder()
        {
            servicer.ProcessHost = processHost;
            processHost.Take = false;
            BuildStartMessage((ushort)N5MicroFunction.StartProcess);

            bool answered = servicer.ProcessChain(MSG);

            Assert.That(answered, Is.True);
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer),
                "a declined start falls back to the pre-CPU immediate answer");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0));
        }

        [Test]
        public void NoProcessHost_StartAnswersImmediately_ExactPreM1Behavior()
        {
            BuildStartMessage((ushort)N5MicroFunction.StartProcess);

            bool answered = servicer.ProcessChain(MSG);

            Assert.That(answered, Is.True);
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer));
        }

        // ═══════════════════════════════════════════════════════
        // The MON-call stop record (MOCALL)
        // ═══════════════════════════════════════════════════════

        private ushort Rd(int hwOffset) => hostMem.ReadNd100Word(MSG + (uint)(hwOffset * 2));

        [Test]
        public void MonStop_WritesTheByteVerifiedRecord_AndAnswersInPlace()
        {
            servicer.ProcessHost = processHost;
            BuildStartMessage((ushort)N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG); // taken -> WAITING

            uint[] addrs = { 0x00010000, 0x00020004 };
            uint[] vals = { 0xAABBCCDD, 0x11223344 };
            bool ok = servicer.AnswerMonitorCallStop(
                savedP: 0x00405060, monNumber: 0xFF /* 377B N5SWAP */, argCount: 2,
                argAddresses: addrs, argValues: vals);

            Assert.That(ok, Is.True);
            // Header record [V §3.10]:
            Assert.That(Rd(N5MessageOffsets.N500A), Is.EqualTo(0x0040), "saved P high -> HW 7");
            Assert.That(Rd(N5MessageOffsets.N500A_LO), Is.EqualTo(0x5060), "saved P low -> HW 10B");
            Assert.That(Rd(N5MessageOffsets.STOPR), Is.EqualTo(1), "STOPR = MOCALL(1)");
            Assert.That(Rd(N5MessageOffsets.NUMPA), Is.EqualTo(2), "NUMPA = argc");
            Assert.That(Rd(N5MessageOffsets.MCNO), Is.EqualTo(0xFF), "MCNO = MON number");
            // Two strided arrays [V carver R1 + §3.10]:
            Assert.That(Rd(0x20), Is.EqualTo(0x0001), "addr[0] high @ HW 0o40");
            Assert.That(Rd(0x21), Is.EqualTo(0x0000), "addr[0] low");
            Assert.That(Rd(0x22), Is.EqualTo(0x0002), "addr[1] high @ HW 0o42");
            Assert.That(Rd(0x23), Is.EqualTo(0x0004), "addr[1] low");
            Assert.That(Rd(0x40), Is.EqualTo(0xAABB), "value[0] high @ HW 0o100");
            Assert.That(Rd(0x41), Is.EqualTo(0xCCDD), "value[0] low");
            Assert.That(Rd(0x42), Is.EqualTo(0x1122), "value[1] high @ HW 0o102");
            Assert.That(Rd(0x43), Is.EqualTo(0x3344), "value[1] low");
            // Answered in place:
            Assert.That(MsgStatus(), Is.EqualTo((ushort)N5MessageStatus.Answer), "N5STA = ANSWER(3)");
            Assert.That(hostMem.AnswerWrittenCalls, Is.EqualTo(new[] { MSG }), "host signalled ONCE, at the stop");
            Assert.That(servicer.ActiveProcessMessageAddress, Is.EqualTo(0), "process no longer active");
        }

        [Test]
        public void MonStop_PreservesPowerFailHighBits()
        {
            servicer.ProcessHost = processHost;
            BuildStartMessage((ushort)N5MicroFunction.StartProcess);
            hostMem.WriteNd100Word(MSG + (uint)(N5MessageOffsets.N5STA * 2),
                (ushort)(0xE000 | (ushort)N5MessageStatus.ToNd500));
            servicer.ProcessChain(MSG);

            servicer.AnswerMonitorCallStop(0x100, 0x41, 0, null, null);

            Assert.That(hostMem.ReadNd100Word(MSG + (uint)(N5MessageOffsets.N5STA * 2)),
                Is.EqualTo((ushort)(0xE000 | (ushort)N5MessageStatus.Answer)),
                "power-fail high bits (160000B) survive the stop answer");
        }

        [Test]
        public void MonStop_NoActiveProcess_ReturnsFalse_WritesNothing()
        {
            Assert.That(servicer.AnswerMonitorCallStop(0x100, 0x41, 0, null, null), Is.False);
            Assert.That(hostMem.AnswerWrittenCalls, Is.Empty);
        }

        [Test]
        public void MonStop_ArgcClampedToTheMicrocodeSlotLimit()
        {
            servicer.ProcessHost = processHost;
            BuildStartMessage((ushort)N5MicroFunction.StartProcess);
            servicer.ProcessChain(MSG);

            servicer.AnswerMonitorCallStop(0x100, 0x41, argCount: 99, argAddresses: null, argValues: null);

            Assert.That(Rd(N5MessageOffsets.NUMPA), Is.EqualTo(16),
                "argc caps at 16 - the microcode's slot limit [V]");
        }

        // ═══════════════════════════════════════════════════════
        // ND500 3022 completion shapes (sync vs async)
        // ═══════════════════════════════════════════════════════

        [Test]
        public void Classic3022_TakenStart_NoFinished_UntilTheStopAnswers()
        {
            var nd500IF = new NDBusND500IF(thumbwheel: 0);
            nd500IF.Servicer.ProcessHost = processHost;

            uint msgByteOffset = 0x1000;
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 0, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + 2, 0xFFFF);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            nd500IF.WriteSharedMemoryWord(msgByteOffset + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);

            uint msgWordAddr = (nd500IF.SharedMemoryStart + msgByteOffset) >> 1;
            nd500IF.Write(1, (ushort)((msgWordAddr >> 16) & 0xFF));
            nd500IF.Write(1, (ushort)(msgWordAddr & 0xFFFF));
            nd500IF.Write(5, 5); // activate + int-enable

            ushort statusAfterActivate = nd500IF.Read(2);
            Assert.That(statusAfterActivate & 0x0008, Is.Zero,
                "no FINISHED on a taken start - the interface stays busy until the stop " +
                "(the real microcode never reaches MSG_END here)");
            // Carve-conformant (CONT-STORE-10611, 2026-08-11): busy is OR'd in at
            // CS 007572 and a taken 3START exits via JMPMAP (011401) without the
            // queue-empty busy-clear (011421-011425) - the run shows BUSY.
            Assert.That(statusAfterActivate & 0x0004, Is.Not.Zero,
                "BUSY stays set for the whole program run (set at 007572, cleared " +
                "only by the stop answer's queue-empty exit)");

            // The process stops (MON call) - the ASYNC answer must complete:
            bool ok = nd500IF.Servicer.AnswerMonitorCallStop(0x2000, 0x41, 0, null, null);
            Assert.That(ok, Is.True);

            ushort statusAfterStop = nd500IF.Read(2);
            Assert.That(statusAfterStop & 0x0008, Is.Not.Zero,
                "the stop answer fires FINISHED (async completion via AnswerWritten)");
            Assert.That(statusAfterStop & 0x0004, Is.Zero,
                "the stop answer clears BUSY (queue-empty exit 011421-011425)");
        }
    }
}
