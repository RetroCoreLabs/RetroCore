//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.Base;

namespace RetroCore.CPU.Intel8080
{
    public partial class Intel8080Instructionset
    {

        #region I/O
        /*
		OUT b D3
		IN b DB
		RIM 20
		SIM 30
		*/

        /// <summary>
        /// D3
        /// </summary>
        void OUT()
        {
            _bus.WriteIO((ushort)_regs.fetched!.OpcodeArgument, _regs.A);
        }

        /// <summary>
        /// DB
        /// </summary>
        void IN()
        {
            _regs.A = _bus.ReadIO((ushort)_regs.fetched!.OpcodeArgument);
        }

        /// <summary>
        /// 20 - 80C85B Specific
        /// RIM (Read Interrupt Mask) - This is a multipurpose instruction used to read the status of interrupts 7.5, 6.5, 5.5 and read serial data input bit.
        ///
        /// The instruction loads eight bits in the accumulator with the following interpretations:
        ///
        ///		SID I7.5 I6.5 I5.5 IE M7.5 M6.5 M5.5
        ///		
        ///		SID = Serial In Data
        ///		Ix.5 = Interrupt Pending
        ///		IE = Interrupt Enable Flag
        ///		Mx.5 = Interrupt Masks for external lines
        /// </summary>	
        void RIM()
        {
            if (_cpuType == Cpu8080.CpuType.Cpu8080) return; // NOP on 8080


            int result = 0;

            // RST5.5 masked ?
            if (_regs.IsInterruptMasked(Intel8080Registers.InterruptPin.RST5_5))
                result |= 1 << 0;

            // RST6.5 masked ?
            if (_regs.IsInterruptMasked(Intel8080Registers.InterruptPin.RST6_5))
                result |= 1 << 1;

            // RST7.5 masked ?
            if (_regs.IsInterruptMasked(Intel8080Registers.InterruptPin.RST7_5))
                result |= 1 << 2;


            // the IE flag is identical in function and level to the INTE pin on the 8080.
            // A 1 bit in this flag indicates that the entire interrupt system is enabled.
            if (_regs.InterruptEnable)
                result |= 1 << 3;


            // RST5.5 pending ?
            if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.RST5_5))
                result |= 1 << 4;

