//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

// ND-110 MOPC (Micro Operator Communication) emulation.
//
// Refactored to match the actual ND-110 microcode behavior as documented in
// opcom-commands.md (derived from ND-110-RASK.LISTING.TXT microcode analysis).
//
// The MOPC is implemented as a non-blocking state machine driven by TickOpcom(),
// which is called from the CPU's main loop when runState is OPCOM or STOP.
//
// Character input model matches the microcode:
//   - Octal digits (0-7): accumulated into octalNumber (like OCTNR register)
//   - Letters (A-Z): accumulated into letterBuffer (like SCRAM register)
//   - Special characters: dispatch to command handlers immediately
//   - '/' triggers examine based on accumulated letters and digits
//   - CR triggers command execution or deposit based on context
//
// BPUN binary loader implemented as a non-blocking state machine matching
// the ETLO1/SEEK/SIKI/EXFOU/BIN/STLP microcode flow.

namespace RetroCore.CPU.ND100
{
    public class OpCom
    {
        private CpuND100 _cpu;

        public OpCom(CpuND100 cpu)
        {
            _cpu = cpu;
        }

        #region External Panel API

        // These properties model the physical controls and switches on the ND-100 operator panel
        // and CPU card. External code (machine setup, UI, test harness) can set these to control
        // boot behavior, lock state, and auto-start configuration.
        //
        // On real hardware:
        //   - EAUTO is derived from the EAUTO~ signal on the CPU board IOR bit 13
        //   - LOCK is from the key switch on the operator panel (LOCK/ON/OFF positions)
        //   - ALD is the Automatic Load Descriptor thumbwheel switch on the CPU card (0-15)
        //   - Panel buttons (STOP, LOAD, OPCOM, MCL) are momentary switches

        /// <summary>
        /// ALD (Automatic Load Descriptor) switch value (0-15).
        /// Position 12 = SMD disk boot, 13 = Winchester boot, 14 = floppy boot, etc.
        /// Readable via internal register I12.
        /// See OPCOM-COMMAND-REFERENCE.md "ALD Switch Position Table" for full mapping.
        /// </summary>
        public int ALD
        {
            get => _cpu.regs.ALD;
            set => _cpu.regs.ALD = (ushort)value;
        }

        // =====================================================================================
        // ALD (Automatic Load Descriptor) Vector Table
        //
        // From microcode ALDVC at CS 003560-003577 (ND-110-RASK.LISTING.TXT).
        // 16 entries indexed by the thumbwheel switch position on the CPU card.
        // Each entry is a load code value that encodes device address + boot behavior.
        //
        // Load code bit fields:
        //   Bits 0-12:  Device address (e.g. 1560₈ = floppy, 1540₈ = SMD, 500₈ = Winchester)
        //   Bit 13:     Load format: 0 = BPUN binary, 1 = mass storage bootstrap
        //   Bit 15:     Start behavior: 0 = load and run from 020₈, 1 = load only (stay stopped)
        //
        // When $ or & is typed without a device number, or the LOAD button is pressed,
        // the ALD value is used as the load code. The microcode ALDLO routine reads
        // the ALD switch via IDBS,ALD, uses it as an index into this vector table,
        // and uses the returned value as the load code for LOAD1.
        //
        // Thumbwheel position numbering: The physical thumbwheel is labeled 0-15.
        // Position 0 is index 0, position 15 is index 15.
        // =====================================================================================

        /// <summary>
        /// ALD vector table — maps switch position (0-15) to load code.
        /// Extracted directly from microcode ALDVC at CS 003560-003577.
        ///
        /// Each value is the octal load code the microcode returns for that switch position.
        /// The integer values here are the decimal equivalents of the octal codes.
        ///
        /// Load code encoding:
        ///   Bits 0-12:  Device address (octal IOX base address of the device)
        ///   Bit 13:     0 = BPUN binary format, 1 = mass storage bootstrap
        ///   Bit 15:     0 = start at 020 after load, 1 = stay stopped after load
        /// </summary>
        private static readonly int[] AldVectorTable = new int[16]
        {
			//  Pos  Octal     Decimal  Device              Format      Action
			0,       //  0:  000000      0  (none)              —           STOP, no load
			880,     //  1:  001560    880  Floppy disc unit 0  BPUN        Load + run from 020
			8512,    //  2:  020500   8512  ST-506 Winchester   Bootstrap   Load + run from 020
			9056,    //  3:  021540   9056  SMD/ECC disk ctrl   Bootstrap   Load + run from 020
			256,     //  4:  000400    256  Paper tape reader   BPUN        Load + run from 020
			896,     //  5:  001600    896  HDLC remote load    BPUN        Load + run from 020
			9072,    //  6:  021560   9072  Floppy disc (boot)  Bootstrap   Load + run from 020
			0,       //  7:  000000      0  (none)              —           STOP, no load
			32768,   //  8:  100000  32768  (none)              —           Run from 020, no load
			33648,   //  9:  101560  33648  Floppy disc unit 0  BPUN        Load only, stopped
			41280,   // 10:  120500  41280  ST-506 Winchester   Bootstrap   Load only, stopped
			41824,   // 11:  121540  41824  SMD/ECC disk ctrl   Bootstrap   Load only, stopped
			33024,   // 12:  100400  33024  Paper tape reader   BPUN        Load only, stopped
			33664,   // 13:  101600  33664  HDLC remote load    BPUN        Load only, stopped
			41840,   // 14:  121560  41840  Floppy disc (boot)  Bootstrap   Load only, stopped
			32768,   // 15:  100000  32768  (none)              —           Run from 020, no load
		};

        /// <summary>
        /// Human-readable description of each ALD position.
        /// Includes the device name, IOX device address, format, and boot behavior.
        /// </summary>
        private static readonly string[] AldDescriptions = new string[16]
        {
			/* 0  */ "STOP, no load (no device)",
			/* 1  */ "Floppy disc unit 0 (IOX 1560), BPUN binary, load + run from 020",
			/* 2  */ "ST-506 Winchester disk (IOX 500), mass storage bootstrap, load + run from 020",
			/* 3  */ "SMD/ECC disk controller (IOX 1540), mass storage bootstrap, load + run from 020",
			/* 4  */ "Paper tape reader (IOX 400), BPUN binary, load + run from 020",
			/* 5  */ "HDLC remote load / network boot (IOX 1600), BPUN binary, load + run from 020",
			/* 6  */ "Floppy disc unit 0 (IOX 1560), mass storage bootstrap, load + run from 020",
			/* 7  */ "STOP, no load (no device)",
			/* 8  */ "Run from 020, no load (resume after power failure)",
			/* 9  */ "Floppy disc unit 0 (IOX 1560), BPUN binary, load only (stay stopped)",
			/* 10 */ "ST-506 Winchester disk (IOX 500), mass storage bootstrap, load only (stay stopped)",
			/* 11 */ "SMD/ECC disk controller (IOX 1540), mass storage bootstrap, load only (stay stopped)",
			/* 12 */ "Paper tape reader (IOX 400), BPUN binary, load only (stay stopped)",
			/* 13 */ "HDLC remote load / network boot (IOX 1600), BPUN binary, load only (stay stopped)",
			/* 14 */ "Floppy disc unit 0 (IOX 1560), mass storage bootstrap, load only (stay stopped)",
			/* 15 */ "Run from 020, no load (resume after power failure)",
        };

        /// <summary>
        /// Set the ALD switch position (0-15) and update the I12 register with the
        /// corresponding load code from the ALDVC vector table.
        ///
        /// This models what happens on real hardware when the operator turns the
        /// thumbwheel switch on the CPU card. The CPU reads the switch via IDBS,ALD
        /// and uses it as an index into the ALDVC vector table.
        /// </summary>
        /// <param name="position">Switch position 0-15</param>
        public void SetAldPosition(int position)
        {
            if (position < 0 || position > 15) return;
            _cpu.regs.ALD = (ushort)AldVectorTable[position];
        }

        /// <summary>
        /// Get the current ALD switch position by reverse-lookup from the I12 register.
        /// Returns -1 if the current ALD value doesn't match any standard switch position.
        /// </summary>
        public int GetAldPosition()
        {
            int current = _cpu.regs.ALD;
            for (int i = 0; i < 16; i++)
            {
                if (AldVectorTable[i] == current) return i;
            }
            return -1;
        }

        /// <summary>
        /// Decode the current ALD load code into a human-readable description.
        /// Shows: switch position, load code (octal), device address, format, and behavior.
        /// </summary>
        public string DecodeAld()
        {
            int loadCode = _cpu.regs.ALD;
            int position = GetAldPosition();
            int deviceAddr = loadCode & 0x1FFF;
            bool massStorage = (loadCode & (1 << 13)) != 0;
            bool loadOnly = (loadCode & (1 << 15)) != 0;

            string posStr = position >= 0 ? position.ToString() : "?";
            string format = massStorage ? "Mass storage bootstrap" : "BPUN binary";
            string behavior = loadOnly ? "Load only (stay stopped)" : "Load and run from 020";
            string desc = position >= 0 ? AldDescriptions[position] : "Custom ALD value";

            string result = $"ALD position: {posStr}\n" +
                            $"Load code: {Numeric.Num2Str((ushort)loadCode, 6)}\n" +
                            $"Device address: {Numeric.Num2Str((ushort)deviceAddr, 6)}\n" +
                            $"Format: {format}\n" +
                            $"Behavior: {behavior}\n" +
                            $"Description: {desc}";
            return result;
        }

        /// <summary>
        /// Resolve a device address to a human-readable device name.
        /// Device addresses are the octal IOX base addresses of ND-100 peripherals.
        /// </summary>
        private static string GetDeviceName(int deviceAddr)
        {
            // Device addresses in decimal (converted from octal IOX base addresses)
            switch (deviceAddr)
            {
                case 256: return "PAPER-TAPE-READER (IOX 400)";
                case 320: return "ST-506 WINCHESTER DISK (IOX 500)";
                case 328: return "ST-506 WINCHESTER DISK 2 (IOX 510)";
                case 864: return "SMD/ECC DISK CONTROLLER (IOX 1540)";
                case 872: return "SMD/ECC DISK CONTROLLER 2 (IOX 1550)";
                case 880: return "FLOPPY DISC UNIT 0 (IOX 1560)";
                case 888: return "FLOPPY DISC UNIT 1 (IOX 1570)";
                case 896: return "HDLC REMOTE LOAD / NETWORK (IOX 1600)";
                case 192: return "CONSOLE TERMINAL (IOX 300)";
                case 51392: return "SCSI DISK CONTROLLER (IOX 144300)";
                default: return "UNKNOWN DEVICE (IOX " + Numeric.Num2Str((ushort)deviceAddr, 6).Trim() + ")";
            }
        }

        /// <summary>
        /// Print the ALD configuration to the console in OPCOM format.
        /// Shows: switch position, load code, device name, format, and boot behavior.
        /// Can be called from external code or wired to a custom OPCOM command.
        /// </summary>
        public void PrintAldInfo()
        {
            int loadCode = _cpu.regs.ALD;
            int position = GetAldPosition();
            int deviceAddr = loadCode & 0x1FFF;
            bool massStorage = (loadCode & (1 << 13)) != 0;
            bool loadOnly = (loadCode & (1 << 15)) != 0;

            SendNewline();
            SendStringForChars("ALD SWITCH POSITION: ");
            if (position >= 0)
            {
                PrintOctal((ushort)position);
            }
            else
            {
                SendStringForChars("CUSTOM");
            }

            SendNewline();
            SendStringForChars("LOAD CODE (I12): ");
            PrintOctal((uint)loadCode);

            SendNewline();
            SendStringForChars("DEVICE: ");
            if (deviceAddr == 0)
            {
                SendStringForChars("NONE (NO DEVICE)");
            }
            else
            {
                SendStringForChars(GetDeviceName(deviceAddr));
            }

            SendNewline();
            SendStringForChars("FORMAT: ");
            SendStringForChars(massStorage ? "MASS STORAGE BOOTSTRAP" : "BPUN BINARY");

            SendNewline();
            SendStringForChars("ACTION: ");
            if (deviceAddr == 0 && !loadOnly)
            {
                SendStringForChars("STOP (NO LOAD)");
            }
            else if (deviceAddr == 0 && loadOnly)
            {
                SendStringForChars("RUN FROM 020 (NO LOAD)");
            }
            else
            {
                SendStringForChars(loadOnly ? "LOAD ONLY (STAY STOPPED)" : "LOAD AND RUN FROM 020");
            }

            SendNewline();
            if (position >= 0)
            {
                SendStringForChars(AldDescriptions[position]);
            }

            PrintPrompt();
        }

