//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Commodore.Bus;

namespace RetroCore.Chips.Commodore.Paula
{
    /// <summary>
    /// Tells the interrupt level Paula puts on the processor's IPL lines.
    /// </summary>
    /// <param name="level">
    /// 0 for none, 1 to 6.
    /// </param>
    public delegate void InterruptLevelChanged(int level);

    /// <summary>
    /// Paula 8364: interrupts, serial port, pot pins, disk and sound.
    /// </summary>
    /// <remarks>
    /// One <see cref="Tick"/> is one colour clock. Source: Amiga Hardware Reference Manual, chapter 7
    /// (interrupts) and chapter 8 (disk, serial port).
    /// </remarks>
    [Chip(3546895,
        Name = "Paula 8364",
        Description = "Amiga interrupts, disk, serial port and sound",
        Manufacturer = "Commodore",
        PartNumber = "8364",
        Year = 1985)]
    [ChipIndirectRegisterMap(typeof(PaulaRegister), RegisterWidthBytes = 2)]
    public sealed partial class Paula8364 : ChipBase, IAmigaRegisterTarget, IIndirectRegisterFile
    {
        private const int TransmitEmpty = 1 << 0;
        private const int Ports = 1 << 3;
        private const int VerticalBlank = 1 << 5;
        private const int BlitterDone = 1 << 6;
        private const int External = 1 << 13;
        private const int Master = 1 << 14;

        // Interrupt level of each request bit, 0 to 13 (chapter 7, table 7-4).
        private static readonly byte[] s_levels = { 1, 1, 1, 2, 3, 3, 3, 4, 4, 4, 4, 5, 5, 6 };

        private int _enabled;
        private int _requested;
        private int _heldLines;
        private int _level;
        private bool _inBlank;
        private int _diskAudioControl;

        // DMACON as Agnus has it: the disk and the sound channels both look at their own bits.
        private int _dmaControl;

        private int _potControl;
        private int _serialPeriod;
        private bool _serialWaiting;
        private long _serialClocksLeft;

        /// <summary>
        /// Raised when the interrupt level changes.
        /// </summary>
        public event InterruptLevelChanged? OnInterruptLevelChanged;

        /// <summary>
        /// Creates the chip.
        /// </summary>
        public Paula8364()
        {
            Name = "Paula 8364";
        }

        /// <summary>
        /// The interrupt level now, 0 to 6.
        /// </summary>
        public int InterruptLevel => _level;

        /// <summary>
        /// The INT2 pin: CIA-A and cards that ask for level 2.
        /// </summary>
        /// <param name="asserted">
        /// True while the line is pulled low.
        /// </param>
        public void SetPortsLine(bool asserted) => SetLine(Ports, asserted);

        /// <summary>
        /// The INT6 pin: CIA-B and cards that ask for level 6.
        /// </summary>
        /// <param name="asserted">
        /// True while the line is pulled low.
        /// </param>
        public void SetExternalLine(bool asserted) => SetLine(External, asserted);

        /// <summary>
        /// The INT3 pin: Agnus tells that a blit is over.
        /// </summary>
        public void BlitterFinished() => Request(BlitterDone);

        /// <inheritdoc/>
        public override void Reset()
        {
            _wake?.Invoke();
            _enabled = 0;
            _heldLines = 0;
            _requested = 0;
            _inBlank = false;
            _diskAudioControl = 0;
            _dmaControl = 0;
            _potControl = 0;
            ResetDisk();
            ResetSound();
            _serialPeriod = 0;
            _serialWaiting = false;
            _serialClocksLeft = 0;
            UpdateLevel();
        }

        /// <summary>
        /// One colour clock: moves the sound channels, the disk and the serial transmitter.
        /// </summary>
        public override void Tick()
        {
            TickSound();
            TickDisk();
            TickSerial();
        }

        private void TickSerial()
        {
            if (_serialClocksLeft > 0) _serialClocksLeft--;
            if (_serialClocksLeft > 0 || !_serialWaiting) return;
            // The word moves to the shift register: start bit, 8 data bits, stop bit. The buffer is
            // empty again, which is what the transmit interrupt says.
            _serialWaiting = false;
            _serialClocksLeft = 10L * ((_serialPeriod & 0x7FFF) + 1);
            Request(TransmitEmpty);
        }

