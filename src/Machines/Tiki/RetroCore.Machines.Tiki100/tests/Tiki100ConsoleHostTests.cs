//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Activity;

using NUnit.Framework;

namespace RetroCore.Machines.Tiki100.Tests
{
    /// <summary>
    /// Tests that the Tiki-100 exposes its two Z80 SIO channels as console/serial ports via
    /// <see cref="IConsoleHost"/>, and that serial traffic lights the device-activity LEDs.
    /// </summary>
    [TestFixture]
    public class Tiki100ConsoleHostTests
    {
        [Test]
        public void Machine_IsConsoleHost_WithTwoSerialPorts()
        {
            Tiki100Machine m = new Tiki100Machine();
            IConsoleHost host = m;

            Assert.That(host.Consoles, Has.Count.EqualTo(2), "Tiki-100 has two SIO channels = two serial ports");
            Assert.That(host.Consoles[0].Name, Is.EqualTo("serial0"));
            Assert.That(host.Consoles[1].Name, Is.EqualTo("serial1"));
            Assert.That(host.PrimaryConsole, Is.SameAs(host.Consoles[0]), "primary must be the first console");
            Assert.That(host.Consoles[0].Kind, Is.EqualTo(ConsoleKind.Serial));
        }

        [Test]
        public void Ports_ExposeRxActivitySurface()
        {
            Tiki100Machine m = new Tiki100Machine();
            IConsoleHost host = m;

            Assert.That(host.Consoles[0] is IConsoleInputActivity, Is.True, "serial0 must surface RX activity for the LED");
            Assert.That(host.Consoles[1] is IConsoleInputActivity, Is.True, "serial1 must surface RX activity for the LED");
        }

        [Test]
        public void InitializeActivity_RegistersFourSerialLeds_GroupedPerPort()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.InitializeActivity();

            List<DeviceActivitySample> snap = new List<DeviceActivitySample>();
            m.DeviceActivity.Snapshot(snap);

            // Among the indicators there must be the four serial ones, two per port group.
            AssertHas(snap, "serial0:tx", DeviceActivityCategory.SerialTransmit, "serial0");
            AssertHas(snap, "serial0:rx", DeviceActivityCategory.SerialReceive, "serial0");
            AssertHas(snap, "serial1:tx", DeviceActivityCategory.SerialTransmit, "serial1");
            AssertHas(snap, "serial1:rx", DeviceActivityCategory.SerialReceive, "serial1");
        }

        [Test]
        public void HostInput_OnSerial0_PulsesSerial0Rx_Only()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.InitializeActivity();

            bool ok = m.Serial0.TryWriteByte((byte)'X');
            Assert.That(ok, Is.True);

