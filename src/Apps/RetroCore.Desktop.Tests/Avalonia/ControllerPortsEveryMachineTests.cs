//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Hosting.Machines.Config;
using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Controllers;
using RetroCore.Machines.Base;
using RetroCore.Machines.PCAT;
using RetroCore.Desktop.Hosting.Config;
using NUnit.Framework;

namespace RetroCore.Desktop.Tests.Avalonia
{
    /// <summary>
    /// Every machine with a joystick, paddle or other controller port, through the shared code:
    /// the ports are listed, each gets its own pad by default, a pad press reaches the port the
    /// default names, and the pad choices the old Joysticks window saved still drive that port.
    /// </summary>
    [TestFixture]
    [NonParallelizable]
    public class ControllerPortsEveryMachineTests
    {
        // ── Delegates ──

        /// <summary>
        /// Makes a machine, set up as the case needs.
        /// </summary>
        /// <returns>
        /// The machine.
        /// </returns>
        public delegate MachineBase MachineFactory();

        // ── Public methods ──

        /// <summary>
        /// Every machine with controller ports, with the ports it lists and the port pad 1 drives.
        /// </summary>
        /// <returns>
        /// The cases.
        /// </returns>
        public static IEnumerable<PortCase> Cases()
        {
            return new[]
            {
                new PortCase("C64", new[] { "control1", "control2" }, "control2", () => new RetroCore.Machines.C64.C64Machine()),
                new PortCase("C128", new[] { "control1", "control2" }, "control2", () => new RetroCore.Machines.C128.C128Machine()),
                new PortCase("Amiga 500", new[] { "control1", "control2" }, "control2", () => new RetroCore.Machines.Amiga.Amiga500Machine()),
                new PortCase("Amiga 1200", new[] { "control1", "control2" }, "control2", () => new RetroCore.Machines.Amiga.Amiga1200Machine()),
                new PortCase("Amiga 3000", new[] { "control1", "control2" }, "control2", () => new RetroCore.Machines.Amiga.Amiga3000Machine()),
                new PortCase("Amiga 4000", new[] { "control1", "control2" }, "control2", () => new RetroCore.Machines.Amiga.Amiga4000Machine()),
                new PortCase("Atari ST", new[] { "joystick0", "joystick1" }, "joystick1", () => new RetroCore.Machines.AtariST.AtariSTMachine("1040", new byte[0x30000])),
                new PortCase("ZX Spectrum, Kempston", new[] { "kempston" }, "kempston", () => new RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine()),
                new PortCase("ZX Spectrum, Interface 2", new[] { "sinclair1", "sinclair2" }, "sinclair1", () =>
                {
                    RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine zx = new RetroCore.Machines.ZXSpectrum.ZXSpectrumMachine();
                    zx.ConfigureFromArgs(new[] { "--joystick=sinclair" });
                    return zx;
                }),
                // BBC: the names on the analogue port (Advanced User Guide figure 26.1).
                new PortCase("BBC Model B", new[] { "joystick1", "joystick2" }, "joystick1", () => new RetroCore.Machines.BBCMicro.BBCMicroMachine("b")),
                new PortCase("Apple II", new[] { "gameport" }, "gameport", () => new RetroCore.Machines.AppleII.AppleIIPlusMachine()),
                new PortCase("CoCo 1", new[] { "right", "left" }, "right", () => new RetroCore.Machines.Coco.Coco1Machine()),
                new PortCase("CoCo 2", new[] { "right", "left" }, "right", () => new RetroCore.Machines.Coco.Coco2Machine()),
                new PortCase("CoCo 3", new[] { "right", "left" }, "right", () => new RetroCore.Machines.Coco.Coco3Machine()),
                // Dragon: the left joystick first, as JOYSTK(0) reads it (Dragon 32 BASIC manual p.86).
                new PortCase("Dragon 32", new[] { "left", "right" }, "left", () => new RetroCore.Machines.Dragon.Dragon32Machine()),
                new PortCase("Dragon 64", new[] { "left", "right" }, "left", () => new RetroCore.Machines.Dragon.Dragon64Machine()),
                new PortCase("PC/AT 386 game port card", new[] { "joystickA", "joystickB" }, "joystickA", () =>
                {
                    PcAt386Machine pc = new PcAt386Machine();
                    pc.ConfigureFromArgs(new[] { "--isa4=gameport" });
                    return pc;
                }),
            };
        }