        /// <inheritdoc/>
        public void WriteRegister(int offset, ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.INTENA:
                    SetOrClear(ref _enabled, value);
                    UpdateLevel();
                    break;
                case AmigaRegister.INTREQ:
                    SetOrClear(ref _requested, value);
                    // A line that is still low asks again at once (not in the Commodore manuals).
                    _requested |= _heldLines;
                    UpdateLevel();
                    break;
                case AmigaRegister.ADKCON:
                    _wake?.Invoke();
                    SetOrClear(ref _diskAudioControl, value);
                    WriteSoundRegister(offset, value);
                    break;
                case AmigaRegister.DMACON:
                    _wake?.Invoke();
                    SetOrClear(ref _dmaControl, value);
                    WriteSoundRegister(offset, value);
                    break;
                case AmigaRegister.POTGO: _potControl = value; break;
                case AmigaRegister.SERPER: _serialPeriod = value; break;
                case AmigaRegister.SERDAT:
                    _wake?.Invoke();
                    _serialWaiting = true;
                    break;
                case AmigaRegister.STRHOR: _inBlank = false; break;
                case AmigaRegister.STRVBL:
                    // The strobe changes from "normal line" to "blank line" once in each picture.
                    if (!_inBlank) Request(VerticalBlank);
                    _inBlank = true;
                    break;
                default:
                    if (!WriteDiskRegister(offset, value)) WriteSoundRegister(offset, value);
                    break;
            }
        }

        /// <inheritdoc/>
        public bool ReadRegister(int offset, bool peek, out ushort value)
        {
            switch (offset)
            {
                case AmigaRegister.INTENAR: value = (ushort)_enabled; return true;
                case AmigaRegister.INTREQR: value = (ushort)_requested; return true;
                case AmigaRegister.ADKCONR: value = (ushort)_diskAudioControl; return true;
                case AmigaRegister.POT0DAT: value = 0; return true;
                case AmigaRegister.POT1DAT: value = 0; return true;
                case AmigaRegister.POTGOR: value = ReadPotPins(); return true;
                case AmigaRegister.SERDATR:
                    if (!peek) _wake?.Invoke();
                    // Bit 13 buffer empty, bit 12 shift register empty, bit 11 the receive pin, high at rest.
                    value = (ushort)(0x0800 | (_serialWaiting ? 0 : 0x2000) | (_serialWaiting || _serialClocksLeft > 0 ? 0 : 0x1000));
                    return true;
                default: return ReadDiskRegister(offset, peek, out value);
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister16(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The number is the register's offset from <c>$DFF000</c>. For a register that can only be written the value
        /// is what the chip holds.
        /// </remarks>
        public ushort PeekIndirectRegister16(int channel, int registerIndex)
        {
            if (channel != 0) return 0;
            if (ReadRegister(registerIndex, peek: true, out ushort value)) return value;
            switch (registerIndex)
            {
                case AmigaRegister.DSKLEN: return (ushort)((_diskControl & 0xC000) | _diskLength);
                case AmigaRegister.DSKSYNC: return _diskSync;
                case AmigaRegister.SERPER: return (ushort)_serialPeriod;
                case AmigaRegister.POTGO: return (ushort)_potControl;
                // Bits 14 and 13 are the blitter's flags in DMACONR; Paula knows nothing of them.
                case AmigaRegister.DMACON: return (ushort)(_dmaControl & 0x7FF);
                default: return PeekSoundRegister(registerIndex);
            }
        }

        private static void SetOrClear(ref int register, ushort value)
        {
            if ((value & 0x8000) != 0) register |= value & 0x7FFF;
            else register &= ~(value & 0x7FFF);
        }

        private void SetLine(int bit, bool asserted)
        {
            if (!asserted)
            {
                _heldLines &= ~bit;
                return;
            }
            _heldLines |= bit;
            Request(bit);
        }

        private void Request(int bits)
        {
            _requested |= bits;
            UpdateLevel();
        }

        private void UpdateLevel()
        {
            int level = 0;
            if ((_enabled & Master) != 0)
            {
                int active = _enabled & _requested;
                for (int bit = s_levels.Length - 1; bit >= 0; bit--)
                {
                    if ((active & (1 << bit)) == 0) continue;
                    level = s_levels[bit];
                    break;
                }
            }
            if (level == _level) return;
            _level = level;
            OnInterruptLevelChanged?.Invoke(level);
        }
    }
}