            // RST6.5 pending ?
            if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.RST6_5))
                result |= 1 << 5;

            // RST7.5 pending ?
            if (_regs.IsInterruptPending(Intel8080Registers.InterruptPin.RST7_5))
                result |= 1 << 6;

            //  read input and set bit 7 to 0 or 1 (SID)
            bool sid;
            if (_cpu.OnSerialInput != null)
            {
                sid = _cpu.OnSerialInput();
            }
            else
            {
                // Legacy wiring: the board answers SID on I/O port 0xFFFF.
                sid = _bus.ReadIO((ushort)0xFFFF) > 0;
            }
            if (sid)
                result |= 0x80;

            // RIM LOADS the accumulator. Until 2026-09-02 this was "A |= result", which left the old
            // accumulator bits in place; a "MOV B,M ; RIM ; ANI 80h ; JNZ" wait loop (TDV-2215 firmware)
            // then spun forever on any character with bit 7 set.
            _regs.A = (byte)result;


        }

        /// <summary>
        /// 30 - 80C85B Specific
        /// SIM (Set Interrupt Mask) - This is a multipurpose instruction and used to implement the 8085 interrupts 7.5, 6.5, 5.5, and serial data output.
        /// 
        /// The instruction interprets the accumulator contents as follows:
        ///		SOD SOE --- R7.5 MSE M7.5 M6.5 M5.5
        ///		
        ///		SOD = Serial Out Data
        ///		SOE = Serial Out Enable(enable SOD output)
        ///		R7.5= Reset(clear) RST 7.5 Interrupt
        ///		MSE = Mask Set Enable(1 to set new masks)
        ///		Mx.5= New RSTx.5 Mask Setting(1 to enable)
        ///		
        ///		Note: RST5.5, RST6.5, RST7.5 are masked by default. Masks must be cleared before use.
        /// </summary>
        void SIM()
        {
            if (_cpuType == Cpu8080.CpuType.Cpu8080) return; // NOP on 8080


            // Bit 3, "Mask Set Enable", if 1, set Mask registers
            if (((_regs.A >> 3) & 0x01) != 0)
            {
                _regs.SetInterruptMask(Intel8080Registers.InterruptPin.RST5_5, ((_regs.A >> 0) & 0x01) != 0);
                _regs.SetInterruptMask(Intel8080Registers.InterruptPin.RST6_5, ((_regs.A >> 1) & 0x01) != 0);
                _regs.SetInterruptMask(Intel8080Registers.InterruptPin.RST7_5, ((_regs.A >> 2) & 0x01) != 0);
            }


            // Reset RST7.5 if 1
            if (((_regs.A >> 4) & 0x01) != 0)
                _regs.ClearInterruptPending(Intel8080Registers.InterruptPin.RST7_5, true);

            // Bit 5 ignored

            // Bit 6 - "Serial out enable", if 1, send "SOD" to serial port
            if (((_regs.A >> 6) & 0x01) != 0)
            {
                //Uses port 0xFFFF which is hardcoded here as the CPU port. Must be detected specific.
                // Normal OUT uses only 8 bits, so it should be easy to dected.

                // _cpu.SendSerialBit((_regs.A >> 7) & 0x01);
                // send serial bit in 7
                if (_cpu.OnSerialOutput != null)
                {
                    _cpu.OnSerialOutput(((_regs.A >> 7) & 0x01) != 0);
                }
                else
                {
                    // Legacy wiring: the board takes SOD from I/O port 0xFFFF.
                    _bus.WriteIO(0xFFFF, (byte)((_regs.A >> 7) & 0x01));
                }
            }

        }


        #endregion I/O


        #region Control
        /*
		DI F3
		EI FB
		NOP 00
		HLT 76
		*/


        /// <summary>
        /// 0x00 NOP
        /// </summary>
        void NOP()
        {
            // Do nada
        }

        /// <summary>
        /// 0x76
        /// HLT - The CPU finishes executing the current instruction and halts any further execution.
        /// An interrupt or reset is necessary to exit from the halt state.
        ///
        /// The program counter contains the address of the next sequential instruction.
        ///
        /// If an 8080 HLT instruction is executed while interrupts are disabled, the only way to restart the processor is
        /// by application of a RESET signal.This forces the program counter to zero. The same is true of the 8085, except
        /// for the TRAP interrupt, which is recognized even when the interrupt system is disabled.
        /// 
        /// The processor can temporarily leave the halt state to service a direct memory access request.However, the processor
        /// reenters the halt state once the request has been serviced.
        ///
        /// A basic purpose for the HLT instruction is to allow the processor to pause while waiting for an interrupt from a
        /// peripheral device. However, a halt wastes processor resources and should be used only when there is no useful
        /// processing tisk available.
        /// </summary>
        void HLT()
        {
            _regs.stopMode |= StopMode.WAIT;
        }

        /// <summary>
        /// 0xFB
        /// EI - The interrupt enable flip-flop is set and all interrupts are enabled.
        /// This instruction is necessary to re-enable the interrupts(except TRAP).
        /// </summary>
        void EI()
        {
            _regs.InterruptEnablePending = true;  // Don't enable immediately (after current instruction)
                                                  //_regs.InterruptEnable = true;
        }

        /// <summary>
        ///  0xF3 DI
        ///  The interrupt enable flip-flop is reset and all the interrupts except the TRAP are disabled.
        /// </summary>
        void DI()
        {
            _regs.InterruptEnable = false;
        }

        #endregion Control

    }
}
