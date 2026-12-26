//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.Abstractions.Iec;
using RetroCore.Abstractions.Machines;
using RetroCore.Devices.IEC;
using NUnit.Framework;

namespace RetroCore.Machines.C64.Tests
{
    /// <summary>
    /// The C64's IEC transport-mode option (<see cref="IIecTransportMachine"/>) and its persistence:
    /// the fast KERNAL-trap path vs the authentic bit-level bus, backed by <c>KernalTrapEnabled</c>,
    /// and the device-slot map — both survive a <c>SavePersistentState</c> / <c>LoadPersistentState</c>
    /// round-trip. Deterministic, no ROMs.
    /// </summary>
    [TestFixture]
    public class C64IecTransportTests
    {
        [Test]
        public void DefaultMode_IsFastTrap_AndSupportsBoth()
        {
            C64Machine c64 = new C64Machine();
            IIecTransportMachine transport = c64;

            Assert.Multiple(() =>
            {
                Assert.That(transport.SupportsFastKernalTrap, Is.True);
                Assert.That(transport.IecTransportMode, Is.EqualTo(IecTransportMode.FastKernalTrap));
                Assert.That(c64.KernalTrapEnabled, Is.True, "fast trap = trap enabled");
            });
        }

        [Test]
        public void SetBitLevel_DisablesTheTrap_AndBack()
        {
            C64Machine c64 = new C64Machine();
            IIecTransportMachine transport = c64;

            transport.IecTransportMode = IecTransportMode.BitLevel;
            Assert.That(c64.KernalTrapEnabled, Is.False, "bit-level = trap disabled");
            Assert.That(transport.IecTransportMode, Is.EqualTo(IecTransportMode.BitLevel));

            transport.IecTransportMode = IecTransportMode.FastKernalTrap;
            Assert.That(c64.KernalTrapEnabled, Is.True);
            Assert.That(transport.IecTransportMode, Is.EqualTo(IecTransportMode.FastKernalTrap));
        }

        [Test]
        public void TransportMode_SurvivesPersistenceRoundTrip()
        {
            C64Machine source = new C64Machine();
            ((IIecTransportMachine)source).IecTransportMode = IecTransportMode.BitLevel;

            DictionaryMachineState state = new DictionaryMachineState();
            source.SavePersistentState(state);

            C64Machine restored = new C64Machine();   // default = fast trap
            restored.LoadPersistentState(new DictionaryMachineState(state.Values));

            Assert.That(((IIecTransportMachine)restored).IecTransportMode, Is.EqualTo(IecTransportMode.BitLevel),
                "the bit-level choice was persisted and restored");
        }

        [Test]
        public void DeviceMap_SurvivesPersistenceRoundTrip()
        {
            C64Machine source = new C64Machine();
            Assert.That(((IIecBusMachine)source).AttachIecDevice(9, IecDeviceFactory.Kind1581), Is.True);

            DictionaryMachineState state = new DictionaryMachineState();
            source.SavePersistentState(state);

            C64Machine restored = new C64Machine();
            restored.LoadPersistentState(new DictionaryMachineState(state.Values));

            IReadOnlyList<IecDeviceSlotInfo> devices = ((IIecBusMachine)restored).IecDevices;
            string? at9 = null;
            for (int i = 0; i < devices.Count; i++)
            {
                if (devices[i].DeviceNumber == 9) at9 = devices[i].KindId;
            }
            Assert.That(at9, Is.EqualTo(IecDeviceFactory.Kind1581), "the 1581 at device 9 was restored");
        }
    }
}
