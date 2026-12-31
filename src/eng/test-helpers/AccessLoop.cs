//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Goes with DataBreakpointFormsCheck.cs: a test project takes in both with a Compile line in its project file.

#nullable enable

using System;
using System.Collections.Generic;

namespace RetroCore.Testing
{
    /// <summary>
    /// One load or store of an <see cref="AccessLoop"/>.
    /// </summary>
    /// <param name="Address">
    /// The first address, as the program knows it.
    /// </param>
    /// <param name="Bytes">
    /// How wide it is.
    /// </param>
    /// <param name="IsWrite">
    /// True for a store.
    /// </param>
    /// <param name="IsChip">
    /// True for the register of a chip, false for memory.
    /// </param>
    /// <param name="After">
    /// Address of the instruction behind it.
    /// </param>
    internal readonly record struct LoopAccess(uint Address, int Bytes, bool IsWrite, bool IsChip, uint After);

    /// <summary>
    /// A program that goes round for ever: a store and a load of memory in each width the CPU has, then a store to and a
    /// load of a chip's register.
    /// </summary>
    internal sealed class AccessLoop
    {
        // Every byte of a value is another one.
        private const uint Value = 0x11223344;

        private readonly List<byte> _code = new List<byte>();
        private readonly List<LoopAccess> _accesses = new List<LoopAccess>();

        private AccessLoop(uint code)
        {
            Code = code;
        }

        // The machine code of one store or load; "here" is the address it stands at.
        private delegate byte[] Instruction(uint here, uint address, int bytes, uint value);

        /// <summary>
        /// Address of the first instruction.
        /// </summary>
        public uint Code { get; }

        /// <summary>
        /// The machine code.
        /// </summary>
        public byte[] Bytes => _code.ToArray();

        /// <summary>
        /// The loads and stores in the order the program does them.
        /// </summary>
        public IReadOnlyList<LoopAccess> Accesses => _accesses;

        /// <summary>
        /// The program for the 68000 family.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of four bytes of memory it writes and reads, a multiple of 4.
        /// </param>
        /// <param name="chip">
        /// Address of a register that can be written and read again and again, or null for none.
        /// </param>
        /// <param name="chipValue">
        /// The byte to store there.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static AccessLoop For68000(uint code, uint data, uint? chip = null, byte chipValue = 0)
        {
            AccessLoop loop = new AccessLoop(code);
            loop._code.AddRange(new byte[] { 0x46, 0xFC, 0x27, 0x00 });                                       // MOVE #$2700,SR
            loop.Add(data, chip, chipValue, 4,
                (_, address, bytes, value) => bytes switch                                                    // MOVE.x #value,(address).L
                {
                    1 => Big(0x13FC, 2, value, 2, address, 4),
                    2 => Big(0x33FC, 2, value, 2, address, 4),
                    _ => Big(0x23FC, 2, value, 4, address, 4),
                },
                (_, address, bytes, _) => Big(bytes switch { 1 => 0x1039u, 2 => 0x3039u, _ => 0x2039u }, 2, address, 4));   // MOVE.x (address).L,D0
            loop._code.AddRange(Big(0x6000, 2, 0u - (uint)loop._code.Count - 2, 2));                          // BRA.W code
            return loop;
        }

        /// <summary>
        /// The program for the 6502 family, which has loads and stores of one byte only.
        /// </summary>
        /// <inheritdoc cref="For68000"/>
        public static AccessLoop For6502(uint code, uint data, uint? chip = null, byte chipValue = 0)
        {
            AccessLoop loop = new AccessLoop(code);
            loop._code.Add(0x78);                                                                             // SEI
            loop.Add(data, chip, chipValue, 1,
                (_, address, _, value) => new byte[] { 0xA9, (byte)value, 0x8D, (byte)address, (byte)(address >> 8) },      // LDA #value, STA address
                (_, address, _, _) => new byte[] { 0xAD, (byte)address, (byte)(address >> 8) });              // LDA address
            loop._code.AddRange(new byte[] { 0x4C, (byte)code, (byte)(code >> 8) });                          // JMP code
            return loop;
        }