        /// <summary>
        /// Print all 16 ALD positions with device names, load codes, and descriptions.
        /// Marks the currently active position with '>' indicator.
        ///
        /// Output format:
        ///   >03: 021540 SMD/ECC DISK CONTROLLER (IOX 1540)
        ///        FORMAT: MASS STORAGE BOOTSTRAP
        ///        ACTION: LOAD AND RUN FROM 020
        /// </summary>
        public void PrintAldTable()
        {
            int currentPos = GetAldPosition();

            SendNewline();
            SendStringForChars("ALD SWITCH POSITION TABLE");
            SendNewline();
            SendStringForChars("========================");

            for (int i = 0; i < 16; i++)
            {
                int loadCode = AldVectorTable[i];
                int deviceAddr = loadCode & 0x1FFF;
                bool massStorage = (loadCode & (1 << 13)) != 0;
                bool loadOnly = (loadCode & (1 << 15)) != 0;

                SendNewline();

                // Mark current position with '>'
                SendCharToConsole(i == currentPos ? '>' : ' ');

                // Position number in octal (0-17)
                SendCharToConsole((char)('0' + (i >> 3)));  // high octal digit
                SendCharToConsole((char)('0' + (i & 7)));   // low octal digit
                SendStringForChars(": ");
                PrintOctal((uint)loadCode);
                SendCharToConsole(' ');

                // Device name
                if (deviceAddr == 0)
                {
                    if (loadOnly)
                        SendStringForChars("(NO DEVICE) RUN FROM 020, NO LOAD");
                    else
                        SendStringForChars("(NO DEVICE) STOP, NO LOAD");
                }
                else
                {
                    SendStringForChars(GetDeviceName(deviceAddr));
                    SendStringForChars(massStorage ? " [BOOTSTRAP]" : " [BPUN]");
                    SendStringForChars(loadOnly ? " LOAD ONLY" : " LOAD+RUN");
                }
            }

            SendNewline();
            SendNewline();
            SendStringForChars("CURRENT: ");
            if (currentPos >= 0)
            {
                PrintOctal((ushort)currentPos);
                SendStringForChars(" = ");
                SendStringForChars(AldDescriptions[currentPos]);
            }
            else
            {
                SendStringForChars("CUSTOM VALUE ");
                PrintOctal((uint)_cpu.regs.ALD);
            }

            PrintPrompt();
        }

        /// <summary>
        /// Helper: send a string character by character (avoids the prompt suffix of SendStringToConsole)
        /// </summary>
        private void SendStringForChars(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                SendCharToConsole(s[i]);
            }
        }

        /// <summary>
        /// EAUTO~ signal (active low).
        /// When false (active): CPU attempts automatic boot via ALD on power-up.
        /// When true (inactive): CPU enters STOP/OPCOM on power-up.
        /// Corresponds to IOR bit 13 in the UART register.
        /// </summary>
        public bool EAUTO { get; set; } = true;

        /// <summary>
        /// Key switch LOCK position.
        /// When true: Normal operation. ALD auto-boot on power failure.
        /// When false (ON position): Manual operation. STOP after power failure.
        /// Corresponds to IOR bit 12 in the UART register.
        /// </summary>
        public bool Locked { get; set; } = true;

        /// <summary>
        /// Simulate pressing the STOP button on the operator panel.
        /// Puts CPU in STOP mode. Equivalent to PANVC vector 0 (microcode STOP at CS 003760).
        /// </summary>
        public void PressStop()
        {
            _cpu.regs.runState = Registers.STATE.STOP;
            ocMode = OpComMode.Init;
        }

        /// <summary>
        /// Simulate pressing the LOAD button on the operator panel.
        /// Triggers boot from ALD setting. Equivalent to PANVC vector 4 (microcode LOAD at CS 003764).
        /// CPU must be in STOP mode.
        /// </summary>
        public void PressLoad()
        {
            if (_cpu.regs.runState == Registers.STATE.STOP ||
                _cpu.regs.runState == Registers.STATE.OPCOM)
            {
                hasOctalInput = false;
                HandleLoadCommand();
            }
        }

        /// <summary>
        /// Simulate pressing the MCL (Master Clear) button on the operator panel.
        /// Equivalent to PANVC vector 7 (microcode MACL at CS 003767).
        /// Resets CPU, clears registers. Memory contents preserved.
        /// </summary>
        public void PressMasterClear()
        {
            _cpu.regs.ResetRegs();
            ocMode = OpComMode.Init;
        }

        /// <summary>
        /// Simulate pressing the OPCOM button on the operator panel.
        /// Enters OPCOM mode without stopping the CPU.
        /// </summary>
        public void PressOpcom()
        {
            _cpu.regs.runState = Registers.STATE.OPCOM;
            ocMode = OpComMode.Init;
        }

        /// <summary>
        /// Simulate pressing the CONTINUE button on the operator panel.
        /// Resumes execution from current P. Equivalent to PANVC vector 5.
        /// </summary>
        public void PressContinue()
        {
            _cpu.regs.runState = Registers.STATE.RUN;
        }

        /// <summary>
        /// Delegate for device boot operations.
        /// Called by the $ / &amp; load command when a device address is specified.
        ///
        /// The machine layer should wire this up to route to the correct device controller
        /// (floppy, SMD, SCSI, HDLC, paper tape, etc.) based on the load code.
        ///
        /// Parameters:
        ///   loadCode - the full load code value from the user input or ALD register.
        ///              Bit 13: 0 = BPUN binary load (serial), 1 = mass storage bootstrap.
        ///              Bits 0-12: device address (e.g. 1560=floppy, 1540=SMD, 500=Winchester).
        ///   isMassStorage - true if bit 13 is set (bootstrap from disk), false if BPUN format.
        ///   deviceAddress - the device address with bit 13 stripped (bits 0-12 only).
        ///
        /// Returns:
        ///   true if boot was initiated successfully (CPU should start running).
        ///   false if boot failed (CPU stays in OPCOM/STOP, error reported).
        ///
        /// The delegate is responsible for:
        ///   - Finding the appropriate device controller for the device address
        ///   - Loading the boot data into CPU memory
        ///   - Setting the P register to the start address (typically 020 for disk boot)
        ///   - NOT changing the CPU runState — OpCom does that based on the return value
        ///
        /// Known device addresses (from OPCOM-COMMAND-REFERENCE.md):
        ///   400  = Paper tape reader (BPUN format)
        ///   500  = ST-506 Winchester controller
        ///   1540 = SMD/ECC disk controller
        ///   1560 = Floppy disc unit 0
        ///   1570 = Floppy disc unit 1
        ///   1600 = HDLC remote load (network boot)
        ///   144300 = SCSI disk controller
        /// </summary>
        public delegate bool DeviceBootDelegate(int loadCode, bool isMassStorage, int deviceAddress);

        /// <summary>
        /// Set by the machine layer to handle device boot requests.
        /// If null, device boot is not available and $ / &amp; prints '?'.
        /// </summary>
        public DeviceBootDelegate OnDeviceBoot { get; set; }

        /// <summary>
        /// Feed a BPUN file directly to the binary loader, bypassing serial I/O.
        /// This is equivalent to typing '$' at the MOPC and then streaming the BPUN
        /// file bytes to the console serial port.
        ///
        /// The method parses the BPUN format and loads the program into CPU memory
        /// using the same protocol the microcode uses (preamble → ! → address → count → data → checksum → action).
        ///
        /// Returns true if load was successful (checksum OK).
        /// Sets CPU state based on the BPUN action field:
        ///   action = 0: CPU starts running at start address
        ///   action ≠ 0: CPU stays stopped, P = start address
        /// </summary>
        public bool LoadBpunDirect(byte[] bpunData)
        {
            if (bpunData == null || bpunData.Length < 4) return false;

            // Parse preamble (7-bit ASCII phase)
            ushort startAddress = 0;
            ushort octalAcc = 0;
            bool hasDigit = false;
            int pos = 0;

            // SEEK/SIKI loop — scan for octal numbers and '!' delimiter
            while (pos < bpunData.Length)
            {
                byte b = (byte)(bpunData[pos++] & 0x7F);
                char c = (char)b;

                if (c >= '0' && c <= '7')
                {
                    octalAcc = (ushort)((octalAcc << 3) | (c - '0'));
                    hasDigit = true;
                }
                else if (c == '\r')
                {
                    if (hasDigit) startAddress = octalAcc;
                    octalAcc = 0;
                    hasDigit = false;
                }
                else if (c == '!')
                {
                    if (hasDigit) startAddress = octalAcc;
                    break; // Enter binary phase
                }
                else
                {
                    if (hasDigit) startAddress = octalAcc;
                    octalAcc = 0;
                    hasDigit = false;
                }
            }

            if (pos >= bpunData.Length) return false;

            // Binary phase — read address, count, data, checksum, action
            // BIN: read 2-byte big-endian word
            if (pos + 1 >= bpunData.Length) return false;
            ushort loadAddress = (ushort)((bpunData[pos] << 8) | bpunData[pos + 1]);
            pos += 2;

            if (pos + 1 >= bpunData.Length) return false;
            ushort wordCount = (ushort)((bpunData[pos] << 8) | bpunData[pos + 1]);
            pos += 2;

            // STLP loop — read data words, write to memory, accumulate checksum
            ushort checksumAcc = 0;
            for (int i = 0; i < wordCount; i++)
            {
                if (pos + 1 >= bpunData.Length) return false;
                ushort word = (ushort)((bpunData[pos] << 8) | bpunData[pos + 1]);
                pos += 2;

                _cpu.WritePhysicalMemory((uint)(loadAddress + i), word);
                checksumAcc = (ushort)(checksumAcc + word);
            }

            // Read and verify checksum
            if (pos + 1 >= bpunData.Length) return false;
            ushort fileChecksum = (ushort)((bpunData[pos] << 8) | bpunData[pos + 1]);
            pos += 2;

            if ((fileChecksum ^ checksumAcc) != 0) return false;

            // Read action code (2-byte big-endian)
            ushort action = 0;
            if (pos + 1 < bpunData.Length)
            {
                action = (ushort)((bpunData[pos] << 8) | bpunData[pos + 1]);
            }

            _cpu.regs.PC = startAddress;

            if (action == 0)
            {
                _cpu.regs.runState = Registers.STATE.RUN;
            }

            return true;
        }

        #endregion External Panel API

        #region State Enums

        /// <summary>
        /// Main MOPC state machine modes.
        /// Matches the microcode flow: MOPC entry → input → dispatch → action → back to input.
        /// </summary>
        internal enum OpComMode
        {
            Init,
            WaitingForInput,
            WaitingForDeposit,
            SingleStepping,
            RunningToBreakpoint,
            BinaryLoading,
            MassStorageLoading,
        }

        /// <summary>
        /// BPUN binary loader sub-states, matching the microcode phases:
        ///   SEEK/SIKI (Preamble) → EXFOU (!) → BIN Address → BIN Count → STLP Data → BIN Checksum → ASS8 Action
        /// </summary>
        internal enum BpunPhase
        {
            Preamble,       // SEEK/SIKI: reading ASCII octal, waiting for ! or CR
            Address,        // EXFOU+BIN: reading 2-byte load address (big-endian)
            Count,          // BIN: reading 2-byte word count (big-endian)
            Data,           // STLP: reading data words, writing to memory
            Checksum,       // BIN: reading 2-byte checksum, verifying
            Action,         // ASS8: reading ASCII octal action code
        }

        /// <summary>
        /// Memory examine mode. Default is physical after master clear.
        /// Virtual mode uses page table mapping (set via nE command).
        /// </summary>
        internal enum ExamineMode
        {
            Physical,
            Virtual,
        }

