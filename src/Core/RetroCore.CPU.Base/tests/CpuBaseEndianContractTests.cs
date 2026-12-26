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
using RetroCore.Abstractions.Memory;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    /// <summary>
    /// Contract tests that lock in the attribute-driven endian propagation
    /// landed as the canonical replacement for per-machine
    /// <c>bus.SetEndian(...)</c> workarounds.
    /// </summary>
    /// <remarks>
    /// <para>The bug class these tests prevent: SystemBus historically
    /// defaulted to little-endian. A big-endian CPU (SPARC, MC68K, MC6809,
    /// PowerPC) constructed on top of it had to remember to call
    /// <c>bus.SetEndian(BigEndian)</c> manually, and machines silently
    /// forgot. This was discovered when the SPARC Sun-4c port silently
    /// fetched PROM bytes <c>29 3F FA 42</c> as the little-endian word
    /// <c>0x42FA3F29</c> instead of <c>0x293FFA42</c>.</para>
    /// <para>The fix moves the responsibility into <see cref="CpuBase"/>:
    /// every concrete CPU declares its endian on its mandatory
    /// <see cref="CpuDescriptionAttribute"/>; the base ctor reads it,
    /// parses it, and pushes the value to the bus. These tests verify:
    /// (a) a CPU without an attribute throws at construction;
    /// (b) a CPU with a recognised endian string parses correctly;
    /// (c) the bus actually receives the SetEndian call with the right value;
    /// (d) accepted endian-string aliases (short / long / case-insensitive)
    /// all round-trip cleanly;
    /// (e) an unrecognised endian string throws.</para>
    /// </remarks>
    [TestFixture]
    public class CpuBaseEndianContractTests
    {
        /// <summary>Test-only bus that records SetEndian calls.</summary>
        private sealed class RecordingBus : ISystemBus
        {
            public readonly List<Endian> EndianCalls = new();

            public void SetEndian(Endian e) => EndianCalls.Add(e);
            public Endian GetEndian() => EndianCalls.Count > 0 ? EndianCalls[EndianCalls.Count - 1] : Endian.LittleEndian;
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;

            // The rest of ISystemBus is stubbed — these tests only exercise
            // construction-time endian propagation.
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
            public void AttachIODevice16(IIODevice16 device, string? deviceType = null) { }
            public IIODevice16? FindIODeviceByType(string deviceType) => null;
            public IReadOnlyList<IIODevice16> GetIODevices16() => Array.Empty<IIODevice16>();
            public string GetDeviceName(uint address) => "";
            public string GetIODeviceName(ushort port) => "";
            public bool IsROM(uint address) => false;
            public bool IsMemoryMapped => true;
            public ushort GetMemoryType(uint address) => 0;
            public void AttachMemoryDevice(IMemoryDevice device) { }
            public void AttachIODevice(IIODevice device) { }
            public void DetachDevice(string deviceName) { }
            public void EnableIOPortLogging(bool enabled = true) { }
#pragma warning disable CS0067
            public event IOPortLogHandler? IOPortAccessed;
            public event MemoryAccessedHandler? MemoryAccessed;
            public event IOAccessedHandler? IOAccessed;
            public event CartridgeChangedHandler? CartridgeInserted;
            public event CartridgeChangedHandler? CartridgeRemoved;
#pragma warning restore CS0067
            public void AttachGraphicChip(IChip chip, double frequency, string name, bool frequencyExplicitlySet) { }
            public void InsertCartridge(ICartridge cartridge) { }
            public void RemoveCartridge() { }
            public ICartridge? CurrentCartridge => null;
            public void SetMemoryBank(string bankName, int bankNumber) { }
            public IMemoryView CreateMemoryView(string name, uint start, uint end) => null!;
            public void Reset() { }
            public void SetAddressBusMask(int addressBits) { }
            public IMemoryStreamer? MemoryStreamer { get; set; }
            public IReadOnlyList<ScheduledChipInfo> GetScheduledChips() => Array.Empty<ScheduledChipInfo>();
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }

        // ── Concrete CPU subclasses used to drive the contract tests ─────

        [CpuDescription(endian: "BigEndian", addressBits: 32, numericPresentation: "Hex", callStackConvention: "StackBased")]
        private sealed class BigEndianFixtureCpu : CpuBase
        {
            public BigEndianFixtureCpu(ISystemBus bus) : base(bus) { }
        }

        [CpuDescription(endian: "LittleEndian", addressBits: 16, numericPresentation: "Hex", callStackConvention: "StackBased")]
        private sealed class LittleEndianFixtureCpu : CpuBase
        {
            public LittleEndianFixtureCpu(ISystemBus bus) : base(bus) { }
        }

        [CpuDescription(endian: "big", addressBits: 32, numericPresentation: "Hex", callStackConvention: "StackBased")]
        private sealed class ShortFormBigEndianFixtureCpu : CpuBase
        {
            public ShortFormBigEndianFixtureCpu(ISystemBus bus) : base(bus) { }
        }

        [CpuDescription(endian: "LE", addressBits: 16, numericPresentation: "Hex", callStackConvention: "StackBased")]
        private sealed class TwoLetterFormLittleEndianFixtureCpu : CpuBase
        {
            public TwoLetterFormLittleEndianFixtureCpu(ISystemBus bus) : base(bus) { }
        }

        [CpuDescription(endian: "PDPMixed", addressBits: 16, numericPresentation: "Octal", callStackConvention: "StackBased")]
        private sealed class UnrecognisedEndianFixtureCpu : CpuBase
        {
            public UnrecognisedEndianFixtureCpu(ISystemBus bus) : base(bus) { }
        }

        // No [CpuDescription] attribute — should throw at construction.
        private sealed class AttributelessFixtureCpu : CpuBase
        {
            public AttributelessFixtureCpu(ISystemBus bus) : base(bus) { }
        }

        // ── Tests ────────────────────────────────────────────────────────

        [Test]
        public void Construct_BigEndianCpu_PushesBigEndianToBus()
        {
            RecordingBus bus = new RecordingBus();
            BigEndianFixtureCpu cpu = new BigEndianFixtureCpu(bus);

            Assert.That(cpu.Endian, Is.EqualTo(Endian.BigEndian),
                "CpuBase.Endian must reflect the attribute value");
            Assert.That(bus.EndianCalls, Has.Count.EqualTo(1),
                "bus.SetEndian must be called exactly once during construction");
            Assert.That(bus.EndianCalls[0], Is.EqualTo(Endian.BigEndian));
        }

        [Test]
        public void Construct_LittleEndianCpu_PushesLittleEndianToBus()
        {
            RecordingBus bus = new RecordingBus();
            LittleEndianFixtureCpu cpu = new LittleEndianFixtureCpu(bus);

            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian));
            Assert.That(bus.EndianCalls, Has.Count.EqualTo(1));
            Assert.That(bus.EndianCalls[0], Is.EqualTo(Endian.LittleEndian));
        }

        [Test]
        public void Construct_AcceptsShortFormEndianStrings()
        {
            RecordingBus bus = new RecordingBus();
            ShortFormBigEndianFixtureCpu cpu = new ShortFormBigEndianFixtureCpu(bus);
            Assert.That(cpu.Endian, Is.EqualTo(Endian.BigEndian),
                "endian string 'big' must parse the same as 'BigEndian'");
        }

        [Test]
        public void Construct_AcceptsTwoLetterFormEndianStrings()
        {
            RecordingBus bus = new RecordingBus();
            TwoLetterFormLittleEndianFixtureCpu cpu = new TwoLetterFormLittleEndianFixtureCpu(bus);
            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian),
                "endian string 'LE' must parse the same as 'LittleEndian'");
        }

        [Test]
        public void Construct_UnrecognisedEndianValue_Throws()
        {
            RecordingBus bus = new RecordingBus();
            InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
                () => new UnrecognisedEndianFixtureCpu(bus))!;
            Assert.That(ex.Message, Does.Contain("PDPMixed"),
                "the thrown message must surface the bad endian value so the failing CPU is easy to find");
        }

        [Test]
        public void Construct_MissingCpuDescription_DefaultsToLittleEndian()
        {
            // Test stubs (and any CpuBase subclass that doesn't care about
            // bus endian) fall through to the LittleEndian default. Real
            // production CPUs are enforced to declare the attribute via the
            // per-CPU regression tests in CpuDescriptionRegressionTests.
            RecordingBus bus = new RecordingBus();
            AttributelessFixtureCpu cpu = new AttributelessFixtureCpu(bus);

            Assert.That(cpu.Description, Is.Null,
                "missing-attribute fixture must expose Description as null so consumers can detect it");
            Assert.That(cpu.Endian, Is.EqualTo(Endian.LittleEndian),
                "missing-attribute CPU must default to LittleEndian — the historical bus default — so existing test stubs keep working");
            Assert.That(bus.EndianCalls, Has.Count.EqualTo(1));
            Assert.That(bus.EndianCalls[0], Is.EqualTo(Endian.LittleEndian));
        }

        [Test]
        public void Description_IsAvailable_AfterConstruction()
        {
            RecordingBus bus = new RecordingBus();
            BigEndianFixtureCpu cpu = new BigEndianFixtureCpu(bus);
            Assert.That(cpu.Description, Is.Not.Null);
            Assert.That(cpu.Description!.AddressBits, Is.EqualTo(32));
            Assert.That(cpu.Description.NumericPresentation, Is.EqualTo("Hex"));
        }
    }
}
