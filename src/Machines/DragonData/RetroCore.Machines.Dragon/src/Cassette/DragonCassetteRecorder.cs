//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Dragon.Cassette
{
    /// <summary>
    /// Records what the machine sends to the cassette: it times the tape signal on the DAC and turns it into bits and
    /// bytes at the tape position.
    /// </summary>
    /// <remarks>
    /// Sources, all public:
    /// the Dragon ROM disassembly, https://github.com/prime6809/DragonRom (DragonROM.asm: CasByteOut at $BE12 sends each
    /// bit, least significant first, as one cycle of the sine table TapeSineTab written to the DAC at PIA1 port A; a
    /// 0 bit steps through every table entry, a 1 bit through every second one, so a 1 is twice the frequency of a 0);
    /// the cassette format, https://archive.worldofdragon.org/index.php?title=Tape%5CDisk_Preservation (1200 Hz for a
    /// 0 bit, 2400 Hz for a 1 bit; leader of $55 bytes, block start byte $3C).
    ///
    /// The sine table starts at the middle level $80 and rises, so every bit starts where the signal crosses the
    /// middle going up, and crosses it going down half a cycle later. The recorder takes the time from the up crossing
    /// to the down crossing, in CPU cycles: half a cycle of 1200 Hz is a 0, half a cycle of 2400 Hz is a 1, and the
    /// boundary is half way between the two. A half cycle shorter than half a cycle of 4800 Hz or longer than a whole
    /// cycle of 1200 Hz is not a tape bit (it is sound, or the joystick DAC ramp) and starts the byte again.
    ///
    /// Bytes: while the motor runs, bits are packed least significant first. The first bits of a recording can belong
    /// to no byte (the first bit after the motor starts may be missed), so the bits are held until a $55 byte followed
    /// by $3C shows where the bytes start; bits before the first whole byte are dropped. A recording that never shows
    /// $3C is packed from its first bit. Bits left over when the motor stops, fewer than eight, are dropped.
    ///
    /// The motor also moves a tape that is being played, and there is no record button to tell the two apart. So the
    /// eighth bit, the first point where there is something to put on the tape, makes it a recording
    /// (<see cref="DragonCassette.BeginRecording"/>): the tape goes back to where the first of them began, and until the
    /// motor stops only recorded bytes move it.
    /// Only recorded while the motor runs and a tape that is not read-only is attached.
    /// </remarks>
    public sealed class DragonCassetteRecorder
    {
        // The middle level of the DAC; the sine table's first entry (TapeSineTab).
        private const byte MiddleLevel = 0x80;

        private readonly DragonCassette _cassette;

        // Half-cycle limits in CPU cycles, from the CPU clock.
        private readonly long _boundary;
        private readonly long _shortest;
        private readonly long _longest;

        private bool _high;
        private bool _haveUp;
        private long _upCycle;

        // Bits waiting until the byte start is known: bit i of the recording in _pending[i >> 3] bit (i & 7).
        private readonly byte[] _pending = new byte[4096];
        private int _pendingBits;
        private bool _aligned;

        // Where the tape stood at the first bit of the recording.
        private long _startPosition;

        // Whole-byte packing once aligned.
        private int _byte;
        private int _byteBits;

        // The last 16 bits, newest in bit 15, to find $55 then $3C.
        private int _window;

        /// <summary>
        /// Creates the recorder for one machine's cassette.
        /// </summary>
        /// <param name="cassette">
        /// The tape that recorded bytes go to.
        /// </param>
        /// <param name="cpuClockHz">
        /// The CPU clock, which turns the tape frequencies into CPU cycles.
        /// </param>
        public DragonCassetteRecorder(DragonCassette cassette, double cpuClockHz)
        {
            _cassette = cassette;
            long half1200 = (long)(cpuClockHz / 2400.0);
            long half2400 = (long)(cpuClockHz / 4800.0);
            _boundary = (half1200 + half2400) / 2;
            _shortest = (long)(cpuClockHz / 9600.0);
            _longest = (long)(cpuClockHz / 1200.0);
        }

        /// <summary>
        /// The half-cycle length in CPU cycles below which a bit is a 1.
        /// </summary>
        public long BitBoundaryCycles => _boundary;

        /// <summary>
        /// The motor relay changed. Starting it begins a new recording; stopping it packs what is waiting.
        /// </summary>
        /// <param name="running">
        /// True when the motor now runs.
        /// </param>
        public void MotorChanged(bool running)
        {
            if (!running)
            {
                FlushUnaligned();
            }

            _haveUp = false;
            _pendingBits = 0;
            _aligned = false;
            _byte = 0;
            _byteBits = 0;
            _window = 0;
        }

        /// <summary>
        /// The CPU wrote PIA1 port A, the DAC.
        /// </summary>
        /// <param name="portA">
        /// The port A output: the DAC value is in bits 2-7.
        /// </param>
        /// <param name="cycle">
        /// The CPU cycle count at the write.
        /// </param>
        public void DacWrite(byte portA, long cycle)
        {
            // The level is followed all the time, so the first crossing after the motor starts is seen for what it is.
            bool high = (portA & 0xFC) >= MiddleLevel;
            if (high == _high)
            {
                return;
            }

            _high = high;
            if (!_cassette.MotorRunning || !_cassette.CanRecord)
            {
                _haveUp = false;
                return;
            }

            if (high)
            {
                _upCycle = cycle;
                _haveUp = true;
                return;
            }

            if (!_haveUp)
            {
                return;
            }

            _haveUp = false;
            long half = cycle - _upCycle;
            if (half < _shortest || half > _longest)
            {
                // Not a tape bit: start the byte again.
                _byte = 0;
                _byteBits = 0;
                return;
            }

            AddBit(half < _boundary);
        }

        private void AddBit(bool one)
        {
            _window = (_window >> 1) | (one ? 0x8000 : 0);
            if (_aligned)
            {
                PackBit(one);
                return;
            }

            if (_pendingBits == 0)
            {
                _startPosition = _cassette.Position;
            }

            if (_pendingBits < _pending.Length * 8)
            {
                int index = _pendingBits >> 3;
                int mask = 1 << (_pendingBits & 7);
                if (one)
                {
                    _pending[index] = (byte)(_pending[index] | mask);
                }
                else
                {
                    _pending[index] = (byte)(_pending[index] & ~mask);
                }

                _pendingBits++;
                if (_pendingBits == 8)
                {
                    _cassette.BeginRecording(_startPosition);
                }
            }

            // $55 then $3C, each least significant bit first: the older byte in bits 0-7 of the window.
            if (_pendingBits >= 16 && (_window & 0xFF) == 0x55 && (_window >> 8) == 0x3C)
            {
                // The bytes start where the $3C byte starts, give or take whole bytes.
                int start = (_pendingBits - 8) & 7;
                _aligned = true;
                _byte = 0;
                _byteBits = 0;
                for (int i = start; i < _pendingBits; i++)
                {
                    PackBit(((_pending[i >> 3] >> (i & 7)) & 1) != 0);
                }

                _pendingBits = 0;
            }
        }

        private void PackBit(bool one)
        {
            if (one)
            {
                _byte |= 1 << _byteBits;
            }

            _byteBits++;
            if (_byteBits == 8)
            {
                _cassette.RecordByte((byte)_byte);
                _byte = 0;
                _byteBits = 0;
            }
        }

        /// <summary>
        /// Packs bits of a recording that never showed the block start, from its first bit.
        /// </summary>
        private void FlushUnaligned()
        {
            if (_aligned || _pendingBits < 8)
            {
                return;
            }

            _byte = 0;
            _byteBits = 0;
            for (int i = 0; i < _pendingBits; i++)
            {
                PackBit(((_pending[i >> 3] >> (i & 7)) & 1) != 0);
            }
        }
    }
}