        /// <summary>
        /// What type of examine/deposit is active.
        /// Matches microcode WRTYP register: 0=memory, 1=register, 2=aux reg, 3=internal reg
        /// </summary>
        internal enum DepositType
        {
            Memory,
            Register,
            InternalRegister,
        }

        #endregion State Enums

        #region State Fields

        // Main state
        private OpComMode ocMode = OpComMode.Init;

        // Input accumulation (matches microcode OCTNR and SCRAM registers)
        private ushort octalNumber;          // Accumulated octal digits (microcode OCTNR)
        private bool hasOctalInput;          // Whether any octal digit was entered (microcode DEPOS flag)
        private string letterBuffer = "";    // Accumulated letter commands (microcode SCRAM equivalent)

        // Examine/deposit state (matches microcode OCTAD, WRTYP, WRADR registers)
        private ExamineMode examineMode = ExamineMode.Physical;
        private byte virtualPageTable;       // Page table for virtual mode (0-3)
        private uint currentAddress;         // Current examine address (microcode OCTAD/CURNR)
        private DepositType depositType;     // What we're depositing into
        private int registerID = -1;         // Register number for deposit
        private int registerLevel = -1;      // Program level for register deposit (0-17)

        // Dump state (microcode DUMPF, CURNR, UPPNR, CNT10 registers)
        private bool dumpActive;
        private uint dumpLowerAddress;
        private uint dumpUpperAddress;

        // Breakpoint state (microcode BRKPT, BPFLG registers)
        private ushort breakpointAddress;
        private bool breakpointActive;

        // Single step state (microcode SINGL register)
        private int singleStepCount;

        // Device I/O base address for current serial load operation
        // Set by ExecuteSerialBinaryLoad, used by INCH subroutine in TickBinaryLoader
        private ushort ioDeviceBase;

        // Status bits of a mass storage card, as the microcode's MASS routine tests them
        // (ND-110-RASK.uc, MAS2 and "DEVICE FINISHED").
        private const ushort MassStorageActive = 1 << 2; // BARG 4: the card is still working
        private const ushort MassStorageError = 1 << 4;  // AARG 2 = 20 octal: inclusive OR of errors

        // BPUN binary loader state (matches microcode registers: R5=start, X=addr, T=count, L=checksum)
        private BpunPhase bpunPhase;
        private ushort bpunStartAddress;     // P register value (from preamble, microcode R5)
        private ushort bpunLoadAddress;      // Memory write pointer (microcode X register)
        private ushort bpunWordCount;        // Words remaining (microcode T register)
        private ushort bpunWordsRemaining;   // Countdown during STLP
        private ushort bpunChecksumAcc;      // Running additive checksum (microcode L register)
        private byte bpunHighByte;           // First byte of BIN pair
        private bool bpunHaveHighByte;       // Waiting for low byte
        private ushort bpunOctalAcc;         // Octal accumulator for ASS8 phases
        private bool bpunHasOctalDigit;      // Whether any digit was entered in current ASS8

        #endregion State Fields

        #region Main Tick Entry Point

        /// <summary>
        /// Called from the CPU's main loop (ExecuteOneClockCycleImpl) when runState is OPCOM or STOP.
        /// Non-blocking: returns immediately if no console data is available.
        ///
        /// Microcode equivalent: MOPC/MRET1 main loop at CS 002267.
        /// </summary>
        internal void TickOpcom()
        {
            switch (ocMode)
            {
                case OpComMode.Init:
                    InitConsole();
                    PrintPrompt();
                    ResetInputState();
                    ocMode = OpComMode.WaitingForInput;
                    break;

                case OpComMode.WaitingForInput:
                {
                    ushort raw = GetByteFromConsole();
                    if (raw == 0) return;
                    char c = (char)(raw & 0x7F); // 7-bit mask for ASCII (microcode INPUT at CS 002356)
                    c = char.ToUpper(c);
                    ProcessInputChar(c);
                    break;
                }

                case OpComMode.WaitingForDeposit:
                {
                    ushort raw = GetByteFromConsole();
                    if (raw == 0) return;
                    char c = (char)(raw & 0x7F);
                    c = char.ToUpper(c);
                    ProcessDepositChar(c);
                    break;
                }

                case OpComMode.SingleStepping:
                    TickSingleStep();
                    break;

                case OpComMode.RunningToBreakpoint:
                    TickBreakpointRun();
                    break;

                case OpComMode.BinaryLoading:
                    TickBinaryLoader();
                    break;

                case OpComMode.MassStorageLoading:
                    TickMassStorageLoad();
                    break;
            }
        }

        #endregion Main Tick Entry Point

        #region Input Character Processing

        /// <summary>
        /// Reset all input accumulation state. Matches microcode SPACE handler at CS 002533
        /// which clears MANIR, BPFLG, SINGL, TXT1, TXT2, and the partial reset SPAC9.
        /// </summary>
        private void ResetInputState()
        {
            octalNumber = 0;
            hasOctalInput = false;
            letterBuffer = "";
            dumpActive = false;
        }

        /// <summary>
        /// Process one input character in the main WaitingForInput mode.
        ///
        /// Matches the microcode INPUT dispatcher at CS 002351-002412:
        ///   - Octal digits → OCDI2 → accumulate in OCTNR
        ///   - Letters → LETTR → accumulate in SCRAM
        ///   - Special chars → individual handlers
        /// </summary>
        private void ProcessInputChar(char c)
        {
            // ESC: exit OPCOM (microcode ESCAP at CS 002530)
            if (c == 0x1B)
            {
                HandleEscape();
                return;
            }

            // Octal digit: accumulate (microcode OCDI2 → OCDIG at CS 002526/002514)
            if (c >= '0' && c <= '7')
            {
                SendCharToConsole(c);
                octalNumber = (ushort)((octalNumber << 3) | (c - '0'));
                hasOctalInput = true;
                return;
            }

            // Letter A-Y: accumulate command name (microcode LETTR at CS 002541)
            // NOTE: Z is NOT a letter — it's a special character (single step command).
            // The microcode IN2 check at CS 002367-002372 only accepts A (101) through Y (131).
            // Z (132) falls through to the special character dispatch at IN3.
            if (c >= 'A' && c <= 'Y')
            {
                SendCharToConsole(c);
                letterBuffer += c;
                return;
            }

            // Special character dispatch — per microcode IN3 at CS 002373-002412
            //
            // Group 1 (always available): Space/@ → SPACE, < → ANGBR, / → SLASH, * → ASTRX, CR
            // Group 2 (STOP mode only, SCRAM must be empty — checked via STTS0 at CS 002476):
            //   ! → EXCL, Z → ZCHAR, " → QUOTE, # → CROSS, $ → DOLOA, & → ETLOA, . → DOT
            switch (c)
            {
                case ' ':
                case '@':
                    // Clear input (microcode SPACE at CS 002533)
                    ResetInputState();
                    break;

                case '/':
                    // Examine memory/register (microcode SLASH at CS 002776)
                    SendCharToConsole(c);
                    HandleSlash();
                    ResetInputState();
                    break;

                // --- STOP-mode-only characters (microcode STTS0 at CS 002476) ---
                // These require: CPU in STOP mode AND no letters in letterBuffer (SCRAM=0).
                //
                // "STOP mode" means the CPU has halted instruction execution. The CPU enters
                // STOP mode when:
                //   - The STOP button is pressed on the operator panel
                //   - The "STOP" command is typed at OPCOM (SCRAM matches STOP code on CR)
                //   - A breakpoint is hit (P matches BRKPT address)
                //   - MCL (Master Clear) completes
                //   - Power-up with key switch in ON position
                //   - Single-step count reaches zero
                //
                // In STOP mode the CPU does not execute macro-instructions. OPCOM has exclusive
                // control and can freely modify registers, memory, and program state.
                // In RUN mode (CPU executing), only examine commands and STOP are safe.
                // The microcode enforces this via STTS0 (CS 002476) which checks COND,STP
                // (the stop flip-flop) and SCRAM=0 before allowing these commands.

                case '!':
                    // Start execution at address (microcode EXCL at CS 002546)
                    if (!CheckStopModeRequired(c)) break;
                    SendCharToConsole(c);
                    HandleExclamation();
                    ResetInputState();
                    break;

                case '<':
                    // Start dump range (microcode ANGBR at CS 002632)
                    SendCharToConsole(c);
                    HandleAngleBracket();
                    // Don't reset — we need the next number for upper bound
                    octalNumber = 0;
                    hasOctalInput = false;
                    letterBuffer = "";
                    break;

                case '*':
                    // Print current examined address (microcode ASTRX at CS 002637)
                    SendCharToConsole(c);
                    PrintOctal(currentAddress);
                    PrintPrompt();
                    ResetInputState();
                    break;

                case '.':
                    // Set breakpoint (microcode DOT at CS 002633)
                    if (!CheckStopModeRequired(c)) break;
                    SendCharToConsole(c);
                    HandleDot();
                    ResetInputState();
                    break;

                case '"':
                    // Manual instruction (microcode QUOTE at CS 002611)
                    if (!CheckStopModeRequired(c)) break;
                    SendCharToConsole(c);
                    HandleQuote();
                    ResetInputState();
                    break;

                case 'Z':
                    // Single step (microcode ZCHAR at CS 002620)
                    if (!CheckStopModeRequired(c)) break;
                    SendCharToConsole(c);
                    HandleZChar();
                    ResetInputState();
                    break;

                case '#':
                    // Memory test (microcode CROSS at CS 002553)
                    if (!CheckStopModeRequired(c)) break;
                    SendCharToConsole(c);
                    HandleMemoryTest();
                    ResetInputState();
                    break;

                case '&':
                case '$':
                    // Binary/bootstrap load (microcode DOLOA/ETLOA at CS 002205)
                    if (!CheckStopModeRequired(c)) break;
                    SendCharToConsole(c);
                    HandleLoadCommand();
                    ResetInputState();
                    break;

                case '\r':
                case '\n':
                    // CR: execute command, deposit, or next examine (microcode CR at CS 002641)
                    HandleCarriageReturn();
                    ResetInputState();
                    break;

                default:
                    // Unknown character — print ? (microcode ILLEG at CS 002413)
                    PrintError();
                    ResetInputState();
                    break;
            }
        }

        /// <summary>
        /// Process one character in deposit mode (memory, register, or internal register).
        ///
        /// Matches microcode ProcessMemoryDepositKey / ProcessDepositRegistryKey behavior:
        ///   - Octal digits: accumulate new value
        ///   - CR: deposit value (if digits entered) or advance to next address (if no digits)
        ///   - Space/@: clear current input without depositing
        ///   - Other: exit deposit mode
        /// </summary>
        private void ProcessDepositChar(char c)
        {
            if (c >= '0' && c <= '7')
            {
                SendCharToConsole(c);
                octalNumber = (ushort)((octalNumber << 3) | (c - '0'));
                hasOctalInput = true;
                return;
            }

            if (c == ' ' || c == '@')
            {
                SendCharToConsole(c);
                octalNumber = 0;
                hasOctalInput = false;
                return;
            }

            if (c == '\r' || c == '\n')
            {
                if (depositType == DepositType.Memory)
                {
                    if (hasOctalInput)
                    {
                        // Deposit and advance (microcode DEPOS at CS 002716 → CR6)
                        _cpu.DepositPhysicalMemory(currentAddress, octalNumber);
                    }
                    // Advance to next address and display
                    SendNewline();
                    currentAddress++;
                    int memVal = _cpu.ExaminePhysicalMemory(currentAddress);
                    PrintOctal(currentAddress);
                    SendCharToConsole('/');
                    PrintOctal((uint)memVal);
                    SendCharToConsole(' ');
                }
                else if (depositType == DepositType.Register)
                {
                    if (hasOctalInput)
                    {
                        WriteRegistryValue(octalNumber);
                    }
                    SendNewline();
                    PrintPrompt();
                    ocMode = OpComMode.WaitingForInput;
                }
                else if (depositType == DepositType.InternalRegister)
                {
                    if (hasOctalInput)
                    {
                        WriteInternalRegisterValue(octalNumber);
                    }
                    SendNewline();
                    PrintPrompt();
                    ocMode = OpComMode.WaitingForInput;
                }
                octalNumber = 0;
                hasOctalInput = false;
                return;
            }

            // Any other char exits deposit mode
            SendNewline();
            PrintPrompt();
            ocMode = OpComMode.WaitingForInput;
            octalNumber = 0;
            hasOctalInput = false;
        }

