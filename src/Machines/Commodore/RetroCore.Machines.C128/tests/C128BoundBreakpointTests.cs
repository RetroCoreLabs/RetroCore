//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Iec;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Dap.Server.Hosting;
using RetroCore.Devices.IEC;
using RetroCore.Machines.Base;
using RetroCore.Testing;
using Thread = RetroCore.Debugger.Dap.Protocol.Types.Thread;

namespace RetroCore.Machines.C128.Tests
{
    /// <summary>
    /// One debugger connection for all processors of the C128: the 8502, the Z80 and the 6502 in a drive.
    /// </summary>
    /// <remarks>
    /// The 8502's program at 1300 is LDA #0, STA $D505, NOP, JMP to itself: the MMU's mode register with bit 0 clear gives
    /// the bus to the Z80. The Z80's program at 1400 is NOP, NOP, LD HL,1500, LD (HL),55, NOP, JR to itself.
    /// </remarks>
    [TestFixture]
    public sealed class C128BoundBreakpointTests
    {
        private const uint Program8502 = 0x1300;
        private const uint ProgramZ80 = 0x1400;
        private const uint AfterZ80Write = ProgramZ80 + 7;
        private const uint Data = 0x1500;

        private static readonly byte[] s_8502Code = { 0xA9, 0x00, 0x8D, 0x05, 0xD5, 0xEA, 0x4C, 0x06, 0x13 };
        private static readonly byte[] s_z80Code = { 0x00, 0x00, 0x21, 0x00, 0x15, 0x36, 0x55, 0x00, 0x18, 0xFE };

        private readonly List<StoppedEventBody> _stops = new List<StoppedEventBody>();
        private readonly List<BreakpointEventBody> _changes = new List<BreakpointEventBody>();
        private C128Machine _c128 = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _c128 = C128TestSupport.BuildBootMachine();
            _c128.Cpu.TurboMode = true;
            _c128.Run(2_000_000);
            Assert.That(_c128.IsZ80Active, Is.False, "the 8502 runs BASIC");
            _session = new DapDebugSession();
            _session.Attach(_c128);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _stops.Clear();
            _changes.Clear();
            _client.Stopped += _stops.Add;
            _client.BreakpointChanged += _changes.Add;
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
            _c128.Dispose();
        }

        private void LoadBothPrograms()
        {
            for (int i = 0; i < s_8502Code.Length; i++) _c128.Cpu.WriteByteForDebugger(Program8502 + (uint)i, s_8502Code[i]);
            for (int i = 0; i < s_z80Code.Length; i++) _c128.Cpu.WriteByteForDebugger(ProgramZ80 + (uint)i, s_z80Code[i]);
            Assert.That(_c128.Cpu.TryGotoAddress(Program8502, out string? error), Is.True, error);
            Assert.That(_c128.Z80.TryGotoAddress(ProgramZ80, out error), Is.True, error);
        }

