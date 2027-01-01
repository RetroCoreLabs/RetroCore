//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.PIC16C5x
{
    /// <summary>
    /// The registers of the CPU. The run loop works on <see cref="State"/>; the properties marked
    /// <c>[Register]</c> show the same values to the debugger.
    /// </summary>
    /// <remarks>
    /// The file registers below the RAM (DS30453D, Table 6-1, page 28):
    ///
    /// - 00h INDF: not a register; stands for the one FSR points to.
    /// - 01h TMR0: the timer, RTCC in the General Instrument manuals.
    /// - 02h PCL: the low 8 bits of the program counter.
    /// - 03h STATUS: see <see cref="StatusBits"/>.
    /// - 04h FSR: the address for INDF and the RAM bank.
    /// - 05h and up: the ports, then RAM.
    ///
    /// W, OPTION, TRIS and the return stack have no file address.
    ///
    /// The debugger is shown port C, port D and TRISC only on a device that has them:
    ///
    /// - Port C: PIC16C55 and PIC16C57 (DS30453D, 7.3, page 35), PIC1650A and PIC1655A (General Instrument
    ///   "PIC Series Microcomputer Data Manual", April 1983, page 34).
    /// - Port D: PIC1650A only (the same page 34: registers A, B, C and D at F5 to F8).
    /// - TRISC: PIC16C55 and PIC16C57 (DS30453D, 7.4, page 35). The NMOS parts have no TRIS register.
    /// </remarks>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Main", "== Main Registers ==", 2)]
    [RegisterGroup("Control", "== Stack and Ports ==", 3)]
    public class Pic16C5xRegisters : RegistersBase
    {
        /// <summary>
        /// The values themselves. A field and not a property, because a property would hand out a copy and a
        /// write to it would be lost.
        /// </summary>
        public CpuStatePic16C5x State;

        /// <summary>
        /// What the device has: needed for the width of the program counter and for the reset.
        /// </summary>
        private readonly Pic16C5xVariantProfile _profile;

        /// <summary>
        /// Construct registers for <paramref name="profile"/> and put them in the state after power-on.
        /// </summary>
        /// <param name="profile">
        /// What the device has.
        /// </param>
        public Pic16C5xRegisters(Pic16C5xVariantProfile profile)
        {
            _profile = profile;
            SetPowerOnState();
        }

        /// <summary>
        /// Instructions since the last reset of the CPU.
        /// </summary>
        public long TotalInstructionsExecuted
        {
            get => State.TotalInstructionsExecuted;
            set => State.TotalInstructionsExecuted = value;
        }

        /// <summary>
        /// <see cref="StopMode.WAIT"/> while the CPU sleeps after SLEEP.
        /// </summary>
        public StopMode stopMode
        {
            get => State.stopMode;
            set => State.stopMode = value;
        }

        #region Core registers (PC + STATUS)

        /// <summary>
        /// The program counter, 9, 10 or 11 bits wide. A write keeps only the bits the device has.
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program Counter (top of program memory at reset)", IsPC = true, IsAddressRegister = true, BitWidth = 12)]
        public override uint PC
        {
            get => State.PC;
            set => State.PC = (ushort)(value & _profile.ProgramMask);
        }

        /// <summary>
        /// The STATUS register. On an NMOS part bits 3 to 7 mean nothing; a program reads them as ones.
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
        /// The working register.
        /// </summary>
        [Register("W", Group = "Main", DisplayOrder = 0, Description = "Working register (accumulator)", BitWidth = 8, ShowInTrace = true, TraceOrder = 1)]
        public byte W { get => State.W; set => State.W = value; }

        /// <summary>
        /// The file select register.
        /// </summary>
        [Register("FSR", Group = "Main", DisplayOrder = 1, Description = "File-select register (indirect pointer)", BitWidth = 8, ShowInTrace = true, TraceOrder = 2)]
        public byte FSR { get => State.FSR; set => State.FSR = value; }

        /// <summary>
        /// The OPTION register of the CMOS parts.
        /// </summary>
        [Register("OPTION", Group = "Main", DisplayOrder = 2, Description = "OPTION register (TMR0 + prescaler config)", BitWidth = 8)]
        public byte OPTION { get => (byte)State.OPTION; set => State.OPTION = (OptionBits)value; }

        /// <summary>
        /// The timer.
        /// </summary>
        [Register("TMR0", Group = "Main", DisplayOrder = 3, Description = "Timer 0 counter", BitWidth = 8)]
        public byte TMR0 { get => State.TMR0; set => State.TMR0 = value; }

        #endregion

        #region Control registers (stack + ports)

        /// <summary>
        /// Level 1 of the return stack, where CALL puts its return address and RETLW takes it.
        /// </summary>
        [Register("STK1", Group = "Control", DisplayOrder = 0, Description = "Return stack level 1 (top)", BitWidth = 12)]
        public ushort STK1 { get => State.StackLevel1; set => State.StackLevel1 = value; }

        /// <summary>
        /// Level 2 of the return stack.
        /// </summary>
        [Register("STK0", Group = "Control", DisplayOrder = 1, Description = "Return stack level 2", BitWidth = 12)]
        public ushort STK0 { get => State.StackLevel2; set => State.StackLevel2 = value; }

        /// <summary>
        /// Output latch of port A.
        /// </summary>
        [Register("PORTA", Group = "Control", DisplayOrder = 2, Description = "PORTA output latch", BitWidth = 8)]
        public byte PORTA { get => State.LatchA; set => State.LatchA = value; }

        /// <summary>
        /// Output latch of port B.
        /// </summary>
        [Register("PORTB", Group = "Control", DisplayOrder = 3, Description = "PORTB output latch", BitWidth = 8)]
        public byte PORTB { get => State.LatchB; set => State.LatchB = value; }

        /// <summary>
        /// Output latch of port C (PIC16C55, PIC16C57, PIC1650A and PIC1655A).
        /// </summary>
        [Register("PORTC", Group = "Control", DisplayOrder = 4, Description = "PORTC output latch", BitWidth = 8)]
        public byte PORTC { get => State.LatchC; set => State.LatchC = value; }

        /// <summary>
        /// Output latch of port D (PIC1650A).
        /// </summary>
        [Register("PORTD", Group = "Control", DisplayOrder = 5, Description = "PORTD output latch", BitWidth = 8)]
        public byte PORTD { get => State.LatchD; set => State.LatchD = value; }

        /// <summary>
        /// Direction of port A, a 1 for an input (CMOS parts).
        /// </summary>
        [Register("TRISA", Group = "Control", DisplayOrder = 6, Description = "PORTA direction (1=input)", BitWidth = 8)]
        public byte TRISA { get => State.TrisA; set => State.TrisA = value; }

        /// <summary>
        /// Direction of port B, a 1 for an input (CMOS parts).
        /// </summary>
        [Register("TRISB", Group = "Control", DisplayOrder = 7, Description = "PORTB direction (1=input)", BitWidth = 8)]
        public byte TRISB { get => State.TrisB; set => State.TrisB = value; }

        /// <summary>
        /// Direction of port C, a 1 for an input (PIC16C55 and PIC16C57).
        /// </summary>
        [Register("TRISC", Group = "Control", DisplayOrder = 8, Description = "PORTC direction (1=input)", BitWidth = 8)]
        public byte TRISC { get => State.TrisC; set => State.TrisC = value; }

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
        /// Power-down flag (STATUS bit 3), active low: SLEEP clears it.
        /// </summary>
        public bool PD
        {
            get => (State.STATUS & StatusBits.PD) != 0;
            set => State.STATUS = value ? State.STATUS | StatusBits.PD : State.STATUS & ~StatusBits.PD;
        }

        /// <summary>
        /// Time-out flag (STATUS bit 4), active low: the watchdog clears it.
        /// </summary>
        public bool TO
        {
            get => (State.STATUS & StatusBits.TO) != 0;
            set => State.STATUS = value ? State.STATUS | StatusBits.TO : State.STATUS & ~StatusBits.TO;
        }

        /// <summary>
        /// The five flags as letters, a capital for 1: C, D (DC), Z, P (PD), T (TO).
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
        /// Sets the five flags from the text of <see cref="GetFlagsAsString"/>.
        /// </summary>
        /// <param name="flagsString">
        /// The letters. A small or a missing letter clears the flag.
        /// </param>
        public override void SetFlagsFromString(string flagsString)
        {
            if (string.IsNullOrEmpty(flagsString))
                return;

            // Capitals set them again below.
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
        /// The registers for the debugger, with the flags as letters. Port C, port D and TRISC are left out
        /// on a device that has none.
        /// </summary>
        /// <returns>
        /// The registers of this device with their values.
        /// </returns>
        public override RegisterInfo GetRegisterInfo()
        {
            RegisterInfo all = base.GetRegisterInfo();
            if (HasPortC && HasPortD && HasTrisC)
            {
                all.Flags = GetFlagsAsString();
                return all;
            }

            // Made again and not taken out of the first one: the list numbers its registers as they are
            // added, and a hole in the numbers would be a register that is not there.
            RegisterInfo ri = new RegisterInfo();
            ri.Flags = GetFlagsAsString();
            Dictionary<string, RegisterDetail>.Enumerator e = all.Registers.GetEnumerator();
            while (e.MoveNext())
            {
                if (IsOnThisDevice(e.Current.Key)) ri.AddRegister(e.Current.Value);
            }
            return ri;
        }

        /// <summary>
        /// The registers in their groups for the debugger. Port C, port D and TRISC are left out on a device
        /// that has none.
        /// </summary>
        /// <returns>
        /// The groups with the registers of this device.
        /// </returns>
        public override RegisterLayout GetRegisterLayout()
        {
            RegisterLayout layout = base.GetRegisterLayout();
            for (int g = 0; g < layout.Groups.Count; g++)
            {
                List<RegisterEntry> entries = layout.Groups[g].Registers;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    if (!IsOnThisDevice(entries[i].Metadata?.Name ?? entries[i].Name)) entries.RemoveAt(i);
                }
            }
            return layout;
        }

        // Ports are counted from port A: three is up to port C, four up to port D.
        private bool HasPortC => _profile.PortCount >= 3;

        private bool HasPortD => _profile.PortCount >= 4;

        // TRIS is an instruction of the CMOS parts only.
        private bool HasTrisC => HasPortC && !_profile.IsNmos;

        private bool IsOnThisDevice(string register)
        {
            switch (register)
            {
                case "PORTC": return HasPortC;
                case "PORTD": return HasPortD;
                case "TRISC": return HasTrisC;
                default: return true;
            }
        }

        #endregion

        #region Reset

        /// <summary>
        /// Puts the registers in the state after power-on.
        /// </summary>
        /// <remarks>
        /// DS30453D, Tables 5-1 to 5-3 (pages 19 and 20): TO and PD are 1, the page bits 0. The flags Z, DC and
        /// C come up unknown; here they are 0. W, TMR0, the low bits of FSR and the port latches of the CMOS
        /// parts come up unknown too, and the manual says nothing of the return stack: they keep what they had.
        /// The configuration word is not touched.
        /// </remarks>
        public void SetPowerOnState()
        {
            State.STATUS = StatusBits.TO | StatusBits.PD;
            State.TotalInstructionsExecuted = 0;
            SetStateOfEveryReset();
        }

        /// <summary>
        /// Puts the registers in the state after the watchdog has reset the device.
        /// </summary>
        /// <remarks>
        /// DS30453D, Table 5-1 (page 19): TO is 0, and PD stays what it was, which is 0 after SLEEP. The flags
        /// Z, DC and C stay, the page bits are cleared (Table 5-2).
        /// </remarks>
        public void SetWatchdogResetState()
        {
            State.STATUS &= StatusBits.PD | StatusBits.Z | StatusBits.DC | StatusBits.C;
            SetStateOfEveryReset();
        }

        private void SetStateOfEveryReset()
        {
            State.PC = _profile.ProgramMask;
            State.FSR |= _profile.FsrOnes;
            State.OPTION = OptionBits.Defined;
            State.TrisA = 0xFF;
            State.TrisB = 0xFF;
            State.TrisC = 0xFF;
            // "On a RESET, the prescaler contains all '0's" (DS30453D, 8.2, page 40).
            State.Prescaler = 0;
            State.WatchdogCycles = 0;
            State.TimerHoldCycles = 0;
            State.ClockPinEdges = 0;
            State.stopMode = StopMode.NONE;
            if (_profile.IsNmos)
            {
                // MCLR will "latch all I/O registers high" (DS33013A, page 4-37).
                State.LatchA = 0xFF;
                State.LatchB = 0xFF;
                State.LatchC = 0xFF;
                State.LatchD = 0xFF;
            }
        }

        #endregion
    }
}