        #endregion Input Character Processing

        #region Command Handlers

        /// <summary>
        /// '/' handler — examine memory or register based on accumulated input.
        ///
        /// Microcode SLASH at CS 002776-003016:
        ///   1. Read SCRAM → Q. Test F=0 (is SCRAM empty?).
        ///   2. If SCRAM=0 (F=0 true): subtract 011 from Q. If result matches → RWX (memory examine).
        ///   3. If SCRAM≠0: chain of comparisons using Q-D and D+Q with constants:
        ///      The dispatch chain tests scrambled letter codes in this order:
        ///        I(17) → X(4) → T(1) → S(3) → P(4) → L(13) → A(1) → B(2) → D(16) → R(3) → U(14)
        ///        → IO(3) → ACT(12) → OPR(5) → ILLEG (if no match)
        ///      Each match jumps to the corresponding handler (IXX, XXX, TXX, SXX, PXX, LXX, AXX, BXX, DXX, RXX, UXX, IOOPC, ACTX, OPRX).
        ///   4. The register handlers (SXX..XXX at CS 003017-003026) load a register number (0-7) into Q
        ///      and jump to REGXX, which sets up the examine through OCDIX → RWY.
        ///   5. RWY (CS 003036-003044) sets up: OCTAD=address, WRADR=address, OCTA2=segment,
        ///      DISPL=type, WRTYP=type, RONLY=0 (deposit allowed). Then calls RWZ to read and display.
        ///   6. RWZ (CS 003045-003051): reads value via DSPLY subroutine, prints via PROCT,
        ///      then checks DISPL to optionally send label to display panel.
        /// </summary>
        private void HandleSlash()
        {
            if (letterBuffer.Length == 0)
            {
                // Memory examine — microcode RWX at CS 003034:
                //   R1 = 0 (cleared, indicates memory type)
                //   OCTNR → Q (load address)
                //   Falls through to RWY which sets OCTAD, WRADR, WRTYP=0 (memory), RONLY=0
                //   Then RWZ reads memory[OCTAD] via DSPLY and prints via PROCT
                if (hasOctalInput)
                {
                    currentAddress = octalNumber;
                }
                int memVal = _cpu.ExaminePhysicalMemory(currentAddress);
                PrintOctal((uint)memVal);
                SendCharToConsole(' ');
                depositType = DepositType.Memory;
                ocMode = OpComMode.WaitingForDeposit;
                return;
            }

            // Register name shortcuts: single letter S/D/P/B/L/A/T/X
            // With optional level prefix in octalNumber (e.g. "7P/" → level 7, P register)
            if (letterBuffer.Length == 1)
            {
                int regNum = MapSingleLetterToRegister(letterBuffer[0]);
                if (regNum >= 0)
                {
                    registerID = regNum;
                    // Four bits of level: the microcode puts the register's digit behind the level (OCDIX
                    // from REGXX) and takes bits 3-6 as the level (mask 170 octal in IRWRD).
                    registerLevel = hasOctalInput ? (octalNumber & 0xF) : 0;
                    int regVal = ReadRegistryValue();
                    if (regVal >= 0)
                    {
                        PrintOctal((uint)regVal);
                        SendCharToConsole(' ');
                        depositType = DepositType.Register;
                        ocMode = OpComMode.WaitingForDeposit;
                        return;
                    }
                }
            }

            // Register with R notation: [level]R[number] (e.g. "7R2/" = level 7, register 2 = P)
            if (letterBuffer.Contains("R") && !letterBuffer.Contains("RD"))
            {
                if (IdentifyRegister())
                {
                    int regVal = ReadRegistryValue();
                    if (regVal >= 0)
                    {
                        PrintOctal((uint)regVal);
                        SendCharToConsole(' ');
                        depositType = DepositType.Register;
                        ocMode = OpComMode.WaitingForDeposit;
                        return;
                    }
                }
                PrintError();
                return;
            }

            // Internal register: I + digits (e.g. "I7/" = PIE register)
            if (letterBuffer.Length >= 1 && letterBuffer[0] == 'I' && !letterBuffer.Contains("IO") && !letterBuffer.Contains("IRD"))
            {
                // Parse register number from remaining letterBuffer or octalNumber
                string regStr = letterBuffer.Substring(1);
                if (regStr.Length > 0)
                {
                    registerID = Numeric.ParseIntValue("o" + regStr); // the console counts in octal, whatever the program is set to
                }
                else if (hasOctalInput)
                {
                    registerID = octalNumber;
                }
                else
                {
                    PrintError();
                    return;
                }
                int regVal = ReadInternalRegisterValue();
                if (regVal >= 0)
                {
                    PrintOctal((uint)regVal);
                    SendCharToConsole(' ');
                    depositType = DepositType.InternalRegister;
                    ocMode = OpComMode.WaitingForDeposit;
                    return;
                }
                PrintError();
                return;
            }

            // IO/ — execute IOX with device address (microcode IOOPC at CS 003052)
            // Even address = input (read), odd address = output (write from OPR)
            if (letterBuffer == "IO" && hasOctalInput)
            {
                HandleIOExamine();
                return;
            }

            // OPR/ — examine OPR pseudo-register
            if (letterBuffer == "OPR")
            {
                registerID = 2; // OPR = internal register I2
                int regVal = ReadInternalRegisterValue();
                if (regVal >= 0)
                {
                    PrintOctal((uint)regVal);
                    SendCharToConsole(' ');
                    depositType = DepositType.InternalRegister;
                    ocMode = OpComMode.WaitingForDeposit;
                    return;
                }
                PrintError();
                return;
            }

            // ACT/ — restore normal activity display
            if (letterBuffer == "ACT")
            {
                // Display panel command — acknowledged but no hardware to control in emulator
                PrintPrompt();
                return;
            }

            // U/ — user register display
            if (letterBuffer == "U")
            {
                // Display panel command — acknowledged
                PrintPrompt();
                return;
            }

            // BUS/ — bus activity display (zzBUS/)
            if (letterBuffer.EndsWith("BUS"))
            {
                // Display panel command — acknowledged
                PrintPrompt();
                return;
            }

            // Unknown letter combination
            PrintError();
        }

        /// <summary>
        /// Map single letter register name to register number.
        /// Matches microcode SXX(0), DXX(1), PXX(2), BXX(3), LXX(4), AXX(5), TXX(6), XXX(7)
        /// at CS 003017-003026.
        /// </summary>
        private int MapSingleLetterToRegister(char letter)
        {
            switch (letter)
            {
                case 'S': return 0; // STS
                case 'D': return 1;
                case 'P': return 2;
                case 'B': return 3;
                case 'L': return 4;
                case 'A': return 5;
                case 'T': return 6;
                case 'X': return 7;
                default: return -1;
            }
        }

        /// <summary>
        /// '!' handler — start execution at the accumulated octal address.
        ///
        /// Microcode EXCL at CS 002546-002552:
        ///   1. Check SCRAM = 0 (CS 002546): "AB,SCRAM ALUF,PASSD ALUD,NONE COND,F=0"
        ///      If SCRAM ≠ 0 (letters were typed) → ILLEG (print '?')
        ///      [Enforced by CheckStopModeRequired which checks letterBuffer]
        ///   2. Read OCTNR (CS 002547): "AB,OCTNR ALUF,PASSD ALUD,Q"
        ///   3. Check DEPOS flag (CS 002550): "AB,DEPOS ALUF,PASSD ALUD,NONE COND,F=0"
        ///      If DEPOS = 0 (no digits entered):
        ///        → COMM,START + JMP ESCAP (start from current P)
        ///      If DEPOS ≠ 0 (digits were entered):
        ///        → P = OCTNR: "B,P ALUF,PASSQ ALUD,B" (load Q into P register)
        ///        → JMP ESCAP (which does COMM,START implicitly via cleanup path)
        ///   4. ESCAP (CS 002530): sets STATUS bit 6 (~CONSOLE = normal), WSIOC, → RONLY → SPACE → CONT
        /// </summary>
        private void HandleExclamation()
        {
            if (hasOctalInput)
            {
                // DEPOS set: load typed address into P register
                // Microcode: "B,P ALUF,PASSQ ALUD,B" at CS 002552
                _cpu.regs.PC = octalNumber;
            }
            // COMM,START: begin execution
            // Microcode: "COMM,START T,JMP ESCAP" at CS 002551
            _cpu.regs.runState = Registers.STATE.RUN;
        }

        /// <summary>
        /// '&lt;' handler — start memory dump (set lower address).
        ///
        /// Microcode ANGBR at CS 002632-002636:
        ///   1. Check SCRAM (CS 002632): "AB,SCRAM ALUF,PASSD ALUD,NONE COND,F=0"
        ///      If SCRAM ≠ 0 (letters typed without matching a command) → ILLEG
        ///   2. Read OCTNR (CS 002633): "AB,OCTNR ALUF,PASSD ALUD,Q"
        ///   3. Set CURNR = Q (CS 002634): "AB,CURNR ALUF,PASSQ COMM,EWRF"
        ///      Stores the typed address as the dump start address.
        ///   4. Set DUMPF = 1 (CS 002635): "AB,DUMPF IDBS,BARG COMM,EWRF"
        ///      Activates dump mode. The BARG value is non-zero = dump active.
        ///   5. Clear OCTNR = 0 (CS 002636): "AB,OCTNR ALUF,ZERO COMM,EWRF JMP CONT"
        ///      Resets OCTNR so the next typed number becomes the upper bound.
        ///
        /// The upper address is entered after '&lt;' and before CR.
        /// When CR is received, the CR handler (CS 002641) checks DUMPF and starts the dump.
        /// </summary>
        private void HandleAngleBracket()
        {
            // Microcode checks SCRAM=0 at CS 002632. If letters typed, ILLEG.
            if (letterBuffer.Length > 0)
            {
                PrintError();
                return;
            }

            if (hasOctalInput)
            {
                dumpLowerAddress = octalNumber;
                dumpActive = true;
            }
            else
            {
                PrintError();
            }
        }

        /// <summary>
        /// '.' handler — set breakpoint and run until reached.
        ///
        /// Microcode DOT at CS 003633-003635:
        ///   1. Read OCTNR (CS 003633): "AB,OCTNR ALUF,PASSD ALUD,Q"
        ///   2. Set BRKPT = Q (CS 003634): "AB,BRKPT ALUF,PASSQ COMM,EWRF"
        ///      Stores the typed address as the breakpoint address.
        ///   3. Set BPFLG = non-zero (CS 003635): "AB,BPFLG IDBS,ARG COMM,EWRF JMP SPAC9"
        ///      Activates breakpoint mode. The ARG value is non-zero.
        ///   4. Goes to SPAC9 (partial reset: clears TXT1/TXT2, → CONT)
        ///
        /// After setting the breakpoint, the CPU enters semi-RUN mode. Each instruction
        /// is executed, and STOP2 (CS 003624) checks BPFLG. If set, BPCHK (CS 003627)
        /// compares P against BRKPT. If P == BRKPT, prints '.' and enters STOP.
        ///
        /// The STOP2/BPCHK loop at CS 003627-003632:
        ///   1. Read BRKPT → Q (CS 003627): "AB,BRKPT ALUF,PASSD ALUD,Q"
        ///   2. Compare P - Q (CS 003630): "A,P ALUF,Q-A COND,F=0"
        ///   3. If F=0 (P == BRKPT): breakpoint hit → print breakpoint char, RONLY
        ///   4. If F≠0 (P ≠ BRKPT): decrement step count, continue to SINGL
        /// </summary>
        private void HandleDot()
        {
            if (hasOctalInput)
            {
                breakpointAddress = octalNumber;
                breakpointActive = true;
                // Enter semi-RUN mode: execute instructions checking P after each
                ocMode = OpComMode.RunningToBreakpoint;
            }
            else
            {
                PrintError();
            }
        }

