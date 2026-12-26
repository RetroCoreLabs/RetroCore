//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Hosting.Machines.Console;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Console;
using NUnit.Framework;

namespace RetroCore.Hosting.Machines.Tests
{
    /// <summary>
    /// Locks the rule that decides whether a host window shows anything at all for a machine with
    /// no framebuffer: a machine exposing console ports but not <c>IGraphicsMachine</c> must get a
    /// VT100 renderer whose surface stands in for the missing display.
    ///
    /// <para>This rule used to live inside the SDL2 demo app, so the Avalonia UI never had it —
    /// serial-only machines (ACCP, CP/M, ND-100) rendered nothing and the user got no hint why.
    /// These tests keep it in the shared host layer where every UI inherits it.</para>
    /// </summary>
    [TestFixture]
    public sealed class ConsoleAutoAttachTests
    {
        /// <summary>A console-only machine: real console ports, no IGraphicsMachine — the ACCP shape.</summary>
        private sealed class ConsoleOnlyMachine : IConsoleHost
        {
            private readonly MachineConsole _console = new MachineConsole("fake-console");
            private readonly IMachineConsole[] _all;

            public ConsoleOnlyMachine() { _all = new IMachineConsole[] { _console }; }

            /// <summary>The single console port a host would bind to.</summary>
            public IMachineConsole PrimaryConsole => _console;

            /// <summary>Every console port on this machine.</summary>
            public IReadOnlyList<IMachineConsole> Consoles => _all;
        }

        [Test]
        public void ConsoleOnlyMachine_GetsAVt100SurfaceToRender()
        {
            ConsoleAutoAttach attach = new ConsoleAutoAttach();
            Assert.That(attach.CurrentSurface, Is.Null, "Nothing attached yet — no surface expected.");

            attach.OnMachineAttached(new ConsoleOnlyMachine());

            Assert.That(attach.HasConsole, Is.True,
                "A machine with console ports and no framebuffer must auto-attach a console renderer.");

            IDisplayChip? surface = attach.CurrentSurface;
            Assert.That(surface, Is.Not.Null,
                "Without a stand-in surface the host has nothing to blit and the window stays blank.");

            uint[]? frame = surface!.GetDisplayBuffer();
            Assert.That(frame, Is.Not.Null, "The stand-in surface must expose a framebuffer.");
            DisplayCapabilities caps = surface.Capabilities;
            Assert.That(frame!.Length, Is.EqualTo(caps.Width * caps.Height),
                "Frame length must match reported capabilities or the host blit will tear.");
        }

        /// <summary>
        /// A machine with only a picture (no console port, as the C64 or a Mac) has no console to
        /// show: retrocore-cli started with no window reads exactly this (CurrentConsole null after
        /// ShowConsole) to say so plainly and stop, instead of running a machine nobody can see.
        /// A console machine, for comparison, gets its console.
        /// </summary>
        [Test]
        public void PictureOnlyMachine_HasNoConsoleToShow_ConsoleMachineHasOne()
        {
            ConsoleAutoAttach pictureOnly = new ConsoleAutoAttach();
            pictureOnly.OnMachineAttached(new object());
            Assert.That(pictureOnly.ShowConsole(null), Is.Null);
            Assert.That(pictureOnly.CurrentConsole, Is.Null);

            ConsoleAutoAttach console = new ConsoleAutoAttach();
            console.OnMachineAttached(new ConsoleOnlyMachine());
            Assert.That(console.ShowConsole(null), Is.EqualTo("fake-console"));
            Assert.That(console.CurrentConsole, Is.Not.Null);
        }

        [Test]
        public void HostText_ReachesTheTerminalAsAscii_AndAnythingElseAsAQuestionMark()
        {
            // The dash U+2014 once reached the terminal as its low byte, 0x14, and showed as a
            // stray letter in every console machine's label line.
            byte[] bytes = ConsoleAutoAttach.ToTerminalBytes("a — bé");
            Assert.That(bytes, Is.EqualTo(new byte[] { (byte)'a', (byte)' ', (byte)'?', (byte)' ', (byte)'b', (byte)'?' }));
        }

        [Test]
        public void Detach_ReleasesTheSurface()
        {
            ConsoleAutoAttach attach = new ConsoleAutoAttach();
            attach.OnMachineAttached(new ConsoleOnlyMachine());
            Assert.That(attach.CurrentSurface, Is.Not.Null);

            attach.OnMachineDetached();

            Assert.That(attach.HasConsole, Is.False, "Detaching must release the console renderer.");
            Assert.That(attach.CurrentSurface, Is.Null, "A stale surface would keep blitting a dead machine.");
        }

        /// <summary>A bare machine with a character-device manager and nothing else.</summary>
        private sealed class BareMachine : RetroCore.Machines.Base.MachineBase
        {
            public BareMachine(RetroCore.SystemBus.SystemBus bus) : base(bus, new BareCpu(bus)) { }

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0L;
        }

        /// <summary>A CPU that never runs.</summary>
        private sealed class BareCpu : RetroCore.CPU.Base.CpuBase
        {
            public BareCpu(RetroCore.Abstractions.ISystemBus bus) : base(bus) { }
        }

        /// <summary>
        /// A machine setting can name what a port is connected to (a PC/AT "tty0=tcp-server:2323"),
        /// but the machine cannot build the connection: the transport packages sit above it. The
        /// host hands it the builder on attach, which makes the waiting connection, and takes the
        /// builder back on detach.
        /// </summary>
        [Test]
        public void Attach_HandsTheMachineTheTransportBuilder_SoItsPortSettingsConnect()
        {
            BareMachine machine = new BareMachine(new RetroCore.SystemBus.SystemBus());
            machine.CharacterDevices.RegisterDevice(new MachineConsole("tty0", ConsoleKind.Serial));
            machine.CharacterDevices.SetConnection("tty0", "null");
            Assert.That(machine.CharacterDevices.AttachedTransports.Count, Is.EqualTo(0), "no host yet");

            ConsoleAutoAttach attach = new ConsoleAutoAttach();
            attach.OnMachineAttached(machine);

            Assert.That(machine.CharacterDevices.AttachedTransports.Count, Is.EqualTo(1), "the attach makes the waiting connection");
            Assert.That(machine.CharacterDevices.AttachedTransports[0].Spec, Is.EqualTo("null"));

            attach.OnMachineDetached();

            Assert.That(machine.CharacterDevices.TransportBuilder, Is.Null, "a detached machine makes no new connections");
            Assert.That(machine.CharacterDevices.AttachedTransports.Count, Is.EqualTo(0));
        }
    }
}
