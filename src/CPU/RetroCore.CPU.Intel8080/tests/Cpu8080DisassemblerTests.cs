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

namespace RetroCore.CPU.Intel8080.Tests
{
    /// <summary>
    /// Disassembler tests — format every opcode class at least once and cross-check
    /// a small program against its expected listing.
    /// </summary>
    [TestFixture]
    public class Cpu8080DisassemblerTests
    {
        [Test]
        public void Nop_Disassembles()
        {
            DisasmAssert(new byte[] { 0x00 }, "NOP");
        }

        [Test]
        public void Hlt_Disassembles()
        {
            DisasmAssert(new byte[] { 0x76 }, "HLT");
        }

        [Test]
        public void Mov_A_B_Disassembles()
        {
            // 0x78 = MOV A,B — no operand
            DisasmAssert(new byte[] { 0x78 }, "MOV A,B");
        }

        [Test]
        public void Mvi_A_Immediate_Disassembles_AsByteOperand()
        {
            // 0x3E 0x42 = MVI A, 0x42
            DisasmAssert(new byte[] { 0x3E, 0x42 }, "MVI A,#$42");
        }

        [Test]
        public void Lxi_B_Immediate_Disassembles_AsWordOperand()
        {
            // 0x01 0x34 0x12 = LXI B, 0x1234 (little-endian in bytes, formatted as hex word)
            DisasmAssert(new byte[] { 0x01, 0x34, 0x12 }, "LXI B,#$1234");
        }

        [Test]
        public void Jmp_Disassembles_AsWordAddress()
        {
            // 0xC3 0x00 0x80 = JMP 0x8000
            DisasmAssert(new byte[] { 0xC3, 0x00, 0x80 }, "JMP $8000");
        }

        [Test]
        public void Call_Disassembles_AsWordAddress()
        {
            // 0xCD 0x05 0x00 = CALL 0x0005 (the BDOS entry)
            DisasmAssert(new byte[] { 0xCD, 0x05, 0x00 }, "CALL $0005");
        }

        [Test]
        public void Add_B_Disassembles()
        {
            DisasmAssert(new byte[] { 0x80 }, "ADD B");
        }

        [Test]
        public void Ret_Disassembles()
        {
            DisasmAssert(new byte[] { 0xC9 }, "RET");
        }

        [Test]
        public void Push_Psw_Disassembles()
        {
            DisasmAssert(new byte[] { 0xF5 }, "PUSH PSW");
        }

        [Test]
        public void Rst_7_Disassembles()
        {
            DisasmAssert(new byte[] { 0xFF }, "RST 7");
        }

        [Test]
        public void Out_Disassembles_AsByteOperand()
        {
            // 0xD3 0x01 = OUT 1
            DisasmAssert(new byte[] { 0xD3, 0x01 }, "OUT #$01");
        }

        [Test]
        public void Sta_Disassembles_AsWordAddress()
        {
            // 0x32 0x00 0x20 = STA 0x2000
            DisasmAssert(new byte[] { 0x32, 0x00, 0x20 }, "STA $2000");
        }

        [Test]
        public void DisassembleRange_WalksContiguousProgram()
        {
            byte[] program = new byte[]
            {
                0x3E, 0x05,              // 0x0100: MVI A,#$05
                0x06, 0x03,              // 0x0102: MVI B,#$03
                0x80,                    // 0x0104: ADD B
                0xC3, 0x00, 0x01,        // 0x0105: JMP $0100
            };

            Cpu8080 cpu = BuildCpuWithMemory(program, 0x0100);

            Dictionary<uint, string> lines = cpu.Disassembler.Disassemble(0x0100, 0x0108);

            Assert.That(lines, Has.Count.EqualTo(4));
            Assert.That(lines[0x0100], Is.EqualTo("MVI A,#$05"));
            Assert.That(lines[0x0102], Is.EqualTo("MVI B,#$03"));
            Assert.That(lines[0x0104], Is.EqualTo("ADD B"));
            Assert.That(lines[0x0105], Is.EqualTo("JMP $0100"));
        }

        [Test]
        public void Cpu_Exposes_Disassembler_AsTypedAccessor()
        {
            Cpu8080 cpu = new Cpu8080(new DisasmBus());
            Assert.That(cpu.Disassembler, Is.Not.Null);
            Assert.That(cpu.Disassembler, Is.InstanceOf<Cpu8080Disassembler>());
        }

        [Test]
        public void GetMnemonicOnly_ReturnsBareMnemonic_StrippingOperands()
        {
            // OpCodeName bakes register operands in ("MOV A,B", "MVI A,"); the bare
            // mnemonic token is what GetMnemonicOnly must return.
            Assert.That(BuildCpuWithMemory(new byte[] { 0x78 }, 0x0000).Disassembler.GetMnemonicOnly(0x0000), Is.EqualTo("MOV"));
            Assert.That(BuildCpuWithMemory(new byte[] { 0x3E, 0x42 }, 0x0000).Disassembler.GetMnemonicOnly(0x0000), Is.EqualTo("MVI"));
            Assert.That(BuildCpuWithMemory(new byte[] { 0xC3, 0x00, 0x80 }, 0x0000).Disassembler.GetMnemonicOnly(0x0000), Is.EqualTo("JMP"));
            Assert.That(BuildCpuWithMemory(new byte[] { 0x00 }, 0x0000).Disassembler.GetMnemonicOnly(0x0000), Is.EqualTo("NOP"));
        }

        // ── Helpers ─────────────────────────────────────────────────────────

        private static void DisasmAssert(byte[] bytes, string expected)
        {
            Cpu8080 cpu = BuildCpuWithMemory(bytes, 0x0000);
            string result = cpu.Disassembler.DisassembleSingleInstruction(0x0000);
            Assert.That(result, Is.EqualTo(expected));
        }

        private static Cpu8080 BuildCpuWithMemory(byte[] bytes, uint address)
        {
            DisasmBus bus = new DisasmBus();
            for (int i = 0; i < bytes.Length; i++)
            {
                bus.Memory[(address + i) & 0xFFFF] = bytes[i];
            }
            return new Cpu8080(bus);
        }

        // Minimal bus for disassembly — reads return the preloaded byte, writes no-op.
        private sealed class DisasmBus : ISystemBus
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