        /// <summary>
        /// '"' handler — manual instruction execution.
        ///
        /// Microcode QUOTE at CS 002611-002613:
        ///   1. Read OCTNR (CS 002611): "AB,OCTNR ALUF,PASSD ALUD,Q"
        ///   2. Set BRKPT = Q (CS 002612): "AB,BRKPT ALUF,PASSQ COMM,EWRF"
        ///      Stores the opcode in BRKPT register (reused as instruction storage).
        ///   3. Set MANIR = non-zero (CS 002613): "AB,MANIR IDBS,ARG COMM,EWRF JMP SPAC9"
        ///      Activates manual instruction mode. Goes to SPAC9 for partial reset.
        ///
        /// The instruction is executed later by the MANIR handler at CS 002614-002617:
        ///   1. Check MANIR (CS 002614): "AB,MANIR ALUF,PASSD COND,F=0"
        ///      If F=0 (MANIR not set) → check BRKPT instead (breakpoint path)
        ///   2. If MANIR set: read BRKPT, load into GPR via LDGPR
        ///   3. Execute: COMM,CLIRQ (clear interrupt request) + COMM,MAP (decode and execute)
        ///
        /// In the emulator, we execute immediately since the effect is the same.
        /// The microcode's deferred execution through MANIR is a timing artifact of the
        /// two-phase MOPC loop (output phase → input phase → action).
        ///
        /// Per the operator manual: "This command starts continuous execution of the
        /// instruction. The execution stops when a character other than 0-7 or A-Y is typed."
        /// TODO: Implement continuous execution mode (currently executes once).
        /// </summary>
        private void HandleQuote()
        {
            if (hasOctalInput)
            {
                ExecuteInstruction(octalNumber);
            }
            else
            {
                PrintError();
            }
        }

        /// <summary>
        /// 'Z' handler — single step N instructions.
        ///
        /// Microcode ZCHAR at CS 002620-002626:
        ///   1. Check BPFLG (CS 002620): "AB,BPFLG ALUF,PASSD ALUD,NONE COND,F=0"
        ///      If BPFLG ≠ 0 (breakpoint is active) → ILLEG (print '?')
        ///      Z command is ILLEGAL when a breakpoint is set.
        ///   2. Read OCTNR (CS 002621): "AB,OCTNR ALUF,PASSD ALUD,Q"
        ///      If BPFLG = 0, read step count from OCTNR.
        ///   3. Jump to SINIT (CS 002626): "ALUF,PASSQ COMM,EWRF JMP SPAC9"
        ///      SINIT stores Q in SINGL register (step count) then goes to SPAC9.
        ///
        /// Execution is performed by BRKZZ/SINGL at CS 002623-002625:
        ///   COMM,START → COMM,SSTOP → COMM,CONTINUE
        ///   This executes exactly one macro-instruction (or one interrupt level change).
        ///
        /// After each instruction, STOP2 (CS 003624) decrements SINGL.
        /// When SINGL reaches 0, the CPU re-enters STOP mode.
        ///
        /// Note: Page faults, protect violations, and interrupt level changes count as
        /// extra instructions. ~3µs overhead per instruction in single-step mode.
        /// </summary>
        private void HandleZChar()
        {
            // Microcode: Z is illegal if breakpoint is active (BPFLG ≠ 0)
            if (breakpointActive)
            {
                PrintError();
                return;
            }

            singleStepCount = hasOctalInput ? octalNumber : 1;
            if (singleStepCount <= 0) singleStepCount = 1;
            ocMode = OpComMode.SingleStepping;
        }

        /// <summary>
        /// '#' handler — memory test.
        ///
        /// Microcode CROSS/MEMOT at CS 002553:
        ///   Tests memory between B (lower) and X (upper) registers in segment from input.
        ///   Prints '#' on success, '?' on failure with diagnostic info in registers.
        ///   Not very useful in an emulator — always succeeds.
        /// </summary>
        private void HandleMemoryTest()
        {
            SendCharToConsole('#');
            PrintPrompt();
        }

        /// <summary>
        /// '$' or '&amp;' handler — binary/bootstrap load.
        ///
        /// Microcode DOLOA/ETLOA at CS 002205:
        ///   Reads OCTNR as load code. If 0 (no number entered), uses ALD register.
        ///   Bit 13 of load code: 0 = BPUN binary loader (ETLO1), 1 = mass storage bootstrap (MASS).
        ///
        /// Load code format (from ALD or typed value):
        ///   Bits 0-12:  Device address (e.g. 1560 = floppy, 1540 = SMD)
        ///   Bit 13:     0 = BPUN binary format, 1 = mass storage bootstrap
        ///
        /// Both loaders use IOX instructions to communicate with the device:
        ///   - BPUN loader (ETLO1): character-at-a-time via IOX N, N+2, N+3
        ///   - Mass storage (MASS): block transfer via IOX N+1, N+3, N+5, N+7, N+4
        /// </summary>
        private void HandleLoadCommand()
        {
            int loadCode = hasOctalInput ? (int)octalNumber : _cpu.regs.ALD;

            // If load code is 0, nothing to load (microcode checks Q after MASKDQ)
            if (loadCode == 0)
            {
                PrintError();
                return;
            }

            bool massStorage = (loadCode & (1 << 13)) != 0;
            int deviceAddress = loadCode & 0x1FFF; // Bits 0-12 = device base address

            if (massStorage)
            {
                // Mass storage bootstrap (microcode MASS at CS 002147)
                ExecuteMassStorageBoot(deviceAddress);
            }
            else
            {
                // BPUN binary loader (microcode ETLO1 at CS 002210)
                ExecuteSerialBinaryLoad(deviceAddress);
            }
        }

        /// <summary>
        /// Mass storage bootstrap loader — matches microcode MASS at CS 002147.
        ///
        /// Performs block I/O using the standard ND-100 device protocol:
        ///   IOX N+1 (A=0)    — Set core address (where to load = address 0)
        ///   IOX N+1 (A=0)    — Set core address again (device protocol requires two writes)
        ///   IOX N+3 (A=0)    — Set block address (load from block 0)
        ///   IOX N+7 (A=2000) — Set word counter (2000₈ = 1024 words = 2KB boot block)
        ///   IOX N+5 (A=4)    — Activate device (start DMA transfer)
        ///   IOX N+4 (read)   — Poll status, wait for bit 2 (transfer complete)
        ///                      (bit 2 is "active": the transfer is complete when it goes OFF)
        ///   On completion: P = 0, start execution (COMM,START)
        ///
        /// This is the standard ND mass storage device protocol used by all disk controllers
        /// (floppy 1560, SMD 1540, Winchester 500, SCSI 144300, etc.).
        ///
        /// Device base address examples:
        ///   1540 = SMD/ECC disk controller
        ///   1560 = Floppy disk controller
        ///   500  = ST-506 Winchester controller
        /// </summary>
        private void ExecuteMassStorageBoot(int deviceBase)
        {
            // Microcode MASS (CS 002147): D = load_code + 2 (device base + 2)
            // The IOX addresses are computed relative to D:
            //   D-1 = N+1, D+1 = N+3, D+5 = N+7, D+3 = N+5, D+2 = N+4

            // The microcode's IOXG subroutine keeps 11 bits of the address (AND 3777 octal).
            ioDeviceBase = (ushort)(deviceBase & 0x7FF);

            if (!StartMassStorageRead())
            {
                // No card answers at this address. What the real CPU reads from an empty bus is
                // not known here, so the operator is told.
                PrintError();
                return;
            }

            // The wait (MAS2) is done one status read per tick, so the card gets its time.
            ocMode = OpComMode.MassStorageLoading;
        }

        /// <summary>
        /// Gives the disk card the read of the boot block: the microcode from MAS1 up to MAS2.
        /// </summary>
        /// <returns>False when no card answers at the address.</returns>
        private bool StartMassStorageRead()
        {
            ushort devN = ioDeviceBase;

            // MAS1: A = 0 (clear A register)
            ushort coreAddress = 0;

            // IOX N+1 (0): Set core address — load into memory starting at address 0
            if (!WriteDevicePort((ushort)(devN + 1), coreAddress)) return false;

            // IOX N+1 (0): Set core address again (some devices require two writes)
            WriteDevicePort((ushort)(devN + 1), coreAddress);

            // IOX N+3 (0): Set block address — read from disk block 0
            WriteDevicePort((ushort)(devN + 3), 0);

            // IOX N+7 (2000₈ = 1024): Set word counter — 1024 words (2KB boot block)
            // Microcode: BMG[12] = 0x0400 = 2000₈ (bit 10 = 1024 decimal)
            WriteDevicePort((ushort)(devN + 7), 0x0400); // 2000 octal = 1024

            // IOX N+5 (4): Activate device — start the DMA transfer
            // Microcode: BMG[2] = 4 (bit 2)
            WriteDevicePort((ushort)(devN + 5), 4);
            return true;
        }

        /// <summary>
        /// One status read of the disk load: the microcode from MAS2 to the start of the program.
        /// There is no limit on the number of reads or retries, as in the microcode; the operator
        /// ends a load that never succeeds with master clear.
        /// </summary>
        private void TickMassStorageLoad()
        {
            // IOX N+4: Poll status — wait for bit 2 (device finished)
            // Microcode MAS2 (CS 002160): loops reading IOX N+4, testing bit 2
            // (Bit 2 is set while the card is active: MAS2 loops as long as it is set.)
            // The first version of this loader did it otherwise, and its notes were:
            // In the emulator, we poll in a bounded loop to avoid infinite hang
            // (now one read per tick, so nothing hangs and the card gets its time)
            ushort status = ReadDevicePort((ushort)(ioDeviceBase + 4));
            // Bit 2 = device finished
            // (finished when the bit is 0)
            if ((status & MassStorageActive) != 0) return;

            // Check for errors (microcode checks A AND R7 for error bits)
            if ((status & MassStorageError) != 0)
            {
                // Error bits set — retry from MAS1
                // For simplicity in emulator, just report error
                // (now the read is started again, as in the microcode)
                StartMassStorageRead();
                return;
            }

            // Timeout — device didn't respond
            // (there is no such end any more: the reads go on, as in the microcode)

            // No errors — start execution at address 0
            // Microcode: "B,P ALUF,ZERO ALUD,B" → P = 0, then COMM,START → ESCAP
            _cpu.regs.PC = 0;
            _cpu.regs.runState = Registers.STATE.RUN;
            ocMode = OpComMode.Init; // Will re-init when CPU next enters OPCOM
        }

        /// <summary>
        /// Serial binary loader — matches microcode ETLO1 at CS 002210.
        ///
        /// For character-at-a-time devices (terminal, paper tape, HDLC, floppy BPUN).
        /// Uses IOX to communicate with the device:
        ///   IOX N+3 (4005₈): Activate device (DVACT)
        ///   IOX N+2: Read status, test bit 3 (data ready)
        ///   IOX N: Read data byte
        ///
        /// After DVACT, enters the BPUN protocol state machine which reads
        /// bytes one at a time via the device IOX addresses.
        ///
        /// The device number is stored in ioDeviceBase for use by the binary loader tick.
        /// </summary>
        private void ExecuteSerialBinaryLoad(int deviceBase)
        {
            ioDeviceBase = (ushort)deviceBase;

            // DVACT (CS 002243): Activate device with IOX N+3, value 4005₈
            // 4005₈ = 0x0805: bit 0 = interrupt enable, bit 2 = activate, bit 11 = word length config
            WriteDevicePort((ushort)(ioDeviceBase + 3), 0x0805); // 4005 octal

            // Enter BPUN protocol state machine
            bpunPhase = BpunPhase.Preamble;
            bpunStartAddress = 0;
            bpunOctalAcc = 0;
            bpunHasOctalDigit = false;
            bpunChecksumAcc = 0;
            bpunHaveHighByte = false;
            ocMode = OpComMode.BinaryLoading;
        }

