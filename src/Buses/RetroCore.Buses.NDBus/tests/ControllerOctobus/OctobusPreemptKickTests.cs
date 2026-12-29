//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// ============================================================================
// FILE: OctobusPreemptKickTests.cs
// PURPOSE: X5PRO, the kick that takes a running process off its CPU, and a
//          message that has to wait for a busy CPU - with the REAL CPU run
//          thread (AttachRealCpu startRunThread:true).
//
// X5PRO is word 6 of the CPU's mailbox extension block. The microprogram writes
// the receiver process number there when it fetches a message (MICRO-5800-B30
// 015207) and -1 when it goes idle (017433). SINTRAN's 20 ms clock routine adds
// CPU time to the process it names (MP-P2-N500.NPL, 500H2) and sends kick 1
// when a message outranks it (ACT52). ACTIVATE (024723) then saves the context,
// puts the message in progress back in the queue (OCB_CLNUP: N5STA 2 -> 1) and
// walks the queue.
//
// The process here never stops by itself: FD 40 40 is TSET b.0 on a cell that is
// already set, C6 FD branches back to it. Same bytes as nd100x
// tests/test_mfbus_bridge.c.
// ============================================================================

using System.Threading;
using RetroCore.Abstractions.Chips; using RetroCore.SystemBus; using RetroCore.CPU.ND100.OldFramework.Chips;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Abstractions.Memory; using RetroCore.SystemBus;
using RetroCore.SystemBus.Memory; using RetroCore.Abstractions.Chips; using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.ND500;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.Buses.NDBus;
using NUnit.Framework;

namespace RetroCore.Buses.NDBus.Tests.ControllerOctobus
{
    [TestFixture]
    public class OctobusPreemptKickTests
    {
        private const ushort C = 0x8000, K = 0x0040;

        private static ushort Frame(ushort flags, byte station, byte info)
            => (ushort)(flags | ((station & 0x3F) << 8) | info);

        private const uint MPM_BASE = 0x00420000;
        private const uint MPM_SIZE = 0x40000;
        private const uint HEADER = MPM_BASE;
        private const uint EXT1 = MPM_BASE + 256;
        private const uint RING = MPM_BASE + 0x800;
        private const uint CTX = MPM_BASE + 0xA00;
        private const uint MSG = MPM_BASE + 0x1000;
        private const uint MSG2 = MPM_BASE + 0x1100;
        private const uint DATA_OFFSET = 0x2000;
        private const uint CODE_OFFSET = 0x3000;
        private const uint CODE = MPM_BASE + CODE_OFFSET;
        private const uint X5PRO = EXT1 + 6 * 2;
        private const ushort RING_SLOTS = 8;
        private const int CPU_NUMBER = 1;
        private const int PROCESS = 1;

        private static readonly byte[] Spin = { 0xFD, 0x40, 0x40, 0xC6, 0xFD };

        private RAM ram;
        private OctobusND5000Station station;
        private NDBusOctobus octobus;
        private CpuND500 cpu;
        private Nd500CpuProcessBridge bridge;

        [SetUp]
        public void Setup()
        {
            ram = new RAM(MPM_BASE, MPM_SIZE, "preempt-kick-mpm");
            station = new OctobusND5000Station();
            octobus = new NDBusOctobus(thumbwheel: 0);
            octobus.RegisterStation(station);
            station.AttachFabric(octobus.Fabric);
            station.AttachSharedMemory(ram, MPM_BASE, MPM_SIZE);
            station.ConfigureMailbox(HEADER, cpuNumber: CPU_NUMBER);
            station.Servicer.ContextBlockAreaBase = 0x800;   // the start of the register blocks, in SINTRAN's patched control store
            InitMailboxStructures();
            cpu = new CpuND500(new Registers(), new RetroCore.SystemBus.MachineBuilder().Memory().Ram(0, 64 * 1024 - 1, "RAM").Build());
            station.EnableKicks();
            bridge = station.AttachRealCpu(cpu, startRunThread: true);
            Nd500ProcessMemoryMapping.GrantLowDataSegment(cpu, ram, MPM_BASE);

            for (uint i = 0; i < Spin.Length; i++) ram.Write(CODE + i, Spin[i]);
            ram.Write(MPM_BASE + DATA_OFFSET, 0xFF);   // the semaphore the spin waits for, held
            WriteWord32(CTX + 0x00, CODE_OFFSET);      // P
            WriteWord32(CTX + 0x08, DATA_OFFSET);      // B
        }

