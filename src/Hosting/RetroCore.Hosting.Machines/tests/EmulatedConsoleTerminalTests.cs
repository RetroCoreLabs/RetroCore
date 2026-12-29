//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using NUnit.Framework;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Commands.Abstractions;
using RetroCore.Hosting.Abstractions;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// A complete terminal on a machine's console: connected by command or by the machine's setting,
    /// shown or put behind the text screen, and gone with the machine.
    /// </summary>
    [TestFixture]
    public sealed class EmulatedConsoleTerminalTests
    {
        private const int LongestWait = 10_000;

        /// <summary>A CPU that never runs.</summary>
        private sealed class NoCpu : RetroCore.CPU.Base.CpuBase
        {
            public NoCpu(RetroCore.Abstractions.ISystemBus bus) : base(bus) { }
        }

        private abstract class NoMachine : MachineBase
        {
            protected NoMachine(RetroCore.SystemBus.SystemBus bus) : base(bus, new NoCpu(bus)) { }

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0L;
        }

        /// <summary>A computer with a console and, when asked, a setting for its terminal.</summary>
        private sealed class Computer : NoMachine, IConsoleHost, IConsoleTerminalChoice
        {
            public readonly MachineConsole Port = new MachineConsole("console", ConsoleKind.Serial);

            public Computer() : base(new RetroCore.SystemBus.SystemBus()) { }

            public IMachineConsole PrimaryConsole => Port;
            public IReadOnlyList<IMachineConsole> Consoles => new IMachineConsole[] { Port };
            public string ConsoleTerminal { get; private set; } = string.Empty;
            public event ConsoleTerminalChanged? OnConsoleTerminalChanged;

            public void Choose(string terminal)
            {
                ConsoleTerminal = terminal;
                OnConsoleTerminalChanged?.Invoke(terminal);
            }
        }

        /// <summary>A terminal that sends every key down as the letter A and keeps what it receives.</summary>
        public sealed class Terminal : MachineBase, IConsoleHost, IGraphicsMachine, IInputMachine, IHostLineTerminal, IDisposable
        {
            private readonly MachineConsole _line = new MachineConsole("serial0", ConsoleKind.Serial);

            public Terminal() : this(new RetroCore.SystemBus.SystemBus()) { }

            private Terminal(RetroCore.SystemBus.SystemBus bus) : base(bus, new NoCpu(bus)) { }

            public IMachineConsole PrimaryConsole => _line;
            public IReadOnlyList<IMachineConsole> Consoles => new IMachineConsole[] { _line };
            public IDisplayChip Display { get; } = new Screen();
            public bool OnlineAtReset { get; private set; }
            public bool Online { get; private set; }
            public bool Disposed { get; private set; }

            public void SwitchOnline() => Online = true;

            public override void Reset() => OnlineAtReset = Online;

            public override long Run(int maxInstructions) => 0L;

            public void KeyDown(HostKey key) => _line.EmitByteToHost((byte)'A');

            public void KeyUp(HostKey key) { }

            public bool TryReceive(out byte value) => _line.TryDequeueInput(out value);

            public void Dispose() => Disposed = true;
        }

        private sealed class Screen : IDisplayChip
        {
            private readonly uint[] _pixels = new uint[] { 1, 2, 3, 4 };

            public string Name => "screen";
            public string ChipType => "test";
            public bool IsEnabled { get; set; } = true;
            public DisplayCapabilities Capabilities => new DisplayCapabilities { Width = 2, Height = 2 };
            public bool HasNewFrame => false;
            public uint[]? GetDisplayBuffer() => _pixels;
            public DisplayStatistics GetDisplayStatistics() => default;
            public void SetActive(bool active) { }
            public void Reset() { }
        }

        private sealed class Catalogue : IMachineCatalogue
        {
            public IReadOnlyList<MachineCatalogueEntry> Entries { get; } = new[]
            {
                new MachineCatalogueEntry { Id = "vt", DisplayName = "Test terminal", Tags = new[] { "terminal" }, MachineTypeFullName = typeof(Terminal).FullName! },
                new MachineCatalogueEntry { Id = "pc", DisplayName = "Test computer", Tags = new[] { "micro" }, MachineTypeFullName = typeof(Computer).FullName! },
            };

            public event CatalogueChanged? OnChanged { add { } remove { } }

            public void Rescan() { }

            public MachineCatalogueEntry? FindById(string id)
            {
                for (int i = 0; i < Entries.Count; i++)
                {
                    if (Entries[i].Id == id) return Entries[i];
                }
                return null;
            }

            public MachineCatalogueEntry? FindByDisplayName(string name) => null;
        }

        private EmulationEngine _engine = null!;
        private ConsoleAutoAttach _text = null!;
        private ConsoleTextCommandTests.Sink _sink = null!;
        private EmulatedConsoleTerminal _holder = null!;
        private Computer _computer = null!;

        [SetUp]
        public void SetUp()
        {
            _engine = new EmulationEngine();
            _text = new ConsoleAutoAttach();
            _sink = new ConsoleTextCommandTests.Sink();
            _holder = new EmulatedConsoleTerminal(_engine, _text, _sink) { Catalogue = new Catalogue() };
            _computer = new Computer();
            _engine.AttachMachine(_computer);
            _text.OnMachineAttached(_computer);
            _holder.OnMachineAttached(_computer);
        }

        [TearDown]
        public void TearDown()
        {
            _holder.Dispose();
            _text.OnMachineDetached();
            _engine.Dispose();
        }

        private Terminal Connected()
        {
            Assert.That(_holder.TryConnect("vt", null, out string problem), Is.True, problem);
            return (Terminal)_holder.Terminal!;
        }

        [Test]
        public void TextOfTheComputer_ReachesTheTerminal()
        {
            Terminal terminal = Connected();

            _computer.Port.EmitBytesToHost(Encoding.ASCII.GetBytes("HELLO"));

            StringBuilder got = new StringBuilder();
            Assert.That(SpinWait.SpinUntil(() =>
            {
                while (terminal.TryReceive(out byte b)) got.Append((char)b);
                return got.Length >= 5;
            }, LongestWait), Is.True, "only got '" + got + "'");
            Assert.That(got.ToString(), Is.EqualTo("HELLO"));
        }

        [Test]
        public void AKeyInTheTerminalsQueue_ReachesTheComputer()
        {
            Connected();

            _holder.Engine!.Input.TryEnqueue(HostInputEvent.KeyDown(HostKey.A));

            byte got = 0;
            Assert.That(SpinWait.SpinUntil(() => _computer.Port.TryDequeueInput(out got), LongestWait), Is.True);
            Assert.That(got, Is.EqualTo((byte)'A'));
        }

        [Test]
        public void TheTerminalStartsOnItsLine_NotInLocalMode()
        {
            Assert.That(Connected().OnlineAtReset, Is.True);
        }

        [Test]
        public void ConsoleShow_PutsTheTextScreenInFront_AndTheTerminalStaysConnected()
        {
            Terminal terminal = Connected();
            Assert.That(_holder.InFront, Is.True);
            Assert.That(_holder.RenderedDisplay!.GetDisplayBuffer(), Is.EqualTo(new uint[] { 1, 2, 3, 4 }));

            _text.ShowConsole(null);

            Assert.That(_holder.InFront, Is.False);
            Assert.That(_holder.Terminal, Is.SameAs(terminal));

            Assert.That(Connected(), Is.SameAs(terminal), "the same terminal only comes in front again");
            Assert.That(_holder.InFront, Is.True);
        }

        [TestCase("pc", null, "'pc' is not a terminal. Terminals: vt.")]
        [TestCase("nothing", null, "'nothing' is not a terminal. Terminals: vt.")]
        [TestCase("vt", "tty9", "The machine has no console port 'tty9'. console.list shows them.")]
        public void AWrongTerminalOrPort_IsRefused_AndTheConnectedOneStays(string id, string? port, string words)
        {
            Terminal terminal = Connected();

            Assert.That(_holder.TryConnect(id, port, out string problem), Is.False);

            Assert.That(problem, Is.EqualTo(words));
            Assert.That(_holder.Terminal, Is.SameAs(terminal));
            Assert.That(terminal.Disposed, Is.False);
        }

        [Test]
        public void TheMachinesSetting_ConnectsTheTerminal_AndTakesItAway()
        {
            _computer.Choose("vt");
            Terminal terminal = (Terminal)_holder.Terminal!;
            Assert.That(terminal, Is.Not.Null);

            _computer.Choose(string.Empty);

            Assert.That(_holder.Terminal, Is.Null);
            Assert.That(terminal.Disposed, Is.True);
            Assert.That(_holder.InFront, Is.False);
        }

        [Test]
        public void WhenTheComputerLeaves_ItsTerminalGoesToo_AndItsSettingIsNoLongerFollowed()
        {
            Terminal terminal = Connected();

            _holder.OnMachineDetached();
            _computer.Choose("vt");

            Assert.That(terminal.Disposed, Is.True);
            Assert.That(_holder.Terminal, Is.Null);
        }
    }
}
