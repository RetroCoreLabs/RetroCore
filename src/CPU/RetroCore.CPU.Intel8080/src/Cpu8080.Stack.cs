//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intel8080
{
    public partial class Cpu8080
    {

        #region Stack

        /// <summary>
        /// Push 8-bit value to Stack
        /// </summary>
        /// <param name="val">Byte to push.</param>
        public void StackPushByte(byte val)
        {
            Bus.WriteMemory(--_regs.SP, val);
        }


        /// <summary>
        /// Push 16-bit value to Stack
        /// </summary>
        /// <param name="val">Word to push (high byte stored at higher address — i8080 little-endian push order).</param>
        public void StackPushWord(ushort val)
        {
            // i8080 uses little-endian (LSB first)
            byte lo = (byte)(val & 0xFF);
            byte hi = (byte)(val >> 8);

            Bus.WriteMemory(--_regs.SP, hi);
            Bus.WriteMemory(--_regs.SP, lo);
        }

        /// <summary>
        /// Pull 8-bit value from Stack
        /// </summary>
        /// <returns>Byte popped from the top of stack.</returns>
        public byte StackPopByte()
        {
            return Bus.ReadMemory(_regs.SP++);
        }

        /// <summary>
        /// Pull 16-bit value from Stack
        /// </summary>
        /// <returns>Word popped from the top of stack, assembled from two byte reads.</returns>
        public ushort StackPullWord()
        {
            // i8080 uses little-endian (LSB first)
            byte lo = Bus.ReadMemory(_regs.SP++);
            byte hi = Bus.ReadMemory(_regs.SP++);

            return (ushort)((hi << 8) | lo);
        }

        #endregion Stack
    }
}