        [TearDown]
        public void TearDown()
        {
            bridge?.Detach();
            cpu.OnRunThreadPark = null;
            cpu.StopRunThread(); // cooperative join, per the run thread's contract
        }

        private void WriteWord(uint a, ushort v) { ram.Write(a, (byte)(v >> 8)); ram.Write(a + 1, (byte)(v & 0xFF)); }
        private ushort ReadWord(uint a) => (ushort)((ram.Read(a) << 8) | ram.Read(a + 1));
        private void WriteWord32(uint a, uint v) { WriteWord(a, (ushort)(v >> 16)); WriteWord(a + 2, (ushort)(v & 0xFFFF)); }
        private uint ReadWord32(uint a) => ((uint)ReadWord(a) << 16) | ReadWord(a + 2);
        private ushort Status(uint msg) => (ushort)(ReadWord(msg + (uint)(N5MessageOffsets.N5STA * 2)) & 0x1FFF);

        private void InitMailboxStructures()
        {
            WriteWord(HEADER + 0 * 2, 0);
            WriteWord(HEADER + 3 * 2, 0);
            WriteWord(HEADER + 4 * 2, 0);
            WriteWord(HEADER + 5 * 2, RING_SLOTS);
            uint ringByteOffset = RING - MPM_BASE;
            WriteWord(HEADER + 6 * 2, (ushort)(ringByteOffset >> 16));
            WriteWord(HEADER + 7 * 2, (ushort)(ringByteOffset & 0xFFFF));
            WriteWord(EXT1 + 0, 0xFFFF); WriteWord(EXT1 + 2, 0xFFFF);
            WriteWord(EXT1 + 5 * 2, 0xFFFF); WriteWord(EXT1 + 6 * 2, 0xFFFF);
        }

        /// <summary>A 3START for <paramref name="process"/> at <paramref name="msg"/>, linked to <paramref name="next"/>.</summary>
        private void BuildStart(uint msg, int process, uint next)
        {
            uint link = next == 0 ? 0xFFFFFFFFu : next - MPM_BASE;
            WriteWord(msg + 0, (ushort)(link >> 16));
            WriteWord(msg + 2, (ushort)(link & 0xFFFF));
            WriteWord(msg + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            WriteWord(msg + (uint)(N5MessageOffsets.X5CPU * 2), (ushort)process);
            WriteWord(msg + (uint)(N5MessageOffsets.MICFU * 2), (ushort)N5MicroFunction.StartProcess);
        }

        /// <summary>Queue head := MSG, and kick 1 from the ND-100 to wake the parked CPU.</summary>
        private void QueueAndKick()
        {
            uint w = MSG - MPM_BASE;
            WriteWord(EXT1 + 0, (ushort)(w >> 16));
            WriteWord(EXT1 + 2, (ushort)(w & 0xFFFF));
            station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1);
        }

        private static bool WaitFor(System.Func<bool> condition, int milliseconds = 5000)
        {
            for (int i = 0; i < milliseconds / 5; i++)
            {
                if (condition()) return true;
                Thread.Sleep(5);
            }
            return condition();
        }

        private void StartTheSpin()
        {
            Assert.That(ReadWord(X5PRO), Is.EqualTo(0xFFFF), "X5PRO is -1 before any process runs");
            BuildStart(MSG, PROCESS, 0);
            QueueAndKick();
            Assert.That(WaitFor(() => ReadWord(X5PRO) == PROCESS), Is.True,
                "X5PRO names process 1 once the CPU executes it");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "the process is executing");
            Assert.That(Status(MSG), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "its message is WAITING, unanswered");
            Assert.That(bridge.Preempts, Is.EqualTo(0), "nothing has been preempted yet");
        }