        /// <summary>
        /// CR handler — execute command, deposit, start dump, or advance examine.
        ///
        /// Microcode CR at CS 002641-002765 — the most complex handler in MOPC.
        /// Reached through the output pipeline: INPUT receives CR → prints LF → prints '#'
        /// → CR handler runs after '#' is sent.
        ///
        /// The dispatch order in microcode:
        ///   1. Clear PRCHR (CS 002641): "AB,PRCHR ALUF,ZERO COMM,EWRF"
        ///   2. Check DUMPF (CS 002642): if non-zero, start dump (CR1 path at CS 002751)
        ///   3. Check SCRAM (CS 002643): load SCRAM → Q for command matching
        ///   4. Compare SCRAM against known codes:
        ///      - 114 octal → "IRD" (internal register dump) → dump 16 internal registers
        ///      - Then subtract further:
        ///        CR2: check for "E" (5-6 range) → examine mode change
        ///        CR21: check for "F" → display format
        ///        CR20: check 176 → "MCL"/"MACL" → master clear
        ///        CR3: check 426 → "STOP" → set SSTOP
        ///   5. CR16: If no command match, check DEPOS:
        ///      - If DEPOS set: check SCRAM against "DEP" code (052)
        ///        - If match or SCRAM=0: perform deposit (memory/register/internal based on WRTYP)
        ///        - If no match: ILLEG
        ///      - If DEPOS not set: check for letters (SCRAM) and display mode (DISPL)
        ///        - If SCRAM set: ILLEG (letters typed but no valid command)
        ///        - If DISPL set (memory examine active): advance to next address (CR6 at CS 002706)
        ///        - Otherwise: RONLY
        ///   6. CR6: OCTAD = OCTAD+1, read memory[OCTAD], display via DSPLY+PROCT, → SPACE
        /// </summary>
        private void HandleCarriageReturn()
        {
            // Check for letter commands first (microcode CR checks SCRAM against known codes)
            if (letterBuffer.Length > 0)
            {
                string cmd = letterBuffer;
                if (hasOctalInput)
                {
                    // Commands like "nE" for virtual mode
                    cmd = octalNumber.ToString() + letterBuffer;
                }

                if (letterBuffer == "STOP")
                {
                    // Microcode: SCRAM = "STOP" code (426 octal) → COMM,SSTOP
                    _cpu.regs.runState = Registers.STATE.STOP;
                    PrintPrompt();
                    return;
                }

                if (letterBuffer == "MCL" || letterBuffer == "MACL")
                {
                    // Microcode: SCRAM = "MACL" code (176 octal) → master clear
                    // Prints ## when complete (per operator manual)
                    _cpu.regs.ResetRegs();
                    SendNewline();
                    SendCharToConsole('#');
                    SendCharToConsole('#');
                    SendCharToConsole(' ');
                    return;
                }

                if (letterBuffer == "E")
                {
                    // Switch to physical examine mode
                    examineMode = ExamineMode.Physical;
                    PrintPrompt();
                    return;
                }

                // Check for "nE" — virtual examine mode with page table n (0-17 octal for MMS2)
                if (letterBuffer.EndsWith("E") && letterBuffer.Length == 1 && hasOctalInput)
                {
                    virtualPageTable = (byte)octalNumber;
                    examineMode = ExamineMode.Virtual;
                    PrintPrompt();
                    return;
                }

                // ALD — print current ALD configuration (emulator extension for user-friendliness)
                if (letterBuffer == "ALD")
                {
                    PrintAldInfo();
                    return;
                }

                // ALDTABLE — print all 16 ALD positions (emulator extension)
                if (letterBuffer == "ALDTABLE")
                {
                    PrintAldTable();
                    return;
                }

                // RD — register dump: xx<yyRD dumps working registers for levels xx to yy
                if (letterBuffer == "RD")
                {
                    HandleRegisterDump();
                    return;
                }

                // IRD — internal register dump: dumps all 16 internal registers (STOP only)
                if (letterBuffer == "IRD")
                {
                    HandleInternalRegisterDump();
                    return;
                }

                // RDE — scratch register dump: xx<yyRDE (microprogram debugging)
                if (letterBuffer == "RDE")
                {
                    HandleScratchRegisterDump();
                    return;
                }

                // F — display format command: uuzzyxF sets display panel format
                if (letterBuffer == "F")
                {
                    // Display panel format — acknowledged but no hardware in emulator
                    PrintPrompt();
                    return;
                }

                // DEP — deposit while running (used instead of CR when CPU is in RUN mode)
                if (letterBuffer == "DEP")
                {
                    HandleDepositWhileRunning();
                    return;
                }

                // Check for dump with upper address
                if (dumpActive && hasOctalInput)
                {
                    dumpUpperAddress = octalNumber;
                    ExecuteMemoryDump();
                    dumpActive = false;
                    PrintPrompt();
                    return;
                }

                // Unknown letter command
                PrintError();
                return;
            }

            // Dump with pending lower address and new upper
            if (dumpActive && hasOctalInput)
            {
                dumpUpperAddress = octalNumber;
                ExecuteMemoryDump();
                dumpActive = false;
                PrintPrompt();
                return;
            }

            // No letters, just CR — this is a no-op prompt refresh
            PrintPrompt();
        }

        /// <summary>
        /// ESC handler — exit OPCOM mode and resume execution.
        ///
        /// Microcode ESCAP at CS 002530:
        ///   Sets STATUS bit 6 (~CONSOLE = normal terminal mode) via WSIOC/COMM,SIOC.
        ///   Falls through RONLY → SPACE → CONT (COMM,CONTINUE).
        /// </summary>
        private void HandleEscape()
        {
            _cpu.regs.runState = Registers.STATE.RUN;
        }

        /// <summary>
        /// IO/ command — execute IOX instruction with specified device address.
        ///
        /// Microcode IOOPC at CS 003052-003060:
        ///
        ///   1. R4 = A                    — Save A register (none of the working registers are affected)
        ///   2. Q = OCTNR                 — Read device address from OCTNR register
        ///      COMM,LDIRV                — Load IRV for register vector access
        ///   3. R1 = Q                    — R1 = IOX device address
        ///   4. Q = OPR                   — Read OPR pseudo-register (output data for odd-address writes)
        ///   5. A = Q                     — A = OPR value (the data sent on odd-address IOX)
        ///   6. → call IOXX1             — Execute the IOX: R1=address, A=data
        ///                                  IOXX1 checks device ranges:
        ///                                    30x → TERMX (on-board UART)
        ///                                    10-13 → CLKX (clock/timer)
        ///                                    other → general COMM,IOX on bus
        ///                                  For general IOX: address goes on bus, A is output data
        ///                                  Result returns in A (from IDBS,DBR for bus, or handler for on-board)
        ///   7. Q = A                     — Q = IOX result (input data)
        ///      → call PROCT             — Print result as 6-digit octal number
        ///   8. A = R4                    — Restore original A register
        ///      → RONLY                  — Return to OPCOM, deposit not allowed
        ///
        /// Per the operator manual (OPCOM-COMMAND-REFERENCE.md):
        ///   - Even address: Input to CPU (read from device). Data is printed but NOT stored.
        ///   - Odd address: Output from CPU (write to device). Output data comes from OPR register.
        ///   - None of the working registers (S,D,P,B,L,A,T,X) are affected.
        ///
        /// To set OPR before an output IOX:
        ///   #OPR/xxxxx yyyyyDEP     — Set OPR to yyyyy
        ///   #ddddIO/                — Execute IOX with device address dddd
        /// </summary>
        private void HandleIOExamine()
        {
            ushort deviceAddr = octalNumber;

            // Save A register (microcode: R4 = A at CS 003052)
            ushort savedA = (ushort)_cpu.regs.ReadInternalRegister(ROPRegister.A, 0);

            // Load OPR value into A (microcode: Q = OPR, A = Q at CS 003055-003056)
            // For even addresses (input), A value doesn't matter — the device writes the bus.
            // For odd addresses (output), A is the data sent to the device.
            ushort oprValue = (ushort)_cpu.regs.OPR;

            // Execute the IOX
            // Even address = read (input to CPU): device puts data on bus → returned in result
            // Odd address = write (output from CPU): oprValue is sent to device
            bool isOutput = (deviceAddr & 1) != 0;

            ushort result;
            if (isOutput)
            {
                // Odd address: write OPR value to device (microcode: COMM,IOX with A=OPR)
                WriteDevicePort(deviceAddr, oprValue);
                result = oprValue; // Display what was written
            }
            else
            {
                // Even address: read from device (microcode: COMM,IOX, then IDBS,DBR → A)
                result = ReadDevicePort(deviceAddr);
            }

            // Print result as 6-digit octal (microcode: Q = A, PROCT at CS 003057)
            PrintOctal(result);
            SendCharToConsole(' ');

            // Restore A register (microcode: A = R4 at CS 003060)
            _cpu.regs.WriteInternalRegister(ROPRegister.A, 0, savedA);

            // Go to RONLY → SPACE (no deposit allowed after IO/)
            PrintPrompt();
        }

        /// <summary>
        /// Check that CPU is in STOP mode and no letters are accumulated (SCRAM=0).
        /// Microcode STTS0 at CS 002476: checks SCRAM=0 and COND,STP.
        /// If not in STOP or letters are pending, prints '?' and returns false.
        /// </summary>
        private bool CheckStopModeRequired(char c)
        {
            bool inStop = _cpu.regs.runState == Registers.STATE.STOP ||
                          _cpu.regs.runState == Registers.STATE.OPCOM;
            bool scramEmpty = letterBuffer.Length == 0;

            if (!inStop || !scramEmpty)
            {
                PrintError();
                ResetInputState();
                return false;
            }
            return true;
        }

        #endregion Command Handlers

        #region Single Step and Breakpoint

        /// <summary>
        /// Execute one instruction per tick in single-step mode.
        ///
        /// Microcode BRKZZ/SINGL at CS 002623:
        ///   COMM,START → COMM,SSTOP → COMM,CONTINUE (execute one instruction)
        ///   STOP2 at CS 003624 decrements SINGL counter.
        ///
        /// Since TickCpu() is one microcycle, we run cycles until the instruction completes
        /// (regs.Cycles reaches 0 after being non-zero).
        /// </summary>
        private void TickSingleStep()
        {
            if (singleStepCount <= 0)
            {
                // Done — print current P and return to input
                PrintOctal(_cpu.regs.PC);
                PrintPrompt();
                ocMode = OpComMode.WaitingForInput;
                return;
            }

            // Execute one full macro-instruction by running microcycles
            var savedState = _cpu.regs.runState;
            _cpu.regs.runState = Registers.STATE.RUN;
            _cpu.TickCpuOneCycle();
            // Keep ticking until instruction completes (cycles consumed)
            while (_cpu.regs.Cycles > 0)
            {
                _cpu.TickCpuOneCycle();
            }
            _cpu.regs.runState = savedState;

            singleStepCount--;

            if (singleStepCount <= 0)
            {
                PrintOctal(_cpu.regs.PC);
                PrintPrompt();
                ocMode = OpComMode.WaitingForInput;
            }
        }

        /// <summary>
        /// Run instructions until breakpoint address is hit or console key pressed.
        ///
        /// Microcode STOP2/BPCHK at CS 003624-003632:
        ///   After each instruction, checks P against BRKPT.
        ///   If match, prints '.' and enters STOP.
        ///   Breakpoint fires BEFORE the instruction at that address executes.
        /// </summary>
        private void TickBreakpointRun()
        {
            // Check for keypress to abort
            ushort raw = GetByteFromConsole();
            if (raw != 0)
            {
                char c = (char)(raw & 0x7F);
                if (!char.IsLetterOrDigit(c))
                {
                    breakpointActive = false;
                    PrintPrompt();
                    ocMode = OpComMode.WaitingForInput;
                    return;
                }
            }

            // Check breakpoint BEFORE executing (microcode checks P = BRKPT before instruction)
            if (_cpu.regs.PC == breakpointAddress)
            {
                breakpointActive = false;
                SendCharToConsole('.');
                PrintPrompt();
                ocMode = OpComMode.WaitingForInput;
                return;
            }

            // Execute one instruction
            var savedState = _cpu.regs.runState;
            _cpu.regs.runState = Registers.STATE.RUN;
            _cpu.TickCpuOneCycle();
            while (_cpu.regs.Cycles > 0)
            {
                _cpu.TickCpuOneCycle();
            }
            _cpu.regs.runState = savedState;
        }

        #endregion Single Step and Breakpoint

        #region Memory Dump