        /// <summary>
        /// The program for the 8080, the 8085 and the Z80.
        /// </summary>
        /// <param name="port">
        /// A port it writes to as well, or null for none.
        /// </param>
        /// <inheritdoc cref="For68000"/>
        public static AccessLoop For8080(uint code, uint data, uint? chip = null, byte chipValue = 0, ushort? port = null)
        {
            AccessLoop loop = new AccessLoop(code);
            loop._code.Add(0xF3);                                                                             // DI
            loop.Add(data, chip, chipValue, 2,
                (_, address, bytes, value) => bytes == 1
                    ? new byte[] { 0x3E, (byte)value, 0x32, (byte)address, (byte)(address >> 8) }             // MVI A,value ; STA address
                    : new byte[] { 0x21, (byte)value, (byte)(value >> 8), 0x22, (byte)address, (byte)(address >> 8) },      // LXI H,value ; SHLD address
                (_, address, bytes, _) => new byte[] { (byte)(bytes == 1 ? 0x3A : 0x2A), (byte)address, (byte)(address >> 8) });    // LDA, LHLD
            // MVI A,high ; OUT low : the Z80 puts A on the upper half of the address, the 8080 has 8 bits only.
            if (port != null) loop._code.AddRange(new byte[] { 0x3E, (byte)(port.Value >> 8), 0xD3, (byte)port.Value });
            loop._code.AddRange(new byte[] { 0xC3, (byte)code, (byte)(code >> 8) });                          // JMP code
            return loop;
        }

        /// <summary>
        /// The program for the 6809.
        /// </summary>
        /// <inheritdoc cref="For68000"/>
        public static AccessLoop For6809(uint code, uint data, uint? chip = null, byte chipValue = 0)
        {
            AccessLoop loop = new AccessLoop(code);
            loop._code.AddRange(new byte[] { 0x1A, 0x50 });                                                   // ORCC #$50 : IRQ and FIRQ off
            loop.Add(data, chip, chipValue, 2,
                (_, address, bytes, value) => bytes == 1
                    ? Big(0x86, 1, value, 1, 0xB7, 1, address, 2)                                             // LDA #value ; STA address
                    : Big(0xCC, 1, value, 2, 0xFD, 1, address, 2),                                            // LDD #value ; STD address
                (_, address, bytes, _) => Big(bytes == 1 ? 0xB6u : 0xFCu, 1, address, 2));                    // LDA address ; LDD address
            loop._code.AddRange(Big(0x7E, 1, code, 2));                                                       // JMP code
            return loop;
        }

        /// <summary>
        /// The program for the 8086 family in real mode with CS and DS at 0: one and two bytes.
        /// </summary>
        /// <inheritdoc cref="For68000"/>
        public static AccessLoop For8086(uint code, uint data, uint? chip = null, byte chipValue = 0, ushort? port = null) => ForX86(code, data, chip, chipValue, 2, port);

        /// <summary>
        /// The program for an 80386 or later in real mode with CS and DS at 0: one, two and four bytes.
        /// </summary>
        /// <inheritdoc cref="For68000"/>
        public static AccessLoop For80386(uint code, uint data, uint? chip = null, byte chipValue = 0, ushort? port = null) => ForX86(code, data, chip, chipValue, 4, port);