            Assert.That(Level(m.DeviceActivity, "serial0:rx"), Is.EqualTo(1.0f));
            Assert.That(Level(m.DeviceActivity, "serial0:tx"), Is.EqualTo(0.0f));
            Assert.That(Level(m.DeviceActivity, "serial1:rx"), Is.EqualTo(0.0f), "other port's LED must stay dark");
        }

        // ── Serial ports as runtime-discoverable character devices (the console.attach target) ──

        [Test]
        public void InitializeActivity_RegistersBothSerialPorts_AsCharacterDevices()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.InitializeActivity();   // the engine calls this on attach

            // Both SIO ports must be discoverable through the runtime character-device API
            // (MachineBase.CharacterDevices) so console.attach can bridge transports to them.
            //
            // The registered device is the machine's port as published by
            // MachineBase.ConsolePorts — i.e. the TX-history-buffered wrapper that
            // MachineBase installs centrally, NOT the raw Z80Sio2ChannelConsole that
            // Serial0 / Serial1 expose. Transports and renderers must both resolve to
            // that same buffered object or one of them would bypass the history ring.
            Assert.That(m.CharacterDevices.FindDevice("serial0"), Is.SameAs(m.ConsolePorts[0]));
            Assert.That(m.CharacterDevices.FindDevice("serial1"), Is.SameAs(m.ConsolePorts[1]));

            // ...and that published port really does retain history.
            Assert.That(m.ConsolePorts[0], Is.InstanceOf<IConsoleHistory>());
            Assert.That(m.ConsolePorts[1], Is.InstanceOf<IConsoleHistory>());
        }

        [Test]
        public void CharacterDevices_Attach_BridgesTransportToNamedSerialPort()
        {
            Tiki100Machine m = new Tiki100Machine();
            m.InitializeActivity();

            // This is exactly what `console.attach serial1 <spec>` does: resolve the device by
            // name through the manager and attach a transport to it.
            FakeTransport t = new FakeTransport();
            bool ok = m.CharacterDevices.Attach("serial1", t, "test");

            Assert.That(ok, Is.True, "attaching to serial1 by name must succeed");

            // The transport is bridged to the PUBLISHED (history-buffered) port, not
            // the raw Serial1 chip adapter — see the note in
            // InitializeActivity_RegistersBothSerialPorts_AsCharacterDevices.
            Assert.That(t.AttachedTo, Is.SameAs(m.ConsolePorts[1]));
            Assert.That(m.CharacterDevices.AttachedTransports, Has.Count.EqualTo(1));
            Assert.That(m.CharacterDevices.Attach("nope", new FakeTransport(), "x"), Is.False, "unknown port name is rejected");
        }

        [Test]
        public void DeclaredSerialPorts_MatchRuntimeConsoles()
        {
            Tiki100Machine m = new Tiki100Machine();
            IConsoleHost host = m;

            // The static [SerialPort] declarations (host-readable without instantiation) must line
            // up with the runtime ports — same count, same names, in order. This is the drift guard
            // for the hybrid model: static metadata describes, the runtime list is the truth.
            System.Collections.Generic.IReadOnlyList<SerialPortAttribute> declared = m.DeclaredSerialPorts;
            Assert.That(declared, Has.Count.EqualTo(host.Consoles.Count), "declared port count must match the runtime list");
            for (int i = 0; i < declared.Count; i++)
            {
                Assert.That(host.Consoles[i].Name, Is.EqualTo(declared[i].Name), $"declared port {i} name must match the runtime console");
                Assert.That(declared[i].Kind, Is.EqualTo(ConsoleKind.Serial));
            }
            Assert.That(declared[0].Label, Is.EqualTo("SIO channel A"));
        }

        // Minimal IConsoleTransport recording what it was attached to (no real I/O).
        private sealed class FakeTransport : IConsoleTransport
        {
            public IMachineConsole? AttachedTo;
            public string Name => "fake";
            public ConsoleTransportState State => ConsoleTransportState.Open;
            public event ConsoleTransportStateChanged? OnStateChanged { add { } remove { } }
            public void Attach(IMachineConsole console) => AttachedTo = console;
            public void Detach() => AttachedTo = null;
        }

        private static void AssertHas(List<DeviceActivitySample> snap, string id, DeviceActivityCategory cat, string group)
        {
            for (int i = 0; i < snap.Count; i++)
            {
                if (snap[i].Id == id)
                {
                    Assert.That(snap[i].Category, Is.EqualTo(cat), id + " category");
                    Assert.That(snap[i].Group, Is.EqualTo(group), id + " group");
                    return;
                }
            }

            Assert.Fail("serial indicator '" + id + "' was not registered");
        }

        private static float Level(DeviceActivityHub hub, string id)
        {
            List<DeviceActivitySample> snap = new List<DeviceActivitySample>();
            hub.Snapshot(snap);
            for (int i = 0; i < snap.Count; i++)
            {
                if (snap[i].Id == id) return snap[i].Level;
            }

            Assert.Fail("indicator '" + id + "' not found");
            return -1f;
        }

        /// <summary>
        /// A byte the program writes to the serial chip's data ports, 4 and 6, leaves on the port that
        /// belongs to it. The chip took its start address off twice, so no byte ever left.
        /// </summary>
        [Test]
        public void AByteWrittenToTheSerialChipsPorts_LeavesOnItsSerialPort()
        {
            Tiki100Machine machine = new Tiki100Machine();
            IConsoleHost host = machine;
            string sent = string.Empty;
            host.Consoles[0].OnByteOutput += value => sent += "A" + (char)value;
            host.Consoles[1].OnByteOutput += value => sent += "B" + (char)value;

            machine.Bus.WriteIO(0x04, (byte)'x');
            machine.Bus.WriteIO(0x06, (byte)'y');

            Assert.That(sent, Is.EqualTo("AxBy"));
        }
    }
}
