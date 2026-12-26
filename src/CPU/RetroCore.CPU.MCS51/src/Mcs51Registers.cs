//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Numerics;
using RetroCore.CPU.Base;
using RetroCore.CPU.Base.Registers;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// MCS-51 registers, with two faces: the hot path works on the public <see cref="State"/>
    /// struct, and the debugger sees the <c>[Register]</c> properties below, each a thin
    /// pass-through to a field of that struct.
    /// </summary>
    /// <remarks>
    /// R0-R7 are not registers of their own: they are the eight bytes of the register bank
    /// that PSW.4 and PSW.3 select, at internal RAM 00h-07h, 08h-0Fh, 10h-17h or 18h-1Fh
    /// (manual page 1-8). The properties here read and write that RAM.
    ///
    /// The port properties show the LATCHES (what the program wrote). The pin levels are the
    /// latch combined with what the outside world drives; see <see cref="Mcs51Cpu.GetPortPins"/>.
    /// </remarks>
    [RegisterGroup("Core", "== Program Counter and Status ==", 1)]
    [RegisterGroup("Main", "== Accumulator, B, Registers R0-R7 ==", 2)]
    [RegisterGroup("Pointers", "== Stack and Data Pointer ==", 3)]
    [RegisterGroup("Control", "== Interrupts, Timers, Serial Port, Power ==", 4)]
    [RegisterGroup("Ports", "== Port Latches ==", 5)]
    public class Mcs51Registers : RegistersBase
    {
        /// <summary>
        /// The hot-path state. A FIELD, so <c>State.ACC = x</c> changes it in place (a property
        /// would hand back a copy and the write would be lost).
        /// </summary>
        public CpuStateMcs51 State;

        /// <summary>
        /// Build the registers in their reset state, with internal RAM all zero (see
        /// <see cref="ResetRegs"/> for why RAM is zero at power-on here).
        /// </summary>
        public Mcs51Registers()
        {
            State = default;
            State.P0Input = 0xFF;
            State.P1Input = 0xFF;
            State.P2Input = 0xFF;
            State.P3Input = 0xFF;
            ResetRegs();
        }

        /// <summary>
        /// Instructions retired since reset.
        /// </summary>
        public long TotalInstructionsExecuted
        {
            get => State.TotalInstructionsExecuted;
            set => State.TotalInstructionsExecuted = value;
        }

        /// <summary>
        /// The stop latch: WAIT while in Idle, HALT while in Power Down.
        /// </summary>
        public StopMode stopMode
        {
            get => State.stopMode;
            set => State.stopMode = value;
        }

        #region Core (PC and PSW)

        /// <summary>
        /// Program counter.
        /// </summary>
        [Register("PC", Group = "Core", DisplayOrder = 0, Description = "Program counter", IsPC = true, IsAddressRegister = true, BitWidth = 16)]
        public override uint PC
        {
            get => State.PC;
            set => State.PC = (ushort)value;
        }

        /// <summary>
        /// Program status word, with the parity bit worked out from ACC as the hardware does.
        /// Writing it stores CY, AC, F0, RS1, RS0, OV and the user flag; the parity bit cannot
        /// be written (the hardware sets it from ACC every cycle, manual page 3-6).
        /// </summary>
        [Register("PSW", Group = "Core", DisplayOrder = 1, Description = "Program status word (CY AC F0 RS1 RS0 OV F1 P)", IsFlagsRegister = true, BitWidth = 8, ShowInTrace = true, TraceOrder = 0)]
        public override uint FLAGS
        {
            get => (byte)(State.PSW | (BitOperations.PopCount(State.ACC) & 1));
            set => State.PSW = (byte)(value & 0xFE);
        }

        #endregion

        #region Main (ACC, B, R0-R7)

        /// <summary>
        /// Accumulator.
        /// </summary>
        [Register("A", Group = "Main", DisplayOrder = 0, Description = "Accumulator (SFR E0h)", BitWidth = 8, ShowInTrace = true, TraceOrder = 1)]
        public byte A { get => State.ACC; set => State.ACC = value; }

        /// <summary>
        /// B register.
        /// </summary>
        [Register("B", Group = "Main", DisplayOrder = 1, Description = "B register (SFR F0h)", BitWidth = 8, ShowInTrace = true, TraceOrder = 2)]
        public byte B { get => State.B; set => State.B = value; }

        /// <summary>
        /// R0 of the selected register bank.
        /// </summary>
        [Register("R0", Group = "Main", DisplayOrder = 2, Description = "R0 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 3)]
        public byte R0 { get => GetR(0); set => SetR(0, value); }

        /// <summary>
        /// R1 of the selected register bank.
        /// </summary>
        [Register("R1", Group = "Main", DisplayOrder = 3, Description = "R1 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 4)]
        public byte R1 { get => GetR(1); set => SetR(1, value); }

        /// <summary>
        /// R2 of the selected register bank.
        /// </summary>
        [Register("R2", Group = "Main", DisplayOrder = 4, Description = "R2 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 5)]
        public byte R2 { get => GetR(2); set => SetR(2, value); }

        /// <summary>
        /// R3 of the selected register bank.
        /// </summary>
        [Register("R3", Group = "Main", DisplayOrder = 5, Description = "R3 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 6)]
        public byte R3 { get => GetR(3); set => SetR(3, value); }

        /// <summary>
        /// R4 of the selected register bank.
        /// </summary>
        [Register("R4", Group = "Main", DisplayOrder = 6, Description = "R4 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 7)]
        public byte R4 { get => GetR(4); set => SetR(4, value); }

        /// <summary>
        /// R5 of the selected register bank.
        /// </summary>
        [Register("R5", Group = "Main", DisplayOrder = 7, Description = "R5 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 8)]
        public byte R5 { get => GetR(5); set => SetR(5, value); }

        /// <summary>
        /// R6 of the selected register bank.
        /// </summary>
        [Register("R6", Group = "Main", DisplayOrder = 8, Description = "R6 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 9)]
        public byte R6 { get => GetR(6); set => SetR(6, value); }

        /// <summary>
        /// R7 of the selected register bank.
        /// </summary>
        [Register("R7", Group = "Main", DisplayOrder = 9, Description = "R7 of the selected bank", BitWidth = 8, ShowInTrace = true, TraceOrder = 10)]
        public byte R7 { get => GetR(7); set => SetR(7, value); }

        #endregion

        #region Pointers (SP, DPTR)

        /// <summary>
        /// Stack pointer.
        /// </summary>
        [Register("SP", Group = "Pointers", DisplayOrder = 0, Description = "Stack pointer (SFR 81h)", BitWidth = 8, ShowInTrace = true, TraceOrder = 12)]
        public byte SP { get => State.SP; set => State.SP = value; }

        /// <summary>
        /// Data pointer, DPH:DPL.
        /// </summary>
        [Register("DPTR", Group = "Pointers", DisplayOrder = 1, Description = "Data pointer (DPH 83h, DPL 82h)", BitWidth = 16, IsAddressRegister = true, ShowInTrace = true, TraceOrder = 11)]
        public ushort DPTR
        {
            get => (ushort)((State.DPH << 8) | State.DPL);
            set
            {
                State.DPH = (byte)(value >> 8);
                State.DPL = (byte)value;
            }
        }

        #endregion

        #region Control (IE, IP, timers, serial, power)

        /// <summary>
        /// Interrupt enable register.
        /// </summary>
        [Register("IE", Group = "Control", DisplayOrder = 0, Description = "Interrupt enable (SFR A8h)", BitWidth = 8)]
        public byte IE { get => State.IE; set => State.IE = value; }

        /// <summary>
        /// Interrupt priority register.
        /// </summary>
        [Register("IP", Group = "Control", DisplayOrder = 1, Description = "Interrupt priority (SFR B8h)", BitWidth = 8)]
        public byte IP { get => State.IP; set => State.IP = value; }

        /// <summary>
        /// Timer/counter control register.
        /// </summary>
        [Register("TCON", Group = "Control", DisplayOrder = 2, Description = "Timer/counter control (SFR 88h)", BitWidth = 8)]
        public byte TCON { get => State.TCON; set => State.TCON = value; }

        /// <summary>
        /// Timer/counter mode register.
        /// </summary>
        [Register("TMOD", Group = "Control", DisplayOrder = 3, Description = "Timer/counter mode (SFR 89h)", BitWidth = 8)]
        public byte TMOD { get => State.TMOD; set => State.TMOD = value; }

        /// <summary>
        /// Timer 0, TH0:TL0.
        /// </summary>
        [Register("T0", Group = "Control", DisplayOrder = 4, Description = "Timer 0 (TH0 8Ch, TL0 8Ah)", BitWidth = 16)]
        public ushort T0
        {
            get => (ushort)((State.TH0 << 8) | State.TL0);
            set
            {
                State.TH0 = (byte)(value >> 8);
                State.TL0 = (byte)value;
            }
        }

        /// <summary>
        /// Timer 1, TH1:TL1.
        /// </summary>
        [Register("T1", Group = "Control", DisplayOrder = 5, Description = "Timer 1 (TH1 8Dh, TL1 8Bh)", BitWidth = 16)]
        public ushort T1
        {
            get => (ushort)((State.TH1 << 8) | State.TL1);
            set
            {
                State.TH1 = (byte)(value >> 8);
                State.TL1 = (byte)value;
            }
        }

        /// <summary>
        /// Serial port control register.
        /// </summary>
        [Register("SCON", Group = "Control", DisplayOrder = 6, Description = "Serial port control (SFR 98h)", BitWidth = 8)]
        public byte SCON { get => State.SCON; set => State.SCON = value; }

        /// <summary>
        /// The serial receive buffer (what a read of SBUF returns).
        /// </summary>
        [Register("SBUF", Group = "Control", DisplayOrder = 7, Description = "Serial receive buffer (SFR 99h, read side)", BitWidth = 8)]
        public byte SBUF { get => State.SbufReceive; set => State.SbufReceive = value; }

        /// <summary>
        /// Power control register.
        /// </summary>
        [Register("PCON", Group = "Control", DisplayOrder = 8, Description = "Power control (SFR 87h)", BitWidth = 8)]
        public byte PCON { get => State.PCON; set => State.PCON = value; }

        #endregion

        #region Ports (latches)

        /// <summary>
        /// Port 0 latch.
        /// </summary>
        [Register("P0", Group = "Ports", DisplayOrder = 0, Description = "Port 0 latch (SFR 80h)", BitWidth = 8)]
        public byte P0 { get => State.P0; set => State.P0 = value; }

        /// <summary>
        /// Port 1 latch.
        /// </summary>
        [Register("P1", Group = "Ports", DisplayOrder = 1, Description = "Port 1 latch (SFR 90h)", BitWidth = 8)]
        public byte P1 { get => State.P1; set => State.P1 = value; }

        /// <summary>
        /// Port 2 latch.
        /// </summary>
        [Register("P2", Group = "Ports", DisplayOrder = 2, Description = "Port 2 latch (SFR A0h)", BitWidth = 8)]
        public byte P2 { get => State.P2; set => State.P2 = value; }

        /// <summary>
        /// Port 3 latch.
        /// </summary>
        [Register("P3", Group = "Ports", DisplayOrder = 3, Description = "Port 3 latch (SFR B0h)", BitWidth = 8)]
        public byte P3 { get => State.P3; set => State.P3 = value; }

        #endregion

        #region Flags (single PSW bits, for tests and the flag string)

        /// <summary>
        /// Carry flag, PSW.7.
        /// </summary>
        public bool CY
        {
            get => (State.PSW & Mcs51Sfr.PswCY) != 0;
            set => State.PSW = value ? (byte)(State.PSW | Mcs51Sfr.PswCY) : (byte)(State.PSW & ~Mcs51Sfr.PswCY);
        }

        /// <summary>
        /// Auxiliary carry flag, PSW.6.
        /// </summary>
        public bool AC
        {
            get => (State.PSW & Mcs51Sfr.PswAC) != 0;
            set => State.PSW = value ? (byte)(State.PSW | Mcs51Sfr.PswAC) : (byte)(State.PSW & ~Mcs51Sfr.PswAC);
        }

        /// <summary>
        /// General purpose flag 0, PSW.5.
        /// </summary>
        public bool F0
        {
            get => (State.PSW & Mcs51Sfr.PswF0) != 0;
            set => State.PSW = value ? (byte)(State.PSW | Mcs51Sfr.PswF0) : (byte)(State.PSW & ~Mcs51Sfr.PswF0);
        }

        /// <summary>
        /// Overflow flag, PSW.2.
        /// </summary>
        public bool OV
        {
            get => (State.PSW & Mcs51Sfr.PswOV) != 0;
            set => State.PSW = value ? (byte)(State.PSW | Mcs51Sfr.PswOV) : (byte)(State.PSW & ~Mcs51Sfr.PswOV);
        }

        /// <summary>
        /// Parity flag, PSW.0: one when ACC holds an odd number of one bits. Read only.
        /// </summary>
        public bool P => (BitOperations.PopCount(State.ACC) & 1) != 0;

        /// <summary>
        /// The selected register bank, 0 to 3 (PSW.4 and PSW.3).
        /// </summary>
        public int RegisterBank
        {
            get => (State.PSW >> 3) & 3;
            set => State.PSW = (byte)((State.PSW & ~Mcs51Sfr.PswRS) | ((value & 3) << 3));
        }

        /// <summary>
        /// The flags as text: C, A, F, O, P upper case when set and lower case when clear, then
        /// the register bank, for example "CaFoP RB0".
        /// </summary>
        /// <returns>
        /// The flag string.
        /// </returns>
        public override string GetFlagsAsString()
        {
            char[] text = new char[9];
            text[0] = CY ? 'C' : 'c';
            text[1] = AC ? 'A' : 'a';
            text[2] = F0 ? 'F' : 'f';
            text[3] = OV ? 'O' : 'o';
            text[4] = P ? 'P' : 'p';
            text[5] = ' ';
            text[6] = 'R';
            text[7] = 'B';
            text[8] = (char)('0' + RegisterBank);
            return new string(text);
        }

        /// <summary>
        /// Set CY, AC, F0 and OV from a string written by <see cref="GetFlagsAsString"/>. Upper
        /// case sets a flag, lower case or absent clears it; P is ignored because it follows
        /// ACC; "RBn" selects bank n.
        /// </summary>
        /// <param name="flagsString">
        /// The flag string.
        /// </param>
        public override void SetFlagsFromString(string flagsString)
        {
            if (string.IsNullOrEmpty(flagsString)) return;
            CY = false;
            AC = false;
            F0 = false;
            OV = false;
            for (int i = 0; i < flagsString.Length; i++)
            {
                char c = flagsString[i];
                if (c == 'C') CY = true;
                else if (c == 'A') AC = true;
                else if (c == 'F') F0 = true;
                else if (c == 'O') OV = true;
                else if (c == 'B' && i + 1 < flagsString.Length && flagsString[i + 1] >= '0' && flagsString[i + 1] <= '3')
                {
                    RegisterBank = flagsString[i + 1] - '0';
                }
            }
        }

        /// <summary>
        /// The register info for the debugger, with the flag string filled in.
        /// </summary>
        /// <returns>
        /// The register info.
        /// </returns>
        public override RegisterInfo GetRegisterInfo()
        {
            RegisterInfo info = base.GetRegisterInfo();
            info.Flags = GetFlagsAsString();
            return info;
        }

        #endregion

        #region Reset

        /// <summary>
        /// Put every SFR in its reset value (manual page 3-27, Table 3): PC 0000h, ACC, B and
        /// PSW 00h, SP 07h, DPTR 0000h, the four port latches FFh, IE, IP, TMOD, TCON, the timers,
        /// SCON and PCON 00h.
        /// </summary>
        /// <remarks>
        /// Internal RAM is kept: "The internal RAM is not affected by reset. On power up the RAM
        /// content is indeterminate" (page 3-26). The constructor starts RAM at zero because there
        /// is no way to know what a real chip powers up with; that difference is listed in
        /// Nuget/BUGS.md. The levels the outside world drives on the pins are kept too, since
        /// they belong to the board, not to the chip.
        ///
        /// SBUF is "indeterminate" after reset (Table 3). The receive buffer is kept as it was
        /// (zero after power-on); also in BUGS.md. The reset table marks the unimplemented bits
        /// of IE, IP and PCON as X; this core stores them as zero.
        /// </remarks>
        public void ResetRegs()
        {
            Mcs51InternalRam ram = State.Ram;
            byte p0In = State.P0Input, p1In = State.P1Input, p2In = State.P2Input, p3In = State.P3Input;
            byte sbufRx = State.SbufReceive;

            State = default;

            State.Ram = ram;
            State.P0Input = p0In;
            State.P1Input = p1In;
            State.P2Input = p2In;
            State.P3Input = p3In;
            State.SbufReceive = sbufRx;

            State.SP = 0x07;
            State.P0 = 0xFF;
            State.P1 = 0xFF;
            State.P2 = 0xFF;
            State.P3 = 0xFF;

            // The pin samples start at the levels the pins have now, so reset does not invent
            // a 1-to-0 edge on INT0, INT1, T0, T1 or RXD.
            byte p3Pins = (byte)(State.P3 & State.P3Input);
            State.Int0Sample = (p3Pins & 0x04) != 0;
            State.Int1Sample = (p3Pins & 0x08) != 0;
            State.T0Sample = (p3Pins & 0x10) != 0;
            State.T1Sample = (p3Pins & 0x20) != 0;
            State.RxdSample = (p3Pins & 0x01) != 0;
        }

        #endregion

        /// <summary>
        /// Read Rn of the selected bank.
        /// </summary>
        /// <param name="n">
        /// Register number, 0 to 7.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        private byte GetR(int n) => State.Ram[(State.PSW & Mcs51Sfr.PswRS) + n];

        /// <summary>
        /// Write Rn of the selected bank.
        /// </summary>
        /// <param name="n">
        /// Register number, 0 to 7.
        /// </param>
        /// <param name="value">
        /// The new value.
        /// </param>
        private void SetR(int n, byte value) => State.Ram[(State.PSW & Mcs51Sfr.PswRS) + n] = value;
    }
}