        /// <summary>
        /// The program for RISC-V, 32 and 64 bits.
        /// </summary>
        /// <inheritdoc cref="For68000"/>
        public static AccessLoop ForRiscV(uint code, uint data, uint? chip = null, byte chipValue = 0)
        {
            AccessLoop loop = new AccessLoop(code);
            loop.Add(data, chip, chipValue, 4,
                (here, address, bytes, value) =>
                {
                    (uint far, uint near) = Halves(address - here);
                    (uint high, uint low) = Halves(value);
                    return Little(
                        0x0000_0297u | far,                                                                   // AUIPC x5,far
                        0x0000_0337u | high,                                                                  // LUI x6,high
                        0x0003_0313u | (low << 20),                                                           // ADDI x6,x6,low
                        0x0062_8023u | (Log2(bytes) << 12) | ((near & 0x1Fu) << 7) | ((near >> 5) << 25));    // SB, SH, SW x6,near(x5)
                },
                (here, address, bytes, _) =>
                {
                    (uint far, uint near) = Halves(address - here);
                    return Little(
                        0x0000_0297u | far,                                                                   // AUIPC x5,far
                        0x0002_8383u | (Log2(bytes) << 12) | (near << 20));                                   // LB, LH, LW x7,near(x5)
                });
            uint back = 0u - (uint)loop._code.Count;
            loop._code.AddRange(Little(0x0000_006Fu | (((back >> 20) & 1) << 31) | (((back >> 1) & 0x3FF) << 21)
                | (((back >> 11) & 1) << 20) | (((back >> 12) & 0xFF) << 12)));                               // J code
            return loop;
        }

        /// <summary>
        /// The program for System/360 and System/370, with all addresses below 4096.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of four bytes of storage it writes and reads, a multiple of 4.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static AccessLoop ForS370(uint code, uint data)
        {
            AccessLoop loop = new AccessLoop(code);
            // The value comes out of the program itself, over which it jumps.
            uint value = code + 4;
            loop._code.AddRange(Big(0x47F0, 2, code + 8, 2, Value, 4));                                       // B code+8 ; DC X'11223344'
            loop._code.AddRange(Big(0x5810, 2, value, 2));                                                    // L 1,value
            loop.Add(data, null, 0, 4,
                (_, address, bytes, _) => Big(bytes switch { 1 => 0x4210u, 2 => 0x4010u, _ => 0x5010u }, 2, address, 2),    // STC, STH, ST 1,address
                (_, address, bytes, _) => Big(bytes switch { 1 => 0x4320u, 2 => 0x4820u, _ => 0x5820u }, 2, address, 2));   // IC, LH, L 2,address
            loop._code.AddRange(Big(0x47F0, 2, code, 2));                                                     // B code
            return loop;
        }

        /// <summary>
        /// The program for SPARC.
        /// </summary>
        /// <inheritdoc cref="For68000"/>
        public static AccessLoop ForSparc(uint code, uint data, uint? chip = null, byte chipValue = 0)
        {
            AccessLoop loop = new AccessLoop(code);
            loop.Add(data, chip, chipValue, 8,
                (_, address, bytes, value) => Big(
                    0x0300_0000u | (address >> 10), 4,                                                        // SETHI %hi(address),%g1
                    0x0500_0000u | (value >> 10), 4,                                                          // SETHI %hi(value),%g2
                    0x8410_A000u | (value & 0x3FF), 4,                                                        // OR %g2,%lo(value),%g2
                    (bytes switch { 1 => 0xC428_6000u, 2 => 0xC430_6000u, 4 => 0xC420_6000u, _ => 0xC438_6000u }) | (address & 0x3FF), 4),     // STB, STH, ST, STD %g2,[%g1+%lo(address)]
                (_, address, bytes, _) => Big(
                    0x0300_0000u | (address >> 10), 4,                                                        // SETHI %hi(address),%g1
                    (bytes switch { 1 => 0xC608_6000u, 2 => 0xC610_6000u, 4 => 0xC600_6000u, _ => 0xC418_6000u }) | (address & 0x3FF), 4));    // LDUB, LDUH, LD [%g1+%lo(address)],%g3; LDD into %g2 and %g3
            loop._code.AddRange(Big(0x3080_0000u | ((0u - (uint)loop._code.Count / 4) & 0x3F_FFFF), 4));      // BA,A code
            return loop;
        }

