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
using RetroCore.CPU.Base;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Interrupt-service pipeline tests. Validate priority order (TRAP > RST7.5
    /// > RST6.5 > RST5.5 > INTR), vectored restart addresses, the RST7.5 sticky
    /// flip-flop, TRAP non-maskability, and HLT wake-on-interrupt.
    /// </summary>
    [TestFixture]
    public class Cpu8080InterruptTests
    {
        [Test]
        public void NoInterrupt_Pending_ExecutesInstructionNormally()
        {
            Cpu8080 cpu = BuildCpu(program: new byte[] { 0x00 /* NOP */ });
            cpu.Reset();
            cpu.Registers.PC = 0x0100;
            cpu.Registers.SP = 0xFF00;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0101), "NOP advances PC by 1 — interrupt path should not fire.");
        }

        [Test]
        public void Trap_NonMaskable_ExecutesVector_0x24()
        {
            Cpu8080 cpu = BuildCpu(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = false;  // TRAP ignores the enable latch

            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.TRAP);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(0x24 + 1)),
                "Vector 0x24 + 1 (PC incremented by the NOP fetch after vector handling).");
            // Stack pushed the original PC (0x1000) before jump.
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFF00 - 2)));
        }

        [Test]
        public void Rst_Interrupts_RequireInterruptEnable()
        {
            Cpu8080 cpu = BuildCpu(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = false;  // Interrupts disabled

            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST6_5);
            cpu.ExecuteOne();  // NOP at 0x1000

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x1001),
                "RST6.5 should be ignored while InterruptEnable=false.");
        }

        [Test]
        public void Rst7_5_Priority_BeatsRst6_5()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;

            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST7_5);
            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST6_5);
            cpu.ExecuteOne();

            // Vector 0x3C + 1 (post-NOP PC advance).
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(0x3C + 1)),
                "RST7.5 (higher priority) must service first, not RST6.5.");
        }

        [Test]
        public void Trap_Priority_BeatsRst7_5()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;

            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST7_5);
            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.TRAP);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(0x24 + 1)),
                "TRAP (highest priority) must service before any RSTx.5.");
        }

        [Test]
        public void Rst_Mask_SuppressesInterrupt()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;
            // Mask RST5.5 — must be suppressed.
            cpu.Registers.SetInterruptMask(Intel8080Registers.InterruptPin.RST5_5, setMask: true);

            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST5_5);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x1001),
                "Masked RST5.5 must not service — NOP at 0x1000 executes normally.");
            // But the pending bit should still be set so a later unmask services it.
            Assert.That(cpu.Registers.IsInterruptPending(Intel8080Registers.InterruptPin.RST5_5), Is.True);
        }

        [Test]
        public void Rst7_5_StickyFlipFlop_CannotBeClearedExternally()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x00 });
            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST7_5);

            // External clear is refused per silicon — the sticky flip-flop protects against glitches.
            cpu.ClearInterruptPending(Intel8080Registers.InterruptPin.RST7_5);

            Assert.That(cpu.Registers.IsInterruptPending(Intel8080Registers.InterruptPin.RST7_5), Is.True,
                "RST7.5 pending bit survives external clear — only interrupt-service or RESET / SIM-bit-4 clears it.");
        }

        [Test]
        public void InterruptServicing_ClearsInterruptEnable()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;
            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST6_5);

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.InterruptEnable, Is.False,
                "Servicing an interrupt clears the enable latch — matches silicon (software must EI to re-enable).");
        }

        [Test]
        public void InterruptServicing_PushesPc_ToStack()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x2468;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;
            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST6_5);

            cpu.ExecuteOne();

            // Stack should contain 0x2468 as a little-endian word at SP..SP+1
            // After push, SP decremented by 2, pointing at the low byte.
            ushort popped = cpu.StackPullWord();
            Assert.That(popped, Is.EqualTo((ushort)0x2468), "Original PC must be pushed so RET from ISR returns correctly.");
        }

        [Test]
        public void INTR_Opcode_ExecutesOnTheDataBus()
        {
            // Set_INTR_Opcode stores a byte the external controller places on the data bus
            // when INTR is acknowledged. On service, the 8080 executes that opcode directly.
            // Most commonly an RST n (0xC7..0xFF) which pushes PC and jumps to n*8.
            Cpu8080 cpu = BuildCpu(program: new byte[] { 0x00 });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;

            cpu.Set_INTR_Opcode(0xFF);   // RST 7 — jumps to 0x38 after pushing PC.
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)(0x38 + 1)),
                "INTR executed RST 7 — vector 0x38, plus 1 for the NOP fetch after.");
            Assert.That(cpu.Registers.InterruptEnable, Is.False, "INTR also clears interrupt enable.");
        }

        [Test]
        public void Hlt_WaitsForInterrupt_ThenResumes()
        {
            // Program:
            //   0x1000: HLT            — sets StopMode.WAIT, PC advances to 0x1001
            //   0x1001: NOP            — the instruction after HLT (return address)
            Cpu8080 cpu = BuildCpu8085(program: new byte[0x100]);
            cpu.Registers.PC = 0x1000;
            cpu.Registers.SP = 0xFF00;
            cpu.Registers.InterruptEnable = true;
            // HLT opcode at 0x1000
            WriteBus(cpu, 0x1000, 0x76);
            WriteBus(cpu, 0x1001, 0x00);

            cpu.ExecuteOne();   // Execute HLT

            Assert.That(cpu.Registers.stopMode.HasFlag(StopMode.WAIT), Is.True,
                "HLT sets the WAIT stop-mode bit.");

            // Raise an interrupt — CheckForInterrupt should clear WAIT and service.
            cpu.SetInterruptPending(Intel8080Registers.InterruptPin.RST6_5);
            cpu.ExecuteOne();

            Assert.That(cpu.Registers.stopMode.HasFlag(StopMode.WAIT), Is.False,
                "Interrupt service must clear the WAIT latch.");
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        [Test]
        public void Rim_LoadsA_AndSamplesTheSerialInputDelegate()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x20 /* RIM */, 0x20 /* RIM */ });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            cpu.Registers.A = 0xFF;                 // every bit set: a RIM that OR-ed into A would keep them
            cpu.OnSerialInput = () => false;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.A & 0x80, Is.EqualTo(0x00), "SID low: bit 7 of A must be clear, RIM loads A");
            Assert.That(cpu.Registers.A & 0x08, Is.EqualTo(0x00), "IE is off after reset");

            cpu.OnSerialInput = () => true;
            cpu.ExecuteOne();
            Assert.That(cpu.Registers.A & 0x80, Is.EqualTo(0x80), "SID high: bit 7 of A set");
        }

        [Test]
        public void Sim_WithSerialOutputEnable_DrivesTheSerialOutputDelegate()
        {
            Cpu8080 cpu = BuildCpu8085(program: new byte[] { 0x30 /* SIM */, 0x30 /* SIM */ });
            cpu.Reset();
            cpu.Registers.PC = 0x1000;
            bool? level = null;
            cpu.OnSerialOutput = v => level = v;

            cpu.Registers.A = 0xC0;                 // SOD = 1, SOE = 1
            cpu.ExecuteOne();
            Assert.That(level, Is.True);

            cpu.Registers.A = 0x40;                 // SOD = 0, SOE = 1
            cpu.ExecuteOne();
            Assert.That(level, Is.False);
        }

        private static Cpu8080 BuildCpu(byte[] program)
        {
            IntBus bus = new IntBus();
            for (int i = 0; i < program.Length; i++)
            {
                bus.Memory[(0x1000 + i) & 0xFFFF] = program[i];
            }
            return new Cpu8080(bus);
        }

        private static Cpu8080 BuildCpu8085(byte[] program)
        {
            IntBus bus = new IntBus();
            for (int i = 0; i < program.Length; i++)
            {
                bus.Memory[(0x1000 + i) & 0xFFFF] = program[i];
            }
            return new Cpu8080(bus, Cpu8080.CpuType.CPU8085);
        }

        private static void WriteBus(Cpu8080 cpu, uint addr, byte value)
        {
            IntBus b = (IntBus)cpu.Bus;
            b.Memory[addr & 0xFFFF] = value;
        }

        private sealed class IntBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public readonly byte[] Memory = new byte[0x10000];

            public byte ReadMemory(uint address) => Memory[address & 0xFFFF];
            public void WriteMemory(uint address, byte value) => Memory[address & 0xFFFF] = value;
            public ushort ReadMemory16(uint address)
            {
                byte lo = Memory[address & 0xFFFF];
                byte hi = Memory[(address + 1) & 0xFFFF];
                return (ushort)((hi << 8) | lo);
            }
            public void WriteMemory16(uint address, ushort value)
            {
                Memory[address & 0xFFFF] = (byte)(value & 0xFF);
                Memory[(address + 1) & 0xFFFF] = (byte)(value >> 8);
            }
            public uint ReadMemory32(uint address) => 0;
            public void WriteMemory32(uint address, uint value) { }
            public byte ReadMemory(uint address, MemoryAccessType accessType) => ReadMemory(address);
            public void WriteMemory(uint address, byte value, MemoryAccessType accessType) => WriteMemory(address, value);
            public ushort ReadMemory16(uint address, MemoryAccessType accessType) => ReadMemory16(address);
            public void WriteMemory16(uint address, ushort value, MemoryAccessType accessType) => WriteMemory16(address, value);
            public uint ReadMemory32(uint address, MemoryAccessType accessType) => 0;
            public void WriteMemory32(uint address, uint value, MemoryAccessType accessType) { }
            public byte ReadMemory(uint address, ReadFlags flags) => ReadMemory(address);
            public ushort ReadMemory16(uint address, ReadFlags flags) => ReadMemory16(address);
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
