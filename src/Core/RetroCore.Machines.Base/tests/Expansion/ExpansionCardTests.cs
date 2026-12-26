//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Chips;
using RetroCore.Abstractions.Diagnostics;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Memory;
using RetroCore.Abstractions.Storage;
using RetroCore.Machines.Base.Expansion;
using NUnit.Framework;

namespace RetroCore.Machines.Base.Tests.Expansion
{
    /// <summary>
    /// Tests for the expansion-card infrastructure in
    /// <c>RetroCore.Machines.Base.Expansion</c>: the
    /// <see cref="IExpansionCard"/> / <see cref="IExpansionHost"/> contract,
    /// the <see cref="RomCartridge"/> reference implementation, and the
    /// <see cref="StorageSlotRegistry.UnregisterSlot"/> teardown path used by
    /// hot-swap-capable machines.
    /// </summary>
    [TestFixture]
    public class ExpansionCardTests
    {
        // ── DefaultExpansionHost ────────────────────────────────────────────

        [Test]
        public void DefaultExpansionHost_RequiresBusAndStorage()
        {
            StorageSlotRegistry storage = new StorageSlotRegistry();
            Assert.Throws<ArgumentNullException>(() => new DefaultExpansionHost(null!, storage));
            Assert.Throws<ArgumentNullException>(() => new DefaultExpansionHost(new OverlayRecordingBus(), null!));
        }

        [Test]
        public void DefaultExpansionHost_ExposesBusAndStorage_NullInterruptsByDefault()
        {
            OverlayRecordingBus bus = new OverlayRecordingBus();
            StorageSlotRegistry storage = new StorageSlotRegistry();

            DefaultExpansionHost host = new DefaultExpansionHost(bus, storage);

            Assert.That(host.Bus, Is.SameAs(bus));
            Assert.That(host.Storage, Is.SameAs(storage));
            Assert.That(host.RaiseIRQ, Is.Null);
            Assert.That(host.RaiseFIRQ, Is.Null);
            Assert.That(host.RaiseNMI, Is.Null);
        }

        [Test]
        public void DefaultExpansionHost_PropagatesInterruptRaisers()
        {
            bool irqLast = false, firqLast = false, nmiLast = false;
            DefaultExpansionHost host = new DefaultExpansionHost(
                new OverlayRecordingBus(),
                new StorageSlotRegistry(),
                raiseIRQ: v => irqLast = v,
                raiseFIRQ: v => firqLast = v,
                raiseNMI: v => nmiLast = v);

            host.RaiseIRQ!.Invoke(true);
            host.RaiseFIRQ!.Invoke(true);
            host.RaiseNMI!.Invoke(true);

            Assert.That(irqLast, Is.True);
            Assert.That(firqLast, Is.True);
            Assert.That(nmiLast, Is.True);
        }

        // ── IExpansionPort (generic cartridge connector) ────────────────────

        [Test]
        public void Port_RoutesEachLine_ToItsMachineSink()
        {
            // The host doubles as the IExpansionPort; each Set… must fan out to
            // the matching machine-supplied raiser with the asserted level.
            bool? irq = null, firq = null, nmi = null, halt = null;
            DefaultExpansionHost host = new DefaultExpansionHost(
                new OverlayRecordingBus(),
                new StorageSlotRegistry(),
                raiseIRQ: v => irq = v,
                raiseFIRQ: v => firq = v,
                raiseNMI: v => nmi = v,
                raiseHalt: v => halt = v);

            host.Port.SetIrq(true);
            host.Port.SetFirq(true);
            host.Port.SetNmi(true);
            host.Port.SetHalt(true);

            Assert.That(irq, Is.True);
            Assert.That(firq, Is.True);
            Assert.That(nmi, Is.True);
            Assert.That(halt, Is.True);
        }

        [Test]
        public void Port_UnroutedLine_IsSafeNoOp()
        {
            // A machine that doesn't route a line (null sink) must let a card drive
            // it without throwing — the call is simply a no-op.
            DefaultExpansionHost host = new DefaultExpansionHost(
                new OverlayRecordingBus(), new StorageSlotRegistry());

            Assert.DoesNotThrow(() =>
            {
                host.Port.SetIrq(true);
                host.Port.SetFirq(true);
                host.Port.SetNmi(true);
                host.Port.SetHalt(true);
            });
        }

        [Test]
        public void Port_ReleaseAll_DeassertsEveryLine_OnCartridgeRemoval()
        {
            // On cartridge removal the card calls Port.ReleaseAll(); every routed
            // line must be driven to false so nothing it left asserted (a latched
            // /NMI, a held FIRQ edge) outlives the removed cart.
            bool irq = true, firq = true, nmi = true, halt = true;
            DefaultExpansionHost host = new DefaultExpansionHost(
                new OverlayRecordingBus(),
                new StorageSlotRegistry(),
                raiseIRQ: v => irq = v,
                raiseFIRQ: v => firq = v,
                raiseNMI: v => nmi = v,
                raiseHalt: v => halt = v);

            // Card asserts some lines, then is removed.
            host.Port.SetNmi(true);
            host.Port.SetFirq(true);

            host.Port.ReleaseAll();

            Assert.That(irq, Is.False, "IRQ must be released.");
            Assert.That(firq, Is.False, "FIRQ must be released.");
            Assert.That(nmi, Is.False, "NMI must be released.");
            Assert.That(halt, Is.False, "HALT must be released.");
        }

