//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// Hot-path CPU state for the PIC16C5x core — a <b>mutable struct</b> with
    /// <b>public fields</b>. Not <c>readonly struct</c> because every field mutates as
    /// the program runs; no heap references so the GC never scans hot state.
    /// </summary>
    /// <remarks>
    /// This is the fast surface of the dual-surface register pattern; the slow
    /// surface is <see cref="Pic16C5xRegisters"/>, whose <c>[Register]</c> properties
    /// are thin pass-throughs to these fields.
    ///
    /// Field-by-field this mirrors the CPU-internal registers of the
    /// PIC16C5x device. The 12-bit instruction word and
    /// the general-purpose file RAM are NOT here: the program ROM is an internal
    /// word array on the CPU, and the GP file RAM is a small byte array on the CPU
    /// (a heap reference, kept out of this struct on purpose).
    /// </remarks>
    public struct CpuStatePic16C5x
    {
        // ── Core architectural registers (W / PC / STATUS / FSR …) ──

        /// <summary>
        /// W — the working register / accumulator.
        /// </summary>
        public byte W;

        /// <summary>
        /// STATUS register: bit0 C, bit1 DC, bit2 Z, bit3 PD, bit4 TO, bits5-7 PA (page select). See <see cref="StatusBits"/>.
        /// </summary>
        public StatusBits STATUS;

        /// <summary>
        /// FSR — file-select register, the indirect-addressing pointer (and direct-mode bank bits on banked parts).
        /// </summary>
        public byte FSR;

        /// <summary>
        /// OPTION register: TMR0 clock source/edge, prescaler assignment, and prescaler rate. See <see cref="OptionBits"/>.
        /// </summary>
        public OptionBits OPTION;

        /// <summary>
        /// TMR0 — the 8-bit timer/counter register at file address 1.
        /// </summary>
        public byte TMR0;

        /// <summary>
        /// ALU latch — the result of the most recent ALU op, exposed for debugging.
        /// </summary>
        public byte ALU;

        /// <summary>
        /// CONFIG word — hard-wired at ROM-programming time; holds the watchdog-enable (WDTE) and oscillator-select bits. See <see cref="ConfigBits"/>.
        /// </summary>
        public ConfigBits CONFIG;

        // ── Program counter + return stack ───────────────────────────────────

        /// <summary>
        /// Program counter (9-11 bits depending on variant).
        /// </summary>
        public ushort PC;

        /// <summary>
        /// Previous program counter — the address of the instruction currently executing.
        /// </summary>
        public ushort PREVPC;

        /// <summary>
        /// Top of the 2-level hardware return stack. CALL pushes here; RETLW pops here.
        /// </summary>
        public ushort Stack1;

        /// <summary>
        /// Bottom of the 2-level hardware return stack.
        /// </summary>
        public ushort Stack0;

        // ── Timer / watchdog / prescaler ─────────────────────────────────────

        /// <summary>
        /// Watchdog timer down-counter.
        /// </summary>
        public ushort WDT;

        /// <summary>
        /// Shared prescaler/postscaler counter (really 8-bit; stored here as u16).
        /// </summary>
        public ushort Prescaler;

        /// <summary>
        /// Inhibits TMR0 increment for a couple of cycles after a TMR0 write.
        /// </summary>
        public int DelayTimer;

        /// <summary>
        /// Last sampled state of the RTCC / T0CKI input pin (for edge detection).
        /// </summary>
        public int Rtcc;

        /// <summary>
        /// External T0CKI edges counted since the last instruction, fed to the timer when TMR0 is in counter mode.
        /// </summary>
        public int CountCycles;

        // ── Decode + pipeline state ──────────────────────────────────────────

        /// <summary>
        /// The full 12-bit opcode word currently executing.
        /// </summary>
        public ushort Opcode;

        /// <summary>
        /// Cycles the current instruction consumes (1, or 2 for CALL/GOTO/RETLW; handlers bump it +1 for a taken skip or a PCL write).
        /// </summary>
        public int InstCycles;

        // ── I/O port latches + direction (TRIS) ──────────────────────────────

        /// <summary>
        /// PORTA output latch.
        /// </summary>
        public byte PortDataA;
        /// <summary>
        /// PORTB output latch.
        /// </summary>
        public byte PortDataB;
        /// <summary>
        /// PORTC output latch.
        /// </summary>
        public byte PortDataC;
        /// <summary>
        /// PORTD output latch (PIC1650 only).
        /// </summary>
        public byte PortDataD;

        /// <summary>
        /// PORTA direction (TRIS A): 1 bits = input / high-Z.
        /// </summary>
        public byte PortTrisA;
        /// <summary>
        /// PORTB direction (TRIS B): 1 bits = input / high-Z.
        /// </summary>
        public byte PortTrisB;
        /// <summary>
        /// PORTC direction (TRIS C): 1 bits = input / high-Z.
        /// </summary>
        public byte PortTrisC;

        // ── RetroCore bookkeeping ────────────────────────────────────────────

        /// <summary>
        /// Monotonic retired-instruction counter since last reset (mirrored to the base CPU counter).
        /// </summary>
        public long TotalInstructionsExecuted;

        /// <summary>
        /// CPU-wide stop/halt latch. SLEEP parks the core here.
        /// </summary>
        public StopMode stopMode;
    }
}
