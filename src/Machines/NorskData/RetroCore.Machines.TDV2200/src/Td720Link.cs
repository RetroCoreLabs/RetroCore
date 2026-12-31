//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The byte channel between the 9 S main board and the TD720 graphics board: one byte latch in
    /// each direction, each with a full flag.
    /// </summary>
    /// <remarks>
    /// <para><b>What both firmwares poll (read in the ROMs)</b></para>
    /// Main board, U32:
    ///  - 96D6: port 90 bit 0 set means a byte from the board is waiting; 96DF reads it from port 80.
    ///  - 96E9: port 90 bit 1 set means the board can take a byte; 96F1 writes it to port 80.
    /// Graphics board, U61:
    ///  - 0C33: port 20 bit 6 set means a byte from the main board is waiting; 0C3D reads it from port 40.
    ///  - 0C52: port 20 bit 5 set means the board may send; 0C59 writes the byte to port 40.
    /// <para><b>The model</b></para>
    /// Two one-byte latches, which is the least hardware that gives all four bits: a write fills a
    /// latch and sets its full flag, a read of the other side empties it. No longer queue, so the two
    /// processors pace each other the way the polling loops expect. The real parts on the board are
    /// not known (no photo yet).
    /// </remarks>
    public sealed class Td720Link
    {
        /// <summary>
        /// Gets or sets the graphics board at the other end, for the tools that list chips; null when none is fitted.
        /// </summary>
        public RetroCore.Abstractions.Chips.IChipHost? Board { get; set; }

        private byte _toBoard;
        private bool _toBoardFull;
        private byte _toMain;
        private bool _toMainFull;

        /// <summary>
        /// True while a byte from the main board waits for the graphics board.
        /// </summary>
        public bool ToBoardFull => _toBoardFull;

        /// <summary>
        /// True while a byte from the graphics board waits for the main board.
        /// </summary>
        public bool ToMainFull => _toMainFull;

        /// <summary>
        /// Empties both latches.
        /// </summary>
        public void Reset()
        {
            _toBoard = 0;
            _toBoardFull = false;
            _toMain = 0;
            _toMainFull = false;
        }

        /// <summary>
        /// Main board writes port 80: the byte goes into the latch towards the board.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void MainWrite(byte value)
        {
            _toBoard = value;
            _toBoardFull = true;
        }

        /// <summary>
        /// Main board reads port 80: takes the byte from the board and empties that latch.
        /// </summary>
        /// <returns>
        /// The byte the board last wrote.
        /// </returns>
        public byte MainRead()
        {
            _toMainFull = false;
            return _toMain;
        }

        /// <summary>
        /// Main board reads port 80 for the debugger: same byte, latch left as it is.
        /// </summary>
        /// <returns>
        /// The byte the board last wrote.
        /// </returns>
        public byte MainPeek() => _toMain;

        /// <summary>
        /// Main board status, port 90: bit 0 a byte from the board waits, bit 1 the board can take one.
        /// </summary>
        public byte MainStatus => (byte)((_toMainFull ? 0x01 : 0x00) | (_toBoardFull ? 0x00 : 0x02));

        /// <summary>
        /// Graphics board writes port 40: the byte goes into the latch towards the main board.
        /// </summary>
        /// <param name="value">
        /// The byte.
        /// </param>
        public void BoardWrite(byte value)
        {
            _toMain = value;
            _toMainFull = true;
        }

        /// <summary>
        /// Graphics board reads port 40: takes the byte from the main board and empties that latch.
        /// </summary>
        /// <returns>
        /// The byte the main board last wrote.
        /// </returns>
        public byte BoardRead()
        {
            _toBoardFull = false;
            return _toBoard;
        }

        /// <summary>
        /// Graphics board reads port 40 for the debugger: same byte, latch left as it is.
        /// </summary>
        /// <returns>
        /// The byte the main board last wrote.
        /// </returns>
        public byte BoardPeek() => _toBoard;

        /// <summary>
        /// The link's bits in the board's status port 20: bit 6 a byte from the main board waits,
        /// bit 5 the board may send.
        /// </summary>
        public byte BoardStatusBits => (byte)((_toBoardFull ? 0x40 : 0x00) | (_toMainFull ? 0x00 : 0x20));
    }
}
