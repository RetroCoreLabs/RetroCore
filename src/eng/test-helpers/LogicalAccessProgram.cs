//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Goes with LogicalDataBreakpointCheck.cs: a test project takes in both with a Compile line in its project file.

#nullable enable

namespace RetroCore.Testing
{
    /// <summary>
    /// A small program for one CPU: interrupts off, write a value to memory, read a byte of it back, stay there.
    /// </summary>
    internal sealed class LogicalAccessProgram
    {
        private LogicalAccessProgram(uint code, uint data, params byte[] bytes)
        {
            Code = code;
            Bytes = bytes;
            WriteAddress = data;
            ReadAddress = data;
            WriteValue = Value;
            ReadValue = Value;
        }

        private const byte Value = 0x33;

        /// <summary>
        /// Address of the first instruction.
        /// </summary>
        public uint Code { get; }

        /// <summary>
        /// The machine code.
        /// </summary>
        public byte[] Bytes { get; }

        /// <summary>
        /// Address of the instruction after the write: the one that reads.
        /// </summary>
        public uint AfterWrite { get; private init; }

        /// <summary>
        /// Address of the jump to itself at the end.
        /// </summary>
        public uint End { get; private init; }

        /// <summary>
        /// Address of a byte the program writes. On a CPU with wide writes it is not the first one of the write.
        /// </summary>
        public uint WriteAddress { get; private init; }

        /// <summary>
        /// The byte written there.
        /// </summary>
        public byte WriteValue { get; private init; }

        /// <summary>
        /// Address of the byte the program reads.
        /// </summary>
        public uint ReadAddress { get; private init; }

        /// <summary>
        /// The byte read there.
        /// </summary>
        public byte ReadValue { get; private init; }

        /// <summary>
        /// The program for the 68000 family.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of the four bytes it writes.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram For68000(uint code, uint data) => new LogicalAccessProgram(code, data,
            0x46, 0xFC, 0x27, 0x00,                                                                 // MOVE #$2700,SR
            0x23, 0xFC, 0x11, 0x22, 0x33, 0x44, B(data, 24), B(data, 16), B(data, 8), B(data, 0),   // MOVE.L #$11223344,(data).L
            0x10, 0x39, B(data + 1, 24), B(data + 1, 16), B(data + 1, 8), B(data + 1, 0),           // MOVE.B (data+1).L,D0
            0x60, 0xFE)                                                                             // BRA *
        {
            AfterWrite = code + 14,
            End = code + 20,
            WriteAddress = data + 2,
            ReadAddress = data + 1,
            ReadValue = 0x22,
        };

