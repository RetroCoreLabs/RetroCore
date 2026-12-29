//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Text.Json;
using NUnit.Framework;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines.OperatorPanel;
using RetroCore.Buses.IEC;
using RetroCore.Commands.BuiltIn.Modules;
using RetroCore.Commands.Dispatch;
using RetroCore.Commands.Registry;
using RetroCore.Hosting.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Commands.BuiltIn.Tests
{
    /// <summary>
    /// The commands <c>machine.iec.state</c> and <c>machine.iec.press</c>, at a machine with a real IEC bus.
    /// </summary>
    [TestFixture]
    public sealed class IecStateCommandTests
    {
        private RecordingContext _ctx = null!;
        private CommandDispatcher _dispatcher = null!;
        private IecMachine _machine = null!;

        /// <summary>A machine with a drive that has a mechanism at 8, one with a front panel at 10 and a printer at 4.</summary>
        [SetUp]
        public void SetUp()
        {
            _machine = new IecMachine();
            FakeSession session = new FakeSession { MachineToAttach = _machine };
            session.Attach(new MachineCatalogueEntry { Id = "fake", DisplayName = "fake", FilesPresent = true });
            CommandRegistry registry = new CommandRegistry();
            registry.AddModule(new MachineCommandModule(session, new FakeCatalogue()));
            _dispatcher = new CommandDispatcher(registry);
            _ctx = new RecordingContext();
            registry.BindContext(_ctx);
        }

        /// <summary>Each device is told, with its mechanism or that it has none.</summary>
        [Test]
        public void AllDevices_AreTold()
        {
            _dispatcher.InvokeText("machine.iec.state", _ctx);

            Assert.That(_ctx.Sink.Errors, Is.Empty);
            string text = string.Join("\n", _ctx.Sink.Lines);
            Assert.That(text, Does.Contain("8  Test drive: ").And.Contain("; track 17, side 1, motor on, light off, error light on"));
            Assert.That(text, Does.Contain("4  Test printer: ").And.Contain("; no head, motor or light to show"));
        }

        /// <summary>In JSON what a device does not have is null.</summary>
        [Test]
        public void Json_HasNullForWhatIsNotThere()
        {
            _dispatcher.InvokeText("machine.iec.state 8 --json", _ctx);
            using JsonDocument drive = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines));
            JsonElement only = drive.RootElement.GetProperty("devices");
            Assert.That(only.GetArrayLength(), Is.EqualTo(1));
            Assert.That(only[0].GetProperty("track").GetInt32(), Is.EqualTo(17));
            Assert.That(only[0].GetProperty("motor").GetBoolean(), Is.True);

            _ctx.Sink.Lines.Clear();
            _dispatcher.InvokeText("machine.iec.state 4 --json", _ctx);
            using JsonDocument printer = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines));
            Assert.That(printer.RootElement.GetProperty("devices")[0].GetProperty("track").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(printer.RootElement.GetProperty("devices")[0].GetProperty("light").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }

        /// <summary>A drive with a front panel shows its lamps by the names on the drive.</summary>
        [Test]
        public void FrontPanel_ItsLampsAreTold()
        {
            _dispatcher.InvokeText("machine.iec.state 10", _ctx);
            Assert.That(_ctx.Sink.Lines[0], Does.Contain("10  Test hard drive: ").And.EndWith("; lamps lit: SWAP 9"));

            _ctx.Sink.Lines.Clear();
            _dispatcher.InvokeText("machine.iec.state 10 --json", _ctx);
            using JsonDocument drive = JsonDocument.Parse(string.Join("\n", _ctx.Sink.Lines));
            JsonElement lamps = drive.RootElement.GetProperty("devices")[0].GetProperty("lamps");
            Assert.That(lamps.GetProperty("SWAP 9").GetBoolean(), Is.True);
            Assert.That(lamps.GetProperty("ERROR").GetBoolean(), Is.False);
        }

        /// <summary>The buttons are listed, and pressed by name in upper or lower case.</summary>
        [Test]
        public void Press_ListsTheButtons_AndPressesOne()
        {
            _dispatcher.InvokeText("machine.iec.press 10", _ctx);
            string list = string.Join("\n", _ctx.Sink.Lines);
            Assert.That(list, Does.Contain("reset        RESET: Starts the drive again."));
            Assert.That(list, Does.Contain("Now: lamps lit: SWAP 9."));
            Assert.That(_machine.HardDrive.Resets, Is.Zero);

            _dispatcher.InvokeText("machine.iec.press 10 RESET", _ctx);
            Assert.That(_ctx.Sink.Errors, Is.Empty);
            Assert.That(_machine.HardDrive.Resets, Is.EqualTo(1));
            Assert.That(_ctx.Sink.Lines[^1], Is.EqualTo("Device 10: RESET pressed."));
        }

        /// <summary>A wrong button, a drive without buttons and a word for the number are errors.</summary>
        /// <param name="typed">What is typed after the command.</param>
        /// <param name="error">What is answered.</param>
        [TestCase("10 power", "Device 10 has no button 'power'. machine.iec.press 10 lists its buttons.")]
        [TestCase("8 reset", "Device 8 has no buttons. The CMD HD hard drive (cmdhd) has.")]
        [TestCase("disk", "Device must be a number (e.g. 9).")]
        public void Press_WhatIsNotThere_IsAnError(string typed, string error)
        {
            _dispatcher.InvokeText("machine.iec.press " + typed, _ctx);
            Assert.That(_ctx.Sink.Errors, Is.EqualTo(new[] { error }));
        }

        /// <summary>A number nobody has, and a word, are errors.</summary>
        /// <param name="device">What is typed.</param>
        /// <param name="error">What is answered.</param>
        [TestCase("9", "Nothing is attached at device 9.")]
        [TestCase("disk", "Device must be a number (e.g. 8).")]
        public void WrongDevice_IsAnError(string device, string error)
        {
            _dispatcher.InvokeText("machine.iec.state " + device, _ctx);
            Assert.That(_ctx.Sink.Errors, Is.EqualTo(new[] { error }));
        }

        private sealed class DriveWithHead : IECDevice, IIecDriveStateSource
        {
            public DriveWithHead()
                : base(8)
            {
            }

            public IecDriveState ReadDriveState()
            {
                return new IecDriveState { Track = 17, Side = 1, MotorOn = true, LightOn = false, ErrorLightOn = true };
            }

            protected override void OnBusChanged(IECLine busState)
            {
            }
        }

        private sealed class DriveWithPanel : IECDevice, IIecFrontPanel
        {
            public DriveWithPanel()
                : base(10)
            {
                FrontPanel = new OperatorPanelElement[]
                {
                    new OperatorKey("reset", "RESET", "Starts the drive again.", _ =>
                    {
                        Resets++;
                        return "RESET pressed.";
                    }),
                    new OperatorLamp("error", "ERROR", "Something went wrong.", () => false),
                    new OperatorLamp("swap9lamp", "SWAP 9", "The drive answers as number 9.", () => true),
                };
            }

            public int Resets { get; private set; }

            public IReadOnlyList<OperatorPanelElement> FrontPanel { get; }

            protected override void OnBusChanged(IECLine busState)
            {
            }
        }

        private sealed class IecMachine : FakeLoaderMachine, IIecBusMachine
        {
            public IecMachine()
            {
                IECBus bus = new IECBus();
                bus.AddDevice(new DriveWithHead());
                bus.AddDevice(HardDrive);
                DebugBuses.Register("IEC", BusKind.Iec, bus);
            }

            public DriveWithPanel HardDrive { get; } = new DriveWithPanel();

            public IReadOnlyList<IecDeviceKindInfo> AvailableIecKinds { get; } = Array.Empty<IecDeviceKindInfo>();

            public IReadOnlyList<IecDeviceSlotInfo> IecDevices { get; } = new[]
            {
                new IecDeviceSlotInfo(4, "printer", "Test printer"),
                new IecDeviceSlotInfo(8, "drive", "Test drive"),
                new IecDeviceSlotInfo(10, "harddrive", "Test hard drive"),
            };

            public bool AttachIecDevice(int deviceNumber, string kindId) => false;

            public bool DetachIecDevice(int deviceNumber) => false;
        }
    }
}
