//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Security.Cryptography;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

/* 
	The logic just partially implemented.
	Need a solution for	 and button feedback

	See also chapter 4.3 The Display in the ND-06.014.2A EN ND-100 Reference Manual
	See also: https://www.ndwiki.org/wiki/ND-100_front_panel

	How to read and write to HW clock
	http://norsk-data.com/library/libsw/ND-HWCLCK-1-NO.pdf
 */
namespace RetroCore.CPU.ND100
{
    public class ControlPanel
    {

        CpuND100 _cpu;
        ControlPanelRegs _cpRegs;
        bool cpuControlPanelInitialized = false;

        public ControlPanel(CpuND100 cpu)
        {
            _cpu = cpu;
            _cpRegs = new ControlPanelRegs();
        }



        enum PanelLockKeyState
        {
            /// <summary>
            /// When placed in this position, the operator’s panel control switches are disabled. This is the normal position for an operating machine.
            /// Main power is applied to the computer.
            ///
            /// Note: Automatic restart may be initiated after power failure only if the lock key is switched in this position.
            /// </summary>
            LOCK,

            /// <summary>
            /// in this position the panel switches can be operated. Main power is applied to the computer.
            /// </summary>
            ON,

            /// <summary>
            /// in this position the main power is disabled. Stand-by voltage is applied to memory and display. This position will not be present (or valid) on machines delivered from January 1980.
            /// </summary>
            STANDBY
        }
        /// <summary>
        /// Variable to hold the KEY position in the Control Panel
        /// </summary>
        PanelLockKeyState cpuControlPanelLockKey = PanelLockKeyState.ON;

        enum StatusIndicators
        {
            /// <summary>
            /// Indicates that + 5V is present in the rack.
            /// </summary>
            PowerOn,

            /// <summary>
            /// Indicates that the CPU is running.
            /// </summary>
            RUN,

            /// <summary>
            /// OPCOM - OperatorCommunication.
            ///
            /// indicates that the operators communication microprogram is running. This light may also be lit in RUN mode by pressing the OPCOM button.
            /// (OPCOM and RUN are lit at the same time).
            /// The OPCOM light will always be lit when the computer is not running.
            /// 
            /// Note: When OPCOM and RUN are lit at the same time, input from the console terminal will only interact with the OPCOM microprogram. Output to console may come from OPCOM or the active program.
            /// </summary>
            OPCOM,

        }

        internal enum PanelButton
        {
            /// <summary>
            /// This is the MASTER CLEAR button used to force the computer system into a defined initialized state.
            /// First, the red and green indicator lamps on the CPU board will light up. Then the microprogram is forced to execute the master clear routine.
            /// This will also be executed when the MACL command is given to MOPC (refer to Section 4.2.2.1.1), when the CPU goes through the power up sequence,
            /// or when the bus line called MCL is activated by an interface.
            /// The master clear routine turns off the green indicator lamp, then the PIE register is cleared.The paging and interrupt systems are turned off.
            /// The paging system is set in REX mode. Subsequent memory examine functions with MOPC are set to 24 bit physical examine mode.
            /// The CPU self test microprogram is executed.If no errors are found, the green indicator lamp is lit, and the terminal interface on the CPU board(the MOPC terminal) is initialized to receive and transmit 7 bits and even parity.
            /// Parity is not checked by MOPC on input. An interrupt level change to level 0 is then executed. After this the CPU will be in stop mode
            /// </summary>
            MCL,

            /// <summary>
            /// This push button has the same effect as giving the STOP command to MOPC. The CPU will enter stop mode'and MOPC will be active.
            /// </summary>
            STOP,

            /// <summary>
            /// This push button has the same effect as writing $ or &amp; to MOPC. lts exact effect is determined by the setting of the ALD thumb-wheel switch on the CPU board.
            /// </summary>
            LOAD,

            /// <summary>
            /// OPCOM is always operative in stop mode. When the machine is running, pressing this button will allow the operator to use the CPU board terminal for operator communication.
            /// When the CPU is running, it will enable MOPC to read input from the terminal interface located on the CPU board.It will also inhibit input interrupts from this terminal,
            /// and disable the transfer of data from the terminal interface to any macro program(main memory program). The terminal interface will be in this state until the escape character is typed, or the CPU is stopped and restarted.
            ///
            /// When MOPC is entered a # is printed at the beginning of each line.
            /// </summary>
            OPCOM,
        }