        /// <summary>
        /// The program for the 6502 family.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of the byte it writes and reads.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram For6502(uint code, uint data) => new LogicalAccessProgram(code, data,
            0x78,                                    // SEI
            0xA9, Value,                             // LDA #Value
            0x8D, B(data, 0), B(data, 8),            // STA data
            0xAD, B(data, 0), B(data, 8),            // LDA data
            0x4C, B(code + 9, 0), B(code + 9, 8))    // JMP *
        {
            AfterWrite = code + 6,
            End = code + 9,
        };

        /// <summary>
        /// The program for the 8080, the 8085 and the Z80.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of the byte it writes and reads.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram For8080(uint code, uint data) => new LogicalAccessProgram(code, data,
            0xF3,                                    // DI
            0x3E, Value,                             // MVI A,Value
            0x32, B(data, 0), B(data, 8),            // STA data
            0x3A, B(data, 0), B(data, 8),            // LDA data
            0xC3, B(code + 9, 0), B(code + 9, 8))    // JMP *
        {
            AfterWrite = code + 6,
            End = code + 9,
        };

        /// <summary>
        /// The program for the 6809.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of the byte it writes and reads.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram For6809(uint code, uint data) => new LogicalAccessProgram(code, data,
            0x1A, 0x50,                              // ORCC #$50 : IRQ and FIRQ off
            0x86, Value,                             // LDA #Value
            0xB7, B(data, 8), B(data, 0),            // STA data
            0xB6, B(data, 8), B(data, 0),            // LDA data
            0x20, 0xFE)                              // BRA *
        {
            AfterWrite = code + 7,
            End = code + 10,
        };

        /// <summary>
        /// The program for the 8086 family in real mode with CS and DS at 0.
        /// </summary>
        /// <param name="code">
        /// Address for the program, below 64 KB.
        /// </param>
        /// <param name="data">
        /// Address of the two bytes it writes, below 64 KB.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram For8086(uint code, uint data) => new LogicalAccessProgram(code, data,
            0xFA,                                             // CLI
            0xC7, 0x06, B(data, 0), B(data, 8), 0x22, 0x33,   // MOV WORD PTR [data],3322h
            0xA0, B(data + 1, 0), B(data + 1, 8),             // MOV AL,[data+1]
            0xEB, 0xFE)                                       // JMP *
        {
            AfterWrite = code + 7,
            End = code + 10,
            WriteAddress = data + 1,
            ReadAddress = data + 1,
        };

        /// <summary>
        /// The program for RISC-V, 32 and 64 bits.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of the byte it writes and reads: less than 2048 bytes past a multiple of 4096 from
        /// <paramref name="code"/>.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram ForRiscV(uint code, uint data)
        {
            uint far = (data - code) & 0xFFFFF000u;
            uint near = (data - code) & 0xFFFu;
            return new LogicalAccessProgram(code, data, LittleEndianWords(
                0x0000_0297u | far,                                              // AUIPC x5,far
                0x0330_0313u,                                                    // ADDI x6,x0,Value
                0x0062_8023u | ((near & 0x1Fu) << 7) | ((near >> 5) << 25),      // SB x6,near(x5)
                0x0002_C383u | (near << 20),                                     // LBU x7,near(x5)
                0x0000_006Fu))                                                   // J *
            {
                AfterWrite = code + 12,
                End = code + 16,
            };
        }

        private static byte[] LittleEndianWords(params uint[] words)
        {
            byte[] bytes = new byte[words.Length * 4];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = B(words[i / 4], 8 * (i % 4));
            return bytes;
        }

        /// <summary>
        /// The program for System/360 and System/370.
        /// </summary>
        /// <param name="code">
        /// Address for the program, below 4096.
        /// </param>
        /// <param name="data">
        /// Address of the byte it writes and reads, below 4096.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram ForS370(uint code, uint data) => new LogicalAccessProgram(code, data,
            0x92, Value, B(data, 8), B(data, 0),              // MVI data,Value
            0x43, 0x10, B(data, 8), B(data, 0),               // IC 1,data
            0x47, 0xF0, B(code + 8, 8), B(code + 8, 0))       // B *
        {
            AfterWrite = code + 4,
            End = code + 8,
        };

        /// <summary>
        /// The program for SPARC.
        /// </summary>
        /// <param name="code">
        /// Address for the program.
        /// </param>
        /// <param name="data">
        /// Address of the byte it writes and reads.
        /// </param>
        /// <returns>
        /// The program.
        /// </returns>
        public static LogicalAccessProgram ForSparc(uint code, uint data) => new LogicalAccessProgram(code, data, BigEndianWords(
            0x0300_0000u | (data >> 10),              // SETHI %hi(data),%g1
            0x8410_2000u | Value,                     // MOV Value,%g2
            0xC428_6000u | (data & 0x3FFu),           // STB %g2,[%g1+%lo(data)]
            0xC608_6000u | (data & 0x3FFu),           // LDUB [%g1+%lo(data)],%g3
            0x3080_0000u))                            // BA,A *
        {
            AfterWrite = code + 12,
            End = code + 16,
        };

        private static byte[] BigEndianWords(params uint[] words)
        {
            byte[] bytes = new byte[words.Length * 4];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = B(words[i / 4], 24 - 8 * (i % 4));
            return bytes;
        }

        private static byte B(uint value, int shift) => (byte)(value >> shift);
    }
}