        // ── RomCartridge ────────────────────────────────────────────────────

        [Test]
        public void RomCartridge_RequiresData_AndNonEmpty()
        {
            Assert.Throws<ArgumentNullException>(() => new RomCartridge(null!, 0xC000, "Test"));
            Assert.Throws<ArgumentException>(() => new RomCartridge(new byte[0], 0xC000, "Empty"));
        }

        [Test]
        public void RomCartridge_ComputesEndAddress_FromRomSize()
        {
            byte[] data = new byte[0x2000]; // 8 KB
            RomCartridge cart = new RomCartridge(data, 0xC000, "Test Cart");

            Assert.That(cart.StartAddress, Is.EqualTo(0xC000u));
            Assert.That(cart.EndAddress, Is.EqualTo(0xC000u + 0x2000u - 1));
            Assert.That(cart.IsInstalled, Is.False);
        }

        [Test]
        public void RomCartridge_Install_InvokesInstallOverlay_WithEnabledTrue()
        {
            byte[] data = { 0xAA, 0xBB, 0xCC };
            OverlayRecordingBus bus = new OverlayRecordingBus();
            DefaultExpansionHost host = new DefaultExpansionHost(bus, new StorageSlotRegistry());
            RomCartridge cart = new RomCartridge(data, 0xC000, "Test");

            cart.Install(host);

            Assert.That(cart.IsInstalled, Is.True);
            Assert.That(bus.Installs.Count, Is.EqualTo(1));
            OverlayInstall record = bus.Installs[0];
            Assert.That(record.StartAddress, Is.EqualTo(0xC000u));
            Assert.That(record.EndAddress, Is.EqualTo(0xC002u));
            Assert.That(record.Name, Is.EqualTo("Test"));
            Assert.That(record.ReadOnly, Is.True);
            Assert.That(record.Enabled, Is.True);
            Assert.That(record.Data, Is.SameAs(data));
        }

        [Test]
        public void RomCartridge_Install_Twice_Throws()
        {
            RomCartridge cart = new RomCartridge(new byte[] { 0x01 }, 0xC000, "Test");
            DefaultExpansionHost host = new DefaultExpansionHost(new OverlayRecordingBus(), new StorageSlotRegistry());

            cart.Install(host);
            Assert.Throws<InvalidOperationException>(() => cart.Install(host));
        }

        [Test]
        public void RomCartridge_Uninstall_DisablesOverlay_IfInstalled()
        {
            OverlayRecordingBus bus = new OverlayRecordingBus();
            RomCartridge cart = new RomCartridge(new byte[] { 0xFF }, 0xC000, "Test");

            cart.Install(new DefaultExpansionHost(bus, new StorageSlotRegistry()));
            cart.Uninstall();

            Assert.That(cart.IsInstalled, Is.False);
            Assert.That(bus.EnabledChanges.Count, Is.EqualTo(1));
            Assert.That(bus.EnabledChanges[0].Name, Is.EqualTo("Test"));
            Assert.That(bus.EnabledChanges[0].Enabled, Is.False);
        }

        [Test]
        public void RomCartridge_Uninstall_WithoutInstall_IsNoOp()
        {
            RomCartridge cart = new RomCartridge(new byte[] { 0xFF }, 0xC000, "Test");
            Assert.DoesNotThrow(() => cart.Uninstall());
            Assert.That(cart.IsInstalled, Is.False);
        }

        [Test]
        public void RomCartridge_CanBeReinstalled_AfterUninstall()
        {
            OverlayRecordingBus bus = new OverlayRecordingBus();
            DefaultExpansionHost host = new DefaultExpansionHost(bus, new StorageSlotRegistry());
            RomCartridge cart = new RomCartridge(new byte[] { 0xFF }, 0xC000, "Test");

            cart.Install(host);
            cart.Uninstall();
            cart.Install(host);

            Assert.That(cart.IsInstalled, Is.True);
            Assert.That(bus.Installs.Count, Is.EqualTo(2));
        }

        // ── StorageSlotRegistry.UnregisterSlot ──────────────────────────────

        [Test]
        public void UnregisterSlot_RemovesSlot_AndReturnsTrue()
        {
            StorageSlotRegistry reg = new StorageSlotRegistry();
            reg.RegisterSlot(
                new StorageSlotDescriptor("temp", MachineMediaType.Disks, 1, "temp slot", new[] { ".img" }),
                mountHandler: (_, _, _, _) => true);

            Assert.That(reg.GetSlots().Count, Is.EqualTo(1));

            bool removed = reg.UnregisterSlot("temp");

            Assert.That(removed, Is.True);
            Assert.That(reg.GetSlots().Count, Is.EqualTo(0));
        }

