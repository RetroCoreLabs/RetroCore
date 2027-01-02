//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Chips;
using NUnit.Framework;

namespace RetroCore.SystemBus.Tests
{
    /// <summary>
    /// Regression guard for the covariant-return-vs-default-interface-method
    /// trap that landed initial chip.list / DAP integration broken: the
    /// concrete <see cref="SystemBus.MemorySpaces"/> returns
    /// <see cref="MemorySpace"/>, while <see cref="ISystemBus.MemorySpaces"/>
    /// declares <see cref="IMemorySpace"/> with a default implementation of
    /// null. C# does NOT treat a covariant-return concrete property as an
    /// interface implementation when the interface has a default
    /// implementation — without the explicit <c>IReadOnlyList&lt;IMemorySpace&gt;? ISystemBus.MemorySpaces</c>
    /// forward in <see cref="SystemBus"/>, every caller that reads through
    /// the interface (chip browser, DAP server, any new tooling) silently
    /// gets null and the per-space metadata never reaches them.
    /// </summary>
    /// <remarks>
    /// Tests deliberately go THROUGH the interface — assigning the bus to an
    /// <see cref="ISystemBus"/>-typed local — so the trap is reproduced
    /// exactly as the production callers experience it.
    /// </remarks>
    [TestFixture]
    public class MemorySpaceInterfaceTests
    {
        /// <summary>
        /// Before <see cref="SystemBus.ConfigureMemorySpaces"/> runs, the
        /// interface's MemorySpaces returns null (no per-space metadata
        /// available). Flat-memory machines stay in this state.
        /// </summary>
        [Test]
        public void ISystemBus_MemorySpaces_IsNull_WhenSpacesNotConfigured()
        {
            ISystemBus bus = new SystemBus();
            Assert.That(bus.MemorySpaces, Is.Null, "Flat-memory buses (no Configure call) must surface null through the interface.");
        }

        /// <summary>
        /// After ConfigureMemorySpaces the interface's MemorySpaces returns
        /// the configured spaces. THIS is the test that catches the
        /// covariant-return trap: if SystemBus.MemorySpaces (concrete) was
        /// the only property defined, the interface getter would return the
        /// default null and this assertion would fail.
        /// </summary>
        [Test]
        public void ISystemBus_MemorySpaces_ReturnsConfiguredSpaces_ThroughInterface()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("Control", "OBIO", "OBMEM");

            ISystemBus iface = bus;
            IReadOnlyList<IMemorySpace>? spacesViaInterface = iface.MemorySpaces;

            Assert.That(spacesViaInterface, Is.Not.Null, "ISystemBus.MemorySpaces must reach the concrete _spaces — covariant return needs an explicit interface forward.");
            Assert.That(spacesViaInterface!.Count, Is.EqualTo(3));
            Assert.That(spacesViaInterface[0].Name, Is.EqualTo("Control"));
            Assert.That(spacesViaInterface[1].Name, Is.EqualTo("OBIO"));
            Assert.That(spacesViaInterface[2].Name, Is.EqualTo("OBMEM"));
        }

        /// <summary>
        /// Concrete and interface views point at the same backing array —
        /// pinning the contract that the interface impl is a forward, not a
        /// snapshot copy. A naive implementation that did
        /// <c>new List&lt;IMemorySpace&gt;(...)</c> on every interface access
        /// would also pass the count/name checks above but break this one
        /// and leak per-access allocations.
        /// </summary>
        [Test]
        public void Interface_And_Concrete_Spaces_AreSameInstance()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("A", "B");

            IReadOnlyList<MemorySpace>? concrete = bus.MemorySpaces;
            IReadOnlyList<IMemorySpace>? iface = ((ISystemBus)bus).MemorySpaces;

            Assert.That(concrete, Is.Not.Null);
            Assert.That(iface, Is.Not.Null);
            Assert.That(ReferenceEquals(concrete, iface), Is.True,
                "Interface forward should expose the same _spaces array, not a copy.");
        }

        /// <summary>
        /// Devices installed via the per-space mapper show up in
        /// <see cref="IMemorySpace.GetDevices"/> — the link
        /// <c>MachineAttachmentInfo.Refresh</c> walks to tag each chip with
        /// its space name. Broken here means broken Space column in
        /// chip.list.
        /// </summary>
        [Test]
        public void GetDevices_ReturnsInstalledDevices_PerSpace()
        {
            SystemBus bus = new SystemBus();
            bus.ConfigureMemorySpaces("Control", "OBIO");

            FakeDevice fakeChip = new FakeDevice(0x100, 0x10F, "FakeChip");
            bus.GetSpaceMapper(1).InstallDevice(fakeChip, "FakeChip");

            ISystemBus iface = bus;
            IReadOnlyList<IMemorySpace>? spaces = iface.MemorySpaces;
            Assert.That(spaces, Is.Not.Null);
            IReadOnlyList<IMemoryDevice> obioDevices = spaces![1].GetDevices();
            Assert.That(obioDevices.Count, Is.EqualTo(1));
            Assert.That(ReferenceEquals(obioDevices[0], fakeChip), Is.True);
            Assert.That(spaces[0].GetDevices().Count, Is.EqualTo(0), "Control space had no installs.");
        }

        /// <summary>Minimal IMemoryDevice for the device-mapping test — no scheduler, no clocking, just enough surface to be installable.</summary>
        private sealed class FakeDevice : IMemoryDevice
        {
            public FakeDevice(uint start, uint end, string name)
            {
                StartAddress = start;
                EndAddress = end;
                Name = name;
            }

            public string Name { get; }
            public string ChipType => "Fake";
            public uint StartAddress { get; }
            public uint EndAddress { get; }
            public uint Size => EndAddress - StartAddress + 1;
            public ushort MemoryType { get => 0; set { } }
            public bool IsEnabled { get => true; set { } }
            public bool IsMappedAddress(uint address) => address >= StartAddress && address <= EndAddress;
            public byte ReadByte(uint address) => 0;

            public byte PeekByte(uint address) => ReadByte(address);
            public void WriteByte(uint address, byte value) { }
            public void Reset() { }
        }
    }
}