        private Breakpoint Set(string reference, string? processor = null)
        {
            Breakpoint answer = _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = reference, Processor = processor }).Breakpoints[0];
            Assert.That(answer.Verified, Is.True, answer.Message);
            return answer;
        }

        private int ThreadOf(string name)
        {
            List<Thread> threads = _client.Threads().Threads;
            for (int i = 0; i < threads.Count; i++)
            {
                if (threads[i].Name.Contains(name)) return threads[i].Id;
            }
            Assert.Fail("no thread for " + name);
            return 0;
        }

        /// <summary>
        /// Physical addresses on the 8502, which has no address translation of its own.
        /// </summary>
        [Test]
        public void OnThe8502_ThePhysicalAddressIsTheProgramsOwn()
        {
            _session.Detach();
            new BoundBreakpointCheck(_c128, _c128.Cpu, LogicalAccessProgram.For6502(Program8502, ProgramZ80)) { PhysicalCode = Program8502 }.Run();
        }

        /// <summary>
        /// The processors are threads, the 8502 the first one.
        /// </summary>
        [Test]
        public void EachProcessorIsAThread()
        {
            List<Thread> threads = _client.Threads().Threads;
            Assert.That(threads, Has.Count.EqualTo(2));
            Assert.That(threads[0].Id, Is.EqualTo(1));
            Assert.That(ThreadOf("8502"), Is.EqualTo(1));
            Assert.That(ThreadOf("z80"), Is.EqualTo(2));

            List<ProcessorInfo> processors = ((ListProcessorsResponseBody)_client.SendRequest(DapCommands.ListProcessors, new ListProcessorsRequest()).Body!).Processors;
            Assert.That(processors, Has.Count.EqualTo(2));
            Assert.That(processors[0].Name, Is.EqualTo("8502"));
            Assert.That(processors[0].Primary, Is.True);
            Assert.That(processors[1].Name, Is.EqualTo("z80"));
            Assert.That(processors[1].ThreadId, Is.EqualTo(2));
        }

        /// <summary>
        /// A break point on the Z80 stops there and names the Z80; the 8502 at the same address does not stop.
        /// </summary>
        /// <param name="reference">
        /// The address.
        /// </param>
        /// <param name="processor">
        /// The processor in the field, or null.
        /// </param>
        [TestCase("z80/0x1401", null)]
        [TestCase("z80/phys:0x1401", null)]
        [TestCase("0x1401", "z80")]
        public void ABreakpointOnTheZ80_StopsTheZ80(string reference, string? processor)
        {
            LoadBothPrograms();
            Breakpoint set = Set(reference, processor);
            Assert.That(set.Processor, Is.EqualTo("z80"));
            Assert.That(set.InstructionReference, Does.StartWith("z80/"));

            _c128.Run(200);

            Assert.That(_c128.IsZ80Active, Is.True);
            Assert.That(_c128.Z80.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 1));
            int thread = ThreadOf("z80");
            StoppedEventBody stop = StopOf(thread);
            Assert.That(stop.Reason, Is.EqualTo(DapStopReason.InstructionBreakpoint).Or.EqualTo(DapStopReason.Breakpoint));
            Assert.That(stop.HitBreakpointIds, Is.EqualTo(new[] { set.Id }));

            Assert.That(_client.StackTrace(thread).StackFrames[0].InstructionPointerReference, Does.EndWith("1401"));
            Assert.That(_client.StackTrace(1).StackFrames[0].InstructionPointerReference, Does.EndWith("1305"), "the 8502 waits behind its store");

            _c128.Run(200);
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 1), "stands still");

            _stops.Clear();
            _client.StepIn(thread);
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 2), "one instruction of the Z80");
            Assert.That(StopOf(thread).Reason, Is.EqualTo(DapStopReason.Step));

            _client.Continue(thread);
            _c128.Run(200);
            Assert.That(_c128.Z80.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 8), "the program went on to its end");
        }

        /// <summary>
        /// Step over and step out of the Z80 let the machine run and hold it behind the call. A client that then goes leaves
        /// it running.
        /// </summary>
        /// <param name="over">
        /// True for step over, false for step out.
        /// </param>
        [TestCase(true)]
        [TestCase(false)]
        public void AStepOfTheZ80_RunsToTheEndOfTheCall(bool over)
        {
            Host host = new Host();
            _session.MachineHost = host;
            LoadBothPrograms();
            // LD SP,1700; CALL 1410; NOP; JR to itself. The subroutine: LD HL,1500; INC (HL); RET.
            byte[] program = { 0x31, 0x00, 0x17, 0xCD, 0x10, 0x14, 0x00, 0x18, 0xFE, 0, 0, 0, 0, 0, 0, 0, 0x21, 0x00, 0x15, 0x34, 0xC9 };
            for (int i = 0; i < program.Length; i++) _c128.Cpu.WriteByteForDebugger(ProgramZ80 + (uint)i, program[i]);
            _c128.Cpu.WriteByteForDebugger(Data, 0);
            Set(over ? "z80/0x1403" : "z80/0x1413");
            RunWhileLetRun(host);
            int thread = ThreadOf("z80");
            Assert.That(StopOf(thread).Reason, Is.EqualTo(DapStopReason.Breakpoint));
            Assert.That(host.IsRunning, Is.False);
            _client.SetInstructionBreakpoints();
            _stops.Clear();

            if (over) _client.Next(thread, SteppingGranularity.Instruction);
            else _client.StepOut(thread);
            Assert.That(host.IsRunning, Is.True);
            RunWhileLetRun(host);

            Assert.That(_stops, Has.Count.EqualTo(1));
            Assert.That(StopOf(thread).Reason, Is.EqualTo(DapStopReason.Step));
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 6));
            Assert.That(_c128.Cpu.ReadByteForDebugger(Data), Is.EqualTo(1));
            Assert.That(_c128.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "the 8502 is held");
            Assert.That(host.IsRunning, Is.False);

            _client.Disconnect();
            Assert.That(host.IsRunning, Is.True);
            RunWhileLetRun(host);
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 7));
        }

        /// <summary>
        /// A client goes while its step over a call is under way: neither processor stops at the end of it.
        /// </summary>
        /// <param name="z80">
        /// True for a step of the Z80, the processor the session makes a second one for; false for the 8502.
        /// </param>
        /// <param name="clean">
        /// True when the client says goodbye.
        /// </param>
        /// <param name="anotherStays">
        /// True when a second client stays connected.
        /// </param>
        [Test]
        public void AClientGoesDuringItsStep_TheMachineRunsOn([Values] bool z80, [Values] bool clean, [Values] bool anotherStays)
        {
            Host host = new Host();
            _session.MachineHost = host;
            LoadBothPrograms();
            if (z80)
            {
                // LD SP,1700; CALL 1410; NOP; JR to itself. The subroutine: RET.
                byte[] program = { 0x31, 0x00, 0x17, 0xCD, 0x10, 0x14, 0x00, 0x18, 0xFE, 0, 0, 0, 0, 0, 0, 0, 0xC9 };
                for (int i = 0; i < program.Length; i++) _c128.Cpu.WriteByteForDebugger(ProgramZ80 + (uint)i, program[i]);
            }
            else
            {
                // JSR 1310; NOP; JMP to itself. The subroutine: RTS.
                byte[] program = { 0x20, 0x10, 0x13, 0xEA, 0x4C, 0x04, 0x13, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x60 };
                for (int i = 0; i < program.Length; i++) _c128.Cpu.WriteByteForDebugger(Program8502 + (uint)i, program[i]);
            }
            // The other clients are on a network connection; the test's own one listens in this program.
            if (!anotherStays)
            {
                _client.Dispose();
                _transport.Dispose();
            }
            _session.StartTcp(0);
            TcpTransport transport = new TcpTransport("127.0.0.1", _session.TcpPort);
            using DapClient client = new DapClient(transport);
            transport.Open();
            client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = z80 ? "z80/0x1403" : "0x1300" });
            CpuBase cpu = z80 ? _c128.Z80 : _c128.Cpu;
            RunWhileLetRun(host);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            client.SetInstructionBreakpoints();
            client.Next(z80 ? 2 : 1, SteppingGranularity.Instruction);
            Assert.That(host.IsRunning, Is.True);

            if (clean) client.Disconnect();
            transport.Dispose();
            Assert.That(System.Threading.SpinWait.SpinUntil(ClientHasGone, 20_000), Is.True);
            _stops.Clear();
            RunWhileLetRun(host);

            Assert.That(host.IsRunning, Is.True, "nobody is there to let the machine run again");
            Assert.That(cpu.BreakpointAddress, Is.EqualTo(z80 ? ProgramZ80 + 7 : Program8502 + 4), "the program went on to its end");
            Assert.That(_stops, Is.Empty);
        }

        private bool ClientHasGone()
        {
            RetroCore.Debugger.Dap.Server.Monitoring.DapActivityEntry[] entries = _session.ActivityLog.GetSnapshot();
            return System.Array.Exists(entries, static entry => entry.Command == "client.disconnected");
        }

        private void RunWhileLetRun(Host host)
        {
            for (int i = 0; i < 20 && host.IsRunning; i++) _c128.Run(50);
        }

        private sealed class Host : IDapMachineHost
        {
            public bool IsRunning { get; private set; } = true;

            public void SetRunning(bool run) => IsRunning = run;

            public void RunBetweenSlices(DapMachineWork work) => work();
        }

        /// <summary>
        /// Continue starts the processor that stopped, whichever thread it names: the machine goes on as a whole.
        /// </summary>
        /// <param name="thread">
        /// The thread in the request.
        /// </param>
        [TestCase(1)]
        [TestCase(2)]
        public void Continue_StartsEveryProcessor(int thread)
        {
            LoadBothPrograms();
            Set("z80/0x1401");
            _c128.Run(200);
            Assert.That(_c128.Z80.StopMode, Is.EqualTo(StopMode.PAUSED));

            _client.Continue(thread);
            Assert.That(_c128.Z80.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(_c128.Cpu.StopMode, Is.EqualTo(StopMode.NONE));

            _c128.Run(200);
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 8));
        }

        /// <summary>
        /// The same address on the other processor is another break point.
        /// </summary>
        [Test]
        public void ABreakpointOnThe8502_DoesNotStopTheZ80()
        {
            LoadBothPrograms();
            Breakpoint plain = Set("0x1401");
            Assert.That(plain.Processor, Is.EqualTo("8502"));

            _c128.Run(200);

            Assert.That(_c128.IsZ80Active, Is.True);
            Assert.That(_stops, Is.Empty);
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(ProgramZ80 + 8));
        }

        /// <summary>
        /// Break points of both processors in one list, answered in the order they were sent.
        /// </summary>
        [Test]
        public void OneList_SetsBothProcessors_InOrder()
        {
            LoadBothPrograms();
            List<Breakpoint> set = _client.SetInstructionBreakpoints(
                new InstructionBreakpoint { InstructionReference = "z80/0x1401" },
                new InstructionBreakpoint { InstructionReference = "0x1305" },
                new InstructionBreakpoint { InstructionReference = "nothere/0x1305" }).Breakpoints;
            Assert.That(set[0].Processor, Is.EqualTo("z80"));
            Assert.That(set[1].Processor, Is.EqualTo("8502"));
            Assert.That(set[2].Verified, Is.False);
            Assert.That(set[2].Message, Does.Contain("8502").And.Contain("z80"), "the names there are");
            Assert.That(set[0].Id, Is.Not.EqualTo(set[1].Id));

            // Clearing one processor's leaves nothing behind on the other.
            Assert.That(_client.SetInstructionBreakpoints().Breakpoints, Is.Empty);
            _c128.Run(200);
            Assert.That(_stops, Is.Empty);
        }

        /// <summary>
        /// A break point on data that only the Z80's accesses stop.
        /// </summary>
        /// <param name="reference">
        /// The address.
        /// </param>
        /// <param name="stops">
        /// Whether the Z80's write stops the machine.
        /// </param>
        [TestCase("z80/0x1500", true)]
        [TestCase("z80/phys:0x1500", true)]
        [TestCase("8502/0x1500", false)]
        [TestCase("8502/phys:0x1500", false)]
        public void ADataBreakpoint_CountsTheAccessesOfItsProcessor(string reference, bool stops)
        {
            LoadBothPrograms();
            Breakpoint set = _client.SetDataBreakpoints(new DataBreakpoint { DataId = reference, AccessType = DapDataAccessType.Write }).Breakpoints[0];
            Assert.That(set.Verified, Is.True, set.Message);
            Assert.That(set.Processor, Is.EqualTo(reference.Substring(0, reference.IndexOf('/'))));

            _c128.Run(200);

            Assert.That(_c128.Cpu.ReadByteForDebugger(Data), Is.EqualTo(0x55), "the write is done");
            if (!stops)
            {
                Assert.That(_stops, Is.Empty);
                return;
            }
            Assert.That(_c128.Z80.CpuRegisters!.PC, Is.EqualTo(AfterZ80Write));
            Assert.That(StopOf(ThreadOf("z80")).Reason, Is.EqualTo(DapStopReason.DataBreakpoint));
        }

        /// <summary>
        /// A processor with a port of its own is debugged there, and the answer names the port.
        /// </summary>
        [Test]
        public void AProcessorWithItsOwnPort_IsRefusedHere()
        {
            using MultiCpuDapCoordinator coordinator = new MultiCpuDapCoordinator();
            int port = coordinator.EnableCpu(_c128, "z80", 0);
            Breakpoint answer = _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "z80/0x1401" }).Breakpoints[0];
            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Does.Contain(port.ToString()));
        }

        /// <summary>
        /// The drive's processor stops at a break point, the machine comes back from the run, and the drive goes on. Its
        /// break points end with the drive.
        /// </summary>
        [Test]
        public void ABreakpointInTheDrive_StopsTheMachine_AndEndsWithTheDrive()
        {
            C128TestSupport.RequireDriveRom("1571");
            Assert.That(((IIecBusMachine)_c128).AttachIecDevice(8, IecDeviceFactory.KindLle1571), Is.True);
            CpuBase drive = DriveCpu();
            _c128.Run(300_000);
            uint loop = LowestAddressOfTheIdleLoop(drive);
            Breakpoint set = Set("drive8/0x" + loop.ToString("X"));

            _c128.Run(300_000);

            Assert.That(drive.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(drive.CpuRegisters!.PC, Is.EqualTo(loop));
            int thread = ThreadOf("drive8");
            Assert.That(StopOf(thread).HitBreakpointIds, Is.EqualTo(new[] { set.Id }));
            Assert.That(_c128.RunState, Is.EqualTo(MachineRunState.Paused), "the run ended at once");
            Assert.That(_c128.Cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "the 8502 is held");
            WholeMachineStopsCheck.StandsStill(_c128);

            _client.StepIn(thread);
            Assert.That(drive.CpuRegisters!.PC, Is.Not.EqualTo(loop));
            _stops.Clear();
            _client.Continue(thread);
            _c128.Run(300_000);
            Assert.That(StopOf(thread).HitBreakpointIds, Is.EqualTo(new[] { set.Id }), "round the loop once more");

            _client.Continue(thread);
            _changes.Clear();
            ((IIecBusMachine)_c128).DetachIecDevice(8);
            Assert.That(_client.Threads().Threads, Has.Count.EqualTo(2));
            Assert.That(_changes, Has.Count.EqualTo(1));
            Assert.That(_changes[0].Reason, Is.EqualTo(DapBreakpointEventReason.Removed));
            Assert.That(_changes[0].Breakpoint.Id, Is.EqualTo(set.Id));
        }

        private CpuBase DriveCpu()
        {
            IReadOnlyList<DebuggableCpu> all = _c128.GetDebuggableCpus();
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Name == "drive8") return all[i].Cpu;
            }
            Assert.Fail("no drive8");
            return null!;
        }

        private uint LowestAddressOfTheIdleLoop(CpuBase drive)
        {
            uint lowest = uint.MaxValue;
            for (int i = 0; i < 5000; i++)
            {
                _c128.Run(1);
                uint now = drive.CpuRegisters!.PC;
                if (now < lowest) lowest = now;
            }
            return lowest;
        }

        private StoppedEventBody StopOf(int thread)
        {
            for (int i = 0; i < _stops.Count; i++)
            {
                if (_stops[i].ThreadId == thread) return _stops[i];
            }
            Assert.Fail("no stop of thread " + thread);
            return null!;
        }
    }
}
