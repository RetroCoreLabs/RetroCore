//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Scheduler;
using RetroCore.SystemBus;

namespace RetroCore.CPU.MC68K.Tests
{
    /// <summary>
    /// The shared run loop with a 68000 that reports its clocks: every kind of stop leaves the
    /// scheduler and the CPU at the same clock, and the debugger's steps do what they say.
    /// </summary>
    [TestFixture]
    public class ScheduledRunTests
    {
        /// <summary>
        /// 1 MB of RAM and a 68000 at 7.09379 MHz.
        /// </summary>
        private sealed class ClockedMachine : MachineBase
        {
            private readonly MC68KCpu _cpu;

            public ClockedMachine() : this(new MachineBuilder().WithCpuType(CpuArchitecture.MC68000)
                .Memory().Ram(0, 0xFFFFF, "RAM").Build())
            {
            }

            private ClockedMachine(SystemBus.SystemBus bus) : base(bus, new MC68KCpu(bus))
            {
                _cpu = (MC68KCpu)Cpu;
                EnableDeviceScheduler(7_093_790);
                _cpu.AttachAccessClock(new CpuAccessClock(DeviceScheduler!));
            }

            public MC68KCpu Processor => _cpu;

            private readonly struct Step : IScheduledCpuStep
            {
                private readonly MC68KCpu _cpu;
                public Step(MC68KCpu cpu) => _cpu = cpu;
                public void Execute() => _cpu.ExecuteOneSafe();
            }

            public override long Run(int maxInstructions) => RunScheduled(new Step(_cpu), maxInstructions);

            public override void Reset() => _cpu.Reset();
        }

        private ClockedMachine _machine = null!;
        private DapDebugSession _session = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            if (!MC68KCpu.CountsCycles) Assert.Ignore("Needs the build that counts cycles (-p:FastMode=false).");
            _machine = new ClockedMachine();
            _machine.Bus.WriteMemory32(0, 0x8000);
            _machine.Bus.WriteMemory32(4, 0x1000);
            // $1000 JSR $2000 ; $1006 MOVEQ #1,D1 ; $1008 BSR.S $1010 ; $100A TRAP #0 ; $100C BRA *
            Write(0x1000, 0x4EB9, 0x0000, 0x2000, 0x7201, 0x6106, 0x4E40, 0x60FE);
            Write(0x1010, 0x5282, 0x4E75);                    // ADDQ.L #1,D2 ; RTS
            Write(0x2000, 0x5280, 0x5280, 0x5280, 0x4E75);    // ADDQ.L #1,D0 three times ; RTS
            Write(0x3000, 0x5283, 0x4E73);                    // ADDQ.L #1,D3 ; RTE
            _machine.Bus.WriteMemory32(32 * 4, 0x3000);
            _machine.Reset();

            _session = new DapDebugSession();
            _session.Attach(_machine);
            InProcessTransport transport = new InProcessTransport(_session);
            _client = new DapClient(transport);
            transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client?.Dispose();
            _session?.Dispose();
        }

        private void Write(uint address, params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++) _machine.Bus.WriteMemory16(address + (uint)(2 * i), words[i]);
        }

        private uint Pc => _machine.Processor.State.PC;

        private void AssertSameClock() =>
            Assert.That(_machine.DeviceScheduler!.CurrentTick, Is.EqualTo(_machine.Cpu.TotalCycles));

        private void Request(string command)
        {
            DapResponse response = _client.SendRequest<object>(command, null);
            Assert.That(response.Success, Is.True, response.Message);
        }

        // Next in front of a call only starts the machine, as step out does; the host then runs it.
        private void StepOver()
        {
            Request(DapCommands.Next);
            if (_machine.Cpu.StopMode == StopMode.NONE && _machine.Processor.TryGetStepOverTarget(out _)) _machine.Run(1000);
        }

        [Test]
        public void ABreakpoint_StopsInFrontOfTheInstruction_AndNoTimePasses()
        {
            _client.SendRequest(DapCommands.SetInstructionBreakpoints, new SetInstructionBreakpointsRequest
            {
                Breakpoints = new List<InstructionBreakpoint> { new InstructionBreakpoint { InstructionReference = "0x2002" } },
            });
            _machine.Cpu.ClearStopMode();

            long executed = _machine.Run(1000);

            Assert.That(Pc, Is.EqualTo(0x2002u));
            Assert.That(executed, Is.EqualTo(2));
            Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(_machine.Cpu.TotalCycles, Is.EqualTo(20 + 8), "JSR (xxx).L and ADDQ.L #1,D0");
            AssertSameClock();
        }

        [Test]
        public void StepIn_RunsOneInstruction()
        {
            Request(DapCommands.StepIn);
            Assert.That(Pc, Is.EqualTo(0x2000u));
            AssertSameClock();
        }

        [Test]
        public void StepOver_RunsTheWholeSubroutineOrTrap()
        {
            StepOver();   // JSR
            Assert.That(Pc, Is.EqualTo(0x1006u));
            Assert.That(_machine.Processor.State.D0, Is.EqualTo(3u));
            AssertSameClock();

            _machine.Cpu.ClearStopMode();
            Request(DapCommands.Next);   // MOVEQ: no call
            Assert.That(Pc, Is.EqualTo(0x1008u));

            StepOver();   // BSR
            Assert.That(Pc, Is.EqualTo(0x100Au));
            Assert.That(_machine.Processor.State.D2, Is.EqualTo(1u));

            StepOver();   // TRAP #0
            Assert.That(Pc, Is.EqualTo(0x100Cu));
            Assert.That(_machine.Processor.State.D3, Is.EqualTo(1u));
            AssertSameClock();
        }

        [Test]
        public void AStopRequest_LeavesTheClocksEqual()
        {
            Assert.That(_machine.Run(500), Is.EqualTo(500));
            Assert.That(_machine.RunState, Is.EqualTo(MachineRunState.Stopped));
            AssertSameClock();
        }

        [TestCase(0x4E90, 0x0000, 2u)]   // JSR (A0)
        [TestCase(0x4EA8, 0x0010, 4u)]   // JSR 16(A0)
        [TestCase(0x4EB0, 0x0000, 4u)]   // JSR 0(A0,D0.W)
        [TestCase(0x4EB8, 0x2000, 4u)]   // JSR $2000.W
        [TestCase(0x4EB9, 0x0000, 6u)]   // JSR $xxxxxxxx.L
        [TestCase(0x4EBA, 0x0010, 4u)]   // JSR 16(PC)
        [TestCase(0x4EBB, 0x0000, 4u)]   // JSR 0(PC,D0.W)
        [TestCase(0x6100, 0x0010, 4u)]   // BSR.W
        [TestCase(0x4ED0, 0x0000, 0u)]   // JMP (A0): no return
        [TestCase(0x6000, 0x0010, 0u)]   // BRA.W
        public void StepOverTarget_IsTheAddressAfterTheCall(int opcode, int extension, uint length)
        {
            Write(0x1000, (ushort)opcode, (ushort)extension);
            Assert.That(_machine.Processor.TryGetStepOverTarget(out uint target), Is.EqualTo(length != 0));
            Assert.That(target, Is.EqualTo(length == 0 ? 0 : 0x1000 + length));
        }
    }
}
