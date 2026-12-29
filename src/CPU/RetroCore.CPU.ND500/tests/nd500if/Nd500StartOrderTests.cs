//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
#nullable enable
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions;
using RetroCore.Buses.NDBus.Memory; using RetroCore.CPU.ND500.SharedMemory;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND500.Servicer;
using RetroCore.SystemBus.Memory;

namespace RetroCore.CPU.ND500.Tests
{
    /// <summary>
    /// A process that is started or resumed may run only when all of its state is in place.
    /// </summary>
    /// <remarks>
    /// On the 3022 interface SINTRAN's message is handled on the ND-100's thread, while the ND-500
    /// runs on a thread of its own and looks all the time whether it may run. If the processor is
    /// marked as running half way through, its first instruction can run, fault and be reported
    /// before the bridge knows which process it loaded: the fault then goes into another process's
    /// message. Seen on 29 December 2026 as SINTRAN's "Illegal physical segment", about once in
    /// thirty starts.
    /// <para>
    /// The first five tests use no thread. The stand-in for the shared memory looks at the processor at every
    /// access the hand-over makes; at none of them may the processor already be running.
    /// </para>
    /// </remarks>
    [TestFixture]
    [Category("ND500")]
    [Category("ND500IF")]
    public sealed class Nd500StartOrderTests
    {
        /// <summary>The shared memory, which notes every access made while the processor may run.</summary>
        private sealed class WatchingHost : IServicerHost
        {
            /// <summary>
            /// Where SINTRAN's patched control store says the register blocks start; 0 = not loaded.
            /// </summary>
            public uint RegisterBlockStart = 0x800;

            public bool TryGetContextBlockAreaBase(out uint byteBase)
            {
                byteBase = RegisterBlockStart;
                return byteBase != 0;
            }

            private readonly Dictionary<uint, ushort> _memory = new Dictionary<uint, ushort>();

            /// <summary>The processor to look at; null while the test sets things up.</summary>
            public CpuND500? Watched;

            /// <summary>The accesses made while the hand-over was watched.</summary>
            public int Accesses;

            /// <summary>Those made while the processor was marked as running.</summary>
            public readonly List<string> WhileRunning = new List<string>();

            public ushort ReadNd100Word(uint byteAddress)
            {
                Look("read", byteAddress);
                return _memory.TryGetValue(byteAddress, out ushort value) ? value : (ushort)0;
            }

            public void WriteNd100Word(uint byteAddress, ushort value)
            {
                Look("write", byteAddress);
                _memory[byteAddress] = value;
            }

            public uint Nd500AddressBase => 0;
            public uint MailboxHeaderBase => 0x3000;
            public uint CpuExtensionBlockBase => 0x3100;
            public bool TryTakeSemaphore(uint byteAddress) => true;
            public void ReleaseSemaphore(uint byteAddress) { }
            public void AnswerWritten(uint messageByteAddress) { }
            public void ServicerLog(string message) { }

            /// <summary>"This process is about to run", written into the processor's block.</summary>
            public void WriteCurrentProcess(int processNumber)
            {
                if (Watched == null) return;
                Accesses++;
                Noted = processNumber;
                if (Watched.StopMode == StopMode.NONE) WhileRunning.Add("process " + processNumber + " noted");
            }

            /// <summary>The process last noted.</summary>
            public int Noted = -1;

            /// <summary>Look at the note of the process only, not at every word.</summary>
            public bool OnlyTheNote;

            private void Look(string what, uint byteAddress)
            {
                if (Watched == null || OnlyTheNote) return;
                Accesses++;
                if (Watched.StopMode == StopMode.NONE) WhileRunning.Add(what + " 0x" + byteAddress.ToString("X4"));
            }
        }

        private const uint MpmBase = 0x00420000;
        private const uint MpmSize = 0x10000;
        private const uint Message = 0x2600;
        private const uint NextMessage = 0x2800;
        private const uint ContextOfProcess0 = 0x900;   // 0o4000 + 0o400 * (process + 1), in bytes
        private const uint ContextOfProcess1 = 0xA00;
        private const uint StartOfProcess0 = 0x00020000;
        private const uint StartOfProcess1 = 0x00028000;

