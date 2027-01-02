//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Amd
{
    /// <summary>
    /// AMD Am79C30A Digital Subscriber Controller (DSC): an ISDN S-interface transceiver,
    /// D-channel controller and audio processor behind an 8-bit microprocessor interface.
    /// </summary>
    /// <remarks>
    /// <para><b>Sources</b></para>
    /// AMD ISDN Data Book (1989), "Am79C30A/32A Data Sheet":
    ///  - page 1-9: the Initialization Register (INIT) and its defaults, and reset.
    ///  - pages 1-10 and 1-11: the Interrupt Register (IR) and the INT pin.
    ///  - page 1-13: the eight directly accessed registers and how A2..A0 select them.
    ///  - pages 1-15 to 1-18: the Command Register (CR), its DCF / OCF fields, every
    ///    indirect register and the order of the bytes each command moves through DR.
    /// <para><b>What is modelled</b></para>
    /// The microprocessor interface: the command register, the data register stepping
    /// through each command's bytes, every read/write indirect register, INIT, and the
    /// interrupt register with the INT pin.
    /// <para><b>What fails loudly</b></para>
    /// Each of these throws <see cref="InvalidOperationException"/> naming what is missing:
    ///  - reading an indirect register that has not been written since reset, except INIT.
    ///    Each register's reset value is given in its block's section of the data sheet, and
    ///    is added here when that section is read.
    ///  - the status registers (LSR, MFSB, DRCR, ASR, DSR1, DER, DSR2) and the D, Bb and Bc
    ///    channel buffers: the LIU, DLC and MUX are not modelled.
    ///  - reading the interrupt register outside idle mode: the interrupt sources are the
    ///    LIU, DLC, MUX and MAP blocks, which are not modelled.
    ///  - a command code the data sheet does not define, a data byte in the wrong direction
    ///    for the command, or more data bytes than the command moves.
    /// <para><b>Addresses</b></para>
    /// The chip decodes A2..A0 only; <see cref="StartAddress"/> is where the machine puts it.
    /// </remarks>
    // NOTE on chip browser metadata (retrocore-chip-cli-decoration):
    // Almost all of this chip (INIT, the LIU, MUX, MAP
    // and DLC registers, 81 bytes in all) sits behind the command register: a byte
    // written to CR picks the register, and each DR access steps to the next byte of
    // that command. The flat map names CR/IR and DR, and the indirect map the registers
    // behind them. The other six bus addresses are in no map: they are status
    // registers and channel buffers that are not modelled (a CPU read throws). A raw
    // `chip.read Am79C30A <offset>` peeks IR (offset 0) or the next DR byte (offset 1)
    // without clearing or stepping anything.
    [Chip(0,
        Name = "Am79C30A",
        Description = "Digital Subscriber Controller -- ISDN S interface, D-channel controller and audio processor; INIT, MAP and the CR/DR command interface modelled",
        Manufacturer = "AMD",
        PartNumber = "Am79C30A")]
    [ChipRegisterMap(typeof(Am79C30ABusRegister))]
    [ChipIndirectRegisterMap(typeof(Am79C30ARegister), RegionName = "Internal registers")]
    public sealed class Am79C30A : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        /// <summary>
        /// Reset value of INIT: idle mode, INT pin enabled, MCLK divide by 2, no aborts (page 1-9).
        /// </summary>
        public const byte InitResetValue = 0x00;

        /// <summary>
        /// INIT bit 2: 1 disables the INT pin (page 1-9).
        /// </summary>
        public const byte InitDisableInt = 0x04;

        /// <summary>
        /// INIT bits 1..0: power mode, 00 = idle (page 1-9).
        /// </summary>
        public const byte InitPowerModeMask = 0x03;

        private readonly uint _startAddress;
        private readonly byte[] _registers = new byte[RegisterCount];
        private readonly bool[] _written = new bool[RegisterCount];
        private ushort _memoryType;

        // The command loaded in CR and how far DR has stepped through its bytes.
        private Command? _command;
        private int _commandIndex;
        private byte _interruptRegister;
        private bool _interrupt;

        // ── Indirect register slots ─────────────────────────────────────

        private const int RegInit = 0;
        private const int RegLsr = 1;
        private const int RegLpr = 2;
        private const int RegLmr1 = 3;
        private const int RegLmr2 = 4;
        private const int RegMf = 5;
        private const int RegMfsb = 6;
        private const int RegMfqb = 7;
        private const int RegMcr1 = 8;      // MCR1..MCR4 = 8..11
        private const int RegX = 12;        // X filter, 16 bytes: h0 LSB, h0 MSB .. h7 MSB
        private const int RegR = 28;        // R filter, 16 bytes, same order
        private const int RegGx = 44;       // GX, LSB then MSB
        private const int RegGr = 46;
        private const int RegGer = 48;
        private const int RegStg = 50;
        private const int RegFtgr = 52;     // FTGR1, FTGR2
        private const int RegAtgr = 54;     // ATGR1, ATGR2
        private const int RegMmr1 = 56;
        private const int RegMmr2 = 57;
        private const int RegFrar = 58;     // FRAR1..3 = 58..60, FRAR4 = 61
        private const int RegSrar = 62;     // SRAR1..3 = 62..64, SRAR4 = 65
        private const int RegTar = 66;      // LSB, MSB
        private const int RegDrlr = 68;     // LSB, MSB
        private const int RegDtcr = 70;     // LSB, MSB
        private const int RegDmr1 = 72;     // DMR1..DMR4 = 72..75
        private const int RegDrcr = 76;     // LSB, MSB
        private const int RegRngr1 = 78;
        private const int RegRngr2 = 79;
        private const int RegAsr = 80;
        private const int RegisterCount = 81;

        /// <summary>
        /// Names of the register slots, for the messages of the loud failures.
        /// </summary>
        private static readonly string[] s_registerNames = BuildRegisterNames();

        /// <summary>
        /// The commands of the data sheet's "Microprocessor Access Guide for Indirect
        /// Registers" (page 1-18), indexed by the CR byte. A null entry is a code the data
        /// sheet does not define.
        /// </summary>
        private static readonly Command?[] s_commands = BuildCommands();

        /// <summary>
        /// Called when the INT output changes.
        /// </summary>
        /// <param name="asserted">
        /// <c>true</c> while INT is driven active (low on the pin).
        /// </param>
        public delegate void InterruptChangedHandler(bool asserted);

        /// <summary>
        /// Raised when the INT output changes.
        /// </summary>
        public event InterruptChangedHandler? OnInterruptChanged;

        /// <summary>
        /// Creates the chip with its eight registers at <paramref name="baseAddress"/>.
        /// </summary>
        /// <param name="baseAddress">
        /// Address of register 0 (CR / IR).
        /// </param>
        public Am79C30A(uint baseAddress)
        {
            Name = "AMD Am79C30A DSC";
            _startAddress = baseAddress;
            Reset();
        }

        /// <summary>
        /// <c>true</c> while the INT output is active.
        /// </summary>
        public bool InterruptAsserted => _interrupt;

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress + 7;

        /// <inheritdoc/>
        public uint Size => 8;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <summary>
        /// The INIT register.
        /// </summary>
        public byte Init => _registers[RegInit];

        /// <summary>
        /// Hardware reset: INIT returns to its default, the interrupt register clears and the
        /// chip enters idle mode (page 1-9); a command in progress ends.
        /// </summary>
        public override void Reset()
        {
            Array.Clear(_registers);
            Array.Clear(_written);
            _registers[RegInit] = InitResetValue;
            _written[RegInit] = true;
            _command = null;
            _commandIndex = 0;
            _interruptRegister = 0;
            UpdateInterrupt();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _startAddress <= 7u;

        /// <summary>
        /// Byte read of register A2..A0 (page 1-13).
        /// </summary>
        /// <param name="address">
        /// Bus address inside the chip's eight bytes.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        public byte ReadByte(uint address) => ReadImpl(address, peek: false);

        /// <summary>
        /// Debugger read: the register without the side effects of a real read.
        /// </summary>
        /// <param name="address">
        /// Bus address inside the chip's eight bytes.
        /// </param>
        /// <returns>
        /// IR without clearing it, or the next DR byte without stepping; 0 where a real
        /// read would fail.
        /// </returns>
        public override byte PeekByte(uint address) => ReadImpl(address, peek: true);

        /// <summary>
        /// Reads a register behind the command register, without a command and without stepping anything.
        /// </summary>
        /// <remarks>
        /// The number is the place of the byte in the chip's list, as in <see cref="Am79C30ARegister"/>.
        /// </remarks>
        /// <param name="channel">
        /// Always 0.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The byte the register holds.
        /// </returns>
        /// <exception cref="NotSupportedException">
        /// A status register that is not modelled, or a register whose value after a reset is not known.
        /// </exception>
        public byte PeekIndirectRegister(int channel, int registerIndex)
        {
            if ((uint)registerIndex >= RegisterCount) return 0;
            if (IsStatusRegister(registerIndex))
            {
                throw new NotSupportedException($"{s_registerNames[registerIndex]} is a status register of a block that is not modelled");
            }
            if (!_written[registerIndex])
            {
                throw new NotSupportedException($"{s_registerNames[registerIndex]} has not been written since reset, and its reset value is not modelled");
            }
            return _registers[registerIndex];
        }

        /// <summary>
        /// Reads a register of two bytes; the byte at <paramref name="registerIndex"/> is the low one.
        /// </summary>
        /// <param name="channel">
        /// Always 0.
        /// </param>
        /// <param name="registerIndex">
        /// The register number.
        /// </param>
        /// <returns>
        /// The 16-bit value.
        /// </returns>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
            => (ushort)(PeekIndirectRegister(channel, registerIndex) | (PeekIndirectRegister(channel, registerIndex + 1) << 8));

        /// <summary>
        /// One read path for <see cref="ReadByte"/> and <see cref="PeekByte"/>. A peek skips
        /// every side effect (the IR clear, the DR step) and reads 0 where a CPU read throws.
        /// </summary>
        /// <param name="address">
        /// Bus address inside the chip's eight bytes.
        /// </param>
        /// <param name="peek">
        /// <c>true</c> for a debugger read that must change nothing and must not throw.
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        private byte ReadImpl(uint address, bool peek)
        {
            int reg = (int)((address - _startAddress) & 7);
            switch (reg)
            {
                case 0:
                    return ReadInterruptRegister(peek);
                case 1:
                    return ReadData(peek);
                default:
                    if (peek) return 0;
                    throw NotModelled(DirectReadName(reg));
            }
        }

        /// <summary>
        /// Byte write of register A2..A0 (page 1-13).
        /// </summary>
        /// <param name="address">
        /// Bus address inside the chip's eight bytes.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
            int reg = (int)((address - _startAddress) & 7);
            switch (reg)
            {
                case 0:
                    WriteCommand(value);
                    return;
                case 1:
                    WriteData(value);
                    return;
                default:
                    throw NotModelled(DirectWriteName(reg));
            }
        }

        /// <summary>
        /// Load CR. Any command in progress ends (page 1-15).
        /// </summary>
        /// <param name="value">
        /// The command byte: DCF in bits 7..5, OCF in bits 4..0.
        /// </param>
        private void WriteCommand(byte value)
        {
            Command? command = s_commands[value];
            if (command == null)
            {
                throw new InvalidOperationException(
                    $"Am79C30A: command 0x{value:X2} is not defined by the data sheet (page 1-18)");
            }
            _command = command;
            _commandIndex = 0;
        }

        /// <summary>
        /// Write the next data byte of the command in CR.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        private void WriteData(byte value)
        {
            int slot = NextSlot(isWrite: true);
            _registers[slot] = value;
            _written[slot] = true;
            _commandIndex++;
            if (slot == RegInit) UpdateInterrupt();
        }

        /// <summary>
        /// Read the next data byte of the command in CR.
        /// </summary>
        /// <param name="peek">
        /// <c>true</c> for a debugger read: the byte is returned without stepping, and 0 is
        /// returned where a CPU read would throw (no command, past its last byte, or a
        /// register not written since reset).
        /// </param>
        /// <returns>
        /// The register value.
        /// </returns>
        private byte ReadData(bool peek)
        {
            if (peek)
            {
                if (_command == null || _commandIndex >= _command.Slots.Length) return 0;
                int peekSlot = _command.Slots[_commandIndex];
                return _written[peekSlot] ? _registers[peekSlot] : (byte)0;
            }

            int slot = NextSlot(isWrite: false);
            if (IsStatusRegister(slot))
            {
                throw NotModelled(s_registerNames[slot] + " (a status register of a block that is not modelled)");
            }
            if (!_written[slot])
            {
                throw new InvalidOperationException(
                    $"Am79C30A: {s_registerNames[slot]} read before it was written since reset: its reset value is not modelled yet");
            }
            _commandIndex++;
            return _registers[slot];
        }

        /// <summary>
        /// The register the next DR byte of the current command goes to or comes from.
        /// </summary>
        /// <param name="isWrite">
        /// <c>true</c> for a DR write.
        /// </param>
        /// <returns>
        /// The register slot.
        /// </returns>
        private int NextSlot(bool isWrite)
        {
            if (_command == null)
            {
                throw new InvalidOperationException("Am79C30A: DR accessed before any command was loaded into CR");
            }
            if (_commandIndex >= _command.Slots.Length)
            {
                throw new InvalidOperationException(
                    $"Am79C30A: DR {(isWrite ? "write" : "read")} after the {_command.Slots.Length} bytes of command 0x{_command.Code:X2} ({_command.Name}): not defined by the data sheet");
            }
            if (isWrite ? !_command.CanWrite : !_command.CanRead)
            {
                throw new InvalidOperationException(
                    $"Am79C30A: DR {(isWrite ? "write" : "read")} for command 0x{_command.Code:X2} ({_command.Name}), which the data sheet defines only as a {(isWrite ? "read" : "write")}");
            }
            return _command.Slots[_commandIndex];
        }

        /// <summary>
        /// Read IR: returns the pending causes, clears them and releases INT (page 1-10).
        /// </summary>
        /// <param name="peek">
        /// <c>true</c> for a debugger read: IR as stored, nothing cleared, and no failure in
        /// active mode.
        /// </param>
        /// <returns>
        /// The interrupt register.
        /// </returns>
        private byte ReadInterruptRegister(bool peek)
        {
            if (peek) return _interruptRegister;

            // In idle mode the MAP, MUX and DLC are disabled (page 1-10). The LIU stays
            // active; with no S interface and no hookswitch modelled it has nothing to report.
            if ((_registers[RegInit] & InitPowerModeMask) != 0)
            {
                throw NotModelled("IR in active mode (its sources, the LIU, DLC, MUX and MAP)");
            }
            byte value = _interruptRegister;
            _interruptRegister = 0;
            UpdateInterrupt();
            return value;
        }

        /// <summary>
        /// Drive INT from IR and the INIT disable bit (page 1-11).
        /// </summary>
        private void UpdateInterrupt()
        {
            bool asserted = _interruptRegister != 0 && (_registers[RegInit] & InitDisableInt) == 0;
            if (asserted == _interrupt) return;
            _interrupt = asserted;
            OnInterruptChanged?.Invoke(asserted);
        }

        /// <summary>
        /// Registers whose value comes from a block that is not modelled.
        /// </summary>
        /// <param name="slot">
        /// The register slot.
        /// </param>
        /// <returns>
        /// Whether reading it must fail.
        /// </returns>
        private static bool IsStatusRegister(int slot)
        {
            return slot == RegLsr || slot == RegMfsb || slot == RegDrcr || slot == RegDrcr + 1 || slot == RegAsr;
        }

        /// <summary>
        /// The exception for a part of the chip that is not modelled.
        /// </summary>
        /// <param name="what">
        /// What was accessed.
        /// </param>
        /// <returns>
        /// The exception to throw.
        /// </returns>
        private static InvalidOperationException NotModelled(string what)
        {
            return new InvalidOperationException($"Am79C30A: {what} is not modelled");
        }

        /// <summary>
        /// Name of a directly accessed register on a read (page 1-13).
        /// </summary>
        /// <param name="reg">
        /// A2..A0.
        /// </param>
        /// <returns>
        /// The register's name.
        /// </returns>
        private static string DirectReadName(int reg)
        {
            switch (reg)
            {
                case 2: return "DSR1 (D-channel status register 1)";
                case 3: return "DER (D-channel error register)";
                case 4: return "DCRB (D-channel receive buffer)";
                case 5: return "BBRB (Bb channel receive buffer)";
                case 6: return "BCRB (Bc channel receive buffer)";
                default: return "DSR2 (D-channel status register 2)";
            }
        }

        /// <summary>
        /// Name of a directly accessed register on a write (page 1-13).
        /// </summary>
        /// <param name="reg">
        /// A2..A0.
        /// </param>
        /// <returns>
        /// The register's name, or what the data sheet says about the address.
        /// </returns>
        private static string DirectWriteName(int reg)
        {
            switch (reg)
            {
                case 4: return "DCTB (D-channel transmit buffer)";
                case 5: return "BBTB (Bb channel transmit buffer)";
                case 6: return "BCTB (Bc channel transmit buffer)";
                default: return $"a write to register {reg}, which the data sheet lists only for reading,";
            }
        }

        /// <summary>
        /// Slot names for the failure messages.
        /// </summary>
        /// <returns>
        /// One name per slot.
        /// </returns>
        private static string[] BuildRegisterNames()
        {
            string[] n = new string[RegisterCount];
            n[RegInit] = "INIT";
            n[RegLsr] = "LSR";
            n[RegLpr] = "LPR";
            n[RegLmr1] = "LMR1";
            n[RegLmr2] = "LMR2";
            n[RegMf] = "MF";
            n[RegMfsb] = "MFSB";
            n[RegMfqb] = "MFQB";
            for (int i = 0; i < 4; i++) n[RegMcr1 + i] = "MCR" + (i + 1);
            for (int i = 0; i < 16; i++)
            {
                n[RegX + i] = $"X coefficient h{i / 2} {((i & 1) == 0 ? "LSB" : "MSB")}";
                n[RegR + i] = $"R coefficient h{i / 2} {((i & 1) == 0 ? "LSB" : "MSB")}";
            }
            n[RegGx] = "GX LSB";
            n[RegGx + 1] = "GX MSB";
            n[RegGr] = "GR LSB";
            n[RegGr + 1] = "GR MSB";
            n[RegGer] = "GER LSB";
            n[RegGer + 1] = "GER MSB";
            n[RegStg] = "STG LSB";
            n[RegStg + 1] = "STG MSB";
            n[RegFtgr] = "FTGR1";
            n[RegFtgr + 1] = "FTGR2";
            n[RegAtgr] = "ATGR1";
            n[RegAtgr + 1] = "ATGR2";
            n[RegMmr1] = "MMR1";
            n[RegMmr2] = "MMR2";
            for (int i = 0; i < 4; i++)
            {
                n[RegFrar + i] = "FRAR" + (i + 1);
                n[RegSrar + i] = "SRAR" + (i + 1);
                n[RegDmr1 + i] = "DMR" + (i + 1);
            }
            n[RegTar] = "TAR LSB";
            n[RegTar + 1] = "TAR MSB";
            n[RegDrlr] = "DRLR LSB";
            n[RegDrlr + 1] = "DRLR MSB";
            n[RegDtcr] = "DTCR LSB";
            n[RegDtcr + 1] = "DTCR MSB";
            n[RegDrcr] = "DRCR LSB";
            n[RegDrcr + 1] = "DRCR MSB";
            n[RegRngr1] = "RNGR1";
            n[RegRngr2] = "RNGR2";
            n[RegAsr] = "ASR";
            return n;
        }

        /// <summary>
        /// The command table of page 1-18 ("Microprocessor Access Guide for Indirect
        /// Registers"), with the read / write direction of pages 1-15 to 1-17.
        /// </summary>
        /// <returns>
        /// 256 entries indexed by the CR byte; null where the data sheet defines no command.
        /// </returns>
        private static Command?[] BuildCommands()
        {
            Command?[] t = new Command?[256];

            // INIT (DCF 001)
            Add(t, 0x21, "R/W INIT", true, true, RegInit);

            // LIU (DCF 101)
            Add(t, 0xA1, "Read LSR", true, false, RegLsr);
            Add(t, 0xA2, "R/W LPR", true, true, RegLpr);
            Add(t, 0xA3, "R/W LMR1", true, true, RegLmr1);
            Add(t, 0xA4, "R/W LMR2", true, true, RegLmr2);
            Add(t, 0xA5, "Perform LIU 2-4", true, true, RegLpr, RegLmr1, RegLmr2);
            Add(t, 0xA6, "R/W MF", true, true, RegMf);
            Add(t, 0xA7, "Read MFSB", true, false, RegMfsb);
            Add(t, 0xA8, "Write MFQB", false, true, RegMfqb);

            // MUX (DCF 010)
            Add(t, 0x41, "R/W MCR1", true, true, RegMcr1);
            Add(t, 0x42, "R/W MCR2", true, true, RegMcr1 + 1);
            Add(t, 0x43, "R/W MCR3", true, true, RegMcr1 + 2);
            Add(t, 0x44, "R/W MCR4", true, true, RegMcr1 + 3);
            Add(t, 0x45, "Perform MUX 1-4", true, true, RegMcr1, RegMcr1 + 1, RegMcr1 + 2, RegMcr1 + 3);

            // MAP (DCF 011)
            int[] x = Range(RegX, 16);
            int[] r = Range(RegR, 16);
            Add(t, 0x61, "R/W X coefficients", true, true, x);
            Add(t, 0x62, "R/W R coefficients", true, true, r);
            Add(t, 0x63, "R/W GX", true, true, RegGx, RegGx + 1);
            Add(t, 0x64, "R/W GR", true, true, RegGr, RegGr + 1);
            Add(t, 0x65, "R/W GER", true, true, RegGer, RegGer + 1);
            Add(t, 0x66, "R/W STG", true, true, RegStg, RegStg + 1);
            Add(t, 0x67, "R/W FTGR1, FTGR2", true, true, RegFtgr, RegFtgr + 1);
            Add(t, 0x68, "R/W ATGR1, ATGR2", true, true, RegAtgr, RegAtgr + 1);
            Add(t, 0x69, "R/W MMR1", true, true, RegMmr1);
            Add(t, 0x6A, "R/W MMR2", true, true, RegMmr2);
            // Perform 1-10: 46 bytes, X, R, GX, GR, GER, STG, FTGR, ATGR, MMR1, MMR2.
            Add(t, 0x6B, "Perform MAP 1-10", true, true, Range(RegX, 46));

            // DLC (DCF 100)
            Add(t, 0x81, "R/W FRAR1-3", true, true, RegFrar, RegFrar + 1, RegFrar + 2);
            Add(t, 0x82, "R/W SRAR1-3", true, true, RegSrar, RegSrar + 1, RegSrar + 2);
            Add(t, 0x83, "R/W TAR", true, true, RegTar, RegTar + 1);
            Add(t, 0x84, "R/W DRLR", true, true, RegDrlr, RegDrlr + 1);
            Add(t, 0x85, "R/W DTCR", true, true, RegDtcr, RegDtcr + 1);
            Add(t, 0x86, "R/W DMR1", true, true, RegDmr1);
            Add(t, 0x87, "R/W DMR2", true, true, RegDmr1 + 1);
            Add(t, 0x88, "Perform DLC 1-7", true, true,
                RegFrar, RegFrar + 1, RegFrar + 2, RegSrar, RegSrar + 1, RegSrar + 2,
                RegTar, RegTar + 1, RegDrlr, RegDrlr + 1, RegDtcr, RegDtcr + 1, RegDmr1, RegDmr1 + 1);
            Add(t, 0x89, "Read DRCR", true, false, RegDrcr, RegDrcr + 1);
            Add(t, 0x8A, "R/W RNGR1", true, true, RegRngr1);
            Add(t, 0x8B, "R/W RNGR2", true, true, RegRngr2);
            Add(t, 0x8C, "R/W FRAR4", true, true, RegFrar + 3);
            Add(t, 0x8D, "R/W SRAR4", true, true, RegSrar + 3);
            Add(t, 0x8E, "R/W DMR3", true, true, RegDmr1 + 2);
            Add(t, 0x8F, "R/W DMR4", true, true, RegDmr1 + 3);
            Add(t, 0x90, "Perform DLC 12-15", true, true, RegFrar + 3, RegSrar + 3, RegDmr1 + 2, RegDmr1 + 3);
            Add(t, 0x91, "Read ASR", true, false, RegAsr);
            return t;
        }

        /// <summary>
        /// Put one command in the table.
        /// </summary>
        /// <param name="table">
        /// The table.
        /// </param>
        /// <param name="code">
        /// The CR byte.
        /// </param>
        /// <param name="name">
        /// The data sheet's name for the operation.
        /// </param>
        /// <param name="canRead">
        /// Whether DR may be read for it.
        /// </param>
        /// <param name="canWrite">
        /// Whether DR may be written for it.
        /// </param>
        /// <param name="slots">
        /// The registers its DR bytes move through, in order.
        /// </param>
        private static void Add(Command?[] table, int code, string name, bool canRead, bool canWrite, params int[] slots)
        {
            table[code] = new Command((byte)code, name, canRead, canWrite, slots);
        }

        /// <summary>
        /// A run of consecutive register slots.
        /// </summary>
        /// <param name="first">
        /// The first slot.
        /// </param>
        /// <param name="count">
        /// How many.
        /// </param>
        /// <returns>
        /// The slots.
        /// </returns>
        private static int[] Range(int first, int count)
        {
            int[] a = new int[count];
            for (int i = 0; i < count; i++) a[i] = first + i;
            return a;
        }

        /// <summary>
        /// One indirect command: its code, name, allowed directions and the registers its
        /// data bytes move through.
        /// </summary>
        private sealed class Command
        {
            public readonly byte Code;
            public readonly string Name;
            public readonly bool CanRead;
            public readonly bool CanWrite;
            public readonly int[] Slots;

            public Command(byte code, string name, bool canRead, bool canWrite, int[] slots)
            {
                Code = code;
                Name = name;
                CanRead = canRead;
                CanWrite = canWrite;
                Slots = slots;
            }
        }
    }
}