        /// <summary>
        /// Execute a memory dump from dumpLowerAddress to dumpUpperAddress.
        ///
        /// Microcode dump format (CR1 → DMP11 → DUMP4/DUMP6/DUMP8/DUMP9 at CS 002751-002347):
        ///   Each line: address / value value value value value value value value CR LF
        ///   8 words per line, controlled by CNT10 counter.
        /// </summary>
        private void ExecuteMemoryDump()
        {
            uint addr = dumpLowerAddress;
            int wordsPerLine = 8;

            while (addr <= dumpUpperAddress)
            {
                SendNewline();
                PrintOctal(addr);
                SendCharToConsole('/');

                for (int i = 0; i < wordsPerLine && addr <= dumpUpperAddress; i++)
                {
                    int val = _cpu.ReadPhysicalMemory(addr);
                    PrintOctal((uint)val);
                    SendCharToConsole(' ');
                    addr++;
                }
            }
        }

        /// <summary>
        /// RD command: dump working registers for program levels.
        /// Format: xx&lt;yyRD — dump levels xx through yy.
        /// If no range given, dump level 0.
        /// Prints STS, D, P, B, L, A, T, X for each level.
        /// Ref: OPCOM-COMMAND-REFERENCE.md "Register Dump (xx&lt;yyRD)"
        /// </summary>
        private void HandleRegisterDump()
        {
            int fromLevel = 0;
            int toLevel = 0;

            if (dumpActive)
            {
                fromLevel = (int)dumpLowerAddress;
                toLevel = hasOctalInput ? octalNumber : fromLevel;
                dumpActive = false;
            }
            else if (hasOctalInput)
            {
                fromLevel = octalNumber;
                toLevel = fromLevel;
            }

            for (int level = fromLevel; level <= toLevel && level < 16; level++)
            {
                SendNewline();
                // Print level number
                PrintOctal((ushort)level);
                SendCharToConsole(':');
                // Print 8 registers: STS, D, P, B, L, A, T, X
                for (int r = 0; r < 8; r++)
                {
                    registerID = r;
                    registerLevel = level;
                    int val = ReadRegistryValue();
                    SendCharToConsole(' ');
                    PrintOctal((uint)(val >= 0 ? val : 0));
                }
            }
            PrintPrompt();
        }

        /// <summary>
        /// IRD command: dump all 16 internal registers.
        /// Only allowed in STOP mode (to avoid unlocking PEA, PES, IIC).
        /// Prints registers I0-I15 (PANS, STS, OPR, PSR, PVL, IIC, PID, PIE, CSR, ACTL, ALD, PES, PCR, PEA).
        /// Ref: OPCOM-COMMAND-REFERENCE.md "Internal Register Dump (IRD)"
        /// </summary>
        private void HandleInternalRegisterDump()
        {
            SendNewline();
            for (int i = 0; i < 16; i++)
            {
                registerID = i;
                int val = ReadInternalRegisterValue();
                PrintOctal((uint)(val >= 0 ? val : 0));
                SendCharToConsole(' ');
                if (i == 7)
                {
                    SendNewline(); // 8 per line
                }
            }
            PrintPrompt();
        }

        /// <summary>
        /// RDE command: dump scratch registers for program levels.
        /// Format: xx&lt;yyRDE — dump levels xx through yy.
        /// Intended for microprogram debugging.
        /// Ref: OPCOM-COMMAND-REFERENCE.md "Scratch Register Dump (xx&lt;yyRDE)"
        /// </summary>
        private void HandleScratchRegisterDump()
        {
            // Scratch registers are microprogram-internal and not directly exposed
            // in the emulator's register model. Print what we can.
            int fromLevel = 0;
            int toLevel = 0;

            if (dumpActive)
            {
                fromLevel = (int)dumpLowerAddress;
                toLevel = hasOctalInput ? octalNumber : fromLevel;
                dumpActive = false;
            }

            SendNewline();
            for (int level = fromLevel; level <= toLevel && level < 16; level++)
            {
                PrintOctal((ushort)level);
                SendCharToConsole(':');
                // Scratch registers not directly accessible — print zeros as placeholder
                for (int r = 0; r < 8; r++)
                {
                    SendCharToConsole(' ');
                    PrintOctal((ushort)0);
                }
                SendNewline();
            }
            PrintPrompt();
        }

        /// <summary>
        /// DEP command: deposit value while CPU is running.
        /// Used instead of CR when CPU is in RUN mode to prevent accidental writes.
        /// Format: xxxxxx/oldval newvalDEP
        /// Ref: OPCOM-COMMAND-REFERENCE.md "Deposit in RUN Mode (DEP)"
        /// </summary>
        private void HandleDepositWhileRunning()
        {
            // DEP is typed as letters after the octal value, so octalNumber has the new value
            // and currentAddress is the address from the last examine
            if (hasOctalInput && depositType == DepositType.Memory)
            {
                _cpu.DepositPhysicalMemory(currentAddress, octalNumber);
                PrintPrompt();
            }
            else if (hasOctalInput && depositType == DepositType.Register)
            {
                WriteRegistryValue(octalNumber);
                PrintPrompt();
            }
            else if (hasOctalInput && depositType == DepositType.InternalRegister)
            {
                WriteInternalRegisterValue(octalNumber);
                PrintPrompt();
            }
            else
            {
                PrintError();
            }
            ocMode = OpComMode.WaitingForInput;
        }

        #endregion Memory Dump

        #region BPUN Binary Loader State Machine

        /// <summary>
        /// Non-blocking BPUN binary loader tick. Called each TickOpcom() when in BinaryLoading mode.
        ///
        /// Implements the complete ETLO1 microcode flow:
        ///   SEEK/SIKI (preamble, ASCII) → EXFOU (!) → BIN (address, count) → STLP (data) →
        ///   BIN (checksum) → ASS8 (action code)
        ///
        /// Each phase reads one byte at a time from the device via IOX.
        /// If no byte is available, returns immediately (non-blocking).
        ///
        /// Microcode INCH subroutine (CS 002236):
        ///   1. IOX N+2: Read status register, test bit 3 (data ready)
        ///   2. If not ready: loop (in emulator, return and try next tick)
        ///   3. IOX N: Read data byte
        ///   4. Mask with STS (0x7F preamble, 0xFF binary)
        ///   5. IOX N+3 (4005): Re-activate device (DVACT)
        /// </summary>
        private void TickBinaryLoader()
        {
            // INCH: IOX N+2 — read device status
            ushort status = ReadDevicePort((ushort)(ioDeviceBase + 2));
            if ((status & 0x08) == 0) return; // Bit 3 not set = no data ready, poll again next tick

            // INCH: IOX N — read data byte
            ushort raw = ReadDevicePort(ioDeviceBase);

            // INCH: re-activate device (DVACT: IOX N+3 with 4005₈)
            WriteDevicePort((ushort)(ioDeviceBase + 3), 0x0805);

            switch (bpunPhase)
            {
                case BpunPhase.Preamble:
                    TickBpunPreamble((byte)(raw & 0x7F)); // 7-bit mask (microcode STS = 0x7F)
                    break;

                case BpunPhase.Address:
                case BpunPhase.Count:
                case BpunPhase.Data:
                case BpunPhase.Checksum:
                    TickBpunBinary((byte)(raw & 0xFF)); // 8-bit mask (microcode STS = 0xFF after EXFOU)
                    break;

                case BpunPhase.Action:
                    TickBpunAction((byte)(raw & 0xFF));
                    break;
            }
        }

        /// <summary>
        /// BPUN preamble phase — read ASCII octal numbers until '!' delimiter.
        ///
        /// Microcode SEEK/SIKI loop at CS 002211-002216 via ASS8:
        ///   - Octal digits (060-067): accumulate into number
        ///   - CR (015): store accumulated number as possible start address (→ P via R5)
        ///   - '!' (041): end preamble, switch to binary phase (→ EXFOU)
        ///   - Other chars: ignored, continue reading
        /// </summary>
        private void TickBpunPreamble(byte b)
        {
            char c = (char)b;

            if (c >= '0' && c <= '7')
            {
                // Octal digit — accumulate (microcode ASS82 → OCDIG)
                bpunOctalAcc = (ushort)((bpunOctalAcc << 3) | (c - '0'));
                bpunHasOctalDigit = true;
                return;
            }

            if (c == '\r')
            {
                // CR — store as possible start address (microcode SEEK: R5 → P)
                // R5 is the low half of OCTNR, and ASS8 clears it before each number: with no
                // digit right in front of the CR the start address is 0.
                bpunStartAddress = bpunOctalAcc;
                bpunOctalAcc = 0;
                bpunHasOctalDigit = false;
                return;
            }

            if (c == '!')
            {
                // '!' — end preamble, enter binary phase (microcode EXFOU at CS 002217)
                // EXFOU sets STS = 0xFF (8-bit mask) and reads core address via BIN
                // The number in front of the '!' is not the start address: only SEEK, after a CR,
                // writes P.
                bpunPhase = BpunPhase.Address;
                bpunHaveHighByte = false;
                bpunChecksumAcc = 0; // L = 0 (microcode: "B,L ALUF,ZERO ALUD,B")
                return;
            }

            // Other non-octal chars: ignore, reset accumulator, continue reading
            // (microcode: ASS8 returns on non-octal, SIKI loops back)
            bpunOctalAcc = 0;
            bpunHasOctalDigit = false;
        }

        /// <summary>
        /// BPUN binary phases — read 2-byte big-endian words for address, count, data, checksum.
        ///
        /// Microcode BIN subroutine at CS 002255:
        ///   Read byte 1 (high) → swap to upper position
        ///   Read byte 2 (low) → OR together → 16-bit word in Z register
        ///
        /// After each complete word, advance to the next phase as appropriate.
        /// </summary>
        private void TickBpunBinary(byte b)
        {
            if (!bpunHaveHighByte)
            {
                // First byte of pair — high byte (microcode BIN: read byte, swap)
                bpunHighByte = b;
                bpunHaveHighByte = true;
                return;
            }

            // Second byte — low byte. Combine into 16-bit word (microcode BIN: OR together)
            ushort word = (ushort)((bpunHighByte << 8) | b);
            bpunHaveHighByte = false;

            switch (bpunPhase)
            {
                case BpunPhase.Address:
                    // Core address → X register (memory write pointer)
                    // Microcode EXFOU at CS 002220: "BIN → X"
                    bpunLoadAddress = word;
                    bpunPhase = BpunPhase.Count;
                    break;

                case BpunPhase.Count:
                    // Word count → T register (loop counter)
                    // Microcode EXFOU at CS 002221: "BIN → T"
                    bpunWordCount = word;
                    bpunWordsRemaining = word;
                    if (bpunWordsRemaining == 0)
                    {
                        bpunPhase = BpunPhase.Checksum;
                    }
                    else
                    {
                        bpunPhase = BpunPhase.Data;
                    }
                    break;

                case BpunPhase.Data:
                    // Data word — write to memory and accumulate checksum
                    // Microcode STLP at CS 002223-002226:
                    //   BIN → Z; WRRQ,PT writes Z to memory[X]; X++; T--; L += Z
                    _cpu.WritePhysicalMemory(bpunLoadAddress, word);
                    bpunChecksumAcc = (ushort)(bpunChecksumAcc + word); // L += Z (mod 2^16)
                    bpunLoadAddress++;  // X++
                    bpunWordsRemaining--; // T--

                    if (bpunWordsRemaining == 0)
                    {
                        // All words placed in memory — read checksum next
                        // Microcode: "ALL WORDS ARE PLACED IN MEMORY" comment at CS 002227
                        bpunPhase = BpunPhase.Checksum;
                    }
                    break;

                case BpunPhase.Checksum:
                    // Verify checksum: file_checksum XOR accumulated_sum should be 0
                    // Microcode at CS 002230: "A,Z B,L ALUF,XORAB ALUD,NONE COND,F=0"
                    if ((word ^ bpunChecksumAcc) != 0)
                    {
                        // Checksum mismatch — print ? (microcode → ILLEG)
                        PrintError();
                        ocMode = OpComMode.WaitingForInput;
                        return;
                    }
                    // Checksum OK — read action code next (ASCII octal via ASS8)
                    bpunPhase = BpunPhase.Action;
                    bpunOctalAcc = 0;
                    bpunHasOctalDigit = false;
                    break;
            }
        }

