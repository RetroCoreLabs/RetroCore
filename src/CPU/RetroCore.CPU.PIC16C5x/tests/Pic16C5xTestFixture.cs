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

namespace RetroCore.CPU.PIC16C5x.Tests
{
    /// <summary>
    /// Shared base for the per-instruction PIC16C5x test fixtures. Builds a fresh CPU
    /// for every test (default variant <see cref="Pic16C5xVariant.Pic1654S"/>; override
    /// <see cref="Variant"/> to test a CMOS part), loads a small program at address 0,
    /// and offers helpers for arranging/reading the data register file and the STATUS
    /// flags.
    /// </summary>
    /// <remarks>
    /// Program memory is internal to the CPU, so the bus is a no-op <see cref="NullBus"/>.
    /// Tests arrange state with <see cref="Poke"/> (writes the file register, with SFR
    /// side effects) and read it back with <see cref="Peek"/>.
    /// </remarks>
    public abstract class Pic16C5xTestFixture
    {
        // ── Opcode base values (top bits; OR the operand fields on top) ──────

        /// <summary>
        /// ADDWF base opcode (0x1C0 | d&lt;&lt;5 | f).
        /// </summary>
        protected const int ADDWF = 0x1C0;
        /// <summary>
        /// SUBWF base opcode.
        /// </summary>
        protected const int SUBWF = 0x080;
        /// <summary>
        /// ANDWF base opcode.
        /// </summary>
        protected const int ANDWF = 0x140;
        /// <summary>
        /// IORWF base opcode.
        /// </summary>
        protected const int IORWF = 0x100;
        /// <summary>
        /// XORWF base opcode.
        /// </summary>
        protected const int XORWF = 0x180;
        /// <summary>
        /// MOVF base opcode.
        /// </summary>
        protected const int MOVF = 0x200;
        /// <summary>
        /// COMF base opcode.
        /// </summary>
        protected const int COMF = 0x240;
        /// <summary>
        /// INCF base opcode.
        /// </summary>
        protected const int INCF = 0x280;
        /// <summary>
        /// DECF base opcode.
        /// </summary>
        protected const int DECF = 0x0C0;
        /// <summary>
        /// DECFSZ base opcode.
        /// </summary>
        protected const int DECFSZ = 0x2C0;
        /// <summary>
        /// INCFSZ base opcode.
        /// </summary>
        protected const int INCFSZ = 0x3C0;
        /// <summary>
        /// RRF base opcode.
        /// </summary>
        protected const int RRF = 0x300;
        /// <summary>
        /// RLF base opcode.
        /// </summary>
        protected const int RLF = 0x340;
        /// <summary>
        /// SWAPF base opcode.
        /// </summary>
        protected const int SWAPF = 0x380;
        /// <summary>
        /// MOVWF base opcode (no d-bit; 0x020 | f).
        /// </summary>
        protected const int MOVWF = 0x020;
        /// <summary>
        /// CLRF base opcode (0x060 | f).
        /// </summary>
        protected const int CLRF = 0x060;
        /// <summary>
        /// CLRW opcode.
        /// </summary>
        protected const int CLRW = 0x040;
        /// <summary>
        /// NOP opcode.
        /// </summary>
        protected const int NOP = 0x000;
        /// <summary>
        /// BCF base opcode (0x400 | b&lt;&lt;5 | f).
        /// </summary>
        protected const int BCF = 0x400;
        /// <summary>
        /// BSF base opcode.
        /// </summary>
        protected const int BSF = 0x500;
        /// <summary>
        /// BTFSC base opcode.
        /// </summary>
        protected const int BTFSC = 0x600;
        /// <summary>
        /// BTFSS base opcode.
        /// </summary>
        protected const int BTFSS = 0x700;
        /// <summary>
        /// RETLW base opcode (0x800 | k).
        /// </summary>
        protected const int RETLW = 0x800;
        /// <summary>
        /// CALL base opcode (0x900 | k).
        /// </summary>
        protected const int CALL = 0x900;
        /// <summary>
        /// GOTO base opcode (0xA00 | a9).
        /// </summary>
        protected const int GOTO = 0xA00;
        /// <summary>
        /// MOVLW base opcode (0xC00 | k).
        /// </summary>
        protected const int MOVLW = 0xC00;
        /// <summary>
        /// IORLW base opcode.
        /// </summary>
        protected const int IORLW = 0xD00;
        /// <summary>
        /// ANDLW base opcode.
        /// </summary>
        protected const int ANDLW = 0xE00;
        /// <summary>
        /// XORLW base opcode.
        /// </summary>
        protected const int XORLW = 0xF00;
        /// <summary>
        /// OPTION opcode.
        /// </summary>
        protected const int OPTION = 0x002;
        /// <summary>
        /// SLEEP opcode.
        /// </summary>
        protected const int SLEEP = 0x003;
        /// <summary>
        /// CLRWDT opcode.
        /// </summary>
        protected const int CLRWDT = 0x004;
        /// <summary>
        /// TRIS A opcode.
        /// </summary>
        protected const int TRIS_A = 0x005;
        /// <summary>
        /// TRIS B opcode.
        /// </summary>
        protected const int TRIS_B = 0x006;
        /// <summary>
        /// TRIS C opcode.
        /// </summary>
        protected const int TRIS_C = 0x007;

