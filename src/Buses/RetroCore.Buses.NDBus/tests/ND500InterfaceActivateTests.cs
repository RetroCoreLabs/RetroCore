//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
#nullable enable
using System.Threading;
using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Buses.NDBus.Tests.ControllerOctobus;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Assembler;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.SystemBus.Memory;

namespace RetroCore.Buses.NDBus.Tests
{
    /// <summary>
    /// SINTRAN activates an ND-500 that is running a program: the program is held, the queue is
    /// served from its first message, and the program goes on when its own message is reached.
    /// </summary>
    /// <remarks>
    /// The order is that of the ND-500's microprogram, control store CONT-STORE-10611: 011065-011066
    /// (activate as a trap cause), 011473-011477 (another process is loaded), 010537-010543 and
    /// 011405-011413 (after a stop the walk goes on with the link of the answered message).
    /// The processor runs on its own thread, as in the machine.
    /// </remarks>
    [TestFixture]
    public sealed class ND500InterfaceActivateTests
    {
        private const uint MpmBase = 0x00420000;
        private const uint Blocks = 0x800;             // start of the register blocks
        private const uint MessageOfRunner = 0x1000;
        private const uint MessageOfOther = 0x1200;
        private const uint Data = 0x2000;
        private const uint RunnerCode = 0x3000;
        private const uint OtherCode = 0x3100;
        private const ushort Runner = 1;
        private const ushort Other = 2;

        /// <summary>
        /// TSET b.0 on a byte that is taken, and a branch back to it: never stops by itself.
        /// </summary>
        private static readonly byte[] Spin = { 0xFD, 0x40, 0x40, 0xC6, 0xFD };

        private NDBusND500IF _card = null!;
        private CpuND500 _cpu = null!;
        private Nd500CpuProcessBridge _bridge = null!;

        /// <summary>
        /// A card with a processor, one process that never stops and one that makes a monitor call.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _card = new NDBusND500IF(thumbwheel: 0);
            _card.Servicer.ContextBlockAreaBase = Blocks;
            _cpu = new CpuND500(new Registers(), new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build());
            _bridge = _card.AttachRealCpu(_cpu, startRunThread: true);
            Nd500ProcessMemoryMapping.GrantLowDataSegment(_cpu, (RAM)_card.DeviceRAM, MpmBase);

            Bytes(RunnerCode, Spin);
            Bytes(Data, new byte[] { 0xFF, 0 });
            var call = ND500Assembler.AssembleSingleStatement("callg $0xF80000FF, $1, b.0");   // MON 377B
            Assert.That(call.Success, Is.True);
            Bytes(OtherCode, call.Bytes);
            Block(Runner, RunnerCode);
            Block(Other, OtherCode);
        }

