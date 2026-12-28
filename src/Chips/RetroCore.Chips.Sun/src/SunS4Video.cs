//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The master control register of the S4-Video chip (data sheet page 6 and 7).
    /// </summary>
    [Flags]
    public enum SunS4VideoControlBits : byte
    {
        /// <summary>
        /// Bits 1:0 -- divide the video clock by 1, 2, 3 or 4.
        /// </summary>
        [System.ComponentModel.Description("Divider: the selected clock by 1, 2, 3 or 4; stored, not acted on")]
        Divider = 0x03,

        /// <summary>
        /// Bits 3:2 -- which clock input is the video clock.
        /// </summary>
        [System.ComponentModel.Description("Oscillator select; stored, not acted on")]
        OscillatorSelect = 0x0C,

        /// <summary>
        /// Bit 4 -- cursor enable.
        /// </summary>
        [System.ComponentModel.Description("Cursor enable: a bus error on frame buffer accesses between the cursor addresses; stored, not acted on")]
        CursorEnable = 0x10,

        /// <summary>
        /// Bit 5 -- timing enable.
        /// </summary>
        [System.ComponentModel.Description("Timing enable: the chip makes its own video timing; clear, the timers stand still")]
        TimingEnable = 0x20,

        /// <summary>
        /// Bit 6 -- video enable.
        /// </summary>
        [System.ComponentModel.Description("Video enable: clear, the blank output is always on and the screen is black")]
        VideoEnable = 0x40,

        /// <summary>
        /// Bit 7 -- interrupt enable.
        /// </summary>
        [System.ComponentModel.Description("Interrupt enable: an interrupt at the start of every vertical blank")]
        InterruptEnable = 0x80,
    }

    /// <summary>
    /// The status register of the S4-Video chip (data sheet page 6 and 7).
    /// </summary>
    [Flags]
    public enum SunS4VideoStatusBits : byte
    {
        /// <summary>
        /// Bits 3:0 -- the four MODE inputs.
        /// </summary>
        [System.ComponentModel.Description("Memory type: the chip's MODE inputs")]
        MemoryType = 0x0F,

        /// <summary>
        /// Bits 6:4 -- the three monitor sense inputs.
        /// </summary>
        [System.ComponentModel.Description("Monitor sense: the three sense lines of the monitor cable")]
        MonitorSense = 0x70,

        /// <summary>
        /// Bit 7 -- interrupt pending.
        /// </summary>
        [System.ComponentModel.Description("Interrupt pending: set by the vertical blank, cleared by a write to this register")]
        InterruptPending = 0x80,
    }

    /// <summary>
    /// The control part of Sun's S4-Video chip: registers 0x10 to 0x1F and the interrupt.
    /// </summary>
    /// <remarks>
    /// Sun's "SPARCstation 1 S4 Chip Set" (960-1043-03, January 1990), data sheet S4-Video, pages 5
    /// to 11. The chip drives 8-bit and 1-bit frame buffers (page 5); the colour card
    /// <see cref="SunCgThree"/> and the SBus <see cref="SunBwTwo"/> both use this one.
    /// <para><b>Assumptions</b></para>
    /// The interrupt is cleared by a write to the status register (pages 5 and 6); page 7 says a read
    /// clears it. The monitor sense lines read 3. The bwtwo driver in the IPC's boot PROM takes 4
    /// and 6 for a 76 Hz monitor and every other value for the 1152x900 one at 66 Hz.
    /// </remarks>
    internal sealed class SunS4Video
    {
        /// <summary>
        /// The offset of the first register, the master control register.
        /// </summary>
        internal const uint FirstRegister = 0x10;

        /// <summary>
        /// The size of the window: 16 bytes for a RAMDAC, then the 16 registers.
        /// </summary>
        internal const uint WindowSize = 0x20;

        private const uint StatusRegister = 0x11;
        private const uint VerticalBlankSetHighRegister = 0x19;
        private const uint RegisterMask = 0x0F;
        private const byte VerticalBlankHighMask = 0x0F;
        private const byte MonitorSense1152x900 = 0x30;

        // The status register's place holds nothing; it is made when read.
        private readonly byte[] _registers = new byte[16];
        private readonly byte _memoryType;
        private bool _interruptPending;

        /// <summary>
        /// Builds the chip, all registers 0.
        /// </summary>
        /// <param name="memoryType">
        /// What the board's MODE pins give in status bits 3:0.
        /// </param>
        internal SunS4Video(byte memoryType)
        {
            _memoryType = memoryType;
        }

        /// <summary>
        /// The interrupt line changed.
        /// </summary>
        /// <param name="state">
        /// True while the interrupt is pending.
        /// </param>
        internal delegate void InterruptHandler(bool state);

        /// <summary>
        /// Raised when the interrupt line changes.
        /// </summary>
        internal event InterruptHandler? OnInterrupt;

        /// <summary>
        /// The master control register.
        /// </summary>
        internal SunS4VideoControlBits MasterControl => (SunS4VideoControlBits)_registers[0];

        /// <summary>
        /// True while the picture is on.
        /// </summary>
        internal bool VideoEnabled => (MasterControl & SunS4VideoControlBits.VideoEnable) != 0;

        /// <summary>
        /// Reads a register; no read has a side effect.
        /// </summary>
        /// <param name="offset">
        /// The offset, 0x10 to 0x1F.
        /// </param>
        /// <returns>
        /// The value.
        /// </returns>
        internal byte Read(uint offset)
        {
            if (offset != StatusRegister)
            {
                return _registers[offset & RegisterMask];
            }
            byte pending = _interruptPending ? (byte)SunS4VideoStatusBits.InterruptPending : (byte)0;
            return (byte)(pending | MonitorSense1152x900 | _memoryType);
        }

        /// <summary>
        /// Writes a register; a write to the status register clears the interrupt.
        /// </summary>
        /// <param name="offset">
        /// The offset, 0x10 to 0x1F.
        /// </param>
        /// <param name="value">
        /// The value.
        /// </param>
        internal void Write(uint offset, byte value)
        {
            if (offset == StatusRegister)
            {
                ClearInterrupt();
                return;
            }
            if (offset == VerticalBlankSetHighRegister)
            {
                value &= VerticalBlankHighMask;
            }
            _registers[offset & RegisterMask] = value;
        }

        /// <summary>
        /// The start of a vertical blank: raises the interrupt when it is enabled.
        /// </summary>
        internal void VerticalBlank()
        {
            // Without the timing enable the chip's own counters stand still, so no frame ends.
            const SunS4VideoControlBits InterruptOn = SunS4VideoControlBits.InterruptEnable | SunS4VideoControlBits.TimingEnable;
            if ((MasterControl & InterruptOn) == InterruptOn && !_interruptPending)
            {
                _interruptPending = true;
                OnInterrupt?.Invoke(true);
            }
        }

        /// <summary>
        /// The reset: the master control register is 0, so the screen is black.
        /// </summary>
        /// <remarks>
        /// The data sheet (page 5) gives the other registers no value at reset. They get 0 here, so
        /// that every run is the same.
        /// </remarks>
        internal void Reset()
        {
            Array.Clear(_registers);
            ClearInterrupt();
        }

        /// <summary>
        /// Takes the interrupt back.
        /// </summary>
        internal void ClearInterrupt()
        {
            if (!_interruptPending)
            {
                return;
            }
            _interruptPending = false;
            OnInterrupt?.Invoke(false);
        }
    }
}