        internal void InitialiseCpuPanel()
        {
            _cpu.regs.PANS = 0x8000; // Tell system there is a panel
            _cpu.regs.PANS |= 0x4000; // Set FULL ???
            cpuControlPanelInitialized = true;
        }

        /// <summary>
        /// Called from the main CPU loop to handle panel activities
        /// 
        /// </summary>
        internal void TickCpuPanel()
        {


            // TODO: Find out what to do, for now just never stay in STOP mode
            if (_cpu.regs.runState == Registers.STATE.STOP)
                _cpu.regs.runState = Registers.STATE.OPCOM;


            // To decide: Where will the input signals come from ?
            // Options:
            //   GUI element ? <= Generate Bitmap and run in RetroCore. Console in "command window" and/or tcp ?
            //   tcp socket ?

            // Implement button push

            // OPCOM => Enter OpCom mode
            // MCL => 

            // LOAD => autoboot ? based on ALD ?

            // STOP => cpuMode = Stopped ?
        }

        internal void ProcessPanelButton(PanelButton btn)
        {
            if (!cpuControlPanelInitialized) return;

            Logger.Log($"[TERMINAL] Button [{btn}] pressed", Logger.LogLevel.CPU);

            switch (btn)
            {
                case PanelButton.OPCOM:
                    _cpu.regs.runState = Registers.STATE.OPCOM;
                    break;
                case PanelButton.MCL:

                    // Do what?

                    break;
                case PanelButton.LOAD:
                    // Read regs.ALD
                    // autoboot ?

                    _cpu.regs.runState = Registers.STATE.RUN;
                    break;
                case PanelButton.STOP:
                    _cpu.regs.runState = Registers.STATE.STOP;
                    break;
                default:
                    break;
            }
        }


        enum PFUNC
        {
            Illegal,
            FutureExtenstion,
            MessageAppend,
            MessageControl,
            UpdateLowSeconds,
            UpdateHighSeconds,
            UpdateLowDays,
            UpdateHighDays,
        }
        /// <summary>
        /// Called from TRR logic when "TRR PANC" has been executed
        /// Process the command
        /// </summary>


        ///  PANS (READ)
        /// +-----------+--------+----------+-------+----+--------+------------+
        /// |	15      |  14    |  13		|   12  | 11 | 10-9-8 | 7    -   0 |
        /// +-----------+--------+----------+-------+----+--------+------------+
        /// |DISP.PRESS |INP PDY | RPAN VAL |PAN INT|  0 | PFUNC  |   RPAN     |
        /// +-----------+--------+----------+-------+----+--------+------------+

        ///  PANC (WRITE)
        /// +---+---+--------------+----+----+--------+------------+
        /// |15 | 14|  13		   | 12 | 11 | 10-9-8 | 7    -   0 |
        /// +---+---+--------------+----+----+--------+------------+
        /// | 0 | 0 | Read Request |N.A.|  0 | PFUNC  |   WPAN     |
        /// +---+---+--------------+----+----+--------+------------+

