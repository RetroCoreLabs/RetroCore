//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Machines.Console;
using RetroCore.Machines.Base.Activity;
using RetroCore.Machines.Base.Console;

using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Activity
{
    /// <summary>
    /// Tests that <see cref="MachineBase.InitializeActivity"/> registers and drives serial TX/RX
    /// activity LEDs straight from an <see cref="IConsoleHost"/>'s console ports — the framework path
    /// that replaced the standalone character-device manager.
    /// </summary>
    [TestFixture]
    public class MachineBaseConsoleActivityTests
    {
        private static DeviceActivitySample Find(DeviceActivityHub hub, string id)
        {
            List<DeviceActivitySample> dest = new List<DeviceActivitySample>();
            hub.Snapshot(dest);
            for (int i = 0; i < dest.Count; i++)
            {
                if (dest[i].Id == id)
                {
                    return dest[i];
                }
            }

            Assert.Fail("indicator '" + id + "' not found");
            return default;
        }

        [Test]
        public void InitializeActivity_RegistersSerialTxRx_PerPort()
        {
            ConsoleToyMachine m = new ConsoleToyMachine();
            m.InitializeActivity();

            DeviceActivitySample tx = Find(m.DeviceActivity, "serial0:tx");
            DeviceActivitySample rx = Find(m.DeviceActivity, "serial0:rx");

            Assert.That(tx.Category, Is.EqualTo(DeviceActivityCategory.SerialTransmit));
            Assert.That(rx.Category, Is.EqualTo(DeviceActivityCategory.SerialReceive));
            Assert.That(tx.Group, Is.EqualTo("serial0"), "a port's TX+RX share one section group");
            Assert.That(rx.Group, Is.EqualTo("serial0"));
        }

        [Test]
        public void ChipOutput_PulsesTx_NotRx()
        {
            ConsoleToyMachine m = new ConsoleToyMachine();
            m.InitializeActivity();

            m.Port.EmitByteToHost(0x41); // machine → host (TX)

            Assert.That(Find(m.DeviceActivity, "serial0:tx").Level, Is.EqualTo(1.0f));
            Assert.That(Find(m.DeviceActivity, "serial0:rx").Level, Is.EqualTo(0.0f));
        }

        [Test]
        public void HostInput_PulsesRx_NotTx()
        {
            ConsoleToyMachine m = new ConsoleToyMachine();
            m.InitializeActivity();

            bool ok = m.Port.TryWriteByte(0x42); // host → machine (RX)
            Assert.That(ok, Is.True);

            Assert.That(Find(m.DeviceActivity, "serial0:rx").Level, Is.EqualTo(1.0f));
            Assert.That(Find(m.DeviceActivity, "serial0:tx").Level, Is.EqualTo(0.0f));
        }

        [Test]
        public void InitializeActivity_IsIdempotent()
        {
            ConsoleToyMachine m = new ConsoleToyMachine();
            m.InitializeActivity();
            Assert.DoesNotThrow(() => m.InitializeActivity());

            List<DeviceActivitySample> dest = new List<DeviceActivitySample>();
            m.DeviceActivity.Snapshot(dest);
            Assert.That(dest.Count, Is.EqualTo(2), "exactly one TX + one RX indicator for the single port");
        }

        // A served block lights the drive's lamp by its exact id and by the id without the
        // controller's trailing digits, block after block (the machine keeps the lamps it found),
        // and a lamp registered after the first block is found from then on.
        [Test]
        public void BlockActivity_PulsesTheDriveLamps_AlsoOnesRegisteredLater()
        {
            ConsoleToyMachine m = new ConsoleToyMachine();
            m.DeviceActivity.Register("ata0:0", "Disk 1", "ata", DeviceActivityCategory.HardDisk, DeviceActivityMode.Pulse);

            m.StorageManager.ReportActivity("ata0", 0, isWrite: false);
            Assert.That(Find(m.DeviceActivity, "ata0:0").Level, Is.EqualTo(1.0f), "exact id");

            m.DeviceActivity.Register("ata:0", "Disk", "ata", DeviceActivityCategory.HardDisk, DeviceActivityMode.Pulse);
            for (int i = 0; i < 50; i++)
            {
                m.DeviceActivity.Decay();
            }
            Assert.That(Find(m.DeviceActivity, "ata0:0").Level, Is.EqualTo(0.0f), "faded");

            m.StorageManager.ReportActivity("ata0", 0, isWrite: true);
            Assert.That(Find(m.DeviceActivity, "ata0:0").Level, Is.EqualTo(1.0f), "exact id, second block");
            Assert.That(Find(m.DeviceActivity, "ata:0").Level, Is.EqualTo(1.0f), "the slot id registered after the first block");

            m.DeviceActivity.Decay();
            float before = Find(m.DeviceActivity, "ata0:0").Level;
            m.StorageManager.ReportActivity("ata0", 1, isWrite: false);
            Assert.That(Find(m.DeviceActivity, "ata0:0").Level, Is.EqualTo(before), "another unit does not light unit 0's lamp");
        }

        // ── Minimal MachineBase that is also an IConsoleHost with one real MachineConsole serial port. ──
        private sealed class ConsoleToyMachine : MachineBase, IConsoleHost
        {
            private readonly MachineConsole _port = new MachineConsole("serial0", ConsoleKind.Serial);
            private readonly IMachineConsole[] _ports;

            public ConsoleToyMachine() : base(new MachineBaseTests.NullBus(), new MachineBaseTests.CountingCpu(new MachineBaseTests.NullBus()))
            {
                _ports = new IMachineConsole[] { _port };
            }

            public MachineConsole Port => _port;

            public override void Reset() { }

            public override long Run(int maxInstructions) => 0;

            public IMachineConsole PrimaryConsole => _port;

            public IReadOnlyList<IMachineConsole> Consoles => _ports;
        }
    }
}