        private static AccessLoop ForX86(uint code, uint data, uint? chip, byte chipValue, int widest, ushort? port)
        {
            AccessLoop loop = new AccessLoop(code);
            loop._code.Add(0xFA);                                                                             // CLI
            if (chip != null)
            {
                uint segment = (chip.Value >> 4) & 0xF000;
                loop._code.AddRange(new byte[] { 0xB8, (byte)segment, (byte)(segment >> 8), 0x8E, 0xC0 });    // MOV AX,segment ; MOV ES,AX
            }
            loop.Add(data, chip, chipValue, widest,
                (_, address, bytes, value) =>                                                                 // MOV BYTE, WORD, DWORD PTR [address],value
                {
                    List<byte> code = new List<byte>();
                    if (address > 0xFFFF) code.Add(0x26);                                                     // ES:
                    if (bytes == 4) code.Add(0x66);
                    code.AddRange(new byte[] { (byte)(bytes == 1 ? 0xC6 : 0xC7), 0x06, (byte)address, (byte)(address >> 8) });
                    for (int i = 0; i < bytes; i++) code.Add((byte)(value >> (8 * i)));
                    return code.ToArray();
                },
                (_, address, bytes, _) =>                                                                     // MOV AL, AX, EAX,[address]
                {
                    byte[] load = { (byte)(address > 0xFFFF ? 0x26 : 0x66), (byte)(bytes == 1 ? 0xA0 : 0xA1), (byte)address, (byte)(address >> 8) };
                    return bytes == 4 || address > 0xFFFF ? load : load[1..];
                });
            // MOV DX,port ; OUT DX,AL
            if (port != null) loop._code.AddRange(new byte[] { 0xBA, (byte)port.Value, (byte)(port.Value >> 8), 0xEE });
            uint back = 0u - (uint)loop._code.Count - 3;
            loop._code.AddRange(new byte[] { 0xE9, (byte)back, (byte)(back >> 8) });                          // JMP code
            return loop;
        }

        private void Add(uint data, uint? chip, byte chipValue, int widest, Instruction store, Instruction load)
        {
            for (int bytes = 1; bytes <= widest; bytes *= 2)
            {
                Add(data, bytes, Value, false, store, load);
            }
            if (chip != null) Add(chip.Value, 1, chipValue, true, store, load);
        }

        private void Add(uint address, int bytes, uint value, bool isChip, Instruction store, Instruction load)
        {
            uint part = bytes >= 4 ? value : value & ((1u << (8 * bytes)) - 1);
            _code.AddRange(store(Code + (uint)_code.Count, address, bytes, part));
            _accesses.Add(new LoopAccess(address, bytes, true, isChip, Code + (uint)_code.Count));
            _code.AddRange(load(Code + (uint)_code.Count, address, bytes, 0));
            _accesses.Add(new LoopAccess(address, bytes, false, isChip, Code + (uint)_code.Count));
        }

        // Pairs of a value and its number of bytes, the highest byte first.
        private static byte[] Big(params uint[] pairs)
        {
            List<byte> bytes = new List<byte>();
            for (int i = 0; i < pairs.Length; i += 2)
            {
                for (int shift = 8 * ((int)pairs[i + 1] - 1); shift >= 0; shift -= 8) bytes.Add((byte)(pairs[i] >> shift));
            }
            return bytes.ToArray();
        }

        private static byte[] Little(params uint[] words)
        {
            byte[] bytes = new byte[words.Length * 4];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = (byte)(words[i / 4] >> (8 * (i % 4)));
            return bytes;
        }

        // A number as RISC-V builds it: the upper 20 bits, and the lower 12, which it adds with their sign.
        private static (uint Upper, uint Lower) Halves(uint number) => ((number + 0x800) & 0xFFFF_F000u, number & 0xFFF);

        private static uint Log2(int bytes) => (uint)System.Numerics.BitOperations.Log2((uint)bytes);
    }
}