        /// <summary>
        /// The machine lists its ports, each with its own default pad, and pad 1 pushed up and
        /// fire pressed moves only the port the default names.
        /// </summary>
        /// <param name="c">
        /// The machine.
        /// </param>
        [TestCaseSource(nameof(Cases))]
        public void Pad1_DrivesTheDefaultPort(PortCase c)
        {
            MachineBase machine = c.Make();
            try
            {
                IReadOnlyList<ControllerPort> ports = machine.ControllerPorts.Ports;
                Assert.That(ports.Count, Is.EqualTo(c.Ports.Length), c.Name);
                List<int> pads = new List<int>();
                for (int i = 0; i < ports.Count; i++)
                {
                    Assert.That(ports[i].Id, Is.EqualTo(c.Ports[i]), c.Name);
                    Assert.That(ports[i].Settings.Source, Is.EqualTo(ControllerSource.Pad), c.Name + " " + ports[i].Id);
                    Assert.That(pads, Does.Not.Contain(ports[i].Settings.Pad), c.Name + ": every port has its own pad");
                    pads.Add(ports[i].Settings.Pad);
                }

                GamepadInbox inbox = new GamepadInbox();
                ControllerRouter router = new ControllerRouter(inbox);
                inbox.Connect(7, "pad");
                inbox.Publish(7, new GamepadState(GamepadButtons.DPadUp | GamepadButtons.South, 0, 0, 0, 0, 0, 0));
                router.Attach(machine);
                router.Update();

                for (int i = 0; i < ports.Count; i++)
                {
                    bool driven = ports[i].Id == c.Pad1Port;
                    Assert.That(ports[i].State.IsFireDown(1), Is.EqualTo(driven), c.Name + " " + ports[i].Id + " fire");
                    Assert.That(ports[i].State.Has(ControllerDirections.Up) || ports[i].State.Y < 0, Is.EqualTo(driven), c.Name + " " + ports[i].Id + " up");
                }
                router.Detach();
            }
            finally
            {
                (machine as IDisposable)?.Dispose();
            }
        }

        /// <summary>
        /// The old Joysticks window saved "XInput pad 1 (numbered from 0) drives machine port 0";
        /// on every machine that is the port pad 1 drives by default, so it now gets pad 2, and
        /// every other port gets nothing, as the old window sent it nothing.
        /// </summary>
        /// <param name="c">
        /// The machine.
        /// </param>
        [TestCaseSource(nameof(Cases))]
        public void OldSavedPadChoice_StillDrivesThePort(PortCase c)
        {
            MachineBase machine = c.Make();
            try
            {
                JoystickAssignment[] old = { new JoystickAssignment { Controller = 1, Port = 0 } };
                List<ControllerPortSettings>? converted = LegacyJoystickSettings.Convert(old, machine.ControllerPorts);

                Assert.That(converted, Is.Not.Null);
                Assert.That(converted!.Count, Is.EqualTo(c.Ports.Length));
                for (int i = 0; i < converted.Count; i++)
                {
                    if (converted[i].Port == c.Pad1Port)
                    {
                        Assert.That(converted[i].Source, Is.EqualTo(ControllerSource.Pad), c.Name);
                        Assert.That(converted[i].Pad, Is.EqualTo(2), c.Name);
                    }
                    else
                    {
                        Assert.That(converted[i].Source, Is.EqualTo(ControllerSource.None), c.Name + " " + converted[i].Port);
                    }
                }
                Assert.That(LegacyJoystickSettings.Convert(Array.Empty<JoystickAssignment>(), machine.ControllerPorts), Is.Null,
                    "nothing saved: the ports keep their defaults");
            }
            finally
            {
                (machine as IDisposable)?.Dispose();
            }
        }

        // ── Nested types ──

        /// <summary>
        /// One machine and its controller ports.
        /// </summary>
        public sealed class PortCase
        {
            /// <summary>
            /// Makes a case.
            /// </summary>
            /// <param name="name">
            /// The machine's name, for messages.
            /// </param>
            /// <param name="ports">
            /// The port ids the machine lists, in order.
            /// </param>
            /// <param name="pad1Port">
            /// The port pad 1 drives by default.
            /// </param>
            /// <param name="make">
            /// Makes the machine.
            /// </param>
            public PortCase(string name, string[] ports, string pad1Port, MachineFactory make)
            {
                Name = name;
                Ports = ports;
                Pad1Port = pad1Port;
                Make = make;
            }

            /// <summary>
            /// Gets the machine's name.
            /// </summary>
            public string Name { get; }

            /// <summary>
            /// Gets the port ids the machine lists.
            /// </summary>
            public string[] Ports { get; }

            /// <summary>
            /// Gets the port pad 1 drives by default.
            /// </summary>
            public string Pad1Port { get; }

            /// <summary>
            /// Gets the machine factory.
            /// </summary>
            public MachineFactory Make { get; }

            /// <summary>
            /// Returns the machine's name, for the test list.
            /// </summary>
            /// <returns>
            /// The name.
            /// </returns>
            public override string ToString()
            {
                return Name;
            }
        }
    }
}
