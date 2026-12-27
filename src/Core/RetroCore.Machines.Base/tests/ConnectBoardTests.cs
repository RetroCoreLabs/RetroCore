//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base.Tests
{
    /// <summary>
    /// <c>MachineBase.ConnectBoard()</c> starts the clocks of the fluent chain and connects its interrupt lines.
    /// </summary>
    [TestFixture]
    public class ConnectBoardTests
    {
        private const double Clock = 1_000_000;

        [Test]
        public void Parts_AreClockedAtTheirRate_InTheOrderWritten()
        {
            List<string> calls = new List<string>();
            BoardWiring wiring = new BoardWiring();
            wiring.SetClock(Clock);
            wiring.AddClocked(new Part("A", calls), "A", Clock, last: false);
            wiring.AddClocked(new Part("slow", calls), "slow", Clock / 4, last: false);
            wiring.AddClocked(new Part("Z", calls), "Z", Clock, last: true);
            BoardMachine machine = new BoardMachine(wiring);

            Assert.That(machine.DeviceScheduler!.CpuClockSpeed, Is.EqualTo(Clock));
            for (int i = 0; i < 400; i++)
            {
                machine.DeviceScheduler.ProcessTick();
            }

            int slowCalls = 0;
            int fullCalls = 0;
            for (int i = 0; i < calls.Count; i++)
            {
                if (calls[i] == "A") fullCalls++;
                if (calls[i] != "slow") continue;
                slowCalls++;
                Assert.That(calls[i - 1], Is.EqualTo("A"), "written before it");
                Assert.That(calls[i + 1], Is.EqualTo("Z"), "written after it");
            }
            Assert.That(fullCalls, Is.EqualTo(400));
            Assert.That(slowCalls, Is.EqualTo(100));
        }

        [Test]
        public void ASharedLine_IsReleasedOnlyWhenTheLastPartLetsGo()
        {
            InterruptPin one = new InterruptPin();
            InterruptPin two = new InterruptPin();
            BoardWiring wiring = Wiring();
            wiring.AddIrq(one);
            wiring.AddIrq(two);
            BoardMachine machine = new BoardMachine(wiring);

            one.Set(true);
            two.Set(true);
            two.Set(false);
            Assert.That(machine.Lines, Is.EqualTo(new[] { "raise IRQ" }), "the first part still pulls the line");

            one.Set(false);
            Assert.That(machine.Lines, Is.EqualTo(new[] { "raise IRQ", "clear IRQ" }));
        }

        [Test]
        public void IrqAndNmi_AreSeparateLines()
        {
            InterruptPin irq = new InterruptPin();
            InterruptPin nmi = new InterruptPin();
            BoardWiring wiring = Wiring();
            wiring.AddIrq(irq);
            wiring.AddNmi(nmi);
            BoardMachine machine = new BoardMachine(wiring);

            nmi.Set(true);
            irq.Set(true);
            nmi.Set(false);
            Assert.That(machine.Lines, Is.EqualTo(new[] { "raise NMI", "raise IRQ", "clear NMI" }));
        }

        [Test]
        public void ABoardWithoutClocks_IsRefused()
        {
            Assert.Throws<InvalidOperationException>(() => new BoardMachine(null));
            Assert.Throws<InvalidOperationException>(() => new BoardMachine(new BoardWiring()));
        }

        [Test]
        public void AMachineThatHasASchedulerAlready_IsRefused()
        {
            BoardMachine machine = new BoardMachine(Wiring());
            Assert.Throws<InvalidOperationException>(machine.ConnectAgain);
        }

        private static BoardWiring Wiring()
        {
            BoardWiring wiring = new BoardWiring();
            wiring.SetClock(Clock);
            wiring.AddClocked(new Part("A", new List<string>()), "A", Clock, last: false);
            return wiring;
        }

        private sealed class Part : ISchedulableDevice
        {
            private readonly string _name;
            private readonly List<string> _calls;

            public Part(string name, List<string> calls)
            {
                _name = name;
                _calls = calls;
            }

            public void Clock(in SchedulerTick tick) => _calls.Add(_name);
        }

        private sealed class LineCpu : CpuBase
        {
            public LineCpu() : base(new MachineBaseTests.NullBus())
            {
            }

            public List<string> Lines { get; } = new List<string>();

            public override void RaiseInterrupt(IrqType type) => Lines.Add("raise " + type);

            public override void ClearInterrupt(IrqType type) => Lines.Add("clear " + type);
        }

        private sealed class BoardMachine : MachineBase
        {
            public BoardMachine(BoardWiring? wiring) : base(new MachineBaseTests.NullBus { Wiring = wiring }, new LineCpu())
            {
                ConnectBoard();
            }

            public List<string> Lines => ((LineCpu)Cpu).Lines;

            public void ConnectAgain() => ConnectBoard();

            public override long Run(int maxInstructions) => 0;

            public override void Reset()
            {
            }
        }
    }
}