        [Test]
        public void UnregisterSlot_UnknownSlot_ReturnsFalse()
        {
            StorageSlotRegistry reg = new StorageSlotRegistry();
            Assert.That(reg.UnregisterSlot("does-not-exist"), Is.False);
        }

        [Test]
        public void UnregisterSlot_IsCaseInsensitive()
        {
            StorageSlotRegistry reg = new StorageSlotRegistry();
            reg.RegisterSlot(
                new StorageSlotDescriptor("Floppy", MachineMediaType.Disks, 1, "d", new[] { ".img" }),
                mountHandler: (_, _, _, _) => true);

            Assert.That(reg.UnregisterSlot("FLOPPY"), Is.True);
            Assert.That(reg.GetSlots().Count, Is.EqualTo(0));
        }

        [Test]
        public void ExpansionCard_CanAddSlot_OnInstall_AndRemoveOnUninstall()
        {
            // End-to-end: a card-provided storage slot lifecycle.
            OverlayRecordingBus bus = new OverlayRecordingBus();
            StorageSlotRegistry storage = new StorageSlotRegistry();
            DefaultExpansionHost host = new DefaultExpansionHost(bus, storage);

            SlotAddingCard card = new SlotAddingCard();
            card.Install(host);

            Assert.That(storage.GetSlots().Count, Is.EqualTo(1));
            Assert.That(storage.GetSlots()[0].SlotId, Is.EqualTo("card-floppy"));

            card.Uninstall();

            Assert.That(storage.GetSlots().Count, Is.EqualTo(0));
        }

        // ── Test doubles ────────────────────────────────────────────────────

        private sealed class SlotAddingCard : IExpansionCard
        {
            private IExpansionHost? _host;
            public string Name => "Slot-Adding Test Card";

            public void Install(IExpansionHost host)
            {
                _host = host;
                host.Storage.RegisterSlot(
                    new StorageSlotDescriptor("card-floppy", MachineMediaType.Disks, 2,
                        "Test card floppy", new[] { ".dsk" }),
                    mountHandler: (_, _, _, _) => true);
            }

            public void Uninstall()
            {
                _host?.Storage.UnregisterSlot("card-floppy");
                _host = null;
            }
        }

        /// <summary>Minimal ISystemBus fake that records overlay installs + enable-changes.</summary>
        private sealed class OverlayRecordingBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public List<OverlayInstall> Installs { get; } = new List<OverlayInstall>();
            public List<OverlayEnableChange> EnabledChanges { get; } = new List<OverlayEnableChange>();

            public void InstallOverlay(uint startAddress, uint endAddress, byte[] data, bool readOnly, string name, bool enabled = false)
            {
                Installs.Add(new OverlayInstall
                {
                    StartAddress = startAddress,
                    EndAddress = endAddress,
                    Data = data,
                    ReadOnly = readOnly,
                    Name = name,
                    Enabled = enabled
                });
            }

            public bool SetOverlayEnabled(string name, bool enabled)
            {
                EnabledChanges.Add(new OverlayEnableChange { Name = name, Enabled = enabled });
                return true;
            }

            // Everything else is a no-op — the expansion-card tests don't touch the rest.
            public byte ReadMemory(uint address) => 0;
            public void WriteMemory(uint address, byte value) { }
            public ushort ReadMemory16(uint address) => 0;
            public void WriteMemory16(uint address, ushort value) { }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) { }
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) { }
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => 0;
            public ushort ReadMemory16(uint address, ReadFlags flags) => 0;
            public uint ReadMemory32(uint address, ReadFlags flags) => 0;
            public byte ReadIO(ushort port) => 0;
            public void WriteIO(ushort port, byte value) { }
            public ushort ReadIO16(ushort port) => 0;
            public void WriteIO16(ushort port, ushort value) { }
            public bool ReadIOWord(uint port, out ushort value) { value = 0; return false; }
            public bool WriteIOWord(uint port, ushort value) => false;
            public string GetDeviceName(uint address) => string.Empty;
            public string GetIODeviceName(ushort port) => string.Empty;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public void RegisterDevice(IChip device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
            public event IOPortLogHandler? IOPortAccessed { add { } remove { } }
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public event MemoryAccessedHandler? MemoryAccessed { add { } remove { } }
            public event IOAccessedHandler? IOAccessed { add { } remove { } }
            public event CartridgeChangedHandler? CartridgeInserted { add { } remove { } }
            public event CartridgeChangedHandler? CartridgeRemoved { add { } remove { } }
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public bool IsROM(uint address) => false;
            public Endian GetEndian() => Endian.BigEndian;
            public ushort ReadMemory32W(uint address, bool wordAligned) => 0;
            public void WriteMemory32W(uint address, ushort value, bool wordAligned) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void SetEndian(Endian bigEndian) { }
        }

        internal sealed class OverlayInstall
        {
            public uint StartAddress;
            public uint EndAddress;
            public byte[] Data = null!;
            public bool ReadOnly;
            public string Name = string.Empty;
            public bool Enabled;
        }

        internal sealed class OverlayEnableChange
        {
            public string Name = string.Empty;
            public bool Enabled;
        }
    }
}
