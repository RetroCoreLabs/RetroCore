//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.MOS.Video.VICII
{
    /// <summary>
    /// Backing store for the 64 decoded register slots, with an indexer keyed by
    /// <see cref="Vic2Register"/>.
    /// </summary>
    public sealed class Vic2Registers
    {
        private readonly byte[] _values = new byte[Count];

        /// <summary>
        /// Number of register slots in one decoded image.
        /// </summary>
        public const int Count = 0x40;

        /// <summary>
        /// Indexer access to a register slot by enum offset.
        /// </summary>
        /// <param name="register">
        /// Register to access.
        /// </param>
        /// <value>
        /// The byte stored in the slot.
        /// </value>
        public byte this[Vic2Register register]
        {
            get => _values[(int)register];
            set => _values[(int)register] = value;
        }

        /// <summary>
        /// Read a register by enum offset.
        /// </summary>
        /// <param name="register">
        /// Register to read.
        /// </param>
        /// <returns>
        /// The stored register value.
        /// </returns>
        public byte Read(Vic2Register register) => _values[(int)register];

        /// <summary>
        /// Write a register by enum offset.
        /// </summary>
        /// <param name="register">
        /// Register to write.
        /// </param>
        /// <param name="value">
        /// Value to store.
        /// </param>
        public void Write(Vic2Register register, byte value) => _values[(int)register] = value;

        /// <summary>
        /// Apply the power-on default register values. The C64 KERNAL relies on
        /// the VIC powering up in standard text mode with the display enabled.
        /// </summary>
        public void InitRegisterConfig()
        {
            this[Vic2Register.SCROLY_ctrl_1] = 0b10011011;
            this[Vic2Register.SCROLX_ctrl_2] = 0b00001000;
            this[Vic2Register.BGCOL0] = 0;
            this[Vic2Register.BGCOL1] = 0;
            this[Vic2Register.BGCOL2] = 0;
            this[Vic2Register.BGCOL3] = 0;
        }

        /// <summary>
        /// Clear every register slot to zero.
        /// </summary>
        public void Reset()
        {
            for (Vic2Register i = 0; i < (Vic2Register)Count; i++)
            {
                this[i] = 0;
            }
        }
    }
}
