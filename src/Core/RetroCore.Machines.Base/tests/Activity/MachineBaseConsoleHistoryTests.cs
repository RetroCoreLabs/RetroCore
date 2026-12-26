//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Activity
{
    /// <summary>
    /// Tests that <see cref="MachineBase.InitializeActivity"/> installs the console TX-history
    /// ring CENTRALLY, for every <see cref="IConsoleHost"/> machine, so no machine has to wrap
    /// its own ports. This is the contract that lets a late <c>console.show</c> replay what the
    /// guest already printed into a brand-new renderer.
    /// </summary>
    [TestFixture]
    public class MachineBaseConsoleHistoryTests
    {
        [Test]
        public void ConsolePorts_AreEmpty_BeforeInitializeActivity()
        {
            ToyMachine m = new ToyMachine();

            Assert.That(m.ConsolePorts, Is.Empty);
            Assert.That(m.PrimaryConsolePort, Is.Null);
        }

        [Test]
        public void InitializeActivity_WrapsEveryRawPort_WithoutTheMachineDoingAnything()
        {
            ToyMachine m = new ToyMachine();

            // The machine publishes RAW ports and knows nothing about history.
            Assert.That(m.PrimaryConsole, Is.Not.InstanceOf<IConsoleHistory>(),
                "the machine's own port must stay a pure, unbuffered chip-side port");

            m.InitializeActivity();

            Assert.That(m.ConsolePorts, Has.Count.EqualTo(2));
            for (int i = 0; i < m.ConsolePorts.Count; i++)
            {
                Assert.That(m.ConsolePorts[i], Is.InstanceOf<IConsoleHistory>(),
                    "MachineBase must install the history ring centrally");
            }
        }

        [Test]
        public void WrappedPorts_KeepNameAndOrder()
        {
            ToyMachine m = new ToyMachine();
            m.InitializeActivity();

            // CharacterDeviceManager and `console.show <name>` both resolve by name.
            Assert.That(m.ConsolePorts[0].Name, Is.EqualTo("serial0"));
            Assert.That(m.ConsolePorts[1].Name, Is.EqualTo("serial1"));
        }

        [Test]
        public void PrimaryConsolePort_IsTheBufferedCounterpartOfPrimaryConsole()
        {
            ToyMachine m = new ToyMachine();
            m.InitializeActivity();

            Assert.That(m.PrimaryConsolePort, Is.Not.Null);
            Assert.That(m.PrimaryConsolePort, Is.SameAs(m.ConsolePorts[0]));
            Assert.That(m.PrimaryConsolePort!.Name, Is.EqualTo(m.PrimaryConsole.Name));
            Assert.That(m.PrimaryConsolePort, Is.Not.SameAs(m.PrimaryConsole),
                "the published port is the wrapper, not the raw port");
        }

        [Test]
        public void GuestOutputIsRetained_AndReplayable()
        {
            ToyMachine m = new ToyMachine();
            m.InitializeActivity();

            // Guest prints before anyone attaches a renderer.
            m.PortA.EmitByteToHost((byte)'H');
            m.PortA.EmitByteToHost((byte)'I');

            IConsoleHistory history = (IConsoleHistory)m.ConsolePorts[0];
            List<byte> replayed = new List<byte>();
            history.ReplayHistory(b => replayed.Add(b));

            Assert.That(replayed, Is.EqualTo(new byte[] { (byte)'H', (byte)'I' }),
                "a late console.show must be able to replay what was already printed");
        }

        [Test]
        public void RegisteredCharacterDeviceIsTheBufferedPort_NotTheRawOne()
        {
            ToyMachine m = new ToyMachine();
            m.InitializeActivity();

            // Transports (telnet / modem / file) and renderers must see the SAME
            // object, or output would bypass the ring for one of them.
            IMachineConsole? registered = m.CharacterDevices.FindDevice("serial0");

            Assert.That(registered, Is.Not.Null);
            Assert.That(registered, Is.SameAs(m.ConsolePorts[0]));
        }

        [Test]
        public void AlreadyBufferedPort_IsNotDoubleWrapped()
        {
            // A machine that legitimately supplies its own IConsoleHistory port must
            // be published as-is — a second ring would waste a quarter-megabyte and
            // add a redundant hop on the TX hot path.
            PreBufferedMachine m = new PreBufferedMachine();
            m.InitializeActivity();

            Assert.That(m.ConsolePorts, Has.Count.EqualTo(1));
            Assert.That(m.ConsolePorts[0], Is.SameAs(m.Wrapped),
                "an existing IConsoleHistory port must pass through untouched");
        }

        [Test]
        public void RxActivitySurfaceSurvivesTheWrapping()
        {
            // MachineBase feature-detects IConsoleInputActivity to drive the RX LED.
            // If the wrapper swallowed it, every wrapped port would go dark.
            ToyMachine m = new ToyMachine();
            m.InitializeActivity();

            Assert.That(m.ConsolePorts[0], Is.InstanceOf<IConsoleInputActivity>());
        }

        // ── MachineBase + IConsoleHost with two RAW (unbuffered) ports. ──
        private sealed class ToyMachine : MachineBase, IConsoleHost
        {
            private readonly MachineConsole _a = new MachineConsole("serial0", ConsoleKind.Serial);
            private readonly MachineConsole _b = new MachineConsole("serial1", ConsoleKind.Serial);
            private readonly IMachineConsole[] _ports;

            public ToyMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus()))
            {
                _ports = new IMachineConsole[] { _a, _b };
            }

            public MachineConsole PortA => _a;

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0;

            public IMachineConsole PrimaryConsole => _a;

            public IReadOnlyList<IMachineConsole> Consoles => _ports;
        }

        // ── A machine that already supplies a history-retaining port. ──
        private sealed class PreBufferedMachine : MachineBase, IConsoleHost
        {
            private readonly HistoryBufferedConsole _wrapped;
            private readonly IMachineConsole[] _ports;

            public PreBufferedMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus()))
            {
                _wrapped = new HistoryBufferedConsole(new MachineConsole("serial0", ConsoleKind.Serial));
                _ports = new IMachineConsole[] { _wrapped };
            }

            public HistoryBufferedConsole Wrapped => _wrapped;

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0;

            public IMachineConsole PrimaryConsole => _wrapped;

            public IReadOnlyList<IMachineConsole> Consoles => _ports;
        }
    }
}
