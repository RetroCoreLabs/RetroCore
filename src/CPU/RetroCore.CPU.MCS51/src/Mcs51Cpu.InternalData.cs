//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MCS51
{
    /// <summary>
    /// Internal data memory: direct and indirect addressing, the special function registers,
    /// the bit space, the stack, and the port latches and pins.
    /// </summary>
    /// <remarks>
    /// Direct addresses 00h-7Fh are internal RAM; 80h-FFh are the SFRs. Indirect addresses (@R0,
    /// @R1, the stack) 00h-7Fh are RAM and 80h-FFh are the upper 128 bytes of RAM, which only the
    /// 8052 family has (pages 1-8 and 1-9). Bit addresses 00h-7Fh are the bits of RAM bytes
    /// 20h-2Fh; 80h-FFh are the bits of the SFRs whose address ends in 0h or 8h (page 1-9).
    ///
    /// Ports. Reading a port reads the PIN, except for the read-modify-write instructions, which
    /// read the LATCH when the destination is a port or a port bit (page 3-9): ANL, ORL, XRL, JBC,
    /// CPL, INC, DEC, DJNZ, MOV PX.Y,C, CLR PX.Y and SETB PX.Y. A pin is low when its latch is 0
    /// (the output pulls it down) or when the outside world pulls it down; that is the
    /// "quasi-bidirectional" port of page 3-7. Port 0 has no internal pull-ups, so a P0 pin whose
    /// latch is 1 floats; what it reads is whatever the board drives, which the board sets with
    /// <see cref="SetPortInput"/>.
    /// </remarks>
    public partial class Mcs51Cpu
    {
        // Per port, the pins whose level the board cannot give (SetPortPinsNotModeled); a
        // program read of one of them throws instead of returning a made-up level.
        private readonly byte[] _pinsNotModeled = new byte[4];
        private readonly string[] _pinsNotModeledWhy = { string.Empty, string.Empty, string.Empty, string.Empty };

        /// <summary>
        /// The pin levels of a port: latch AND outside level.
        /// </summary>
        /// <param name="port">
        /// Port number, 0 to 3.
        /// </param>
        /// <returns>
        /// The levels a read of the port would see.
        /// </returns>
        public byte GetPortPins(int port)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            switch (port)
            {
                case 0: return (byte)(s.P0 & s.P0Input);
                case 1: return (byte)(s.P1 & s.P1Input);
                case 2: return (byte)(s.P2 & s.P2Input);
                case 3: return (byte)(s.P3 & s.P3Input);
                default: throw new ArgumentOutOfRangeException(nameof(port), port, "The MCS-51 has ports 0 to 3.");
            }
        }

        /// <summary>
        /// The latch of a port: what the program last wrote.
        /// </summary>
        /// <param name="port">
        /// Port number, 0 to 3.
        /// </param>
        /// <returns>
        /// The latch value.
        /// </returns>
        public byte GetPortLatch(int port)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            switch (port)
            {
                case 0: return s.P0;
                case 1: return s.P1;
                case 2: return s.P2;
                case 3: return s.P3;
                default: throw new ArgumentOutOfRangeException(nameof(port), port, "The MCS-51 has ports 0 to 3.");
            }
        }

        /// <summary>
        /// Set the levels the outside world drives on a port. A 0 bit pulls that pin low; a 1 bit
        /// leaves it to the chip. INT0, INT1, T0, T1 and RXD are port 3 pins (P3.2, P3.3, P3.4,
        /// P3.5, P3.0); the chip samples them once every machine cycle (page 3-25).
        /// </summary>
        /// <param name="port">
        /// Port number, 0 to 3.
        /// </param>
        /// <param name="level">
        /// The levels, one bit per pin.
        /// </param>
        public void SetPortInput(int port, byte level)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            switch (port)
            {
                case 0: s.P0Input = level; break;
                case 1: s.P1Input = level; break;
                case 2: s.P2Input = level; break;
                case 3: s.P3Input = level; break;
                default: throw new ArgumentOutOfRangeException(nameof(port), port, "The MCS-51 has ports 0 to 3.");
            }
        }

        /// <summary>
        /// Name the pins of a port whose level the board does not model. A program read of such a
        /// pin (a plain port read, or a bit read of that pin) throws
        /// <see cref="Mcs51NotModeledException"/> instead of returning a level nobody can vouch for.
        /// Read-modify-write instructions read the latch, not the pins (page 3-9), so they are not
        /// affected.
        /// </summary>
        /// <param name="port">
        /// Port number, 0 to 3.
        /// </param>
        /// <param name="mask">
        /// One bit per pin; 1 marks the pin as not modeled. 0 clears every mark.
        /// </param>
        /// <param name="why">
        /// What the pin is on the board and why its level is unknown, in plain words; it goes into
        /// the exception's message.
        /// </param>
        public void SetPortPinsNotModeled(int port, byte mask, string why)
        {
            if (port < 0 || port > 3) throw new ArgumentOutOfRangeException(nameof(port), port, "The MCS-51 has ports 0 to 3.");
            _pinsNotModeled[port] = mask;
            _pinsNotModeledWhy[port] = why ?? string.Empty;
        }

        /// <summary>
        /// Read an internal RAM byte for the debugger or a test (no side effects).
        /// </summary>
        /// <param name="address">
        /// RAM address, 00h to FFh (80h-FFh exists only on the 8052 family).
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        public byte PeekInternalRam(int address) => _regs.State.Ram[address & 0xFF];

        /// <summary>
        /// Write an internal RAM byte for the debugger or a test.
        /// </summary>
        /// <param name="address">
        /// RAM address, 00h to FFh.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void PokeInternalRam(int address, byte value) => _regs.State.Ram[address & 0xFF] = value;

        /// <summary>
        /// Rn of the selected register bank, by reference.
        /// </summary>
        /// <param name="n">
        /// Register number, 0 to 7.
        /// </param>
        /// <returns>
        /// A reference to the RAM byte that is Rn now.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal ref byte R(int n)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            return ref s.Ram[(s.PSW & Mcs51Sfr.PswRS) + n];
        }

        /// <summary>
        /// Read a direct address as a source operand (ports read the pins).
        /// </summary>
        /// <param name="address">
        /// Direct address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadDirect(byte address)
        {
            if (address < 0x80) return _regs.State.Ram[address];
            return ReadSfr(address, false);
        }

        /// <summary>
        /// Read a direct address for a read-modify-write instruction (ports read the latch).
        /// </summary>
        /// <param name="address">
        /// Direct address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadDirectLatch(byte address)
        {
            if (address < 0x80) return _regs.State.Ram[address];
            return ReadSfr(address, true);
        }

        /// <summary>
        /// Write a direct address.
        /// </summary>
        /// <param name="address">
        /// Direct address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteDirect(byte address, byte value)
        {
            if (address < 0x80)
            {
                _regs.State.Ram[address] = value;
                return;
            }
            WriteSfr(address, value);
        }

        /// <summary>
        /// Read an indirect address (@R0, @R1, the stack).
        /// </summary>
        /// <param name="address">
        /// Indirect address.
        /// </param>
        /// <returns>
        /// The byte.
        /// </returns>
        /// <exception cref="Mcs51NotModeledException">
        /// On the 8051 family for addresses 80h-FFh, where there is no RAM.
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadIndirect(byte address)
        {
            if (address >= _internalRamSize) throw NoUpperRam(address);
            return _regs.State.Ram[address];
        }

        /// <summary>
        /// Write an indirect address (@R0, @R1, the stack).
        /// </summary>
        /// <param name="address">
        /// Indirect address.
        /// </param>
        /// <param name="value">
        /// The byte.
        /// </param>
        /// <exception cref="Mcs51NotModeledException">
        /// On the 8051 family for addresses 80h-FFh, where there is no RAM.
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteIndirect(byte address, byte value)
        {
            if (address >= _internalRamSize) throw NoUpperRam(address);
            _regs.State.Ram[address] = value;
        }

        /// <summary>
        /// Push a byte: SP is incremented first, then the byte is stored at the new SP (page 2-64).
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Push(byte value)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            s.SP++;
            WriteIndirect(s.SP, value);
        }

        /// <summary>
        /// Pop a byte: the byte at SP is read, then SP is decremented (page 2-64).
        /// </summary>
        /// <returns>
        /// The byte.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte Pop()
        {
            ref CpuStateMcs51 s = ref _regs.State;
            byte value = ReadIndirect(s.SP);
            s.SP--;
            return value;
        }

        /// <summary>
        /// Read a bit as a source operand (port bits read the pin).
        /// </summary>
        /// <param name="bit">
        /// Bit address.
        /// </param>
        /// <returns>
        /// The bit.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool ReadBit(byte bit)
        {
            int mask = 1 << (bit & 7);
            if (bit < 0x80) return (_regs.State.Ram[0x20 + (bit >> 3)] & mask) != 0;
            byte address = (byte)(bit & 0xF8);
            // P0, P1, P2 and P3 are at 80h, 90h, A0h and B0h: a bit read of a pin the board does
            // not model fails here, before the whole-port read below would fail on its neighbours.
            if ((address & 0xCF) == 0x80)
            {
                int port = (address >> 4) & 3;
                if ((_pinsNotModeled[port] & mask) != 0) throw PinNotModeled(port, (byte)mask);
                return (GetPortPins(port) & mask) != 0;
            }
            return (ReadSfr(address, false) & mask) != 0;
        }

        /// <summary>
        /// Read a bit for JBC, whose read is a read-modify-write (port bits read the latch).
        /// </summary>
        /// <param name="bit">
        /// Bit address.
        /// </param>
        /// <returns>
        /// The bit.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal bool ReadBitLatch(byte bit)
        {
            int mask = 1 << (bit & 7);
            if (bit < 0x80) return (_regs.State.Ram[0x20 + (bit >> 3)] & mask) != 0;
            return (ReadSfr((byte)(bit & 0xF8), true) & mask) != 0;
        }

        /// <summary>
        /// Write a bit. The byte that holds it is read (the latch, for a port), the bit changed,
        /// and the whole byte written back; "they read the port byte, all 8 bits, modify the
        /// addressed bit, then write the new byte back to the latch" (page 3-9).
        /// </summary>
        /// <param name="bit">
        /// Bit address.
        /// </param>
        /// <param name="value">
        /// The new bit.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteBit(byte bit, bool value)
        {
            int mask = 1 << (bit & 7);
            if (bit < 0x80)
            {
                ref byte b = ref _regs.State.Ram[0x20 + (bit >> 3)];
                b = value ? (byte)(b | mask) : (byte)(b & ~mask);
                return;
            }
            byte address = (byte)(bit & 0xF8);
            byte old = ReadSfr(address, true);
            WriteSfr(address, value ? (byte)(old | mask) : (byte)(old & ~mask));
        }

        /// <summary>
        /// Read a special function register.
        /// </summary>
        /// <param name="address">
        /// SFR address, 80h to FFh.
        /// </param>
        /// <param name="latch">
        /// True for a read-modify-write read: ports give their latch. False: ports give their pins.
        /// </param>
        /// <returns>
        /// The register's value.
        /// </returns>
        /// <exception cref="Mcs51NotModeledException">
        /// For timer 2's registers on the 8052 family, and for an address that holds no register:
        /// "Read accesses to these addresses will in general return random data" (page 3-5).
        /// </exception>
        internal byte ReadSfr(byte address, bool latch)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            switch (address)
            {
                case Mcs51Sfr.P0: return latch ? s.P0 : ReadPortPins(0);
                case Mcs51Sfr.SP: return s.SP;
                case Mcs51Sfr.DPL: return s.DPL;
                case Mcs51Sfr.DPH: return s.DPH;
                case Mcs51Sfr.PCON: return s.PCON;
                case Mcs51Sfr.TCON: return s.TCON;
                case Mcs51Sfr.TMOD: return s.TMOD;
                case Mcs51Sfr.TL0: return s.TL0;
                case Mcs51Sfr.TL1: return s.TL1;
                case Mcs51Sfr.TH0: return s.TH0;
                case Mcs51Sfr.TH1: return s.TH1;
                case Mcs51Sfr.P1: return latch ? s.P1 : ReadPortPins(1);
                case Mcs51Sfr.SCON: return s.SCON;
                case Mcs51Sfr.SBUF: return s.SbufReceive;
                case Mcs51Sfr.P2: return latch ? s.P2 : ReadPortPins(2);
                case Mcs51Sfr.IE: return s.IE;
                case Mcs51Sfr.P3: return latch ? s.P3 : ReadPortPins(3);
                case Mcs51Sfr.IP: return s.IP;
                case Mcs51Sfr.PSW: return (byte)(s.PSW | (BitOperations.PopCount(s.ACC) & 1));
                case Mcs51Sfr.ACC: return s.ACC;
                case Mcs51Sfr.B: return s.B;
                case Mcs51Sfr.T2CON:
                case Mcs51Sfr.RCAP2L:
                case Mcs51Sfr.RCAP2H:
                case Mcs51Sfr.TL2:
                case Mcs51Sfr.TH2:
                    if (_profile.HasTimer2) throw NotModeled("timer 2 (SFR " + address.ToString("X2") + "h read)");
                    throw NoSfr(address, "read");
                default:
                    throw NoSfr(address, "read");
            }
        }

        /// <summary>
        /// Write a special function register.
        /// </summary>
        /// <param name="address">
        /// SFR address, 80h to FFh.
        /// </param>
        /// <param name="value">
        /// The new value.
        /// </param>
        /// <exception cref="Mcs51NotModeledException">
        /// For timer 2's registers on the 8052 family.
        /// </exception>
        internal void WriteSfr(byte address, byte value)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            switch (address)
            {
                case Mcs51Sfr.P0: WritePortLatch(0, value); break;
                case Mcs51Sfr.SP: s.SP = value; break;
                case Mcs51Sfr.DPL: s.DPL = value; break;
                case Mcs51Sfr.DPH: s.DPH = value; break;
                case Mcs51Sfr.PCON: WritePcon(value); break;
                case Mcs51Sfr.TCON: s.TCON = value; break;
                case Mcs51Sfr.TMOD: s.TMOD = value; break;
                case Mcs51Sfr.TL0: s.TL0 = value; break;
                case Mcs51Sfr.TL1: s.TL1 = value; break;
                case Mcs51Sfr.TH0: s.TH0 = value; break;
                case Mcs51Sfr.TH1: s.TH1 = value; break;
                case Mcs51Sfr.P1: WritePortLatch(1, value); break;
                case Mcs51Sfr.SCON: s.SCON = value; break;
                case Mcs51Sfr.SBUF: StartTransmit(value); break;
                case Mcs51Sfr.P2: WritePortLatch(2, value); break;
                case Mcs51Sfr.IE:
                    s.IE = value;
                    s.InterruptBlockedByInstruction = true;
                    break;
                case Mcs51Sfr.P3: WritePortLatch(3, value); break;
                case Mcs51Sfr.IP:
                    s.IP = value;
                    s.InterruptBlockedByInstruction = true;
                    break;
                case Mcs51Sfr.PSW: s.PSW = (byte)(value & ~Mcs51Sfr.PswP); break;
                case Mcs51Sfr.ACC: s.ACC = value; break;
                case Mcs51Sfr.B: s.B = value; break;
                case Mcs51Sfr.T2CON:
                case Mcs51Sfr.RCAP2L:
                case Mcs51Sfr.RCAP2H:
                case Mcs51Sfr.TL2:
                case Mcs51Sfr.TH2:
                    if (_profile.HasTimer2) throw NotModeled("timer 2 (SFR " + address.ToString("X2") + "h write)");
                    // On the 8051 these addresses hold nothing: "write accesses will have no
                    // effect" (page 3-5).
                    break;
                default:
                    // An address that holds no register: "write accesses will have no effect" (page 3-5).
                    break;
            }
        }

        /// <summary>
        /// Write a port latch and tell the board when the value changed.
        /// </summary>
        /// <param name="port">
        /// Port number, 0 to 3.
        /// </param>
        /// <param name="value">
        /// The new latch value.
        /// </param>
        internal void WritePortLatch(int port, byte value)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            byte old;
            switch (port)
            {
                case 0: old = s.P0; s.P0 = value; break;
                case 1: old = s.P1; s.P1 = value; break;
                case 2: old = s.P2; s.P2 = value; break;
                default: old = s.P3; s.P3 = value; break;
            }
            if (old == value) return;
            Mcs51PortLatchChangedHandler? handler = PortLatchChanged;
            if (handler != null) handler(port, value);
        }

        /// <summary>
        /// Write PCON. On the CHMOS parts setting IDL enters Idle and setting PD enters Power
        /// Down, PD winning when both are set; the writing instruction is the last one executed
        /// (page 3-28). On the HMOS parts PCON holds only SMOD.
        /// </summary>
        /// <param name="value">
        /// The new value.
        /// </param>
        private void WritePcon(byte value)
        {
            ref CpuStateMcs51 s = ref _regs.State;
            if (!_profile.HasPowerModes)
            {
                // "In the HMOS devices the PCON register only contains SMOD" (page 3-28).
                s.PCON = (byte)(value & Mcs51Sfr.PconSMOD);
                return;
            }
            s.PCON = value;
            if ((value & Mcs51Sfr.PconPD) != 0) s.stopMode = StopMode.HALT;
            else if ((value & Mcs51Sfr.PconIDL) != 0) s.stopMode = StopMode.WAIT;
        }

        /// <summary>
        /// A program read of a port's pins: latch AND outside level, refused when a pin is not
        /// modeled by the board (<see cref="SetPortPinsNotModeled"/>).
        /// </summary>
        /// <param name="port">
        /// Port number, 0 to 3.
        /// </param>
        /// <returns>
        /// The pin levels.
        /// </returns>
        /// <exception cref="Mcs51NotModeledException">
        /// When the board marked a pin of the port as not modeled.
        /// </exception>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ReadPortPins(int port)
        {
            byte unknown = _pinsNotModeled[port];
            if (unknown != 0) throw PinNotModeled(port, unknown);
            return GetPortPins(port);
        }

        /// <summary>
        /// The exception for a program read of a pin the board does not model.
        /// </summary>
        /// <param name="port">
        /// Port number, 0 to 3.
        /// </param>
        /// <param name="mask">
        /// The pins read that are not modeled.
        /// </param>
        /// <returns>
        /// The exception, for the caller to throw.
        /// </returns>
        private Mcs51NotModeledException PinNotModeled(int port, byte mask)
        {
            return NotModeled("a read of port " + port + " pins " + mask.ToString("X2") + "h, whose level the board does not model: "
                + _pinsNotModeledWhy[port]);
        }

        /// <summary>
        /// The exception for an indirect access above the 8051's 128 bytes of RAM.
        /// </summary>
        /// <param name="address">
        /// The indirect address.
        /// </param>
        /// <returns>
        /// The exception, for the caller to throw.
        /// </returns>
        private Mcs51NotModeledException NoUpperRam(byte address)
        {
            return NotModeled("indirect access to " + address.ToString("X2") + "h: the " + _profile.Variant
                + " has no RAM above 7Fh (\"The Upper 128 bytes of RAM are not implemented in the 8051\", page 1-9)");
        }

        /// <summary>
        /// The exception for a read of an SFR address that holds no register.
        /// </summary>
        /// <param name="address">
        /// The SFR address.
        /// </param>
        /// <param name="access">
        /// "read".
        /// </param>
        /// <returns>
        /// The exception, for the caller to throw.
        /// </returns>
        private Mcs51NotModeledException NoSfr(byte address, string access)
        {
            return NotModeled("SFR " + access + " at " + address.ToString("X2") + "h, which holds no register on the "
                + _profile.Variant + " (\"Read accesses to these addresses will in general return random data\", page 3-5)");
        }
    }
}