        /// <summary>
        /// Common general-purpose RAM address used by the tests (above the SFR region).
        /// </summary>
        protected const byte GP = 0x10;

        /// <summary>
        /// CPU under test — rebuilt by <see cref="SetUp"/> for every test.
        /// </summary>
        protected Pic16C5xCpu cpu = null!;

        /// <summary>
        /// No-op bus (program memory is internal to the CPU).
        /// </summary>
        protected NullBus bus = null!;

        /// <summary>
        /// Variant under test. Override in a derived fixture to test a CMOS part.
        /// </summary>
        protected virtual Pic16C5xVariant Variant => Pic16C5xVariant.Pic1654S;

        /// <summary>
        /// Fresh CPU + bus before each test, reset, with PC positioned at address 0.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            bus = new NullBus();
            cpu = new Pic16C5xCpu(bus, Variant);
            cpu.Reset();
            cpu.Registers.PC = 0;
        }

        // ── Program / execution helpers ──────────────────────────────────────

        /// <summary>
        /// Load a program at address 0 and position PC there.
        /// </summary>
        /// <param name="words">
        /// 12-bit instruction words.
        /// </param>
        protected void LoadProg(params ushort[] words)
        {
            cpu.LoadProgram(words);
            cpu.Registers.PC = 0;
        }

        /// <summary>
        /// Execute one instruction; returns its instruction-cycle count.
        /// </summary>
        protected int Step() => cpu.ExecuteOne();

        // ── Encoding helpers ─────────────────────────────────────────────────

        /// <summary>
        /// Encode a byte-oriented file op: <c>base | (d&lt;&lt;5) | f</c>.
        /// </summary>
        /// <param name="baseOp">
        /// Base opcode.
        /// </param>
        /// <param name="toFile">
        /// true → d=1 (store result in the file register); false → d=0 (store in W).
        /// </param>
        /// <param name="f">
        /// File-register address.
        /// </param>
        protected static ushort Enc(int baseOp, bool toFile, int f) => (ushort)(baseOp | (toFile ? 0x20 : 0) | (f & 0x1F));

        /// <summary>
        /// Encode a byte op with no d-bit (MOVWF / CLRF): <c>base | f</c>.
        /// </summary>
        protected static ushort EncF(int baseOp, int f) => (ushort)(baseOp | (f & 0x1F));

        /// <summary>
        /// Encode a bit-oriented file op: <c>base | (b&lt;&lt;5) | f</c>.
        /// </summary>
        protected static ushort EncBit(int baseOp, int b, int f) => (ushort)(baseOp | ((b & 7) << 5) | (f & 0x1F));

        /// <summary>
        /// Encode a literal op: <c>base | k</c>.
        /// </summary>
        protected static ushort EncLit(int baseOp, int k) => (ushort)(baseOp | (k & 0xFF));

        // ── Register-file access (via the internal SFR-aware dispatch) ───────

        /// <summary>
        /// Write a file register (with SFR side effects), for arranging test state.
        /// </summary>
        protected void Poke(byte addr, byte value) => cpu.WriteFile(cpu.FindFile(addr), value);

        /// <summary>
        /// Read a file register (with SFR side effects), for asserting results.
        /// </summary>
        protected byte Peek(byte addr) => cpu.ReadFile(cpu.FindFile(addr));

        // ── Convenience accessors ────────────────────────────────────────────

        /// <summary>
        /// W register.
        /// </summary>
        protected byte W { get => cpu.Registers.W; set => cpu.Registers.W = value; }

        /// <summary>
        /// Carry flag.
        /// </summary>
        protected bool C => cpu.Registers.CF;
        /// <summary>
        /// Digit-carry flag.
        /// </summary>
        protected bool DCf => cpu.Registers.DC;
        /// <summary>
        /// Zero flag.
        /// </summary>
        protected bool Z => cpu.Registers.ZF;
        /// <summary>
        /// Program counter.
        /// </summary>
        protected uint PC => cpu.Registers.PC;

        /// <summary>
        /// Minimal no-op <see cref="ISystemBus"/> — the PIC core never fetches through the bus (program ROM is internal).
        /// </summary>
        public sealed class NullBus : ISystemBus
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