        /// <summary>
        /// BPUN action code phase — read ASCII octal value.
        ///
        /// Microcode at CS 002232: ASS8 reads octal action code.
        ///   Action = 0: COMM,START → begin execution at start address (P = bpunStartAddress)
        ///   Action ≠ 0: stay in OPCOM, P = start address
        /// </summary>
        private void TickBpunAction(byte b)
        {
            char c = (char)b; // all 8 bits: STS is still 0xFF from EXFOU

            if (c >= '0' && c <= '7')
            {
                bpunOctalAcc = (ushort)((bpunOctalAcc << 3) | (c - '0'));
                bpunHasOctalDigit = true;
                return;
            }

            // Non-octal character terminates action code (usually CR)
            ushort action = bpunHasOctalDigit ? bpunOctalAcc : (ushort)0;

            // Set P to start address (microcode: P was set from SEEK phase R5 value)
            _cpu.regs.PC = bpunStartAddress;

            if (action == 0)
            {
                // Action = 0: start execution (microcode COMM,START at CS 002235 → ESCAP)
                _cpu.regs.runState = Registers.STATE.RUN;
            }
            else
            {
                // Action ≠ 0: stay in OPCOM (microcode → ESCAP without COMM,START)
                PrintPrompt();
                ocMode = OpComMode.WaitingForInput;
            }

            // Either way, loader is done
            if (action == 0)
            {
                ocMode = OpComMode.Init; // Will re-init when CPU next enters OPCOM
            }
        }

        #endregion BPUN Binary Loader State Machine

        #region Register Access

        /// <summary>
        /// Parse register identifier from letterBuffer and octalNumber.
        /// Format: "xxRy" where xx = program level (optional, default 0), y = register ID.
        ///
        /// Microcode IdentifyRegister equivalent — parses the accumulated SCRAM and OCTNR
        /// values to determine which register to access.
        /// </summary>
        private bool IdentifyRegister()
        {
            registerLevel = -1;
            registerID = -1;

            // letterBuffer should contain something like "R" or text around "R"
            // and octalNumber has the digits typed before the letters
            int rIndex = letterBuffer.IndexOf('R');
            if (rIndex == -1) return false;

            // Level comes from digits typed before letters
            if (rIndex == 0)
            {
                registerLevel = hasOctalInput ? (octalNumber & 0xF) : 0; // four bits of level
            }
            else
            {
                // Letters before R — not valid in the standard format
                return false;
            }

            // Register ID comes from text after R
            string regPart = letterBuffer.Substring(rIndex + 1);
            if (regPart.Length == 0)
            {
                // Digits never go among the letters: "7R2/" gives the letter R and the one number 72
                // (microcode OCDIG gathers all digits in OCTNR, and RXX hands that number on as it is).
                // Its last digit is the register, the four bits above it the level (IRWRD, mask 170 octal).
                int number = hasOctalInput ? octalNumber : 0;
                registerLevel = (number >> 3) & 0xF;
                registerID = number & 7;
                return true;
            }

            registerID = Numeric.ParseIntValue("o" + regPart); // octal; a name such as D is not a number
            if (registerID < 0)
            {
                // Try named register mapping
                for (int i = 0; i < 8; i++)
                {
                    string ropID = ((ROPRegister)i).ToString();
                    if (regPart == ropID)
                    {
                        registerID = i;
                        break;
                    }
                }
            }

            return registerID >= 0;
        }

        /// <summary>
        /// Read a register value after IdentifyRegister() has been called.
        ///
        /// Microcode ReadRegistryValue equivalent:
        ///   registerID == 0 → read STS from generalRegisters[level]
        ///   registerID > 0  → ReadInternalRegister via ROPRegister enum
        /// </summary>
        private int ReadRegistryValue()
        {
            if (registerID < 0 || registerLevel < 0) return -1;

            if (registerID == 0)
            {
                return _cpu.regs.generalRegisters[registerLevel].STS.ReadBits();
            }
            return _cpu.regs.ReadInternalRegister((ROPRegister)registerID, (byte)registerLevel);
        }

        /// <summary>
        /// Write a register value after IdentifyRegister() has been called.
        ///
        /// Microcode WriteRegistryValue equivalent:
        ///   registerID == 0 → write STS
        ///   registerID > 0  → WriteInternalRegister via ROPRegister enum
        /// </summary>
        private void WriteRegistryValue(ushort value)
        {
            if (registerID < 0 || registerLevel < 0) return;

            if (registerID == 0)
            {
                _cpu.regs.generalRegisters[registerLevel].STS.WriteBits((byte)value);
            }
            else
            {
                _cpu.regs.WriteInternalRegister((ROPRegister)registerID, (byte)registerLevel, value);
            }
        }

        /// <summary>
        /// Read internal register by ID (0-17 octal).
        /// Uses TRA (Transfer Register to A) instruction.
        /// </summary>
        private int ReadInternalRegisterValue()
        {
            if (registerID < 0) return -1;
            return _cpu.regs.doTRA((AccumulatorTransferToARegister)registerID);
        }

        /// <summary>
        /// Write internal register by ID (0-17 octal).
        /// Uses TRR (Transfer from A to Register) instruction.
        /// </summary>
        private void WriteInternalRegisterValue(ushort value)
        {
            if (registerID < 0) return;
            _cpu.regs.doTRR((AccumulatorTransferFromARegister)registerID, value);
        }

        #endregion Register Access

        #region Instruction Execution

        /// <summary>
        /// Execute a single instruction from its opcode value.
        ///
        /// Microcode manual instruction execution (MANIR handler at CS 002614-002617):
        ///   COMM,CLIRQ → COMM,MAP (decode and execute the instruction)
        ///   Saves and restores the current fetched instruction reference.
        /// </summary>
        private void ExecuteInstruction(int opCode)
        {
            if (opCode < 0)
            {
                PrintError();
                return;
            }

            FetchedInstruction di = _cpu.CreateInstruction(0, (ushort)opCode, true);
            if (di != null)
            {
                var saveDecoded = _cpu.regs.fetched;
                _cpu.regs.fetchedInstructionRef = di;
                _cpu.ExecuteDecodedInstruction(di, true);
                _cpu.regs.fetchedInstructionRef = saveDecoded;
            }
            else
            {
                PrintError();
            }
        }

        #endregion Instruction Execution

        #region Console I/O

        // Console I/O is abstracted through delegates so external code (telnet server,
        // web UI, test harness) can redirect serial communication without touching IOX ports.
        //
        // Default implementation routes through the CPU's IOPort (IOX 300-307) which is the
        // on-board UART. Override via SetConsoleIO() to redirect to a telnet socket, etc.
        //
        // Console terminal IOX port addresses (octal 300-307, hex 0xC0-0xC7):
        //   IOX 300 (0xC0) — Read input data (microcode TRMO)
        //   IOX 302 (0xC2) — Read input status (microcode TRM2)
        //   IOX 303 (0xC3) — Write control (microcode TRM3)
        //   IOX 305 (0xC5) — Write output data (microcode COMM,TBSTR)
        //   IOX 306 (0xC6) — Read output status (microcode TRM6)

        private const int ConsoleReadData = 0xC0;
        private const int ConsoleReadStatus = 0xC2;
        private const int ConsoleWriteControl = 0xC3;
        private const int ConsoleWriteData = 0xC5;
        private const int ConsoleReadOutputStatus = 0xC6;

        /// <summary>
        /// Delegate for sending a character to the console terminal.
        /// Default: writes to IOX 305 (console output data port).
        /// </summary>
        public delegate void ConsoleWriteDelegate(char c);

        /// <summary>
        /// Delegate for reading a byte from the console terminal.
        /// Returns 0 if no data is available (non-blocking).
        /// Default: reads from IOX 300 (console input data port).
        /// </summary>
        public delegate ushort ConsoleReadDelegate();

        private ConsoleWriteDelegate _consoleWrite;
        private ConsoleReadDelegate _consoleRead;

        /// <summary>
        /// Redirect console I/O to external handlers (telnet server, web socket, etc.).
        /// Call this to intercept all MOPC serial communication.
        ///
        /// If either delegate is null, the default IOPort-based implementation is used.
        /// </summary>
        /// <param name="writeChar">Handler for outputting a character. Null = use IOPort.</param>
        /// <param name="readByte">Handler for reading a byte (0 = no data). Null = use IOPort.</param>
        public void SetConsoleIO(ConsoleWriteDelegate writeChar, ConsoleReadDelegate readByte)
        {
            _consoleWrite = writeChar;
            _consoleRead = readByte;
        }

        /// <summary>
        /// Initialize the console UART.
        /// Microcode InitConsole equivalent: IOX 303 with activate bit.
        /// </summary>
        private void InitConsole()
        {
            WriteDevicePort(ConsoleWriteControl, 1 << 2);
        }

        /// <summary>
        /// Writes one word to a card's I/O port, over the ND bus as the IOX instruction does.
        /// </summary>
        /// <param name="port">The I/O address.</param>
        /// <param name="data">The word.</param>
        /// <returns>False when no card has this address.</returns>
        private bool WriteDevicePort(ushort port, ushort data)
        {
            // The CPU's own IOPort object raises an event that no ND-100 machine listens to since
            // the cards moved to the bus, so it reached no card.
            return _cpu.Bus.WriteIOWord(port, data);
        }

        /// <summary>
        /// Reads one word from a card's I/O port, over the ND bus as the IOX instruction does.
        /// </summary>
        /// <param name="port">The I/O address.</param>
        /// <returns>The word, or 0 when no card has this address.</returns>
        private ushort ReadDevicePort(ushort port)
        {
            return _cpu.Bus.ReadIOWord(port, out ushort value) ? value : (ushort)0;
        }

        /// <summary>
        /// Send one character to the console.
        /// Routes through the delegate if set, otherwise falls back to IOX 305.
        /// Microcode: COMM,TBSTR (Transmit Buffer Start) via TRMVC IOX 305 handler.
        /// </summary>
        private void SendCharToConsole(char c)
        {
            if (_consoleWrite != null)
            {
                _consoleWrite(c);
            }
            else
            {
                WriteDevicePort(ConsoleWriteData, c);
            }
        }

        /// <summary>
        /// Read one byte from the console. Returns 0 if no data available (non-blocking).
        /// Routes through the delegate if set, otherwise falls back to IOX 300.
        /// Microcode INCH at CS 002236: polls IOX 302 bit 3 until data ready, then reads IOX 300.
        /// In the emulator, this is non-blocking — returns 0 when nothing is available.
        /// </summary>
        private ushort GetByteFromConsole()
        {
            if (_consoleRead != null)
            {
                return _consoleRead();
            }
            return ReadDevicePort(ConsoleReadData);
        }

        /// <summary>
        /// Send CR + LF to console.
        /// </summary>
        private void SendNewline()
        {
            SendCharToConsole('\r');
            SendCharToConsole('\n');
        }

        /// <summary>
        /// Print the MOPC prompt: CR + LF + '# '
        /// Microcode: after each line, LFEED handler prints the prompt character '#'.
        /// </summary>
        private void PrintPrompt()
        {
            SendNewline();
            SendCharToConsole('#');
            SendCharToConsole(' ');
        }

        /// <summary>
        /// Print error indicator '?'.
        /// Microcode ILLEG at CS 002413: prints '?' (octal 077).
        /// </summary>
        private void PrintError()
        {
            SendCharToConsole('?');
            PrintPrompt();
        }

        /// <summary>
        /// Print a value as a 6-digit octal number.
        /// Microcode PROCT at CS 002467: rotates NUMBR register 3 bits at a time,
        /// extracting 6 octal digits, converting each to ASCII (+ 060).
        /// </summary>
        private void PrintOctal(uint value)
        {
            // 6-digit octal, zero-padded (matches microcode PROCT output)
            // Digit by digit, as PROCT does it: the console counts in octal, whatever number base
            // the program is set to.
            for (int shift = 15; shift >= 0; shift -= 3)
            {
                SendCharToConsole((char)('0' + ((value >> shift) & 7)));
            }
        }

        /// <summary>
        /// Print a value as a 6-digit octal number (ushort overload).
        /// </summary>
        private void PrintOctal(ushort value)
        {
            PrintOctal((uint)value);
        }

        #endregion Console I/O
    }
}
