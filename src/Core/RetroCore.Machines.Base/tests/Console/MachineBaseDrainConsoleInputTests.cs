//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Console
{
    /// <summary>
    /// <see cref="MachineBase.DrainConsoleInput"/> is the machine thread's delivery of console bytes
    /// that transports and paste queued from other threads. It must call every port that queues
    /// (<see cref="IQueuedInputConsole"/>), leave plain ports alone, and do nothing on a machine
    /// that has no console ports.
    /// </summary>
    [TestFixture]
    public class MachineBaseDrainConsoleInputTests
    {
        [Test]
        public void DrainConsoleInput_DeliversEveryQueuingPort_AndSkipsPlainPorts()
        {
            TwoPortMachine machine = new TwoPortMachine();
            machine.Queued.TryWriteByte(0x41);
            machine.Queued.TryWriteByte(0x42);
            machine.Plain.TryWriteByte(0x43);

            Assert.That(machine.Queued.Delivered, Is.EqualTo(0), "nothing may be delivered before the machine thread asks");

            int delivered = machine.DrainConsoleInput();

            Assert.That(delivered, Is.EqualTo(2), "the count is what the queuing ports delivered");
            Assert.That(machine.Queued.Delivered, Is.EqualTo(2));
            Assert.That(machine.Queued.DeliverCalls, Is.EqualTo(1));
            Assert.That(machine.Plain.PendingInputCount, Is.EqualTo(1), "a plain MachineConsole port is the chip's own queue; the drain leaves it to the chip");

            Assert.That(machine.DrainConsoleInput(), Is.EqualTo(0), "a second drain with nothing queued delivers nothing");
        }

        [Test]
        public void DrainConsoleInput_OnAMachineWithoutConsoles_DeliversNothing()
        {
            NoConsoleMachine machine = new NoConsoleMachine();
            Assert.That(machine.DrainConsoleInput(), Is.EqualTo(0));
        }

        // ── A port that queues, standing in for the SIO/SCC adapters. ──
        private sealed class QueuingPort : IMachineConsole, IQueuedInputConsole
        {
            private readonly Queue<byte> _queue = new Queue<byte>();

            public int Delivered;
            public int DeliverCalls;

            public string Name => "queued";
            public ConsoleKind Kind => ConsoleKind.Serial;
            public int? BaudRate => null;
            public Encoding Encoding => Encoding.ASCII;
            public bool CanAcceptInput => true;
            public int PendingInputCount => _queue.Count;
            public int PendingOutputCount => 0;

            public event ConsoleByteOutput? OnByteOutput { add { } remove { } }
            public event ConsoleBytesOutput? OnBytesOutput { add { } remove { } }

            public bool TryWriteByte(byte b) { _queue.Enqueue(b); return true; }

            public bool TryWriteBytes(ReadOnlySpan<byte> data)
            {
                for (int i = 0; i < data.Length; i++) _queue.Enqueue(data[i]);
                return true;
            }

            public int DeliverQueuedInput()
            {
                DeliverCalls++;
                int n = 0;
                while (_queue.Count > 0) { _queue.Dequeue(); n++; }
                Delivered += n;
                return n;
            }
        }

        // ── MachineBase that is an IConsoleHost with one queuing port and one plain MachineConsole. ──
        private sealed class TwoPortMachine : MachineBase, IConsoleHost
        {
            private readonly IMachineConsole[] _ports;

            public TwoPortMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus()))
            {
                Queued = new QueuingPort();
                Plain = new MachineConsole("plain", ConsoleKind.Serial);
                _ports = new IMachineConsole[] { Queued, Plain };
            }

            public QueuingPort Queued { get; }
            public MachineConsole Plain { get; }

            public override void Reset() { }
            public override long Run(int maxInstructions) => 0;

            public IMachineConsole PrimaryConsole => Queued;
            public IReadOnlyList<IMachineConsole> Consoles => _ports;
        }

        // ── MachineBase with no console surface at all. ──
        private sealed class NoConsoleMachine : MachineBase
        {
            public NoConsoleMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus())) { }
            public override void Reset() { }
            public override long Run(int maxInstructions) => 0;
        }
    }
}