        private void AssertPreemptedAndBack(string who)
        {
            Assert.That(WaitFor(() => bridge.Preempts == 1), Is.True,
                $"a kick from {who} took the running process off the CPU");
            Assert.That(WaitFor(() => bridge.PreemptResumes == 1), Is.True,
                "the walk the same kick caused found its message and the process executes again");
            Assert.That(WaitFor(() => ReadWord(X5PRO) == PROCESS), Is.True, "X5PRO names process 1 again");
            Assert.That(Status(MSG), Is.EqualTo((ushort)N5MessageStatus.Waiting),
                "and its message is WAITING again, still unanswered");
            uint savedP = ReadWord32(CTX + 0x00);
            Assert.That(savedP == CODE_OFFSET || savedP == CODE_OFFSET + 3, Is.True,
                $"the kick saved P into the context block, inside the spin (0x{savedP:X8})");
            Assert.That(ram.Read(MPM_BASE + DATA_OFFSET), Is.EqualTo(0xFF),
                "the semaphore is still held: the process did not start over and fall through");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "the process is executing");
            Assert.That(bridge.Preempts, Is.EqualTo(1), "one kick, one preempt");
        }

        [Test]
        public void X5Pro_NamesTheExecutingProcess()
        {
            StartTheSpin();   // the checks are in there: -1 before, 1 while it executes
            Assert.That(bridge.PreemptResumes, Is.EqualTo(0));
        }

        [Test]
        public void Kick1FromTheNd100_TakesTheProcessOff_AndItsOwnMessageBringsItBack()
        {
            StartTheSpin();
            station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1);
            AssertPreemptedAndBack("the ND-100");
        }

        [Test]
        public void Kick2FromAnotherNd5000_PreemptsToo()
        {
            StartTheSpin();
            // What SINTRAN's swapper on another CPU sends with WEXT: kick 2, source = its station.
            station.HandleFrame(Frame(C | K, 1, 2), sourceStation: 57);
            AssertPreemptedAndBack("station 071B");
        }

        [Test]
        public void AKickFromTheCpusOwnStation_TakesNothingOff()
        {
            StartTheSpin();
            station.HandleFrame(Frame(C | K, 1, 1), sourceStation: station.StationNumber);
            Thread.Sleep(300);
            Assert.That(bridge.Preempts, Is.EqualTo(0), "a CPU's kick to itself does not preempt it");
            Assert.That(ReadWord(X5PRO), Is.EqualTo(PROCESS), "X5PRO still names process 1");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }

        /// <summary>
        /// 5CPUN, word -6 of the message, is the CPU the message is assigned to. This station
        /// is CPU 1 (extension block = header + 1 * 256). The microprogram takes a message
        /// only when 5CPUN is its own number (MSG_LINK3, MICRO-5800-B30 015151-015154).
        /// </summary>
        [Test]
        public void AMessageAssignedToAnotherCpu_IsLeftInTheQueue_UntilItIsAssignedHere()
        {
            BuildStart(MSG, PROCESS, 0);
            WriteWord(MSG - 12, 2);                       // 5CPUN = 2: CPU 2's message
            QueueAndKick();
            Assert.That(WaitFor(() => station.Servicer.MessagesLeftForAnotherCpu >= 1), Is.True,
                "the walk reached the message and left it");
            Thread.Sleep(200);
            Assert.That(Status(MSG), Is.EqualTo((ushort)N5MessageStatus.ToNd500), "N5STA is still 1: not taken");
            Assert.That(ReadWord(X5PRO), Is.EqualTo(0xFFFF), "and nothing executes");

            WriteWord(MSG - 12, 1);                       // SINTRAN moves it to this CPU
            station.HandleFrame(Frame(C | K, 1, 1), sourceStation: 1);
            Assert.That(WaitFor(() => ReadWord(X5PRO) == PROCESS), Is.True, "now it is taken and the process executes");
        }

        [Test]
        public void AMessageForAnotherProcess_WaitsWhileTheCpuExecutes_AndIsNotAnswered()
        {
            Assert.That(ReadWord(X5PRO), Is.EqualTo(0xFFFF));
            BuildStart(MSG, PROCESS, MSG2);     // process 1, then process 2, in one queue
            BuildStart(MSG2, 2, 0);
            QueueAndKick();

            Assert.That(WaitFor(() => ReadWord(X5PRO) == PROCESS), Is.True, "process 1 executes");
            Assert.That(WaitFor(() => station.Servicer.WalksStoppedAtExecutingCpu >= 1), Is.True,
                "the walk ended when its first message had started process 1");
            Thread.Sleep(200);
            Assert.That(Status(MSG2), Is.EqualTo((ushort)N5MessageStatus.ToNd500),
                "the message for process 2 is still in the queue, untouched: not taken, not answered");
            Assert.That(bridge.DeferredMessages, Is.EqualTo(0), "it was never looked at, so it was not deferred either");
            Assert.That(ReadWord(X5PRO), Is.EqualTo(PROCESS), "X5PRO still names process 1");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "and process 1 still executes");
        }
    }
}