        /// <summary>
        /// Stops the processor's thread.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            _bridge.Detach();
            _cpu.OnRunThreadPark = null;
            _cpu.StopRunThread();
        }

        private void Bytes(uint at, byte[] bytes)
        {
            for (uint i = 0; i < bytes.Length; i += 2)
            {
                _card.WriteSharedMemoryWord(at + i, (ushort)((bytes[i] << 8) | (i + 1 < bytes.Length ? bytes[i + 1] : 0)));
            }
        }

        private void Block(ushort process, uint p)
        {
            uint at = Blocks + 0x100u + 0x100u * process;
            _card.WriteSharedMemoryWord(at + 0, (ushort)(p >> 16));
            _card.WriteSharedMemoryWord(at + 2, (ushort)p);
            _card.WriteSharedMemoryWord(at + 8, 0);
            _card.WriteSharedMemoryWord(at + 10, (ushort)Data);
        }

        private void StartMessage(uint at, ushort process, uint next)
        {
            uint link = next == 0 ? 0xFFFFFFFFu : (MpmBase + next) >> 1;   // an ND-100 word address
            _card.WriteSharedMemoryWord(at + 0, (ushort)(link >> 16));
            _card.WriteSharedMemoryWord(at + 2, (ushort)link);
            _card.WriteSharedMemoryWord(at + (uint)(N5MessageOffsets.X5CPU * 2), process);
            _card.WriteSharedMemoryWord(at + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);
            _card.WriteSharedMemoryWord(at + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
        }

        private ushort MessageStatus(uint at) => (ushort)(_card.ReadSharedMemoryWord(at + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        /// <summary>
        /// What SINTRAN's XACT500 does (MP-P2-N500.NPL 145551-145673): terminate when the card is locked by an
        /// earlier activate, the message's address into MAR, then activate.
        /// </summary>
        private void Activate(uint message)
        {
            if (_card.isLocked) _card.Write(7, 0);
            uint word = (MpmBase + message) >> 1;
            _card.Write(1, (ushort)(word >> 16));
            _card.Write(1, (ushort)word);
            _card.Write(5, 5);
        }

        private static bool WaitFor(System.Func<bool> condition)
        {
            for (int i = 0; i < 1000 && !condition(); i++) Thread.Sleep(5);
            return condition();
        }

        private void StartTheRunner()
        {
            StartMessage(MessageOfRunner, Runner, next: 0);
            Activate(MessageOfRunner);
            Assert.That(WaitFor(() => _bridge.IsExecuting), Is.True, "the first process executes");
            Assert.That(MessageStatus(MessageOfRunner), Is.EqualTo((ushort)N5MessageStatus.Waiting));
        }

        /// <summary>
        /// A message for a second process, put in front of the running one, is served at once.
        /// </summary>
        [Test]
        public void ASecondProcess_IsServedWhileTheFirstRuns_AndTheFirstGoesOn()
        {
            StartTheRunner();
            StartMessage(MessageOfOther, Other, next: MessageOfRunner);
            Activate(MessageOfOther);

            Assert.That(WaitFor(() => MessageStatus(MessageOfOther) == (ushort)N5MessageStatus.Answer), Is.True,
                "the second process ran to its monitor call although the first never stops");
            Assert.That(WaitFor(() => _bridge.PreemptResumes == 1 && _bridge.IsExecuting), Is.True,
                "the first process goes on, through the link of the message just answered");
            Assert.That(_cpu.regs.PC, Is.InRange(RunnerCode, RunnerCode + 5), "in its own program");
            Assert.That(MessageStatus(MessageOfRunner), Is.EqualTo((ushort)N5MessageStatus.Waiting), "its message is still unanswered");
            Assert.That(_bridge.Preempts, Is.EqualTo(1));
        }

        /// <summary>
        /// An activate that names the running program's own message only holds it for a moment.
        /// </summary>
        [Test]
        public void AnActivateWithTheRunningProgramsOwnMessage_LetsItGoOn()
        {
            StartTheRunner();
            Activate(MessageOfRunner);

            Assert.That(WaitFor(() => _bridge.PreemptResumes == 1 && _bridge.IsExecuting), Is.True);
            Assert.That(MessageStatus(MessageOfRunner), Is.EqualTo((ushort)N5MessageStatus.Waiting));
            Assert.That(_card.ActivatesWhileRunning, Is.EqualTo(1));
        }

        /// <summary>
        /// A message behind that of a program that stops is taken without a new activate.
        /// </summary>
        [Test]
        public void TheMessageBehindAProgramThatStops_IsTakenByItself()
        {
            StartMessage(MessageOfRunner, Runner, next: 0);
            StartMessage(MessageOfOther, Other, next: MessageOfRunner);
            Activate(MessageOfOther);

            Assert.That(WaitFor(() => MessageStatus(MessageOfOther) == (ushort)N5MessageStatus.Answer), Is.True);
            Assert.That(WaitFor(() => _bridge.IsExecuting && MessageStatus(MessageOfRunner) == (ushort)N5MessageStatus.Waiting), Is.True,
                "the process behind it was started, and SINTRAN sent nothing more");
        }
    }
}
