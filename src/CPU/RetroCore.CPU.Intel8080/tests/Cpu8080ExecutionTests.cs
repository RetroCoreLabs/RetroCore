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
    /// End-to-end execution tests that exercise the fetch + decode + dispatch +
    /// execute pipeline through the full instruction set. These are the first
    /// tests that actually prove the 8080 CPU can retire an instruction.
    /// </summary>
    [TestFixture]
    public class Cpu8080ExecutionTests
    {
        [Test]
        public void Dispatch_Table_HasAll256Opcodes()
        {
            Cpu8080 cpu = new Cpu8080(new MemoryBus());
            Assert.That(cpu.Instructionset.InstructionCount, Is.EqualTo(256),
                "Full 8080 opcode table must cover every byte 0x00..0xFF.");
        }

        [Test]
        public void NOP_AdvancesPcBy1_ConsumesFourCycles()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0x00; // NOP
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();

            int cycles = cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0001));
            Assert.That(cycles, Is.EqualTo(4));
            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(1));
        }

        [Test]
        public void MVI_A_LoadsImmediate_AdvancesPcBy2()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0x3E; // MVI A,b
            bus.Memory[0x0001] = 0x42; // immediate
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0002));
        }

        [Test]
        public void MOV_B_A_CopiesAccumulatorToB()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0x47; // MOV B,A
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();
            cpu.Registers.A = 0xAB;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0xAB));
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0xAB), "MOV must not mutate the source register.");
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0001));
        }

        [Test]
        public void LXI_B_LoadsWordImmediate_IntoB_andC()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0x01; // LXI B,d
            bus.Memory[0x0001] = 0x34; // low
            bus.Memory[0x0002] = 0x12; // high
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();

            cpu.ExecuteOne();

            // i8080 little-endian: low byte -> C, high byte -> B
            Assert.That(cpu.Registers.B, Is.EqualTo((byte)0x12));
            Assert.That(cpu.Registers.C, Is.EqualTo((byte)0x34));
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0003));
        }

        [Test]
        public void ADD_B_AddsBToA_SetsZeroFlagOnZeroResult()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0x80; // ADD B
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();
            cpu.Registers.A = 0x00;
            cpu.Registers.B = 0x00;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.ZF, Is.True, "0 + 0 = 0 -> Z flag set");
            Assert.That(cpu.Registers.SF, Is.False);
        }

        [Test]
        public void ADD_B_WithCarryWrap_SetsCarryFlag()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0x80; // ADD B
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();
            cpu.Registers.A = 0xFF;
            cpu.Registers.B = 0x01;

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x00));
            Assert.That(cpu.Registers.CF, Is.True, "0xFF + 0x01 wraps -> carry set");
            Assert.That(cpu.Registers.ZF, Is.True);
        }

        [Test]
        public void JMP_SetsPcToAbsoluteAddress()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0xC3; // JMP
            bus.Memory[0x0001] = 0x00; // low
            bus.Memory[0x0002] = 0x80; // high
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x8000));
        }

        [Test]
        public void NOP_Loop_1000Instructions_AccountsCyclesAndCount()
        {
            MemoryBus bus = new MemoryBus();
            // Fill 1024 bytes with NOP so ExecuteOne has something to retire through a 10-bit window
            for (int i = 0; i < 1024; i++) bus.Memory[i] = 0x00;
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();

            long totalCycles = 0;
            for (int i = 0; i < 1000; i++)
            {
                totalCycles += cpu.ExecuteOne();
            }

            Assert.That(cpu.TotalInstructionsExecuted, Is.EqualTo(1000));
            Assert.That(totalCycles, Is.EqualTo(4000), "1000 NOPs × 4 cycles each.");
            Assert.That(cpu.Registers.PC & 0xFFFF, Is.EqualTo((uint)(1000 & 0xFFFF)));
        }

        [Test]
        public void CALL_RET_RoundTrip_StackBalanced()
        {
            MemoryBus bus = new MemoryBus();
            // 0x0000: CALL 0x0100
            bus.Memory[0x0000] = 0xCD;
            bus.Memory[0x0001] = 0x00;
            bus.Memory[0x0002] = 0x01;
            // 0x0003: NOP (post-return landing)
            bus.Memory[0x0003] = 0x00;
            // 0x0100: RET
            bus.Memory[0x0100] = 0xC9;

            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();
            cpu.Registers.SP = 0xFFFE;

            cpu.ExecuteOne(); // CALL 0x0100
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0100), "CALL lands at target.");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFFFE - 2)), "CALL pushes return address (-2).");

            cpu.ExecuteOne(); // RET
            Assert.That(cpu.Registers.PC, Is.EqualTo((uint)0x0003), "RET returns past the CALL.");
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFFFE), "Stack balanced after RET.");
        }

        [Test]
        public void LXI_SP_And_Push_Pop_PSW()
        {
            MemoryBus bus = new MemoryBus();
            // 0x0000: LXI SP, 0xFFFE
            bus.Memory[0x0000] = 0x31;
            bus.Memory[0x0001] = 0xFE;
            bus.Memory[0x0002] = 0xFF;
            // 0x0003: PUSH PSW
            bus.Memory[0x0003] = 0xF5;
            // 0x0004: POP PSW
            bus.Memory[0x0004] = 0xF1;
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();
            cpu.Registers.A = 0x42;
            cpu.Registers.CF = true;
            cpu.Registers.ZF = true;

            cpu.ExecuteOne(); // LXI SP
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)0xFFFE));

            cpu.ExecuteOne(); // PUSH PSW
            Assert.That(cpu.Registers.SP, Is.EqualTo((ushort)(0xFFFE - 2)));

            // Mutate A and flags
            cpu.Registers.A = 0;
            cpu.Registers.CF = false;
            cpu.Registers.ZF = false;

            cpu.ExecuteOne(); // POP PSW
            Assert.That(cpu.Registers.A, Is.EqualTo((byte)0x42), "POP PSW restores A.");
            Assert.That(cpu.Registers.CF, Is.True, "POP PSW restores CF.");
            Assert.That(cpu.Registers.ZF, Is.True, "POP PSW restores ZF.");
        }

        [Test]
        public void HLT_SetsStopMode_Wait()
        {
            MemoryBus bus = new MemoryBus();
            bus.Memory[0x0000] = 0x76; // HLT
            Cpu8080 cpu = new Cpu8080(bus);
            cpu.Reset();

            cpu.ExecuteOne();

            Assert.That(cpu.Registers.stopMode.HasFlag(StopMode.WAIT), Is.True,
                "HLT must raise the WAIT bit in the 8080 stop-mode latch.");
        }

        // ── Test doubles ────────────────────────────────────────────────────

        /// <summary>
        /// Minimal ISystemBus backed by a flat 64KB byte array — enough to execute
        /// real 8080 programs in a test harness.
        /// </summary>
        private sealed class MemoryBus : ISystemBus
        {
            public IReadOnlyList<IMemorySpace>? MemorySpaces => null;
            public readonly byte[] Memory = new byte[0x10000];

            public byte ReadMemory(uint address) => Memory[address & 0xFFFF];
            public void WriteMemory(uint address, byte value) => Memory[address & 0xFFFF] = value;
            public ushort ReadMemory16(uint address)
            {
                byte lo = Memory[address & 0xFFFF];
                byte hi = Memory[(address + 1) & 0xFFFF];
                return (ushort)((hi << 8) | lo); // i8080 little-endian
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