        private WatchingHost _host = null!;
        private Nd500MicrocodeServicer _servicer = null!;
        private Nd500CpuProcessBridge _bridge = null!;
        private CpuND500 _cpu = null!;
        private RAM _mpm = null!;

        private void Build(Nd500Generation generation)
        {
            _host = new WatchingHost();
            _servicer = new Nd500MicrocodeServicer(_host, generation);
            _cpu = new CpuND500(new Registers(), TestMemory.Create(1024 * 1024));
            _mpm = new RAM(MpmBase, MpmSize, "start-order-mpm");
            _cpu.SetMpmMemory(_mpm, MpmSize);
            _bridge = new Nd500CpuProcessBridge(_cpu, _servicer);
            WriteContext(ContextOfProcess0, StartOfProcess0);
            WriteContext(ContextOfProcess1, StartOfProcess1);
        }

        private void WriteContext(uint context, uint p)
        {
            for (int i = 0; i < 4; i++) _mpm.Write(MpmBase + context + (uint)i, (byte)(p >> (24 - 8 * i)));
        }

        private void WriteMessage(ushort process, N5MicroFunction function, uint at = Message)
        {
            _host.WriteNd100Word(at + 0, 0xFFFF);   // LINK = -1
            _host.WriteNd100Word(at + 2, 0xFFFF);
            _host.WriteNd100Word(at + (uint)(N5MessageOffsets.N5STA * 2), (ushort)N5MessageStatus.ToNd500);
            _host.WriteNd100Word(at + (uint)(N5MessageOffsets.X5CPU * 2), process);
            _host.WriteNd100Word(at + (uint)(N5MessageOffsets.MICFU * 2), (ushort)function);
        }

        /// <summary>
        /// Stands between the processor and the bridge. When the bridge has told SINTRAN of the first
        /// stop, it lets SINTRAN's next message come in at once, on another thread.
        /// </summary>
        private sealed class NextMessageAtOnce : ITrapSink
        {
            private readonly Nd500StartOrderTests _test;
            private readonly System.Threading.Thread _nd100;

            public NextMessageAtOnce(Nd500StartOrderTests test)
            {
                _test = test;
                _nd100 = new System.Threading.Thread(Serve) { IsBackground = true, Name = "test-nd100" };
            }

            private void Serve() => _test._servicer.ProcessChain(NextMessage);

            /// <summary>The next message was carried out while the instruction was still being ended.</summary>
            public bool CameIn;

            public bool FirstTaken;

            /// <summary>Where the processor stopped the second time.</summary>
            public uint SecondStop;

            public readonly System.Threading.ManualResetEventSlim StoppedAgain = new System.Threading.ManualResetEventSlim();

            public bool OnUnhandledTrap(ushort trapNumber, uint trappingPc, uint trapAddress)
            {
                bool taken = _test._bridge.OnUnhandledTrap(trapNumber, trappingPc, trapAddress);
                if (!FirstTaken)
                {
                    FirstTaken = taken;
                    _nd100.Start();
                    CameIn = _nd100.Join(300);
                }
                else if (!StoppedAgain.IsSet)
                {
                    SecondStop = trappingPc;
                    StoppedAgain.Set();
                }
                return taken;
            }

            public bool WaitForTheNd100() => _nd100.Join(5000);
        }

        /// <summary>
        /// SINTRAN may answer a stop at once. Its next message must still wait until the instruction
        /// that stopped has ended: the end of an instruction writes registers, and those would then be
        /// the registers of the process the message has just loaded.
        /// </summary>
        [Test]
        public void NextProcess_IsLoaded_OnlyWhenTheStoppedInstructionHasEnded()
        {
            Build(Nd500Generation.ND5000);
            WriteMessage(0, N5MicroFunction.StartProcess);
            WriteMessage(1, N5MicroFunction.StartProcess, NextMessage);
            NextMessageAtOnce between = new NextMessageAtOnce(this);
            _cpu.TrapSink = between;
            _cpu.EnterStopMode(StopMode.WAIT, "");
            _cpu.StartRunThread("start-order-cpu");
            try
            {
                _servicer.ProcessChain(Message);   // process 0 runs into empty memory and stops

                Assert.That(between.StoppedAgain.Wait(10000), Is.True, "process 1 ran and stopped as well");
                Assert.That(between.WaitForTheNd100(), Is.True);
                Assert.That(between.FirstTaken, Is.True, "the first stop went to SINTRAN");
                Assert.That(between.CameIn, Is.False, "the next process was loaded in the middle of an instruction");
                Assert.That(between.SecondStop, Is.EqualTo(StartOfProcess1));
            }
            finally
            {
                _cpu.StopRunThread();
            }
        }