        internal void ProcessTerminalPanc()
        {
            if (!cpuControlPanelInitialized) return;

            PFUNC cmd = (PFUNC)((_cpu.regs.PANC >> 8) & 0b111);

            bool isReadRequest = (_cpu.regs.PANC & 1 << 13) != 0;

            ushort WPAN = (ushort)(_cpu.regs.PANC & 0xFF);
            ushort RPAN = 0;

            Logger.Log($"Processing terminal PANC. PANC= {cmd} IsRead={isReadRequest} WPAN={WPAN}", Logger.LogLevel.Device);

            // Update time from the Host realtime clock
            _cpRegs.UpdateMachineTime();


            switch (cmd)
            {
                case PFUNC.Illegal:
                    break;
                case PFUNC.FutureExtenstion:
                    break;
                case PFUNC.MessageAppend:
                    // TODO: Implement!
                    _cpu.regs.PANS = 0xd200;
                    break;
                case PFUNC.MessageControl:
                    // TODO: Implement!
                    _cpu.regs.PANS = 0xd300;
                    break;

                case PFUNC.UpdateLowSeconds:
                    if (isReadRequest)
                    {
                        _cpu.regs.PANS = 0xf400 | (_cpRegs.Seconds & 0xFF);
                    }
                    else
                    {
                        _cpRegs.Seconds = (ushort)((_cpRegs.Seconds & 0xff00) | WPAN);
                        _cpu.regs.PANS = 0xd400;
                    }

                    break;
                case PFUNC.UpdateHighSeconds:
                    if (isReadRequest)
                    {
                        _cpu.regs.PANS = 0xf500 | ((_cpRegs.Seconds >> 8) & 0xFF);

                    }
                    else
                    {
                        _cpRegs.Seconds = (ushort)((_cpRegs.Seconds & 0x00ff) | (WPAN << 8));
                        _cpu.regs.PANS = 0xd500;
                    }
                    break;
                case PFUNC.UpdateLowDays:
                    if (isReadRequest)
                    {
                        RPAN = (ushort)(_cpRegs.Days & 0x00ff);
                        _cpu.regs.PANS = 0xf600 | RPAN;
                    }
                    else
                    {
                        _cpRegs.Days &= 0xFF00;
                        _cpRegs.Days |= WPAN;
                        _cpu.regs.PANS = 0xd600;
                    }

                    break;
                case PFUNC.UpdateHighDays:
                    if (isReadRequest)
                    {
                        RPAN = (ushort)(_cpRegs.Days >> 8 & 0x00ff);
                        _cpu.regs.PANS = 0xf700 | RPAN;
                    }
                    else
                    {
                        _cpRegs.Days &= 0x00ff;
                        _cpRegs.Days |= (ushort)(WPAN << 8);
                        _cpu.regs.PANS = 0xd700;
                    }
                    break;
                default:
                    break;
            }

            Logger.Log($"Processing terminal PANC. Command = {cmd} Result={Numeric.Num2Str(_cpu.regs.PANS)}", Logger.LogLevel.Device);
        }

        /// <summary>
        /// Called from TRR logic when "TRR LMP" has been executed
        /// Process the command
        /// </summary>
        internal void ProcessTerminalLamp()
        {
            // 4.2.3.3.2

            if (!cpuControlPanelInitialized) return;

            Logger.Log($"Processing terminal LMP. LMP =  {_cpu.regs.LMP}", Logger.LogLevel.CPU);

        }

    }

    class ControlPanelRegs
    {

        /// <summary>
        /// Calculate HW clock info
        ///
        /// HW Clock contains an offset since 00:00:00 1.January 1979 (TBASE)
        /// The clock counts seconds and half-days (12 hours) from this time.
        /// </summary>
        internal void UpdateMachineTime()
        {
            DateTime TBASE = new DateTime(1979, 1, 1, 0, 0, 0);
            DateTime currentDate = DateTime.Now;

            // Sintran doesnt support Y2K (without patches) so stay in year before 2000...
            currentDate = currentDate.AddYears(-28); // 2023-20 = 1995


            // Seconds since midnight
            DateTime midnight = new DateTime(currentDate.Year, currentDate.Month, currentDate.Day, 0, 0, 0);


            // Calculate how many half-dayse since startdate
            TimeSpan difference = currentDate - TBASE;
            int daysDifference = (int)difference.TotalDays;

            Days = (ushort)daysDifference;
            Days = (ushort)(Days * 2); // Has to return the number of half days

            if (currentDate.Hour > 11) // Passed 12 hrs today ?
            {
                Days++; // another half day has passed.
                currentDate = currentDate.AddHours(-12); // Now counting seconds since noone.
            }

            // Calculate the time difference in seconds
            TimeSpan timeSinceMidnight = currentDate - midnight;
            int secondsSinceMidnight = (int)timeSinceMidnight.TotalSeconds;
            Seconds = (ushort)secondsSinceMidnight;

            Logger.Log($"TimeCalculation Days ={Days} seconds={Seconds}", Logger.LogLevel.Device);
        }

        public ControlPanelRegs()
        {
            UpdateMachineTime();
        }
        public ushort Seconds { get; set; }
        public ushort Days { get; set; }
    }
}
