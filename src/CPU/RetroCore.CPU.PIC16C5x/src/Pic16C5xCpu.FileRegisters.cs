//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.PIC16C5x
{
    // The file registers: the ones with a function, the ports and the RAM.
    public partial class Pic16C5xCpu
    {
        private const int Indirect = 0x00;
        private const int TimerFile = 0x01;
        private const int ProgramCounterFile = 0x02;
        private const int StatusFile = 0x03;
        private const int FileSelectFile = 0x04;
        private const int PortAFile = 0x05;
        private const byte StatusOnesNmos = 0xF8;
        private const StatusBits ArithmeticFlags = StatusBits.Z | StatusBits.DC | StatusBits.C;
        private const StatusBits ResetFlags = StatusBits.TO | StatusBits.PD;

        /// <summary>
        /// Finds the register an instruction means.
        /// </summary>
        /// <remarks>
        /// File 0 means the register FSR points to. Addresses 10h to 1Fh are in the bank that FSR bits 5 and 6
        /// choose, also when the instruction names them directly; the addresses below are the same in every
        /// bank (DS30453D, Figures 6-5 and 6-10, pages 27 and 33).
        /// </remarks>
        /// <param name="file">
        /// The five address bits of the instruction.
        /// </param>
        /// <returns>
        /// The address with the bank. 0 when FSR points to file 0 itself.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal int FindFile(int file)
        {
            int fsr = _regs.State.FSR;
            if (file == Indirect) file = fsr & 0x1F;
            return file < 0x10 ? file : file | (fsr & _profile.BankMask);
        }

        /// <summary>
        /// Reads a register.
        /// </summary>
        /// <param name="address">
        /// Its address from <see cref="FindFile"/>.
        /// </param>
        /// <returns>
        /// Its value.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte ReadFile(int address)
        {
            return address >= _profile.RamStart ? _ram[address] : ReadFunctionRegister(address);
        }

        /// <summary>
        /// Writes a register.
        /// </summary>
        /// <param name="address">
        /// Its address from <see cref="FindFile"/>.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteFile(int address, byte value)
        {
            if (address >= _profile.RamStart) _ram[address] = value;
            else WriteFunctionRegister(address, value);
        }

        /// <summary>
        /// Writes the result of an instruction that sets flags.
        /// </summary>
        /// <remarks>
        /// When the register is STATUS, "the write to these three bits is disabled": Z, DC and C get what the
        /// instruction makes of them, all three, also when it sets only one (DS30453D, 6.3, page 29: CLRF STATUS
        /// leaves 000u u1uu). The NMOS manuals say only that such instructions must not be used on STATUS.
        /// </remarks>
        /// <param name="address">
        /// The address from <see cref="FindFile"/>.
        /// </param>
        /// <param name="value">
        /// The result.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void WriteFileOfFlagInstruction(int address, byte value)
        {
            if (address == StatusFile)
            {
                value = (byte)((value & (byte)~ArithmeticFlags) | (byte)(_regs.State.STATUS & ArithmeticFlags));
            }
            WriteFile(address, value);
        }

        /// <summary>
        /// Loads the direction register of a port.
        /// </summary>
        /// <param name="port">
        /// A port the device has.
        /// </param>
        /// <param name="direction">
        /// The direction, a 1 for an input.
        /// </param>
        internal void SetTris(Pic16C5xPort port, byte direction)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            switch (port)
            {
                case Pic16C5xPort.PortA:
                    // Port A has four pins. What is not there cannot be an output.
                    direction |= 0xF0;
                    s.TrisA = direction;
                    break;
                case Pic16C5xPort.PortB: s.TrisB = direction; break;
                default: s.TrisC = direction; break;
            }
            OnTrisChange?.Invoke(port, direction);
        }

        // A reset sets every direction register (DS30453D, 7.4, page 35).
        private void TellAllPinsAreInputs()
        {
            if (_profile.IsNmos || OnTrisChange == null) return;
            for (int i = 0; i < _profile.PortCount; i++) OnTrisChange.Invoke((Pic16C5xPort)i, 0xFF);
        }

        private byte ReadFunctionRegister(int address)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            switch (address)
            {
                // "Reading INDF itself indirectly (FSR = 0) will produce 00h" (DS30453D, 6.7, page 33).
                case Indirect: return 0;
                case TimerFile: return s.TMR0;
                // The address of the next instruction; bit 8 and above cannot be read.
                case ProgramCounterFile: return (byte)s.PC;
                case StatusFile: return _profile.IsNmos ? (byte)((byte)s.STATUS | StatusOnesNmos) : (byte)s.STATUS;
                case FileSelectFile: return (byte)(s.FSR | _profile.FsrOnes);
                default: return ReadPort((Pic16C5xPort)(address - PortAFile));
            }
        }

        private void WriteFunctionRegister(int address, byte value)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            switch (address)
            {
                // "Writing to the INDF Register indirectly results in a no-operation" (DS30453D, page 33).
                case Indirect: break;
                case TimerFile: WriteTimer(ref s, value); break;
                case ProgramCounterFile:
                    // Bit 8 becomes 0 and the page comes from STATUS, as with CALL (DS30453D, 6.5, page 31).
                    JumpInPage(value);
                    break;
                case StatusFile:
                    // TO and PD cannot be written (DS30453D, 6.3, page 29).
                    s.STATUS = _profile.IsNmos
                        ? (StatusBits)(value | StatusOnesNmos)
                        : ((StatusBits)value & ~ResetFlags) | (s.STATUS & ResetFlags);
                    break;
                case FileSelectFile: s.FSR = (byte)(value | _profile.FsrOnes); break;
                default: WritePort((Pic16C5xPort)(address - PortAFile), value); break;
            }
        }

        /// <summary>
        /// Jumps to an address in the page that STATUS bits 5 and 6 choose.
        /// </summary>
        /// <param name="address">
        /// The low 9 bits of the address.
        /// </param>
        internal void JumpInPage(int address)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            int page = (int)(s.STATUS & (StatusBits.PA0 | StatusBits.PA1)) << 4;
            s.PC = (ushort)((page | address) & _profile.ProgramMask);
            TakeSecondCycle();
        }

        /// <summary>
        /// Gives the levels on the pins of a port.
        /// </summary>
        /// <remarks>
        /// CMOS parts: an output pin gives what the CPU drives, an input pin what the outside does (DS30453D,
        /// 7.4, page 35). The note there, that a pin driven high but held low from outside reads low, needs two
        /// drivers against each other and is not modelled.
        ///
        /// NMOS parts: a latch with a 1 only pulls the pin up weakly, so the outside can pull it down; a latch
        /// with a 0 holds it low (1983 data manual, page 28; DS33013A, page 4-42). That is the AND of both.
        /// </remarks>
        private byte ReadPort(Pic16C5xPort port)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            byte latch;
            byte inputs;
            byte pins = 0xFF;
            switch (port)
            {
                case Pic16C5xPort.PortA: latch = s.LatchA; inputs = s.TrisA; pins = _profile.PortAReadMask; break;
                case Pic16C5xPort.PortB: latch = s.LatchB; inputs = s.TrisB; break;
                case Pic16C5xPort.PortC: latch = s.LatchC; inputs = s.TrisC; break;
                default: latch = s.LatchD; inputs = 0xFF; break;
            }

            // Port B of the PIC1655A "cannot be read internally" (1983 data manual, page 34). What a read gives
            // is not documented; the latch is a guess that leaves the other outputs alone.
            bool outputOnly = _profile.HasOneWayPorts && port == Pic16C5xPort.PortB;
            PortReadHandler? outside = OnPortRead;
            if (outside == null || outputOnly) return (byte)(latch & pins);

            byte levels = outside(port);
            int read = _profile.IsNmos ? levels & latch : (levels & inputs) | (latch & ~inputs);
            return (byte)(read & pins);
        }

        private void WritePort(Pic16C5xPort port, byte value)
        {
            ref CpuStatePic16C5x s = ref _regs.State;
            byte inputs = 0;
            switch (port)
            {
                case Pic16C5xPort.PortA:
                    // Port A of the PIC1655A has no outputs; what a write does is not defined (1983 data manual,
                    // page 79). Its latch stays at the ones of the reset, so a read gives the pins.
                    if (_profile.HasOneWayPorts) return;
                    s.LatchA = value;
                    inputs = s.TrisA;
                    break;
                case Pic16C5xPort.PortB: s.LatchB = value; inputs = s.TrisB; break;
                case Pic16C5xPort.PortC: s.LatchC = value; inputs = s.TrisC; break;
                default: s.LatchD = value; break;
            }
            if (_profile.IsNmos) inputs = 0;
            OnPortWrite?.Invoke(port, (byte)(value & ~inputs), inputs);
        }
    }
}
