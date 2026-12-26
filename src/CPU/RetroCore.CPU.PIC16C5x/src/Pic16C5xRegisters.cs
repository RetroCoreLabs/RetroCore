//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// PIC16C5x CPU registers — <b>dual surface</b>. The hot path stores all register
    /// and flag state in the public <see cref="State"/> field (mutable struct, public
    /// fields, zero accessor overhead). The debugger / UI / register-info reflection
    /// surface is the <c>[Register]</c>-decorated properties on this class, which are
    /// thin pass-throughs that read and write the struct fields directly.
    /// </summary>
    /// <remarks>
    /// Groups are ordered by their <see cref="RegisterGroupAttribute"/> order
    /// (1 = Core, 2 = Main, 3 = Control). The STATUS register layout, the OPTION
    /// register layout, and the reset values all follow the PIC16C5x datasheet.
    ///
    /// Data-memory map (the low file-register addresses are special-function registers,
    /// per the datasheet):
    ///
    /// - 0x00 INDF   — indirect addressing slot; reading/writing it operates on the
    ///   register pointed to by FSR. (Reading INDF with FSR = 0 returns 0.)
    /// - 0x01 TMR0   — Timer0 counter.
    /// - 0x02 PCL    — low 8 bits of the program counter (writing it forces a computed jump).
    /// - 0x03 STATUS — arithmetic flags + page preselect (see below).
    /// - 0x04 FSR    — file-select register (the indirect-addressing pointer; unused high
    ///   bits read as 1).
    /// - 0x05 PORTA, 0x06 PORTB, (0x07 PORTC / 0x08 PORTD on parts that have them).
    /// - the remaining addresses up to the part's data-RAM size are general-purpose RAM.
    ///
    /// STATUS register (file 0x03), bit 7..0:
    ///
    /// - 7:5 PA2,PA1,PA0 — program-page preselect for CALL / GOTO.
    /// - 4   /TO         — time-out: 0 after a watchdog timeout, 1 after power-up / CLRWDT / SLEEP.
    /// - 3   /PD         — power-down: 0 after SLEEP, 1 after power-up / CLRWDT.
    /// - 2   Z           — zero result.
    /// - 1   DC          — digit carry / borrow (carry out of bit 3).
    /// - 0   C           — carry / borrow (carry out of bit 7; a /borrow for subtraction).
    ///
    /// OPTION register (loaded by the OPTION instruction; CMOS parts only), bit 7..0:
    ///
    /// - 7:6 unused.
    /// - 5   T0CS — Timer0 clock source: 0 = internal instruction cycle, 1 = T0CKI pin.
    /// - 4   T0SE — Timer0 source edge: 0 = low→high, 1 = high→low.
    /// - 3   PSA  — prescaler assignment: 0 = Timer0, 1 = WDT.
    /// - 2:0 PS   — prescaler rate (Timer0: 1:2..1:256; WDT: 1:1..1:128).
    /// </remarks>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Main", "== Main Registers ==", 2)]
    [RegisterGroup("Control", "== Stack and Ports ==", 3)]
    public class Pic16C5xRegisters : RegistersBase
    {
        // STATUS / OPTION / CONFIG bit definitions live in the [Flags] enums
        // StatusBits / OptionBits / ConfigBits (see Pic16C5xFlags.cs).

        /// <summary>
        /// Hot-path state — <b>public mutable struct</b>, public fields. Declared as a
        /// field (not a property) so that <c>State.W = value</c> mutates in place — a
        /// property getter would return a copy and silently drop the write.
        /// </summary>
        public CpuStatePic16C5x State;

        /// <summary>
        /// Variant profile (masks + behavioural switches). Needed by <see cref="ResetRegs"/> to apply the right STATUS mask and reset vector.
        /// </summary>
        private readonly Pic16C5xVariantProfile _profile;

        /// <summary>
        /// Construct registers for <paramref name="profile"/> and reset them to power-on state.
        /// </summary>
        /// <param name="profile">
        /// The resolved variant profile.
        /// </param>
        public Pic16C5xRegisters(Pic16C5xVariantProfile profile)
        {
            _profile = profile;
            ResetRegs();
        }

        // ── Forwarding helpers for RetroCore plumbing ────────────────────────

        /// <summary>
        /// Monotonic retired-instruction counter — forwards to <see cref="CpuStatePic16C5x.TotalInstructionsExecuted"/>.
        /// </summary>
        public long TotalInstructionsExecuted
        {
            get => State.TotalInstructionsExecuted;
            set => State.TotalInstructionsExecuted = value;
        }

        /// <summary>
        /// CPU-wide stop/halt latch — forwards to <see cref="CpuStatePic16C5x.stopMode"/>. SLEEP parks the core here.
        /// </summary>
        public StopMode stopMode
        {
            get => State.stopMode;
            set => State.stopMode = value;
        }

        #region Core registers (PC + STATUS)

        /// <summary>
        /// Program Counter. <see cref="RegistersBase.PC"/> is <c>uint</c> for a common
        /// surface across CPUs; this forwards to the 9-11 bit <see cref="CpuStatePic16C5x.PC"/>,
        /// masking writes to the variant's program width.
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter (top of ROM at reset)", IsPC = true, IsAddressRegister = true, BitWidth = 12)]
        public override uint PC
        {
            get => State.PC;
            set => State.PC = (ushort)(value & _profile.ProgramMask);
        }

        /// <summary>
        /// STATUS register — C / DC / Z / PD / TO / PA. Exposed as the CPU's FLAGS register.
        /// </summary>
        [Register("STATUS", Group = "Core", DisplayOrder = 1, Description = "STATUS register (C/DC/Z/PD/TO/PA)", IsFlagsRegister = true, BitWidth = 8, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS
        {
            get => (byte)State.STATUS;
            set => State.STATUS = (StatusBits)(byte)value;
        }

        #endregion

        #region Main registers (W / FSR / OPTION / TMR0)

        /// <summary>
        /// W — the working register / accumulator.
        /// </summary>
        [Register("W", Group = "Main", DisplayOrder = 0, Description = "Working register (accumulator)", BitWidth = 8, ShowInTrace = true, TraceOrder = 1)]
        public byte W { get => State.W; set => State.W = value; }

        /// <summary>
        /// FSR — file-select (indirect-addressing pointer + bank bits).
        /// </summary>
        [Register("FSR", Group = "Main", DisplayOrder = 1, Description = "File-select register (indirect pointer)", BitWidth = 8, ShowInTrace = true, TraceOrder = 2)]
        public byte FSR { get => State.FSR; set => State.FSR = value; }

        /// <summary>
        /// OPTION — TMR0 source/edge, prescaler assignment + rate.
        /// </summary>
        [Register("OPTION", Group = "Main", DisplayOrder = 2, Description = "OPTION register (TMR0 + prescaler config)", BitWidth = 8)]
        public byte OPTION { get => (byte)State.OPTION; set => State.OPTION = (OptionBits)value; }

        /// <summary>
        /// TMR0 — the 8-bit timer/counter register (file address 1).
        /// </summary>
        [Register("TMR0", Group = "Main", DisplayOrder = 3, Description = "Timer 0 counter", BitWidth = 8)]
        public byte TMR0 { get => State.TMR0; set => State.TMR0 = value; }

        #endregion

        #region Control registers (stack + ports)

        /// <summary>
        /// Top of the 2-level hardware return stack (CALL pushes here, RETLW pops here).
        /// </summary>
        [Register("STK1", Group = "Control", DisplayOrder = 0, Description = "Return stack level 1 (top)", BitWidth = 12)]
        public ushort STK1 { get => State.Stack1; set => State.Stack1 = value; }

        /// <summary>
        /// Bottom of the 2-level hardware return stack.
        /// </summary>
        [Register("STK0", Group = "Control", DisplayOrder = 1, Description = "Return stack level 0", BitWidth = 12)]
        public ushort STK0 { get => State.Stack0; set => State.Stack0 = value; }

        /// <summary>
        /// PORTA output latch.
        /// </summary>
        [Register("PORTA", Group = "Control", DisplayOrder = 2, Description = "PORTA output latch", BitWidth = 8)]
        public byte PORTA { get => State.PortDataA; set => State.PortDataA = value; }

        /// <summary>
        /// PORTB output latch.
        /// </summary>
        [Register("PORTB", Group = "Control", DisplayOrder = 3, Description = "PORTB output latch", BitWidth = 8)]
        public byte PORTB { get => State.PortDataB; set => State.PortDataB = value; }

        /// <summary>
        /// TRIS A direction register (1 = input / high-Z).
        /// </summary>
        [Register("TRISA", Group = "Control", DisplayOrder = 4, Description = "PORTA direction (1=input)", BitWidth = 8)]
        public byte TRISA { get => State.PortTrisA; set => State.PortTrisA = value; }

        /// <summary>
        /// TRIS B direction register (1 = input / high-Z).
        /// </summary>
        [Register("TRISB", Group = "Control", DisplayOrder = 5, Description = "PORTB direction (1=input)", BitWidth = 8)]
        public byte TRISB { get => State.PortTrisB; set => State.PortTrisB = value; }

        #endregion

        #region Individual flag helpers (read/write STATUS bits)

        /// <summary>
        /// Carry flag (STATUS bit 0).
        /// </summary>
        public bool CF
        {
            get => (State.STATUS & StatusBits.C) != 0;
            set => State.STATUS = value ? State.STATUS | StatusBits.C : State.STATUS & ~StatusBits.C;
        }

        /// <summary>
        /// Digit-carry flag (STATUS bit 1).
        /// </summary>
        public bool DC
        {
            get => (State.STATUS & StatusBits.DC) != 0;
            set => State.STATUS = value ? State.STATUS | StatusBits.DC : State.STATUS & ~StatusBits.DC;
        }

        /// <summary>
        /// Zero flag (STATUS bit 2).
        /// </summary>
        public bool ZF
        {
            get => (State.STATUS & StatusBits.Z) != 0;
            set => State.STATUS = value ? State.STATUS | StatusBits.Z : State.STATUS & ~StatusBits.Z;
        }

        /// <summary>
        /// Power-down flag (STATUS bit 3) — cleared by SLEEP.
        /// </summary>
        public bool PD
        {
            get => (State.STATUS & StatusBits.PD) != 0;
            set => State.STATUS = value ? State.STATUS | StatusBits.PD : State.STATUS & ~StatusBits.PD;
        }

        /// <summary>
        /// Time-out flag (STATUS bit 4) — cleared by a watchdog timeout.
        /// </summary>
        public bool TO
        {
            get => (State.STATUS & StatusBits.TO) != 0;
            set => State.STATUS = value ? State.STATUS | StatusBits.TO : State.STATUS & ~StatusBits.TO;
        }

        /// <summary>
        /// Render STATUS as an ASCII flag string (uppercase = set): C, D(C), Z, P(D), T(O).
        /// </summary>
        public override string GetFlagsAsString()
        {
            string flags = "";
            flags += CF ? "C" : "c"; // Carry
            flags += DC ? "D" : "d"; // Digit carry
            flags += ZF ? "Z" : "z"; // Zero
            flags += PD ? "P" : "p"; // Power-down
            flags += TO ? "T" : "t"; // Time-out
            return flags;
        }

        /// <summary>
        /// Parse a flag string written by <see cref="GetFlagsAsString"/> back into the STATUS bits.
        /// </summary>
        /// <param name="flagsString">
        /// String of flag letters; uppercase = set, lowercase / absent = clear.
        /// </param>
        public override void SetFlagsFromString(string flagsString)
        {
            if (string.IsNullOrEmpty(flagsString))
                return;

            // Clear the five real flag bits first; uppercase letters set them back.
            CF = DC = ZF = PD = TO = false;
            for (int i = 0; i < flagsString.Length; i++)
            {
                switch (flagsString[i])
                {
                    case 'C': CF = true; break;
                    case 'D': DC = true; break;
                    case 'Z': ZF = true; break;
                    case 'P': PD = true; break;
                    case 'T': TO = true; break;
                        // lowercase = already cleared above
                }
            }
        }

        /// <summary>
        /// Surface the PIC flag string in the debugger register-info response.
        /// </summary>
        public override RegisterInfo GetRegisterInfo()
        {
            RegisterInfo ri = base.GetRegisterInfo();
            ri.Flags = GetFlagsAsString();
            return ri;
        }

        #endregion

        #region Reset

        /// <summary>
        /// Reset every register to the PIC16C5x power-on state. Combines the
        /// device-start init, the register reset, and the device-reset STATUS fix-up.
        /// </summary>
        /// <remarks>
        /// The CONFIG word is NOT set here — the CPU sets it from its hard-wired
        /// <c>temp_config</c> after calling this, matching the register-reset behaviour.
        /// General-purpose file RAM is also untouched (RAM is retained across reset on
        /// real silicon).
        /// </remarks>
        public void ResetRegs()
        {
            // One-shot zero of the hot struct (JIT emits a single block clear).
            State = default;

            // device-start: STATUS = ~status_mask (GI parts force the high bits to 1).
            State.STATUS = (StatusBits)(byte)~_profile.StatusMask;
            // device-reset: clear the PA page bits, then set TO and PD.
            State.STATUS &= ~StatusBits.PA;
            State.STATUS |= StatusBits.TO | StatusBits.PD;

            // The remaining register fix-up is the reset_regs() body, shared with
            // the watchdog-timeout reset (which must NOT zero the struct or touch STATUS).
            ResetCore();

            ClearAllIrqFlags();
        }

        /// <summary>
        /// The narrow part of the register reset: set
        /// OPTION, all TRIS to input, the reset vector (top of ROM), and clear the
        /// prescaler / timing latches. Deliberately does NOT clear STATUS, W, FSR,
        /// TMR0, or RAM — so a watchdog-timeout reset can preserve those, matching the
        /// silicon. The CPU applies the hard-wired CONFIG after calling this.
        /// </summary>
        public void ResetCore()
        {
            // reset_regs: OPTION all-ones in its defined bits, all TRIS = input.
            State.OPTION = OptionBits.Defined; // 0x3F
            State.PortTrisA = 0xFF;
            State.PortTrisB = 0xFF;
            State.PortTrisC = 0xFF;

            // PIC resets to the TOP of program memory (program_mask), not address 0.
            State.PC = _profile.ProgramMask;
            State.PREVPC = State.PC;

            State.Prescaler = 0;
            State.DelayTimer = 0;
            State.InstCycles = 0;
            State.CountCycles = 0;
        }

        #endregion
    }
}
