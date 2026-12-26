//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace RetroCore.CPU.Intel8080
{
    public partial class Intel8080Instructionset
    {
        #region PUSH

        /*
		PUSH B C5
			 D D5
			 H E5
			 PSW F5
		*/
        /// <summary>
        /// C5
        /// </summary>
        void PUSH_B()
        {
            StackPushByte(_regs.B);
            StackPushByte(_regs.C);
        }

        /// <summary>
        /// D5
        /// </summary>
        void PUSH_D()
        {
            StackPushByte(_regs.D);
            StackPushByte(_regs.E);
        }


        /// <summary>
        /// E5
        /// </summary>
        void PUSH_H()
        {
            StackPushByte(_regs.H);
            StackPushByte(_regs.L);
        }

        /// <summary>
        /// F5
        /// </summary>
        void PUSH_PSW()
        {
            StackPushByte(_regs.A);
            StackPushByte(_regs.getFlagsAsByte());
        }
        #endregion PUSH


        #region POP

        /*
		POP B C1
			D D1
			H E1
		  PSW F1
		*/
        /// <summary>
        /// C1
        /// </summary>
        void POP_B()
        {
            _regs.C = StackPopByte();
            _regs.B = StackPopByte();
        }

        /// <summary>
        /// D1
        /// </summary>
        void POP_D()
        {
            _regs.E = StackPopByte();
            _regs.D = StackPopByte();
        }


        /// <summary>
        /// E1
        /// </summary>
        void POP_H()
        {
            _regs.L = StackPopByte();
            _regs.H = StackPopByte();

        }

        /// <summary>
        /// F1
        /// </summary>
        void POP_PSW()
        {
            _regs.setFlags(StackPopByte());
            _regs.A = StackPopByte();
        }
        #endregion POP


        #region Other Stack
        /// <summary>
        /// E3
        /// Exchange HL with SP
        /// </summary>
        void XTHL()
        {
            byte tmp = _regs.L;
            _regs.L = _bus.ReadMemory(_regs.SP);
            _bus.WriteMemory(_regs.SP, tmp);

            tmp = _regs.H;
            _regs.H = _bus.ReadMemory((uint)(_regs.SP + 1));
            _bus.WriteMemory((uint)(_regs.SP + 1), tmp);

        }

        /// <summary>
        /// F9
        /// </summary>
        void SPHL()
        {
            _regs.SP = (ushort)(_regs.H << 8 | _regs.L);
        }

        #endregion Other Stack


        #region Stack

        /// <summary>
        /// Push 8-bit value to Stack
        /// </summary>
        /// <param name="val"></param>
        void StackPushByte(byte val)
        {
            _bus.WriteMemory(--_regs.SP, val);
        }


        /// <summary>
        /// Push 16-bit value to Stack
        /// </summary>
        /// <param name="val"></param>
        void StackPushWord(ushort val)
        {

            byte lo = (byte)(val & 0xFF);        // Little endian low byte
            byte hi = (byte)((val >> 8) & 0xFF); // Little endian high byte

            _bus.WriteMemory(--_regs.SP, hi);
            _bus.WriteMemory(--_regs.SP, lo);

        }

        /// <summary>
        /// Pull 8-bit value from Stack
        /// </summary>
        /// <returns></returns>
        byte StackPopByte()
        {
            return _bus.ReadMemory(_regs.SP++);
        }

        /// <summary>
        /// Pull 16-bit value from Stack 
        /// </summary>
        /// <returns></returns>
        ushort StackPullWord()
        {


            byte lo = _bus.ReadMemory(_regs.SP++);
            byte hi = _bus.ReadMemory(_regs.SP++);

            return (ushort)(lo | (hi << 8)); // Little endian word
        }

        #endregion Stack 
    }
}
