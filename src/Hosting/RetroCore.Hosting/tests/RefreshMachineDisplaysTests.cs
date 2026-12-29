//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Hosting.Tests
{
    /// <summary>
    /// A machine option can change which framebuffer chip a machine shows (the Sun-3
    /// <c>display=color</c> option puts a CG4 in place of the bwtwo). The engine reads
    /// <see cref="IGraphicsMachine.Display"/> once at attach; these tests check that
    /// <see cref="EmulationEngine.RefreshMachineDisplays"/> makes it publish the new chip.
    /// </summary>
    [TestFixture]
    public sealed class RefreshMachineDisplaysTests
    {
        /// <summary>Minimal display chip, told apart by reference.</summary>
        private sealed class FakeDisplay : IDisplayChip
        {
            private readonly uint[] _buffer = new uint[16];
            private readonly DisplayCapabilities _caps = new DisplayCapabilities { Width = 4, Height = 4, IsActive = true };

            public FakeDisplay(uint colour = 0)
            {
                System.Array.Fill(_buffer, colour);
            }

            public string Name => "fake-display";
            public string ChipType => "FakeDisplay";
            public bool IsEnabled { get => true; set { } }
            public DisplayCapabilities Capabilities => _caps;
            public bool HasNewFrame => true;
            public uint[]? GetDisplayBuffer() => _buffer;
            public DisplayStatistics GetDisplayStatistics() => default;
            public void SetActive(bool active) { }
            public void Reset() { }
        }

        /// <summary>A machine whose display chip the test can swap, as a display option does.</summary>
        private sealed class SwitchingMachine : MachineBase, IGraphicsMachine
        {
            public SwitchingMachine(IDisplayChip display)
                : base(new Fakes.NullBus(), new Fakes.StubCpu(new Fakes.NullBus()))
            {
                Current = display;
            }

            public IDisplayChip Current { get; set; }

            public IDisplayChip Display => Current;

            public override long Run(int maxInstructions) => 0;

            public override void Reset()
            {
            }
        }

        [Test]
        public void AfterTheMachineSwapsItsDisplay_RefreshPublishesTheNewChip()
        {
            FakeDisplay mono = new FakeDisplay();
            FakeDisplay colour = new FakeDisplay();
            SwitchingMachine machine = new SwitchingMachine(mono);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            Assert.That(engine.ActiveDisplay, Is.SameAs(mono));

            machine.Current = colour;
            Assert.That(engine.ActiveDisplay, Is.SameAs(mono), "the engine caches the chip at attach");

            engine.RefreshMachineDisplays();

            Assert.That(engine.ActiveDisplay, Is.SameAs(colour));
        }

        /// <summary>
        /// The machine swaps its chip and nobody calls refresh: the next frame the engine publishes
        /// is the new chip's picture all the same.
        /// </summary>
        /// <remarks>
        /// retrocore-cli, 2026-12-09: the Sun-3's saved setup sets display=cgfour after the machine
        /// was attached, no refresh followed, and the window stayed blank while the machine drew on
        /// the CG4 (display.status showed 1,026,741 lit pixels on the chip).
        /// </remarks>
        [Test]
        public void AfterTheMachineSwapsItsDisplay_TheNextFramePublishesTheNewChip_WithoutARefreshCall()
        {
            const uint Mono = 0xFF111111;
            const uint Colour = 0xFF22AA44;
            FakeDisplay mono = new FakeDisplay(Mono);
            FakeDisplay colour = new FakeDisplay(Colour);
            SwitchingMachine machine = new SwitchingMachine(mono);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);

            machine.Current = colour;
            engine.TickFrame();

            Assert.That(engine.Frames.TryConsume(out uint[]? pixels, out int width, out int height), Is.True, "a frame was published");
            Assert.That(width * height, Is.EqualTo(16));
            Assert.That(pixels![0], Is.EqualTo(Colour), "the new chip's picture, not the one cached at attach");
            Assert.That(engine.ActiveDisplay, Is.SameAs(colour));
        }

        /// <summary>A machine with several screens, as a Sun with a card in each slot.</summary>
        private sealed class ManyScreens : MachineBase, IGraphicsMachine, IMultiDisplayMachine
        {
            public ManyScreens(params IDisplayChip[] screens)
                : base(new Fakes.NullBus(), new Fakes.StubCpu(new Fakes.NullBus()))
            {
                Screens = screens;
            }

            public IDisplayChip[] Screens { get; set; }

            public IDisplayChip Display => Screens[0];

            public System.Collections.Generic.IReadOnlyList<IDisplayChip> Displays => Screens;

            public override long Run(int maxInstructions) => 0;

            public override void Reset()
            {
            }
        }

        /// <summary>
        /// A second card put in or taken out behind the same first screen: the engine follows, and it
        /// keeps the exchange a host window holds as long as nothing changed.
        /// </summary>
        [Test]
        public void ASecondScreen_ComesAndGoes_WhileTheFirstStays()
        {
            FakeDisplay first = new FakeDisplay();
            FakeDisplay second = new FakeDisplay();
            ManyScreens machine = new ManyScreens(first);
            EmulationEngine engine = new EmulationEngine();
            engine.AttachMachine(machine);
            Assert.That(engine.SecondaryDisplayCount, Is.Zero);

            machine.Screens = new IDisplayChip[] { first, second };
            engine.TickFrame();
            Assert.That(engine.SecondaryDisplayCount, Is.EqualTo(1));
            Assert.That(engine.SecondaryDisplay(0), Is.SameAs(second));

            FrameBufferExchange? held = engine.SecondaryFrames(0);
            engine.TickFrame();
            Assert.That(engine.SecondaryFrames(0), Is.SameAs(held));

            machine.Screens = new IDisplayChip[] { first };
            engine.TickFrame();
            Assert.That(engine.SecondaryDisplayCount, Is.Zero);
        }

        [Test]
        public void WithNoMachineAttached_RefreshDoesNothing()
        {
            EmulationEngine engine = new EmulationEngine();

            engine.RefreshMachineDisplays();

            Assert.That(engine.ActiveDisplay, Is.Null);
        }
    }
}
