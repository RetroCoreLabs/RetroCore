//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

//--

//#define IOX_DETAIL_DEBUG
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

// Status:
//	Implemented:Almost all
// Missing
// * EXAM
// * DEPO
// Improve
// * MON (Enable Eventint to capture MON call, to let machine implementation (via CPU) override MON calls - to simulate SINTRAN
//
// Add more test code, especially for WAIT and IDENT
// Add MOPC logic somewhere so caling "OPCOM" actually has an impact


namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region System Control Instruction

        /*

		Chapter 3.2.3.1, page 3-56 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		
		+-----------+---------+
		|15  -   8  | 7  - 0  |
		+-----------+---------+
		|   MON     |  func   |
		+-----------+---------+
		

		*/


        /// <summary>
        /// MON - Monitor Call
        /// Format: MON&lt;number&gt;
        ///
        /// The instruction is used for monitor calls, and causes an internal interrupt to program level 14.
        /// The parameter&lt;number&gt; following MON must be specified between —200, and 177,
        /// 
        /// This provides for 256 different monitor calls.
        /// This parameter, sign extended, is also loaded into the T register on program level 14. (for MON calls below level 14)
        /// </summary>
        public void MON()
        {

            ushort monitor_number = (byte)(regs.fetched.OpCode & 0x1FF);

            // DIAGNOSTIC: census of the ND-100's OWN monitor calls (see DiagNd100MonCounts).
            //
            // WHY (B12, 2026-09-07): an ND-500 `MON 50B` is dispatched to the ND-100 system-monitor
            // process, which is supposed to perform the work and record a result. The measured
            // behaviour is that the process is resumed with NO result recorded and answers the
            // DEFAULT error `153B`. The question "was the call ever serviced at all" reduces to
            // "did the ND-100 itself ever execute the corresponding monitor call", and until now
            // there was no instrument for that at all - the ND-500 MON log covers only the ND-500
            // side, so a call that never reached the ND-100 and a call that reached it and failed
            // looked identical.
            //
            // One array increment per MON instruction; the array is only read when a run dumps it.
            if (monitor_number < CpuND100.DiagNd100MonCounts.Length)
            {
                CpuND100.DiagNd100MonCounts[monitor_number]++;
            }

            // Detail rows for ONE chosen call number: the census counts but cannot identify which
            // execution belongs to which caller, and a count is not an identification.
            if (monitor_number == CpuND100.DiagNd100MonDetailNumber
                && CpuND100.DiagNd100MonDetailLog.Count < CpuND100.DiagNd100MonDetailMax)
            {
                var dr = regs.currentRegisters;
                CpuND100.DiagNd100MonDetailLog.Add(
                    $"mon{System.Convert.ToString(monitor_number, 8)}B"
                    + $" #{CpuND100.DiagNd100MonCounts[monitor_number]}"
                    + $" PC=0o{System.Convert.ToString(regs.PC, 8)}"
                    // NOTE: no pcPA here. This runs in the Instructions partial class, which has no
                    // CpuND100 instance in scope, and DiagTranslatePcSafe is an instance method.
                    // PC + PIL + the parameter registers already distinguish one execution from
                    // another, which is all this row is for; translate afterwards if it is ever
                    // needed. Not worth contriving a back-reference for a diagnostic.
                    + $" PIL={regs.PIL}"
                    + $" A=0o{System.Convert.ToString((ushort)dr.A, 8)}"
                    + $" X=0o{System.Convert.ToString((ushort)dr.X, 8)}"
                    + $" T=0o{System.Convert.ToString((ushort)dr.T, 8)}"
                    + $" D=0o{System.Convert.ToString((ushort)dr.D, 8)}"
                    + $" B=0o{System.Convert.ToString((ushort)dr.B, 8)}");
            }

            // TODO: Find out if we should emulate some monitor calls to allow disk access in the local file system
            // IF (check some values) THEN
            // emulateMON(monitor_number)



            if (regs.PIL < 14)
            {
                // The field is loaded into the T register on level 14.
                // The higher byte of the T register is sign extended				
                regs.generalRegisters[14].T = monitor_number;
                if ((monitor_number & 1 << 8) != 0)
                    regs.generalRegisters[14].T |= 0xFF00;

            }

#if false // TODO: Add to system configuration - allow "sintran layer" to be enabled/disabled from commandline
			bool blnExecutedOK = false;

			if (cpu.sintran != null)
			{
				blnExecutedOK = cpu.sintran.ExecuteSintranMonitor(monitor_number);
			}
			if (blnExecutedOK)
				regs.PC++; // NO ERROR => SKIP RETURN
#else
            // MON-call tracing fires at Device level (not CPU): TraceMonitorCall already
            // filters to XMSG (MON 200) + HDLC (MON 201) only, so this is low-volume and
            // does NOT flood, while letting the XMSG/XROUT flow be captured in normal Device
            // logging (e.g. the ETH-II boot harness) without the full CPU-level firehose.
            // MON 60B (N500M) is recorded UNCONDITIONALLY - it is the only ND-100 -> ND-500 door,
            // and the trace below is gated on Device logging which the boot harness switches off.
            cpu.sintran?.RecordMon60(monitor_number, regs);

            // THIRD GATE, and the one that actually decides. The two lines above already say the
            // trace is "gated on Device logging which the boot harness switches off" - that is why
            // RecordMon60 sits outside it. Widening the DataCommunication filter inside
            // TraceMonitorCall therefore changed NOTHING on its own: the call was never made.
            // ND100_MON_TRACE_ALL=1 opts in here as well, so all three gates come off together.
            if (Logger.IsLogEnabled(Logger.LogLevel.Device) || Sintran.SintranLayer.s_traceAllMonitorCalls)
                cpu.sintran?.TraceMonitorCall(monitor_number, regs);


            ((CpuND100)cpu).InternalInterruptLvl14(CpuND100.InternalInterrupt.MONITOR_CALL, monitor_number, regs.PC, $"MON {Numeric.Num2Str(monitor_number)}"); /* Monitor Call */
#endif

#if __NO_ABSTR_TRANSLATION_
			// Temp workaround to get SII H to work with BigDisk
			if (monitor_number == 0x59) // MON 131 ABSTR
			{
				//Debug.Assert(false);
				// A has the address to a parameter list
				// 

				switch(regs.currentRegisters.T)
				{
					case 0x240: // 1100 - SMD 15MHZ Controller on IOX 1540
						break;

					//case 0x294: // 1224 WDD controller on IOX 500
					//case 0x265: // 1145 Floppy disk DMS controller on IOX 1560
					

					case 0x241: // 1101
					case 0x24F: // 1107
						Logger.Log($"Mapping ABSTR LOGICAL={Numeric.Num2Str(regs.currentRegisters.T)} to 1100",Logger.LogLevel.Device);
						regs.currentRegisters.T = 0x240;
						break;
					default:
						Logger.Log($"ABSTR LOGICAL={Numeric.Num2Str(regs.currentRegisters.T)}", Logger.LogLevel.Device);
						//regs.currentRegisters.T = 0x240;
						break;
				}

				
			}
#endif



        }

        /// <summary>
        /// IOT - the NORD-1 / NORD-10 I/O-transfer instruction (opcode range 0160000-0163777).
        /// </summary>
        /// <remarks>
        /// <para>
        /// Format: <c>IOT number</c>, code <c>160 nnn</c> - a 5-bit opcode (11100) plus an 11-bit
        /// device-register address. That address field is bit-for-bit the SAME field IOX (0164000)
        /// uses, so IOT is dispatched to the identical device path; only the opcode base differs.
        /// </para>
        /// <para>
        /// The ND-110 microcode listing notes "IOT - INSTRUCTION IS PRIVILEGED WHEN RING = 0 OR 1
        /// AND ILLEGAL WHEN RING = 2 OR 3". This was previously implemented literally, so IOT could
        /// never do anything but trap to level 14. That breaks real software: old ND programs that
        /// predate IOX still issue IOT, notably QED 4.3, whose file-open / file-write path executes
        /// <c>IOT 1042</c> (opcode 161042) and died with "ERROR 24 ... ILLEGAL INSTRUCTION". The
        /// reference emulator nd100x (ndfunc_iot, src/cpu/cpu_instr.c) routes IOT through the normal
        /// device dispatch for exactly this reason, and QED works there.
        /// </para>
        /// <para>
        /// The ring check itself is not done here: the instruction is registered with priv:true, so
        /// CpuND100.Execute has already run CheckPriv() (rings 2/3 allowed, or PONI off) and raised
        /// PRIVILEGED_INSTRUCTION on failure - the same gate IOX and IOXT go through.
        /// </para>
        /// </remarks>
        void IOT()
        {
            // Identical device dispatch to IOX. FetchedInstruction.IOAddress was filled in during
            // fetch (OpCode & 0x07FF) because IOT is registered as InstrType.IOInstruction.
            IOX();
        }

        #region Interrupt Control Instructions

        public void IDENT_PL10()
        {
            doIdent(10);
        }
        public void IDENT_PL11()
        {
            doIdent(11);
        }
        public void IDENT_PL12()
        {
            doIdent(12);
        }
        public void IDENT_PL13()
        {
            doIdent(13);
        }

        void doIdent(byte level)
        {

#if IOX_DETAIL_DEBUG
			Logger.Log($"DoIdent {level}", Logger.LogLevel.Device);
#endif
            // Use machine-level IDENT handler if set (new SystemBus path)
            // Otherwise fall back to legacy IOPort event path
            int id;
            if (cpu.OnIdentIODevice != null)
            {
                id = cpu.OnIdentIODevice(level);
            }
            else
            {
                // Legacy path through IOPort events (used when OnIdentIODevice is not wired)
                id = cpu.IOPort.IdentIOPort(level);
            }

            if (id >= 0)
            {
                regs.currentRegisters.A = (ushort)id;
#if IOX_DETAIL_DEBUG
				Logger.Log($"DoIdent {level} = {id}", Logger.LogLevel.Device);
#endif
            }
            else
            {
#if IOX_DETAIL_DEBUG
				Logger.Log($"DoIdent {level} FAILED", Logger.LogLevel.Device);
#endif

                // If IDENT is executed without an interrupting device to service, the A register is unchanged (ND-06.029.1 EN, page 125)
                // BUT!!!
                // But if we return with a nonezero here, the CONFIGURE:TEST program hangs at a loop starting at 75071
                regs.currentRegisters.A = 0;

                // Not found, trigger IO error
                cpu.InternalInterruptLvl14(CpuND100.InternalInterrupt.IOX_ERROR, level, regs.PC, $"Ident Lvl {level}");

            }

        }

        #endregion Interrupt Control Instructions


        #region Memory Management Control Instructions


        /// <summary>
        /// Turn on interrupt system
        /// </summary>
        public void ION()
        {
            //Logger.Log("ION", Logger.LogLevel.CPU);
            regs.IONI = true;
            regs.checkit = true;
        }

        /// <summary>
        /// IOF - Turn off interrupt system
        /// </summary>
        public void IOF()
        {
            //Logger.Log("IOF", Logger.LogLevel.CPU);
            regs.IONI = false;
        }

        /// <summary>
        /// PON - Memory management on
        /// Code: 150 410
        ///
        /// Format: PON
        ///
        /// This instruction should only be used with the interrupt system on and with the necessary internal hardware status interrupts enabled.
        /// The page index tables and the PCR registers should be initialized before PON is executed.
        ///
        /// The PON instruction is privileged.
        ///
        /// The instruction executed after the PON instruction will use the page index table specified by PCR.
        ///
        /// Programs executing in ring 3 will access shadow memory even when pagin is on. All other rings access main memory.
        /// 
        /// </summary>
        public void PON()
        {
            regs.PONI = true;
        }

        /// <summary>
        /// POF - Memory management off
        /// Code: 150 404
        ///
        /// Format: POF
        ///
        /// This instruction is a privileged instruction and may only be executed if the ring bits are 11 (3) or 10 (2).
        /// The instruction will turn off the memory management system, and the next instruction will be taken from a physical address in lower 64K, the address following the POP instruction.
        ///
        /// The CPU will be in an unrestricted mode without any hardware protection features, i.e.,all instructions are legal and all memory ”available”. POF is privileged.
        /// </summary>
        public void POF()
        {
            regs.PONI = false;
        }

        /// <summary>
        /// PION - Memory management and interrupt system on
        /// Code: 150 412
        ///
        /// Format: PION
        ///
        /// The PION instruction will turn on both the memory management system and the interrupt system.
        /// Refer to lON and PON. PION is privileged.
        /// </summary>
        public void PION()
        {
            //Logger.Log("PION", Logger.LogLevel.CPU);
            regs.IONI = true;
            regs.PONI = true;
        }

        /// <summary>
        /// PIOF - Memory management and interrupt system off
        /// Format: PIOF
        ///
        /// Code: 150 405
        ///
        ///
        /// The PlOF instruction will turn off both the memory management and interrupt systems.
        /// Refer to IOF and POF.
        ///
        /// PIOF is privileged.
        /// </summary>
        public void PIOF()
        {
            //Logger.Log("PIOF", Logger.LogLevel.CPU);
            regs.IONI = false;
            regs.PONI = false;

        }

        /// <summary>
        /// Set extended address mode
        ///
        /// The SEX instruction will set the pagin system in a 24-bit address mode instead of a 19-bit address mode.
        /// A physical addres space up to 16 MWords will then be available.
        ///
        /// Bit number 13 in the status register is set to one, indicating the extended address mode.
        /// </summary>
        public void SEX()
        {
            regs.SEXI = true;
            //Logger.Log("SEXI!!", Logger.LogLevel.CPU);
        }

        /// <summary>
        /// Reset extended address mode
        /// The REX instruction will reset the extended address mode (24 bits) to normal address mode (19 bits).
        /// This implies that 512KWords of physical address space is now available. It also implies FOUR page tables.
        ///
        /// Bit number 13 in the status register is reset, indicating normal address mode.
        /// This mode is compatible with NORD-10/S
        /// </summary>
        public void REX()
        {
            regs.SEXI = false;
            //Logger.Log("SEXI = FALSE", Logger.LogLevel.CPU);
        }

        /// <summary>
        /// Start MOPC
        /// </summary>
        public void OPCOM()
        {
            regs.runState = Registers.STATE.OPCOM;
        }

        /// <summary>
        /// Wait
        /// Code: 151 000
        /// Format: WAIT&lt;number&gt;
        ///
        /// The WAIT instruction will cause the computer to stop if the interrupt system is not on.
        /// The program counter will point to the instruction after the WAIT.
        /// 
        /// In this programmed wait, the RUN lamp on thefront panel is switched off. To start the program in the instruction after the WAIT, type ! (exclamation mark) on the console terminal.
        ///
        /// If the interrupt system is on, WAIT will cause exit from the program level now operating, the corresponding bit in PID is reset,
        /// and the program level with the highest priority will be entered, which normally will then have a lower priority than the program level which executes
        /// the wait instruction.Therefore, the WAIT instruction means ”give up priority”.
        ///
        /// If there are not interrupt requests on any program level when the WAIT instruction is executed, program level zero is entered.A WAIT instruction on program level zero is ignored.
        ///
        /// Note that it is legal to specify WAIT followed by a number less than 4008. This may be useful detect in which location the program stopped.
        /// The WAIT instruction is displayed at the operator’s panel, IR register.
        ///
        /// The WAIT instruction is privileged.
        /// </summary>
        public void WAIT()
        {
            if (!regs.IONI)
            {
                // If the interrupt system is OFF
                // The ND-110 stops with the program counter (P register) pointing at the instruction after the WAIT and the front panel RUN indicator is turned off.
                // To restart the system, type ! on the console terminal
                Logger.Dbg("");
                Logger.Dbg($"WAIT instruction ran with IONI off. CPU stopped after the WAIT instruction. RUN indicator is off.");
                Logger.Dbg("");
                Logger.Dbg("#");
                regs.runState = Registers.STATE.OPCOM; // enter OPCOM mode!
                return;
            }

            if (regs.PIL == 0)
            {
                // cant go lower
                return;
            }

            int mask = ~(1 << regs.PIL);

            regs.PID &= mask; // Give up this level
            regs.checkit = true;
        }



        #endregion Memory Management Control Instructions


        #region Physical memory access EXAM and DEPO
        //Examine and Deposit
        public void EXAM()
        {
            regs.currentRegisters.T = (ushort)cpu.ExaminePhysicalMemory((uint)((regs.currentRegisters.A & 0xFF) << 16 | regs.currentRegisters.D), true);
        }
        public void DEPO()
        {
            cpu.DepositPhysicalMemory((uint)((regs.currentRegisters.A & 0xFF) << 16 | regs.currentRegisters.D), (ushort)regs.currentRegisters.T, true);
        }
        #endregion Physical memory access EXAM and DEPO

        #endregion System Control Instruction


        #region Writable Control Store Instructions

        /// <summary>
        /// LWCS
        /// Code 143 500
        /// </summary>
        void LWCS()
        {
            // LWCS is a no-operation on the ND-110
            // The ND-110 is software compatible but nor microcode compatible and writing to the writable control store has no meaning in the ND-110.
            // A no-operation is executed so that programs written for the ND-100 and NORD-10 can contue

            // do NOP
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"LWCS P={Numeric.Num2Str(regs.currentRegisters.P)} A={Numeric.Num2Str(regs.currentRegisters.A)} X={Numeric.Num2Str(regs.currentRegisters.X)}", Logger.LogLevel.CPU);

        }
        #endregion Writable Control Store Instructions

        #region IOInstructions

        /// <summary>
        /// IOX - Input/Output Execute
        /// Code: 164 000
        /// Format: I0X &lt;device register address&gt;
        ///
        /// The &lt;device register address&gt; is 11 bit. Bit 0 gives the direction of the transfer:
        ///			if 0 - input (from device to CPU)
        ///			if 1 - output (from CPU to device)
        ///
        /// All transfers between the ND-100 and external devices are controlled by using the IOX instruction.
        /// The IOX instruction is loaded into the instruction register, IR, of the CPU.
        ///
        /// The CPU in its turn generates the Input/Output timing and enables the selection of the appropriate device,
        /// which is specified by its device register address, &lt;device register address&gt;, bits 0-10.
        ///
        /// These 11 bits define an upper limit of 2048 device register addresses to the number of registers that may be addressed.
        /// Different devices will, however, require different numbers of device register addresses.
        /// Thus, the maximum number of physical devices that may be connected will depend on the specified configuration of devices.
        ///
        /// Simple devices will usually require at least three different instructions (device register addresses), write control register,
        /// read status register, and read or write data buffer register.
        ///
        /// More complex devices like magnetic tape units may need up to eight instructions.
        /// Instructions for the same device are assigned successive device register addresses.
        ///
        /// ND-110 microcode shows that the IOX instruction
        ///		* Loads Address into R1 (which is a part of the opcode or in the T register for IOXT)
        ///		* Loads A register into command COMM,IOX (I am guessing A is written to DBR)
        ///		* Inputs from DBR to A register.
        ///
        /// The IOX instruction is privileged.
        /// </summary>
        public void IOX()
        {
            RemapIO();

            if ((regs.fetched.IOAddress & 1) == 0) // Read
            {
#if IOX_DETAIL_DEBUG
				if (regs.decodedOpCode.IOAddress>200)
					Logger.Log($"IOX READ ({Numeric.Num2Str(regs.decodedOpCode.IOAddress)})", Logger.LogLevel.Device);
#endif
                // Use SystemBus for 16-bit IO operations
                if (bus.ReadIOWord(regs.fetched.IOAddress, out ushort value))
                {
                    regs.currentRegisters.A = value;
                }
                else
                {
                    // Device not found - trigger IO error
                    cpu.InternalInterruptLvl14(CpuND100.InternalInterrupt.IOX_ERROR, regs.fetched.IOAddress, regs.PC, $"IOX READ {Numeric.Num2Str(regs.fetched.IOAddress)}");
                }
            }
            else // Write
            {
#if IOX_DETAIL_DEBUG
				if (regs.decodedOpCode.IOAddress > 200)
					Logger.Log($"IOX WRITE ({Numeric.Num2Str(regs.decodedOpCode.IOAddress)})", Logger.LogLevel.Device);
#endif
                // Use SystemBus for 16-bit IO operations
                if (!bus.WriteIOWord((uint)regs.fetched.IOAddress, (ushort)regs.currentRegisters.A))
                {
                    // Device not found - trigger IO error
                    cpu.InternalInterruptLvl14(CpuND100.InternalInterrupt.IOX_ERROR, regs.fetched.IOAddress, regs.PC, $"IOX WRITE {Numeric.Num2Str(regs.fetched.IOAddress)}");
                }
            }
        }
        public void IOXT()
        {
            regs.fetched.IOAddress = regs.currentRegisters.T;

            // Some registers are mapped via IO
            if (UpdateMemoryIO()) return;

            RemapIO();

            if ((regs.fetched.IOAddress & 1) == 0) // Read
            {
#if IOX_DETAIL_DEBUG
				if (regs.decodedOpCode.IOAddress > 200)
					Logger.Log($"IOXT READ ({Numeric.Num2Str(regs.decodedOpCode.IOAddress)})", Logger.LogLevel.Device);
#endif
                // Use SystemBus for 16-bit IO operations
                if (bus.ReadIOWord((uint)regs.fetched.IOAddress, out ushort value))
                {
                    regs.currentRegisters.A = value;
                }
                else
                {
                    // Device not found - trigger IO error
                    cpu.InternalInterruptLvl14(CpuND100.InternalInterrupt.IOX_ERROR, regs.fetched.IOAddress, regs.PC, $"IOXT READ {Numeric.Num2Str(regs.fetched.IOAddress)}");
                }
            }
            else // Write
            {
#if IOX_DETAIL_DEBUG
				if (regs.decodedOpCode.IOAddress > 200)
					Logger.Log($"IOXT WRITE({Numeric.Num2Str(regs.decodedOpCode.IOAddress)})", Logger.LogLevel.Device);
#endif
                // Use SystemBus for 16-bit IO operations
                if (!bus.WriteIOWord((uint)regs.fetched.IOAddress, (ushort)regs.currentRegisters.A))
                {
                    // Device not found - trigger IO error
                    cpu.InternalInterruptLvl14(CpuND100.InternalInterrupt.IOX_ERROR, regs.fetched.IOAddress, regs.PC, $"IOXT WRITE {Numeric.Num2Str(regs.fetched.IOAddress)}");
                }
            }
        }


        /// <summary>
        /// Check if the IO address points to special "in memory" registers
        ///
        /// Addresses from 100000 - 100777, are used to specify system control registers which have to be accessed via the ND-100 bus.
        /// An example is the Error Correction Control Register (ECCR), physically located on the memory modules.
        ///
        /// EXCEPTION: Octobus interfaces use addresses 100400-100437 (0x8100-0x811F) which are device addresses,
        /// not memory control registers. These are handled by NDBusOctobus via regular NDBUS device routing.
        /// </summary>
        /// <returns>true if handled as system control register, false to continue to NDBUS device handling</returns>
        private bool UpdateMemoryIO()
        {
            if ((regs.fetched.IOAddress < 0x8000) || (regs.fetched.IOAddress > 0x81FF))
                return false;

            // Octobus interfaces: 100400-100437 (0x8100-0x811F) - handled by NDBusOctobus, not here
            if (regs.fetched.IOAddress >= 0x8100 && regs.fetched.IOAddress <= 0x811F)
                return false;

            switch (regs.fetched.IOAddress)
            {
                case 0x804D:  // 100115
                              // By disabling this register ECCR teste vill say that there is no ECCR memory. Which is a benefit, then it can't fail :)
                              // Test #5 in "MEMORY - Version: D00 - 1986-10-30" fails, because it expects and interrupt - but at the moment I dont know why..
                              // TODO:Fix this ECCR bug
                    regs.SetECCR((ushort)regs.currentRegisters.A);
                    return true;
                default:
                    Logger.Log($"Unexpected system control register IOXT via NDBUS: ({Numeric.Num2Str(regs.fetched.IOAddress)})", Logger.LogLevel.Device);
                    break;
            }
            return false;
        }
        #region HACK to MAP RACK CONTROLLER

        /// <summary>
        /// This hack is neccesary because som TPA programs think the console is at 0000. Probably missing by 0300 ad DEVice no.
        /// </summary>
        private void RemapIO()
        {
            switch (regs.fetched.IOAddress)
            {
                case 0:
                    regs.fetched.IOAddress = 0xC0; // 300; // Read data
                    break;
                case 5: // MY TPE
                    regs.fetched.IOAddress = 0xC5; // 305; //IOX1_WriteDataBuffer;
                    break;
                case 2:
                    regs.fetched.IOAddress = 0xC2; // 302; //IOX2_ReadStatusRegister => Terminal status 302
                    break;

            }
        }
        #endregion HACK to MAP RACK CONTROLLER

        #endregion IOInstructions

        #region Undocumented Instructions

        /// <summary>
        /// GECO - Undocumented
        /// Code: 0142700
        /// Format: GECO  &lt;??&gt;
        /// </summary>
        void GECO()
        {
            // Microcode listing lists this instruction from micro address 004000. Page 99 in the PDF document "MICROPROGRAMLISTNING FOR ND-110_32 BIT VERSION K-Gandalf-OCR"
            // Page 134 listes the GECO offset address as 7427, assuming it is means opcode 1_427_nnn

            // https://www.ndwiki.org/wiki/GECO
            /*
			GECO is a customer-specifed instruction which appears to be included as part of the standard instruction set from ND-100/CE and later.
			The name comes from the customer, GECO (Geophysical Company of Norway).

			SINTRAN III version L, and probably version K and possibly earlier, tests for GECO as part of the startup.
			From this it looks like the registers B, D, A, and X are all used as input parameters. When all are set to 0 the instruction seems to do nothing.
			*/
        }

        /// <summary>
        /// GECOX - Undocumented
        /// Code: 0142100 
        /// Format: GECOX  &lt;??&gt;
        /// </summary>
        void GECOX()
        {
            // wtf ?
            // Microcode listing lists this instruction from micro address 004021. Page 99 in the PDF document "MICROPROGRAMLISTNING FOR ND-110_32 BIT VERSION K-Gandalf-OCR"
            // Page 134 listes the GECOX offset address as 7421, assuming it is means opcode 1_421_nnn
        }

        /// <summary>
        /// VERSN - ND110 SPECIFIC
        /// This instruction is used to read the version of the ND-110 CPU installed.
        ///
        /// Three registers are loaded simultaneously with information in the following format:
        /// A  (the manual calls bits 15-4 "print version"; the microcode shows it is really four fields)
        ///  +--------+----------+---+----------+------+
        ///  |15 -- 13| 12 --  8 | 7 | 6  --  4 |3 -- 0|
        ///  +--------+----------+---+----------+------+
        ///  |PRINT NO| ECO LEVEL| CX|PRINT REL.| ALD  |
        ///  +--------+----------+---+----------+------+
        ///  PRINT NO   : 3-bit board print code; 101 binary =&gt; print 3202 (ND-120 microcode comment)
        ///  ECO LEVEL  : the five ECO straps 5..9 on the CPU board (bit 8 = strap 9 ... bit 12 = strap 5)
        ///  CX         : 1 =&gt; high speed / CX fitted
        ///  PRINT REL. : 3-bit print-release code; 100 binary =&gt; release "D"
        ///  ALD        : the 4-bit ALD switch code
        ///
        /// T
        ///  +-------------------------------+
        ///  | 15                           0|
        ///  +-------------------------------+
        ///  |     Microprogram version      |
        ///  +-------------------------------+
        ///
        /// D
        ///  +---------+---------------------+
        ///  | 15     8| 7       -          0|
        ///  +---------+---------------------+
        ///  |         | Installation nunber |
        ///  +---------+---------------------+
        ///
        ///  The installation number of the CPU is 16 bytes long
        ///
        ///  The VERSN instruction can only load one byte of the installation number into the D register at each time it is executed.
        ///  The A register is used to address the sixteen bytes
        ///
        ///  To read a byte of the installation number the A register must be loaded with an installation byte address before the VERSN instruction is executed.
        ///  The address of the byte to be read us guven the value of bits 8-11 in the A register (equivalentto bytes 0-16).
        ///  To read the complete installation number both the A register bit field must be incremented and the VERSN instruction executed sixteen times
        ///
        ///  Affects: A, T, D
        ///  Page 97, ND-06029-1-EN ND-110 Instruction Set.PDF
        /// </summary>
        ///

        // The three reported identity values are NO LONGER static fields here.
        //
        // They used to be:
        //   //static private byte[] installation_number = { 0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F };
        //   static private byte[] installation_number = { 0x01, 0x04, 0x00, 0x01, 0x07, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01, 0x01 }; //  040171 = CPU?
        //   static private int microcode_version = 0x0708;  // During SINTRAN boot will load new microcode, but it must be minimum 013. Read from "control store" address 0100 for new microcode to load
        //   static private int print_version = 0x80C;
        //
        // Two defects came with that:
        //   1. installation_number had only 15 entries but the A-register byte index is a full 4-bit
        //      field (0..15), so reading the 16th byte threw IndexOutOfRangeException.
        //   2. 'static' meant every emulated machine in the process shared one identity.
        //
        // They now live per-CPU-instance on CpuND100 (VersnInstallationNumber / VersnMicroprogramVersion /
        // VersnPrintVersion), are 16 bytes wide, and are configurable per machine before boot through
        // ND100Machine.SetCpuConfigValue("installation_number" / "microcode_version" / "print_version").
        // The defaults on CpuND100 are EXACTLY the values listed above, so behaviour is unchanged when
        // nothing is configured. The "minimum microcode 013" constraint above is now enforced/documented
        // by the machine-level config validation.

        void VERSN()
        {
            // A bits 8-11 select which of the SIXTEEN installation-number bytes to return in D.
            int offset = (regs.currentRegisters.A >> 8) & 0x0F;

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"Reading VERSN. Offset = {offset} P={Numeric.Num2Str(regs.currentRegisters.P)} A={Numeric.Num2Str(regs.currentRegisters.A)} X={Numeric.Num2Str(regs.currentRegisters.X)}", Logger.LogLevel.CPU);


            regs.currentRegisters.D = cpu.VersnInstallationNumber[offset];

            // A is a BIT-FIELD, not a flat number. The ND-120 VERSN microcode says so verbatim - it XORs
            // the raw ALD-register read with ARG 40377 and comments the result
            // (nd-120\Code\Microcode\ND-120-DELILAH-L.LISTING.txt:128-129):
            //   "INVERT BIT 0-3 (ALD), BIT 4-6 (PRINT RELEASE), BIT 7 (CX); BIT14 (PRINT NO)"
            //   "BIT7=1 => HIGH SPEED, BIT 15-13=101 => 3202"
            // so what the guest sees is:
            //   bits 15-13 PRINT NUMBER, bits 12-8 ECO LEVEL straps, bit 7 CX/high-speed,
            //   bits 6-4 PRINT RELEASE, bits 3-0 ALD switch code.
            // The ND-110 microcode (ND-110-RASK.LISTING.TXT:123-128) XORs with octal 17 only, i.e. it
            // inverts just the ALD nibble and passes bits 4-15 straight through from its board's ALD
            // register - the same layout, different strap values.
            // RetroCore stores the POST-XOR field values on the CPU, so they are assembled directly here.
            // All four fields are configurable ("print_number" / "eco_level" / "print_release" and the
            // legacy composite "print_version").
            //
            // WAS: (cpu.VersnPrintVersion << 4) | (regs.ALD & 0x0F) with print_version defaulting to
            // 0x80C. That produced A = 0x80C0, whose bits 15-13 are 100 (not a code TPE knows), which is
            // exactly why TPE INSTRUCTION printed "Print number.........: ????".
            regs.currentRegisters.A = (ushort)(((cpu.VersnPrintNumber & 0x07) << 13)
                                             | ((cpu.VersnEcoLevel & 0x1F) << 8)
                                             | ((cpu.VersnCxHighSpeed ? 1 : 0) << 7)
                                             | ((cpu.VersnPrintRelease & 0x07) << 4)
                                             | (regs.ALD & 0x0F));

            // INVESTIGATED 2026-07-20 -- "SINTRAN prints CPU TYPE: 110 on an ND-120/CX": that is CORRECT
            // and is NOT a VERSN defect.
            // The boot banner's "CPU TYPE" / "CPU NUMBER" are HWINFO(2) / SYSNO, which SINTRAN takes from
            // the BACK-WIRING PROM via GCPUNR (PH-P2-OPPSTART.NPL:3542-3570, magic 52652B at INF3), and
            // which otherwise keep the values the system-generation tool baked into the SINTRAN image.
            // They never come from VERSN. The documented HWINFO(2) system-type codes are 100 / 102 / 500 /
            // 502 / 5561 - there is NO "120" system-type code at all, so no VERSN value could ever make the
            // banner say 120. (Sources: NDInsight SINTRAN\SINTRAN Structures\SINTRAN-STRUCTURES.md HWINFO(2)
            // section; DOCS\ND_CPU_SYSTEM_TYPE_CODES_REFERENCE.md sections 6 and 8.1, which record HWINFO(2)
            // as purely informational with no OS control-flow branch found.)
            // The ND-120 identity that DOES matter is HWINFO(0), which SYSEVAL derives by probing and by
            // VERSN's T bit 15 ("IF T BIT 17 THEN A+1000=:CHWINFO"), and that path works - TPE INSTRUCTION
            // reports "CPU type.............: ND-120/CX" on the same machine.
            //
            // T = microprogram version. SINTRAN's SYSEVAL (PH-P2-OPPSTART) distinguishes the ND-120 from
            // the ND-110 by T bit 15 (octal bit 17): SET => ND-120, CLEAR => ND-110 (plan §7a.1). The
            // ND-120 is instruction-set-identical to the ND-110/CX, so only this identity bit differs.
            // Bit 15 is NEVER taken from configuration - the CPU TYPE always wins, so a configured
            // microcode_version can only supply bits 0-14 (see CpuND100.VersnMicroprogramVersion).
            ushort microVer = (ushort)(cpu.VersnMicroprogramVersion & 0x7FFF);
            if (cpu.cpuType == CpuND100.CpuType.ND120CX)
                microVer |= 0x8000; // bit 15 => ND-120
            regs.currentRegisters.T = microVer;

        }
        #endregion Undocumented Instructions
    }
}
