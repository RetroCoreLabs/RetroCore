//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   NCR 53C90 Enhanced SCSI Processor data sheet, NCR Standard Products Data Book (04/88), pages 29, 31 and 37
//   NCR 53C94, 53C95, 53C96 Advanced SCSI Controller data sheet (02/90), pages 14 and 15
//

namespace RetroCore.Chips.Ncr.SCSI.NCR53C90
{
    /// <summary>
    /// The command register: two places, one above the other.
    /// </summary>
    /// <remarks>
    /// <para>
    /// 53C90 data sheet page 29: the register is "double ranked ... Once the bottom command has
    /// been completed and reported, the top command will fall to the bottom and execute."
    /// 53C94 data sheet page 14: "The last executed (or executing) command will remain in the
    /// command register and may be read."
    /// </para>
    /// <para>
    /// The bottom place holds the command the sequencer works on; it keeps its byte after the
    /// command has ended so that a read still gives it. The top place holds one waiting command.
    /// </para>
    /// </remarks>
    internal sealed class Ncr53C90CommandRegister
    {
        private byte _bottom;
        private byte _top;
        private bool _bottomBusy;
        private bool _topValid;

        /// <summary>
        /// The byte a read of the register gives: the command that runs or ran last.
        /// </summary>
        public byte Bottom => _bottom;

        /// <summary>
        /// True while the sequencer works on the bottom command.
        /// </summary>
        public bool BottomBusy => _bottomBusy;

        /// <summary>
        /// True while a command waits in the top place.
        /// </summary>
        public bool TopValid => _topValid;

        /// <summary>
        /// Takes a command the host wrote.
        /// </summary>
        /// <param name="command">
        /// The command byte.
        /// </param>
        /// <returns>
        /// False when a waiting command was overwritten: "the top of the command register has
        /// been overwritten", a gross error (53C94 data sheet page 15, cause 2).
        /// </returns>
        public bool Write(byte command)
        {
            if (!_bottomBusy && !_topValid)
            {
                _bottom = command;
                _bottomBusy = true;
                return true;
            }

            bool free = !_topValid;
            _top = command;
            _topValid = true;
            return free;
        }

        /// <summary>
        /// Puts a command straight into the bottom place and throws a waiting one away.
        /// </summary>
        /// <param name="command">
        /// The command byte.
        /// </param>
        /// <remarks>
        /// For the commands that "execute as soon as they are loaded" (53C90 data sheet page 31).
        /// </remarks>
        public void LoadImmediate(byte command)
        {
            _bottom = command;
            _bottomBusy = false;
            _topValid = false;
        }

        /// <summary>
        /// Marks the bottom command as ended and lets a waiting command fall down.
        /// </summary>
        /// <returns>
        /// True when a command fell to the bottom and must now be started.
        /// </returns>
        public bool CompleteBottom()
        {
            _bottomBusy = false;
            if (!_topValid)
            {
                return false;
            }

            _bottom = _top;
            _topValid = false;
            _bottomBusy = true;
            return true;
        }

        /// <summary>
        /// Throws the waiting command away and ends the running one.
        /// </summary>
        /// <remarks>
        /// "Initialize command register FIFO to empty" (53C90 data sheet page 37) and the
        /// "Clear Cmds" steps of its flow charts (pages 51, 54 to 57). The bottom place keeps
        /// its byte for reading.
        /// </remarks>
        public void Clear()
        {
            _bottomBusy = false;
            _topValid = false;
        }

        /// <summary>
        /// Empties both places and zeroes the byte a read gives.
        /// </summary>
        public void Reset()
        {
            _bottom = 0;
            _top = 0;
            _bottomBusy = false;
            _topValid = false;
        }
    }
}
