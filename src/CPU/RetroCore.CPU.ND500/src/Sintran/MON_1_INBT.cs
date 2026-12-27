//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// INBT - Read one byte from a device or file.
        /// Code 1
        ///
        /// Device routing (SINTRAN Appendix B):
        ///   0-63:   Character devices -> Console I/O
        ///   64-127: Mass storage files -> OpenFileTable lookup
        ///   1024+:  Terminals -> Console I/O
        ///   Others: Error 46 (unsupported)
        ///
        /// Input Parameters:
        ///   DeviceNumber (WORD) - Logical device number
        ///
        /// Output Parameters:
        ///   ReturnValue (WORD) - Byte read (or in I1)
        ///   K flag set on error, error code in I1
        /// </summary>
        internal MonitorCallResult INBT(uint argCount, uint[] argAddresses)
        {
            // Defensive check - need INPUT and OUTPUT params
            if (argCount < 2 || argAddresses == null || argAddresses.Length < 2)
            {
                Logger.Log($"MON 1B [INBT / InByte]: Missing parameters (need 2, got {argCount})", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read device number from first parameter
            uint deviceNo = ReadMemory32(argAddresses[0]);

            int byteRead = -1;

            // Special case: Device 0 = Command buffer (program arguments)
            if (deviceNo == 0)
            {
                // Read from command buffer (program arguments following program name). The buffer
                // ALWAYS delivers a terminating CR after its stored bytes (lone CR when launched
                // with no arguments) - see ReadCommandBufferChar. -1 means a read PAST that CR.
                byteRead = ReadCommandBufferChar();
                if (byteRead < 0)
                {
                    // Past the terminating CR: real SINTRAN SUSPENDS the program until the command
                    // input device (the terminal / MODE stream) supplies the next line, which
                    // refills the command buffer (nd500x mon_1B_InByte.c device-0 branch +
                    // shell_feed_command_line; CODE-COVERAGE and the PLANC compiler prompt-read
                    // this way). The old "return byte 0 with SUCCESS" here was a busy-spin feeder:
                    // a device-0 line reader never sees its CR and retries forever. Yield exactly
                    // like the DVINST terminal read; ResumeIO (MonNumber 1) refills one line from
                    // the console and re-executes this call. [LINKER-B01 fix 2026-08-09]
                    Logger.Log("MON 1B [INBT / InByte]: Command buffer past CR - suspend (wait for next command line)", Logger.LogLevel.Device);
                    SetPendingIO(new PendingIOState
                    {
                        Type = PendingIOType.ConsoleInput,
                        MonNumber = 1,
                        ArgAddresses = argAddresses,
                        ArgCount = argCount,
                        OriginalPC = _regs.PC,
                        StartTime = EmulatedNow
                    });
                    return MonitorCallResult.CreatePending();
                }

                Logger.Log($"MON 1B [INBT / InByte]: Read 0x{byteRead:X2} from command buffer", Logger.LogLevel.Device);
            }
            // Route by device class
            else if (DeviceClassification.IsCharacterDevice(deviceNo) ||
                DeviceClassification.IsTerminal(deviceNo))
            {
                // Character device or terminal: use console I/O
                if (_consoleIO == null)
                {
                    // No console handler configured - return EOF immediately, never block
                    Logger.Log($"MON 1B [INBT / InByte]: DeviceNo={deviceNo} -> No console handler, returning EOF", Logger.LogLevel.Device);
                    // Decimal 3 = "End of file" (octal 003). Monitor Calls.md Appendix A, line 26098.
                    // Was 57, which actually means "Space not available to expand file" (octal 071)
                    // - wrong. The C side settled and committed this (INBT empty input -> 3);
                    // corroborated by 73B_SetMaxBytes.yaml ("error code 3 means end of file").
                    _regs.I1 = 3;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                // No input available: real SINTRAN SUSPENDS the process ("the program waits if
                // there is no bytes in the input buffer of the device"). The old behaviour here
                // (return EOF error 3) made the ND LINKER's post-banner command reader busy-spin
                // forever retrying the read - the C emulator hit the identical hang and replaced
                // its EOF with this suspend (mon_1B_InByte.c character-device branch: "This
                // replaces the old busy-spin-on-EOF behaviour that hung the linker's resident
                // char reader"). Yield; ResumeINBT (MonNumber 1) re-executes this call once the
                // console pump reports input available. [LINKER-B01 fix part 2, 2026-08-09]
                if (!_consoleIO.IsInputAvailable())
                {
                    Logger.Log($"MON 1B [INBT / InByte]: DeviceNo={deviceNo} -> No input - suspend (wait for input)", Logger.LogLevel.Device);
                    SetPendingIO(new PendingIOState
                    {
                        Type = PendingIOType.ConsoleInput,
                        MonNumber = 1,
                        ArgAddresses = argAddresses,
                        ArgCount = argCount,
                        OriginalPC = _regs.PC,
                        StartTime = EmulatedNow
                    });
                    return MonitorCallResult.CreatePending();
                }

                // Read character (input is available, won't block)
                byteRead = _consoleIO.ReadChar();

                if (byteRead < 0)
                {
                    byteRead = 0;  // Return 0 on EOF
                }

                Logger.Log($"MON 1B [INBT / InByte]: DeviceNo={deviceNo} -> Read 0x{byteRead:X2} from console", Logger.LogLevel.Device);
            }
            else if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                // Mass storage file: read from open file table
                OpenFileEntry entry = _openFileTable.Get((int)deviceNo);
                if (entry == null || !entry.InUse)
                {
                    Logger.Log($"MON 1B [INBT / InByte]: DeviceNo={deviceNo} -> Error: File not open", Logger.LogLevel.Warning);
                    // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                    // (DeviceNo already passed the mass-storage range check above; this is purely a not-open check.)
                    _regs.I1 = 90;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                byteRead = _openFileTable.ReadByte((int)deviceNo);
                if (byteRead < 0)
                {
                    byteRead = 0;  // Return 0 on EOF
                    Logger.Log($"MON 1B [INBT / InByte]: DeviceNo={deviceNo} -> EOF", Logger.LogLevel.Device);
                }
                else
                {
                    Logger.Log($"MON 1B [INBT / InByte]: DeviceNo={deviceNo} -> Read 0x{byteRead:X2} from file", Logger.LogLevel.Device);
                }
            }
            else
            {
                // Unsupported device type
                Logger.Log($"MON 1B [INBT / InByte]: DeviceNo={deviceNo} -> Error: Unsupported device", Logger.LogLevel.Warning);
                // Decimal 24 = "No such device name" (octal 030), as the C reports
                // (mon_1B_InByte.c:159). Was 46 "no such file name" - wrong category.
                _regs.I1 = 24;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Return byte in I1 register
            _regs.I1 = (uint)(byteRead & 0xFF);

            // Also write to output parameter if provided
            if (argCount >= 2 && argAddresses != null && argAddresses.Length >= 2)
            {
                WriteMemory32(argAddresses[1], (uint)(byteRead & 0xFF));
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
