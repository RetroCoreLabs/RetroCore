//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// Register map of the Sun-4c auxiliary I/O register for the Cli chip browser.
    /// </summary>
    public enum Sun4cAuxIORegisterMap
    {
        /// <summary>
        /// The one AUXIO byte at OBIO <c>0xF7400003</c>.
        /// </summary>
        [System.ComponentModel.Description("AUXIO -- front-panel LED, floppy select / terminal count / eject, density and disk-change inputs")]
        [ChipRegisterBits(typeof(Sun4cAuxIOBits), Access = RegisterAccess.ReadWrite)]
        AuxIO = 0,
    }

    /// <summary>
    /// Bits of the Sun-4c auxiliary I/O register, as named by the
    /// <see cref="Sun4cAuxIO"/> <c>AUX_*</c> constants.
    /// </summary>
    /// <remarks>
    /// Bits 7 and 6 are left out: the code names them only together, as unused bits that
    /// read 1 (<see cref="Sun4cAuxIO.AUX_UNUSED"/>).
    /// </remarks>
    [System.Flags]
    public enum Sun4cAuxIOBits : byte
    {
        /// <summary>
        /// Bit 0 L -- front-panel LED.
        /// </summary>
        [System.ComponentModel.Description("L (output): front-panel LED, 1 = on")]
        Led = 1 << 0,

        /// <summary>
        /// Bit 1 E -- floppy eject.
        /// </summary>
        [System.ComponentModel.Description("E (output): floppy eject")]
        Eject = 1 << 1,

        /// <summary>
        /// Bit 2 T -- terminal count to the 82072.
        /// </summary>
        [System.ComponentModel.Description("T (output): terminal count input of the 82072 floppy controller")]
        TerminalCount = 1 << 2,

        /// <summary>
        /// Bit 3 S -- floppy drive select.
        /// </summary>
        [System.ComponentModel.Description("S (output): floppy drive select, 1 = selected")]
        DriveSelect = 1 << 3,

        /// <summary>
        /// Bit 4 C -- diskette changed.
        /// </summary>
        [System.ComponentModel.Description("C (input): diskette change, 1 = drive selected with no diskette; must be written as 1")]
        DiskChange = 1 << 4,

        /// <summary>
        /// Bit 5 D -- density.
        /// </summary>
        [System.ComponentModel.Description("D (input): diskette density, 1 = high density")]
        Density = 1 << 5,
    }

    /// <summary>
    /// Sun-4c auxiliary input/output register: one byte at type 1 physical address
    /// <c>0xF7400003</c>, carrying the front-panel LED and the floppy drive signals.
    /// </summary>
    /// <remarks>
    /// <para>
    /// From the SPARCstation-1 Programmer's Model 4.2.1.10 (S4 Chip Set 960-1043-03, PDF
    /// p22-23). The bits:
    ///  - bits 7, 6: unused, read as 1. "Unused bit positions should be written with ones."
    ///  - bit 5 D, input: density, a signal from the drive; 1 = high density.
    ///  - bit 4 C, input: floppy diskette change; "must always be written as one in order
    ///    for it to work". Reads 1 when the drive is selected and has no diskette, 0 when
    ///    the drive is not selected or a diskette is in it.
    ///  - bit 3 S, output: floppy drive select; 1 selects the drive.
    ///  - bit 2 T, output: the 82072's terminal count input.
    ///  - bit 1 E, output: floppy eject.
    ///  - bit 0 L, output: front-panel LED, 1 = on.
    /// </para>
    /// <para>
    /// "All bits are set to one on reset." So after reset the LED is on, the drive is
    /// selected and the eject line is set, until the PROM writes the register.
    /// </para>
    /// <para>
    /// The two inputs come from the drive through <see cref="DensityInput"/> and
    /// <see cref="DiskChangeInput"/>, which the machine sets. A bit 4 written as 0 reads 0
    /// whatever the drive says (the document's "must be written as one"). The document says
    /// that only for bit 4, so bit 5 is read straight from the drive.
    /// </para>
    /// <para>
    /// This replaces an older layout (LED in bit 3, a "DC-OK"
    /// bit 1, reset value 0xF0) that the Sun document does not support.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "Sun-4c Auxiliary I/O",
        Description = "8-bit auxiliary I/O register (LED, floppy select / TC / eject, density and disk-change inputs) at 0xF7400003",
        Manufacturer = "Sun Microsystems",
        PartNumber = "AUXIO",
        Year = 1989)]
    [ChipRegisterMap(typeof(Sun4cAuxIORegisterMap))]
    public sealed class Sun4cAuxIO : ChipBase, IMemoryDevice
    {
        /// <summary>
        /// Default sun4c base address: a single-byte register at <c>0xF7400003</c>.
        /// </summary>
        public const uint DefaultBase = 0xF740_0003;

        /// <summary>
        /// Bits 7 and 6: unused, read as 1.
        /// </summary>
        public const byte AUX_UNUSED = 0xC0;

        /// <summary>
        /// Bit 5 D (input): diskette density, 1 = high.
        /// </summary>
        public const byte AUX_DENSITY = 0x20;

        /// <summary>
        /// Bit 4 C (input): diskette changed; must be written as 1.
        /// </summary>
        public const byte AUX_DISK_CHANGE = 0x10;

        /// <summary>
        /// Bit 3 S (output): floppy drive select.
        /// </summary>
        public const byte AUX_DRIVE_SELECT = 0x08;

        /// <summary>
        /// Bit 2 T (output): floppy controller terminal count.
        /// </summary>
        public const byte AUX_FLOPPY_TC = 0x04;

        /// <summary>
        /// Bit 1 E (output): floppy eject.
        /// </summary>
        public const byte AUX_EJECT = 0x02;

        /// <summary>
        /// Bit 0 L (output): front-panel LED.
        /// </summary>
        public const byte AUX_LED = 0x01;

        private readonly uint _startAddress;
        private byte _reg;
        private bool _densityInput;
        private bool _diskChangeInput;
        private ushort _memoryType;

        /// <summary>
        /// Raised when the LED bit changes, so a host UI can show the LED without polling.
        /// </summary>
        /// <param name="ledOn">
        /// <c>true</c> when the LED is now on.
        /// </param>
        public delegate void LedChangedHandler(bool ledOn);

        /// <summary>
        /// Raised when an output line (drive select, terminal count, eject) changes level.
        /// </summary>
        /// <param name="asserted">
        /// The new level of the line.
        /// </param>
        public delegate void OutputLineChangedHandler(bool asserted);

        /// <summary>
        /// Fires when bit 0 (LED) changes. Synchronous; subscribers must stay fast.
        /// </summary>
        public event LedChangedHandler? OnLedChanged;

        /// <summary>
        /// Fires when bit 3 (drive select) changes.
        /// </summary>
        public event OutputLineChangedHandler? OnDriveSelectChanged;

        /// <summary>
        /// Fires when bit 2 (terminal count to the 82072) changes.
        /// </summary>
        public event OutputLineChangedHandler? OnTerminalCountChanged;

        /// <summary>
        /// Fires when bit 1 (eject) changes.
        /// </summary>
        public event OutputLineChangedHandler? OnEjectChanged;

        /// <summary>
        /// Construct the register at the given base address.
        /// </summary>
        /// <param name="baseAddress">
        /// Byte address of the register; <c>0xF7400003</c> on every Sun-4c.
        /// </param>
        public Sun4cAuxIO(uint baseAddress = DefaultBase)
        {
            Name = "Sun-4c AUX I/O";
            _startAddress = baseAddress;
            Reset();
        }

        /// <summary>
        /// The bits as last written, without the drive inputs folded in. For diagnostics.
        /// </summary>
        public byte Register => _reg;

        /// <summary>
        /// <c>true</c> when the front-panel LED bit is set.
        /// </summary>
        public bool Led => (_reg & AUX_LED) != 0;

        /// <summary>
        /// <c>true</c> when the floppy eject line is set.
        /// </summary>
        public bool FloppyEject => (_reg & AUX_EJECT) != 0;

        /// <summary>
        /// <c>true</c> when the floppy terminal count line is set.
        /// </summary>
        public bool FloppyTerminalCount => (_reg & AUX_FLOPPY_TC) != 0;

        /// <summary>
        /// <c>true</c> when the floppy drive is selected.
        /// </summary>
        public bool FloppyDriveSelect => (_reg & AUX_DRIVE_SELECT) != 0;

        /// <summary>
        /// The drive's density line (bit 5), set by the machine from the drive.
        /// </summary>
        public bool DensityInput
        {
            get => _densityInput;
            set => _densityInput = value;
        }

        /// <summary>
        /// The drive's diskette-change line (bit 4): <c>true</c> when the drive is selected
        /// and has no diskette. Set by the machine from the drive.
        /// </summary>
        public bool DiskChangeInput
        {
            get => _diskChangeInput;
            set => _diskChangeInput = value;
        }

        /// <summary>
        /// "All bits are set to one on reset."
        /// </summary>
        public override void Reset()
        {
            Store(0xFF);
        }

        /// <summary>
        /// Read the register: bits 7-6 as 1, the inputs from the drive, the outputs as written.
        /// </summary>
        /// <returns>
        /// The byte the CPU sees.
        /// </returns>
        public byte Read()
        {
            byte value = (byte)(AUX_UNUSED | (_reg & (AUX_DRIVE_SELECT | AUX_FLOPPY_TC | AUX_EJECT | AUX_LED)));
            if (_densityInput) value |= AUX_DENSITY;
            if (_diskChangeInput && (_reg & AUX_DISK_CHANGE) != 0) value |= AUX_DISK_CHANGE;
            return value;
        }

        /// <summary>
        /// Write the register and raise an event for each output line that changed.
        /// </summary>
        /// <param name="value">
        /// The byte written by the CPU.
        /// </param>
        public void Write(byte value)
        {
            Store(value);
        }

        // ── IMemoryDevice ──────────────────────────────────────────────────

        /// <inheritdoc/>
        public uint StartAddress => _startAddress;

        /// <inheritdoc/>
        public uint EndAddress => _startAddress;

        /// <inheritdoc/>
        public uint Size => 1;

        /// <inheritdoc/>
        public ushort MemoryType { get => _memoryType; set => _memoryType = value; }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address == _startAddress;

        /// <inheritdoc/>
        public byte ReadByte(uint address) => Read();

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value) => Write(value);

        /// <summary>
        /// Store a new register value and report the output lines that changed.
        /// </summary>
        /// <param name="value">
        /// The new register value.
        /// </param>
        private void Store(byte value)
        {
            byte changed = (byte)(_reg ^ value);
            _reg = value;
            if ((changed & AUX_LED) != 0) OnLedChanged?.Invoke((value & AUX_LED) != 0);
            if ((changed & AUX_DRIVE_SELECT) != 0) OnDriveSelectChanged?.Invoke((value & AUX_DRIVE_SELECT) != 0);
            if ((changed & AUX_FLOPPY_TC) != 0) OnTerminalCountChanged?.Invoke((value & AUX_FLOPPY_TC) != 0);
            if ((changed & AUX_EJECT) != 0) OnEjectChanged?.Invoke((value & AUX_EJECT) != 0);
        }
    }
}
