//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Input;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// The engine side of the serial-port terminal tabs: each terminal's screen is published, and
    /// while a terminal tab is in front the typed keys go to that terminal's port and not to the
    /// machine's own keyboard.
    /// </summary>
    /// <remarks>
    /// One <see cref="EmulationEngine.TickFrame"/> on a machine with no declared clock runs
    /// exactly one frame, which drains the input queue and publishes every screen, so each test
    /// drives one frame by hand.
    /// </remarks>
    [TestFixture]
    public sealed class TerminalTabEngineTests
    {
        /// <summary>A machine with a keyboard, which records every character it is given.</summary>
        private sealed class KeyboardMachine : MachineBase, IInputMachine
        {
            /// <summary>Every character typed at the machine's own keyboard.</summary>
            public readonly List<char> Typed = new List<char>();

            /// <summary>Creates the fake over the shared null bus and stub CPU.</summary>
            public KeyboardMachine() : base(new Fakes.NullBus(), new Fakes.StubCpu(new Fakes.NullBus()))
            {
            }

            /// <inheritdoc/>
            public override long Run(int maxInstructions)
            {
                return 0;
            }

            /// <inheritdoc/>
            public override void Reset()
            {
            }

            /// <inheritdoc/>
            public void KeyDown(HostKey key)
            {
            }

            /// <inheritdoc/>
            public void KeyUp(HostKey key)
            {
            }

            /// <inheritdoc/>
            public void TextInput(char c)
            {
                Typed.Add(c);
            }
        }

        /// <summary>A display chip that always has a frame of a known size.</summary>
        private sealed class FakeDisplay : IDisplayChip
        {
            private readonly uint[] _buffer;
            private readonly DisplayCapabilities _caps;

            public FakeDisplay(int width, int height)
            {
                _caps = new DisplayCapabilities { Width = width, Height = height, IsActive = true };
                _buffer = new uint[width * height];
            }

            public string Name => "fake-terminal";
            public string ChipType => "FakeDisplay";
            public bool IsEnabled { get => true; set { } }
            public DisplayCapabilities Capabilities => _caps;
            public bool HasNewFrame => true;
            public uint[]? GetDisplayBuffer() => _buffer;
            public DisplayStatistics GetDisplayStatistics() => default;
            public void SetActive(bool active) { }
            public void Reset() { }
        }

        /// <summary>Build a port that records every byte typed into it.</summary>
        /// <param name="name">The port's name.</param>
        /// <param name="received">Receives the bytes the port accepts.</param>
        /// <returns>The port.</returns>
        private static MachineConsole MakePort(string name, out List<byte> received)
        {
            MachineConsole port = new MachineConsole(name);
            List<byte> got = new List<byte>();
            port.OnByteInput += b => got.Add(b);
            received = got;
            return port;
        }

        [Test]
        public void TypedKey_GoesToTheFrontTerminalsPort_NotToTheMachineKeyboard()
        {
            EmulationEngine engine = new EmulationEngine();
            KeyboardMachine machine = new KeyboardMachine();
            engine.AttachMachine(machine);
            MachineConsole ttya = MakePort("ttya", out List<byte> received);

            engine.SetInputConsole(ttya);
            engine.Input.TryEnqueue(HostInputEvent.Text('A'));
            engine.TickFrame();

            Assert.That(received, Is.EqualTo(new List<byte> { (byte)'A' }),
                "With Terminal 1 in front, a typed key must reach its serial port.");
            Assert.That(machine.Typed, Is.Empty,
                "The same key must not also reach the machine's own keyboard.");
        }

        [Test]
        public void TypedKey_GoesBackToTheMachine_WhenNoTerminalIsInFront()
        {
            EmulationEngine engine = new EmulationEngine();
            KeyboardMachine machine = new KeyboardMachine();
            engine.AttachMachine(machine);
            MachineConsole ttya = MakePort("ttya", out List<byte> received);

            engine.SetInputConsole(ttya);
            engine.SetInputConsole(null);
            engine.Input.TryEnqueue(HostInputEvent.Text('B'));
            engine.TickFrame();

            Assert.That(machine.Typed, Is.EqualTo(new List<char> { 'B' }),
                "Leaving the terminal tab for the display must give the keyboard back to the machine.");
            Assert.That(received, Is.Empty);
        }

        [Test]
        public void DetachingTheMachine_DropsTheTerminalsAndTheirKeyTarget()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new KeyboardMachine());
            MachineConsole ttya = MakePort("ttya", out List<byte> received);
            engine.SetTerminalDisplays(new IDisplayChip[] { new FakeDisplay(64, 32) });
            engine.SetInputConsole(ttya);

            KeyboardMachine next = new KeyboardMachine();
            engine.AttachMachine(next);
            engine.Input.TryEnqueue(HostInputEvent.Text('C'));
            engine.TickFrame();

            Assert.That(engine.TerminalDisplayCount, Is.EqualTo(0),
                "The terminals watched the old machine's ports and must go with it.");
            Assert.That(received, Is.Empty, "A key typed after the swap must not reach the old machine's port.");
            Assert.That(next.Typed, Is.EqualTo(new List<char> { 'C' }));
        }

        [Test]
        public void EachTerminalScreen_IsPublishedIntoItsOwnExchange()
        {
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(new KeyboardMachine());
            engine.SetTerminalDisplays(new IDisplayChip[] { new FakeDisplay(64, 32), new FakeDisplay(80, 40) });

            engine.TickFrame();

            Assert.That(engine.TerminalDisplayCount, Is.EqualTo(2));
            FrameBufferExchange? first = engine.TerminalFrames(0);
            FrameBufferExchange? second = engine.TerminalFrames(1);
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            Assert.That(first!.TryConsume(out _, out int w0, out int h0), Is.True, "Terminal 1 published no frame.");
            Assert.That(second!.TryConsume(out _, out int w1, out int h1), Is.True, "Terminal 2 published no frame.");
            Assert.That(new[] { w0, h0, w1, h1 }, Is.EqualTo(new[] { 64, 32, 80, 40 }),
                "Each terminal's frame must land in its own exchange, at its own size.");
            Assert.That(engine.TerminalFrames(2), Is.Null);
        }
    }
}