        /// <summary>Process 0 is loaded and has stopped on a page fault; process 1 is the one the message names.</summary>
        private void ParkProcess0_AndNameProcess1(N5MicroFunction function)
        {
            Build(Nd500Generation.ND5000);
            WriteMessage(0, N5MicroFunction.StartProcess);
            _servicer.ProcessChain(Message);
            Assert.That(_cpu.regs.PC, Is.EqualTo(StartOfProcess0), "process 0 started");
            _cpu.RaiseTrap(CpuND500.TrapCondition.PGF, trapAddress: StartOfProcess0, dataAddress: 0x00345678);
            Assert.That(_cpu.StopMode & StopMode.WAIT, Is.EqualTo(StopMode.WAIT), "process 0 stopped");
            WriteMessage(1, function);
            _host.Watched = _cpu;
        }

        private void AssertNothingWasDoneWhileRunning(uint expectedP)
        {
            _host.Watched = null;
            Assert.That(_host.Accesses, Is.GreaterThan(0), "the hand-over was seen");
            Assert.That(_host.WhileRunning, Is.Empty, "part of the hand-over was done with the processor already running");
            Assert.That(_cpu.StopMode, Is.EqualTo(StopMode.NONE), "running afterwards");
            Assert.That(_cpu.regs.PC, Is.EqualTo(expectedP));
        }

        [Test]
        public void ContinueAfterMonitorCall_OfAnotherProcess_RunsWhenTheAnswerIsIn()
        {
            ParkProcess0_AndNameProcess1(N5MicroFunction.MonitorCallContinue);

            Assert.That(_bridge.OnMonitorCallRestart(Message, 7, true, new uint[0], new uint[0]), Is.True);

            AssertNothingWasDoneWhileRunning(StartOfProcess1);
            Assert.That(_cpu.regs.I1, Is.EqualTo(7u));
        }

        [Test]
        public void ContinueAfterMonitorCallWithData_OfAnotherProcess_RunsWhenTheAnswerIsIn()
        {
            ParkProcess0_AndNameProcess1(N5MicroFunction.WaitMonitorCall);

            Assert.That(_bridge.OnWaitMonitorCallRestart(Message, 7, true, new uint[0], new uint[0], 0, new byte[0]), Is.True);

            AssertNothingWasDoneWhileRunning(StartOfProcess1);
        }

        [Test]
        public void ContinueAfterFault_OfAnotherProcess_RunsWhenTheProcessIsNoted()
        {
            ParkProcess0_AndNameProcess1(N5MicroFunction.TrapContinue);

            Assert.That(_bridge.OnStartProcessND5000(Message, (ushort)N5MicroFunction.TrapContinue, ContextOfProcess1), Is.True);

            AssertNothingWasDoneWhileRunning(StartOfProcess1);
        }

        [Test]
        public void Start_OnTheNd5000_RunsWhenTheProcessIsNoted()
        {
            Build(Nd500Generation.ND5000);
            WriteMessage(1, N5MicroFunction.StartProcess);
            _cpu.EnterStopMode(StopMode.WAIT, "");
            _host.Watched = _cpu;

            Assert.That(_bridge.OnStartProcessND5000(Message, (ushort)N5MicroFunction.StartProcess, ContextOfProcess1), Is.True);

            AssertNothingWasDoneWhileRunning(StartOfProcess1);
        }

        [Test]
        public void Start_OnTheNd500_RunsWhenTheProcessIsNoted()
        {
            Build(Nd500Generation.ND500);
            _cpu.EnterStopMode(StopMode.WAIT, "");
            WriteMessage(0, N5MicroFunction.StartProcess);
            _host.OnlyTheNote = true;   // the message itself is marked after the start, by the same thread
            _host.Watched = _cpu;

            _servicer.ProcessChain(Message);

            Assert.That(_host.Noted, Is.EqualTo(0));
            AssertNothingWasDoneWhileRunning(StartOfProcess0);
        }
    }
}
