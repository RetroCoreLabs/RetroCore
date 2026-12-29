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
using RetroCore.CPU.Base.Registers;
using NUnit.Framework;

namespace RetroCore.CPU.Base.Tests
{
    [TestFixture]
    public class CpuBaseAndRegistersTests
    {
        [Test]
        public void CpuBase_Construct_StoresBusAndSensibleDefaults()
        {
            NullBus bus = new NullBus();
            ToyCpu cpu = new ToyCpu(bus);

            Assert.That(cpu.Bus, Is.SameAs(bus));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.BlockingState, Is.EqualTo(BlockingState.None));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0L));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0L));
        }

        [Test]
        public void CpuBase_Reset_ClearsCountersAndState()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            cpu.ExecuteOneAndAccount(cycles: 4);
            cpu.EnterBlockingStatePublic(BlockingState.WaitingForInput, "waiting");
            cpu.EnterStopModePublic(StopMode.PAUSED, "user hit pause", faultingPc: 0x1234);

            cpu.Reset();

            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE));
            Assert.That(cpu.BlockingState, Is.EqualTo(BlockingState.None));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(0L));
            Assert.That(cpu.TotalCycles, Is.EqualTo(0L));
        }

        [Test]
        public void CpuBase_RaiseClearInterrupt_RoutesToRegisters()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            cpu.RaiseInterrupt(IrqType.NMI);
            Assert.That(cpu.CpuRegisters!.ReadIrqFlag(IrqType.NMI), Is.True);
            cpu.ClearInterrupt(IrqType.NMI);
            Assert.That(cpu.CpuRegisters!.ReadIrqFlag(IrqType.NMI), Is.False);
        }

        [Test]
        public void CpuBase_AccountInstruction_IncrementsCounters()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            cpu.ExecuteOneAndAccount(cycles: 4);
            cpu.ExecuteOneAndAccount(cycles: 6);
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(2L));
            Assert.That(cpu.TotalCycles, Is.EqualTo(10L));
        }

        [Test]
        public void RegistersBase_Reflection_DiscoversAttributedRegisters()
        {
            ToyRegisters regs = new ToyRegisters { PC = 0x1234, AX = 0x5678 };
            RegisterInfo info = regs.GetRegisterInfo();

            Assert.That(info.GetRegisterByName("PC"), Is.Not.Null, "PC should be discovered");
            Assert.That(info.GetRegisterByName("AX"), Is.Not.Null, "AX should be discovered via [Register] attribute");
            Assert.That(info.GetRegisterByName("PC")!.registerValue, Is.EqualTo(0x1234u));
            Assert.That(info.GetRegisterByName("AX")!.registerValue, Is.EqualTo(0x5678u));
        }

        // cpu.reg pc gave "Cannot evaluate: pc" while cpu.reg PC worked. A name that matches one
        // register when case is ignored finds it; "flags" matches both FLAGS (the number) and
        // Flags (the letters), which every CPU has from RegistersBase, so it finds neither.
        [Test]
        public void RegisterInfo_GetRegisterByName_IgnoresCase_WhenOnlyOneRegisterMatches()
        {
            ToyRegisters regs = new ToyRegisters { PC = 0x1234, AX = 0x5678 };
            RegisterInfo info = regs.GetRegisterInfo();

            Assert.That(info.GetRegisterByName("pc")!.registerValue, Is.EqualTo(0x1234u));
            Assert.That(info.GetRegisterByName("Ax")!.registerValue, Is.EqualTo(0x5678u));
            Assert.That(info.GetRegisterByName("FLAGS")!.registerName, Is.EqualTo("FLAGS"), "an exact name wins");
            Assert.That(info.GetRegisterByName("Flags")!.registerName, Is.EqualTo("Flags"), "an exact name wins");
            Assert.That(info.GetRegisterByName("flags"), Is.Null, "two registers match: no guess");
            Assert.That(info.GetRegisterByName("nosuch"), Is.Null);
        }

        [Test]
        public void RegistersBase_Layout_GroupsAreOrderedByGroupOrder()
        {
            ToyRegisters regs = new ToyRegisters();
            RegisterLayout layout = regs.GetRegisterLayout();

            // ToyRegisters declares two groups: "General" (order 2) and "Core" (order 1).
            // Core must come first after sorting.
            Assert.That(layout.Groups, Has.Count.GreaterThanOrEqualTo(2));
            Assert.That(layout.Groups[0].GroupName, Is.EqualTo("Core"));
            Assert.That(layout.Groups[1].GroupName, Is.EqualTo("General"));
        }

        [Test]
        public void CpuBase_EnterStopMode_CapturesReasonAndFaultingPc()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            cpu.EnterStopModePublic(StopMode.CRASHED, "illegal opcode", 0xDEAD);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.CRASHED));
            Assert.That(cpu.LastStopReason, Is.EqualTo("illegal opcode"));
            Assert.That(cpu.LastFaultingPC, Is.EqualTo(0xDEADu));
        }

        [Test]
        public void CpuBase_EnterStopMode_FiresStopModeChanged()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            StopMode capturedOld = StopMode.NONE;
            StopMode capturedNew = StopMode.NONE;
            string capturedReason = "";
            int fireCount = 0;

            CpuBase.StopModeChangedHandler handler = (oldMode, newMode, reason) =>
            {
                capturedOld = oldMode;
                capturedNew = newMode;
                capturedReason = reason;
                fireCount++;
            };
            cpu.StopModeChanged += handler;

            cpu.EnterStopModePublic(StopMode.PAUSED, "user pause", 0);

            Assert.That(fireCount, Is.EqualTo(1));
            Assert.That(capturedOld, Is.EqualTo(StopMode.NONE));
            Assert.That(capturedNew, Is.EqualTo(StopMode.PAUSED));
            Assert.That(capturedReason, Is.EqualTo("user pause"));
        }

        [Test]
        public void CpuBase_EnterStopMode_DoesNotFireWhenUnchanged()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            cpu.EnterStopModePublic(StopMode.PAUSED, "first", 0);

            int fireCount = 0;
            cpu.StopModeChanged += (_, _, _) => fireCount++;

            // Entering the same mode must NOT fire the event.
            cpu.EnterStopModePublic(StopMode.PAUSED, "same again", 0);

            Assert.That(fireCount, Is.EqualTo(0));
        }

        [Test]
        public void CpuBase_ClearStopMode_FiresStopModeChangedOnce()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            cpu.EnterStopModePublic(StopMode.CRASHED, "bad opcode", 0);

            int fireCount = 0;
            StopMode capturedOld = StopMode.NONE;
            StopMode capturedNew = StopMode.NONE;
            cpu.StopModeChanged += (oldMode, newMode, _) =>
            {
                capturedOld = oldMode;
                capturedNew = newMode;
                fireCount++;
            };

            cpu.ClearStopMode();
            Assert.That(fireCount, Is.EqualTo(1));
            Assert.That(capturedOld, Is.EqualTo(StopMode.CRASHED));
            Assert.That(capturedNew, Is.EqualTo(StopMode.NONE));

            // Second clear when already NONE must NOT fire again.
            cpu.ClearStopMode();
            Assert.That(fireCount, Is.EqualTo(1));
        }

        /// <summary>
        /// A watch with no <c>Read</c> accessor must be refused at arm time.
        ///
        /// <para>It used to be accepted: <c>ArmRegisterWatch</c> skipped priming when the accessor
        /// was null but stored the watch anyway, so the next executed instruction threw a
        /// <see cref="NullReferenceException"/> out of the per-instruction evaluation — inside the
        /// debugger's run loop, far from the call that caused it.</para>
        /// </summary>
        [Test]
        public void ArmRegisterWatch_RejectsWatchWithNoAccessor()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());

            // Read is a non-nullable field on a struct, so simply not assigning it leaves a null
            // delegate with no compiler complaint at all — this is how it happens in practice.
            RegisterWatch bad = new RegisterWatch
            {
                RegisterName = "AX",
                Mode = RegisterWatchMode.AnyChange,
                Mask = 0xFFFFFFFFUL,
            };

            int id = cpu.ArmRegisterWatch(in bad);

            Assert.That(id, Is.EqualTo(-1), "A watch with no accessor must be refused, not armed.");
            Assert.That(cpu.GetArmedRegisterWatches(), Is.Empty, "The refused watch must not be stored.");
        }

        /// <summary>A watch that does carry an accessor still arms, and running an instruction is safe.</summary>
        [Test]
        public void ArmRegisterWatch_AcceptsWatchWithAccessor()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());

            RegisterWatch good = new RegisterWatch
            {
                Read = regs => ((ToyRegisters)regs).AX,
                RegisterName = "AX",
                Mode = RegisterWatchMode.AnyChange,
                Mask = 0xFFFFFFFFUL,
            };

            int id = cpu.ArmRegisterWatch(in good);

            Assert.That(id, Is.GreaterThanOrEqualTo(0));
            Assert.That(cpu.GetArmedRegisterWatches().Length, Is.EqualTo(1));
        }

        // ── stops on the use of a register ───────────────────────────────────

        private static int WatchUseOfAx(ToyCpu cpu, RegisterWatchAccess access)
        {
            RegisterWatch watch = new RegisterWatch
            {
                Read = regs => ((ToyRegisters)regs).AX,
                RegisterName = "AX",
                Access = access,
            };
            return cpu.ArmRegisterWatch(in watch);
        }

        /// <summary>
        /// Stops for the use it waits for, once for each use, also when the value stays the same.
        /// </summary>
        [TestCase(RegisterWatchAccess.Read, 1u, 0u, true)]
        [TestCase(RegisterWatchAccess.Read, 0u, 1u, false)]
        [TestCase(RegisterWatchAccess.Write, 0u, 1u, true)]
        [TestCase(RegisterWatchAccess.Write, 1u, 0u, false)]
        [TestCase(RegisterWatchAccess.Read | RegisterWatchAccess.Write, 1u, 0u, true)]
        [TestCase(RegisterWatchAccess.Read | RegisterWatchAccess.Write, 0u, 1u, true)]
        [TestCase(RegisterWatchAccess.Read | RegisterWatchAccess.Write, 2u, 2u, false)]
        public void AUseStop_StopsForTheUseItWaitsFor(RegisterWatchAccess access, uint read, uint written, bool stops)
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            int id = WatchUseOfAx(cpu, access);
            Assert.That(id, Is.GreaterThanOrEqualTo(0));
            Assert.That(cpu.WantsRegisterUse, Is.True);
            Assert.That(cpu.CheckBreakpointAndHaltIfHit(), Is.False, "nothing was used yet");

            cpu.UseRegisters(read, written);

            Assert.That(cpu.CheckBreakpointAndHaltIfHit(), Is.EqualTo(stops));
            if (stops) Assert.That(cpu.LastRegisterWatchHits, Is.EqualTo(new[] { id }));
            Assert.That(cpu.CheckBreakpointAndHaltIfHit(), Is.False, "one use is one stop");
        }

        /// <summary>
        /// With no such stop set the CPU is not asked to work out what an instruction uses.
        /// </summary>
        [Test]
        public void TheUseOfRegisters_IsWantedOnlyWhileAUseStopIsSet()
        {
            ToyCpu cpu = new ToyCpu(new NullBus());
            Assert.That(cpu.WantsRegisterUse, Is.False);
            WatchUseOfAx(cpu, RegisterWatchAccess.None);
            Assert.That(cpu.WantsRegisterUse, Is.False, "a stop on the value needs no report");

            int id = WatchUseOfAx(cpu, RegisterWatchAccess.Read);
            Assert.That(cpu.WantsRegisterUse, Is.True);
            cpu.RemoveRegisterWatch(id);
            Assert.That(cpu.WantsRegisterUse, Is.False);
            WatchUseOfAx(cpu, RegisterWatchAccess.Read);
            cpu.ClearRegisterWatches();
            Assert.That(cpu.WantsRegisterUse, Is.False);
        }

        [Test]
        public void AUseStop_OnARegisterTheCpuDoesNotReport_IsRefused()
        {
            ToyCpu cpu = new ToyCpu(new NullBus()) { Reports = false };

            Assert.That(WatchUseOfAx(cpu, RegisterWatchAccess.Read), Is.EqualTo(-1));
            Assert.That(cpu.GetArmedRegisterWatches(), Is.Empty);
        }

        /// <summary>
        /// A register is found by the name the debugger shows, and that name goes before a property's name.
        /// </summary>
        [Test]
        public void ARegisterProperty_IsFoundByTheShownNameFirst()
        {
            TwoNameRegisters regs = new TwoNameRegisters();

            Assert.That(regs.FindRegisterProperty("a")!.Name, Is.EqualTo("A_Current"));
            Assert.That(regs.FindRegisterProperty("A_Current")!.Name, Is.EqualTo("A_Current"));
            Assert.That(regs.FindRegisterProperty("B")!.Name, Is.EqualTo("Other"), "not the property B, which is shown as C");
            Assert.That(regs.FindRegisterProperty("nothing"), Is.Null);
        }

        // ── Test doubles ─────────────────────────────────────────────────────

        /// <summary>Minimal CpuBase subclass used by tests.</summary>
        [CpuDescription(endian: "LittleEndian", addressBits: 16, numericPresentation: "Hex", callStackConvention: "StackBased")]
        private sealed class ToyCpu : CpuBase
        {
            public ToyCpu(ISystemBus bus) : base(bus)
            {
                CpuRegisters = new ToyRegisters();
            }

            public void ExecuteOneAndAccount(int cycles) => AccountInstruction(cycles);

            public bool Reports { get; set; } = true;
            public bool WantsRegisterUse => RegisterUseWanted;
            public override uint RegisterUseBit(string registerName) => Reports ? 1u : 0u;
            public void UseRegisters(uint read, uint written) => ReportRegisterUse(read, written);

            public void EnterStopModePublic(StopMode mode, string reason, uint faultingPc) => EnterStopMode(mode, reason, faultingPc);
            public void EnterBlockingStatePublic(BlockingState state, string description) => EnterBlockingState(state, description);
        }

        [RegisterGroup("Core", "== Core ==", 1)]
        [RegisterGroup("General", "== General ==", 2)]
        private sealed class ToyRegisters : RegistersBase
        {
            [Register("AX", Group = "General", DisplayOrder = 0)]
            public uint AX { get; set; }
        }

        private sealed class TwoNameRegisters : RegistersBase
        {
            [Register("A")]
            public uint A_Current { get; set; }

            [Register("C")]
            public uint B { get; set; }

            [Register("B")]
            public uint Other { get; set; }
        }

        /// <summary>Null bus that only exists so the tests can construct a CpuBase subclass.</summary>
        private sealed class NullBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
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
            public void SetEndian(Endian bigEndian) { }
            public Endian GetEndian() => Endian.LittleEndian;
            public void WriteMemory32W(uint pa, ushort value, bool isByte = false) { }
            public ushort ReadMemory32W(uint pa, bool isByte = false) => 0;
        }
    }
}
