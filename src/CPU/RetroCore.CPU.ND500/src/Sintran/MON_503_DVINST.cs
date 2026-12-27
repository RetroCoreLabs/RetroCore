//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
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
        private const int DVINST_MAX_BYTES = 2048;

        /// <summary>
        /// DVINST (InputString)
        /// Code 503 (octal) = 323 decimal
        /// </summary>
        ///
        /// Function:
        /// Reads a string from a device, e.g., a terminal or an opened file.
        /// This monitor call provides fast input to ND-500 programs.
        ///
        /// - Maximum string length is 2048 bytes.
        /// - Break strategies control when input terminates.
        /// - Echo strategies control how input is echoed back.
        ///
        /// Input Parameters:
        ///   [I] DevNo (INTEGER): Logical device number
        ///   [I] MaxNo (INTEGER): Maximum bytes to read (max 2048)
        ///   [O] NoOfBytesRet (INTEGER): Number of bytes actually read
        ///   [O] Buff (STRING): Buffer to store input string
        ///   [I] BreakStrat (INTEGER): Break strategy for this call
        ///   [I] EchoStrat (INTEGER): Echo strategy for this call
        ///   [I] BreakT1-T4 (INTEGER): 128-bit break table (strategy 7 or 8)
        ///   [I] EchoT1-T4 (INTEGER): 128-bit echo table (strategy 7 or 8)
        ///
        /// Break Strategy Values (per-call override):
        ///   less than 0: No break - input continues until max chars or EOF
        ///    0: All characters break - every character terminates input
        ///    1: Control characters (0-31) break
        ///    2: MAC (machine code) - CR, LF, ESC, EOF, 0x27
        ///  3-6: System-defined tables
        ///    7: User-defined 128-bit table (uses BreakT1-T4)
        ///    8: Last user-defined table (don't resend)
        ///    9: Max chars only - break only when MaxNo reached
        ///
        /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
        internal MonitorCallResult DVINST(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count (need at least 4: DevNo, MaxNo, NoOfBytesRet, Buff)
            if (argAddresses == null || argAddresses.Length < 4 || argCount < 4)
            {
                Logger.Log($"MON 503B [DVINST / InputString]: argCount={argCount} -> Error: Missing parameters (need at least 4)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read parameters
            uint deviceNo = ReadMemory32(argAddresses[0]);
            uint maxBytes = ReadMemory32(argAddresses[1]);
            uint retCountAddr = argAddresses[2];  // Output: bytes read
            uint bufferAddr = argAddresses[3];    // Output: string buffer

            // Per-call break/echo strategy parameters
            int breakStrat = (argCount > 4)
                ? (int)ReadMemory32(argAddresses[4])
                : _terminalStateManager.GetBreakStrategy(deviceNo);  // Use device default

            int echoStrat = (argCount > 5)
                ? (int)ReadMemory32(argAddresses[5])
                : _terminalStateManager.GetEchoStrategy(deviceNo);   // Use device default

            // Get terminal state for this device
            var termState = _terminalStateManager.Get(deviceNo);
            bool eightBitIO = termState?.EightBitIO ?? false;

            // Break table handling:
            // Strategy 7 or 8 with inline T1-T4: read and store to device state
            // Strategy 7 or 8 without inline: use device's current user table
            // Note: DVINST docs say "Use 8 for user-defined break table"
            if ((breakStrat == BreakStrategy.User || breakStrat == BreakStrategy.LastUser)
                && argCount > 9)
            {
                // Strategy 7 or 8 with inline tables - read and store to device state
                uint[] words = new uint[4];
                words[0] = ReadMemory32(argAddresses[6]);
                words[1] = ReadMemory32(argAddresses[7]);
                words[2] = ReadMemory32(argAddresses[8]);
                words[3] = ReadMemory32(argAddresses[9]);
                _terminalStateManager.UpdateUserBreakTable(deviceNo, words);
            }

            // Echo table handling:
            // Strategy 7 or 8 with inline T1-T4: read and store to device state
            // Strategy 7 or 8 without inline: use device's current user table
            // Note: DVINST docs say "Use 8 for user-defined echo table"
            if ((echoStrat == EchoStrategy.User || echoStrat == EchoStrategy.LastUser)
                && argCount > 13)
            {
                // Strategy 7 or 8 with inline tables - read and store to device state
                uint[] words = new uint[4];
                words[0] = ReadMemory32(argAddresses[10]);
                words[1] = ReadMemory32(argAddresses[11]);
                words[2] = ReadMemory32(argAddresses[12]);
                words[3] = ReadMemory32(argAddresses[13]);
                _terminalStateManager.UpdateUserEchoTable(deviceNo, words);
            }

            // Refresh terminal state after potential updates
            termState = _terminalStateManager.Get(deviceNo);

            // Guard against a mis-decoded user break table. The ND LINKER's 503B DVINST uses a
            // 14-arg layout that differs from NC's (arg[1] is a procedure pointer, not MaxNo;
            // args[6..9] are not an inline break table - see MON_TO_BINARY_PLAN "503B DVINST
            // arg-layout mismatch"). Read positionally, its "table" is garbage that breaks on the
            // letter 'T' but NOT on CR, so every command truncates at its first 'T'. A valid
            // terminal line-input break table ALWAYS breaks on CR (0x0D). If a user-table strategy
            // yields a table that does not break on CR, treat it as invalid and fall back to
            // MAC-style line breaks (CR/LF/ESC/EOF). NC uses strategy 1 and is unaffected.
            // (Remove once the linker's true 503B parameter layout is mapped and the args are read
            // correctly.)
            //
            // Ported from nd500x mon_503B_InputString.c:214-221. Without it LED hangs: it asks for
            // a 60-byte line with strategy 7 and an EMPTY user table, so CR never terminates the
            // read - DVINST sits waiting for 55 more bytes and the typed command is never delivered.
            if ((breakStrat == BreakStrategy.User || breakStrat == BreakStrategy.LastUser) &&
                (termState == null || !termState.UserBreakTable.TestBit(TerminalState.BreakCR)))
            {
                Logger.Log("MON 503B [DVINST]: user break table does not break on CR - falling back " +
                           "to MAC-style line break (unresolved 503B arg layout)", Logger.LogLevel.Warning);
                breakStrat = BreakStrategy.Mac;
            }

            // Identify device type
            string devType = "unknown";
            if (DeviceClassification.IsCharacterDevice(deviceNo)) devType = "character";
            else if (DeviceClassification.IsTerminal(deviceNo)) devType = "terminal";
            else if (DeviceClassification.IsMassStorageFile(deviceNo)) devType = "file";

            Logger.Log($"MON 503B [DVINST]: IN: DevNo={deviceNo} ({Convert.ToString(deviceNo, 8)}o), MaxNo={maxBytes}, BuffAddr=0x{bufferAddr:X8}", Logger.LogLevel.Debug);
            Logger.Log($"MON 503B [DVINST]:     DeviceType={devType}, BreakStrat={breakStrat}, EchoStrat={echoStrat}", Logger.LogLevel.Debug);

            // Validate byte count
            if (maxBytes > DVINST_MAX_BYTES)
            {
                Logger.Log($"MON 503B [DVINST]: MaxNo {maxBytes} exceeds max {DVINST_MAX_BYTES}", Logger.LogLevel.Warning);
                // Decimal 124 = "Illegal parameter" (octal 174). Monitor Calls.md Appendix A, line 26245.
                _regs.I1 = 124;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            if (maxBytes == 0)
            {
                // Nothing to read
                WriteMemory32(retCountAddr, 0);  // NoOfBytesRet = 0
                return new MonitorCallResult(success: true, kFlag: false);
            }

            byte[] buffer = new byte[DVINST_MAX_BYTES];
            uint bytesRead = 0;
            int ch;

            // Route by device class
            if (DeviceClassification.IsCharacterDevice(deviceNo) ||
                DeviceClassification.IsTerminal(deviceNo))
            {
                // Character device or terminal: use console I/O
                if (_consoleIO == null)
                {
                    Logger.Log($"MON 503B [DVINST]: DeviceNo={deviceNo} -> No console handler", Logger.LogLevel.Warning);
                    WriteMemory32(retCountAddr, 0);
                    return new MonitorCallResult(success: true, kFlag: false);
                }

                // Set blocking state for debugger visibility
                _regs.BlockingState = BlockingState.WaitingForInput;
                _regs.BlockingDescription = "MON 503 DVINST - waiting for terminal input";

                try
                {
                    while (bytesRead < maxBytes)
                    {
                        // Read character - blocks for interactive console
                        // ReadChar returns -1 on timeout or EOF. For interactive console,
                        // we keep waiting until we get at least one character (blocking behavior).
                        ch = _consoleIO.ReadChar();
                        if (ch < 0)
                        {
                            // Check if console has been shut down (real EOF)
                            if (_consoleIO.IsShutdown)
                            {
                                if (bytesRead == 0)
                                {
                                    // Genuine EOF from an INSTALLED console with nothing buffered =
                                    // batch stdin exhausted. Do NOT fall through and return
                                    // "0 bytes + success": the caller then re-reads forever
                                    // (measured on the C side: NC 515k+ and the linker 123k
                                    // zero-byte reads, a silent spin that looks like a hang).
                                    // nd500x suspends here and its shell run loop breaks the run
                                    // when wait_for_input reports EOF; the equivalent here is to
                                    // stop the CPU so the program - and any nested sub-program -
                                    // terminates cleanly. An interactive terminal never reaches
                                    // this: its ReadChar blocks and only reports shutdown when the
                                    // session is actually closed, where stopping is likewise right.
                                    Logger.Log($"MON 503B [DVINST]: console EOF on device {deviceNo} with no input - stopping the run (batch end)", Logger.LogLevel.Machine);
                                    return MonitorCallResult.CreateHalt("MON 503B DVINST - console EOF (batch end)");
                                }

                                break;  // Real EOF, but deliver what was already read
                            }

                            // If we have no bytes yet and console is interactive, yield to allow frame renders
                            // This is the I/O wait state mechanism - we save state and return,
                            // allowing the emulation loop to render frames while we wait for input
                            if (bytesRead == 0 && _consoleIO.IsInteractive)
                            {
                                // Check if debugger requested pause - exit MON call early
                                // This is critical for debugger pause to work while waiting for input
                                if ((_regs.stopMode & StopMode.PAUSED) != 0)
                                {
                                    // Return what we have (nothing) - program will retry
                                    break;
                                }

                                // YIELD: Save state and return to allow frame renders
                                // BlockingState.WaitingForInput is already set (line 164)
                                SetPendingIO(new PendingIOState
                                {
                                    Type = PendingIOType.ConsoleInput,
                                    MonNumber = 503,
                                    ArgAddresses = argAddresses,
                                    ArgCount = argCount,
                                    State = new System.Collections.Generic.Dictionary<string, object>
                                    {
                                        ["deviceNo"] = deviceNo,
                                        ["maxBytes"] = maxBytes,
                                        ["retCountAddr"] = retCountAddr,
                                        ["bufferAddr"] = bufferAddr,
                                        ["breakStrat"] = breakStrat,
                                        ["echoStrat"] = echoStrat,
                                        ["eightBitIO"] = eightBitIO,
                                        ["bytesRead"] = bytesRead,
                                        ["buffer"] = buffer
                                    },
                                    OriginalPC = _regs.PC,
                                    StartTime = EmulatedNow
                                });

                                // Return pending (CPU should NOT continue to caller)
                                return MonitorCallResult.CreatePending();
                            }
                            // Non-interactive console or we have some bytes - return what we have
                            break;
                        }

                        buffer[bytesRead++] = (byte)ch;

                        // Echo based on strategy
                        if (ShouldEchoCharEx((byte)ch, echoStrat, termState, eightBitIO))
                        {
                            _consoleIO.WriteChar(ch);
                        }

                        // Check for break character based on strategy
                        if (IsBreakCharEx((byte)ch, breakStrat, termState, eightBitIO))
                        {
                            break;
                        }
                    }
                }
                finally
                {
                    // Clear blocking state when done (even on exception)
                    _regs.BlockingState = BlockingState.None;
                    _regs.BlockingDescription = "";
                }

                Logger.Log($"MON 503B [DVINST]: Read {bytesRead} bytes from console (device {deviceNo})", Logger.LogLevel.Debug);
            }
            else if (DeviceClassification.IsMassStorageFile(deviceNo))
            {
                // Mass storage file: read from open file table
                OpenFileEntry entry = _openFileTable.Get((int)deviceNo);
                if (entry == null || !entry.InUse)
                {
                    Logger.Log($"MON 503B [DVINST]: File {deviceNo} not open", Logger.LogLevel.Warning);
                    // Decimal 90 = "No file opened with this number" (octal 132). Monitor Calls.md Appendix A, line 26198.
                    // (DeviceNo already passed the mass-storage range check above; this is purely a not-open check.)
                    _regs.I1 = 90;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                // Check access mode allows reading. DVINST is byte-stream (sequential) input.
                // Matches C reference (mon_503B_InputString.c:272): blocks ACCESS_SEQ_WRITE(0)
                // and ACCESS_SEQ_APPEND(5) - the two write-only sequential modes.
                if (entry.AccessMode == FileAccessMode.SequentialWrite ||
                    entry.AccessMode == FileAccessMode.SequentialWriteAppend)
                {
                    Logger.Log($"MON 503B [DVINST]: File {deviceNo} not open for reading", Logger.LogLevel.Warning);
                    // Decimal 84 = "Not open for sequential read" (octal 124). Monitor Calls.md Appendix A, line 26192.
                    _regs.I1 = 84;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                bool hitFileEof = false;
                while (bytesRead < maxBytes)
                {
                    ch = _openFileTable.ReadByte((int)deviceNo);
                    if (ch < 0)
                    {
                        hitFileEof = true;
                        break;  // EOF
                    }

                    buffer[bytesRead++] = (byte)ch;

                    // Check for break character (for file I/O too)
                    if (IsBreakCharEx((byte)ch, breakStrat, termState, eightBitIO))
                    {
                        break;
                    }
                }

                // ZERO bytes at file EOF is error 3 "End of file" with K set, NOT a success -
                // port of mon_503B_InputString.c:424-427. The ND LINKER's file-read loop (call
                // site 0xB0039D42, dispatcher 0xB004D4F4 service 0x143) polls DVINST until this
                // exact K=1/I1=3 return ends the loop (C trace: 366th call returns I1=3 K=1 and
                // the linker winds down and writes the DOM); "0 bytes + success" here made it
                // retry forever - the LINKER-B01 post-command spin at 0xB0039Cxx/0xB0039Dxx,
                // fix part 5, 2026-08-09. A read that DELIVERED bytes before hitting EOF is
                // still a success; the EOF is reported on the NEXT call, exactly like the C.
                if (bytesRead == 0 && hitFileEof)
                {
                    Logger.Log($"MON 503B [DVINST]: File {deviceNo} at EOF - error 3 End of file", Logger.LogLevel.Device);
                    WriteMemory32(retCountAddr, 0);
                    // Decimal 3 = "End of file" (octal 003). Monitor Calls.md Appendix A, line 26098.
                    _regs.I1 = 3;
                    return new MonitorCallResult(success: false, kFlag: true);
                }

                Logger.Log($"MON 503B [DVINST]: Read {bytesRead} bytes from file {deviceNo}", Logger.LogLevel.Debug);
            }
            else
            {
                // Unsupported device type
                Logger.Log($"MON 503B [DVINST]: Unsupported device {deviceNo}", Logger.LogLevel.Warning);
                // Decimal 24 = "No such device name" (octal 030), as the C reports.
                _regs.I1 = 24;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Write buffer to emulator memory
            for (uint i = 0; i < bytesRead; i++)
            {
                WriteMemory8(bufferAddr + i, buffer[i]);
            }

            // Return number of bytes read
            WriteMemory32(retCountAddr, bytesRead);

            // Log the string content (sanitized for display)
            if (bytesRead > 0)
            {
                int displayLen = (int)Math.Min(bytesRead, 64);
                char[] displayBuf = new char[displayLen];
                for (int i = 0; i < displayLen; i++)
                {
                    byte c = buffer[i];
                    displayBuf[i] = (c >= 0x20 && c < 0x7F) ? (char)c : '.';
                }
                string content = new string(displayBuf);
                string suffix = bytesRead > 64 ? "..." : "";

                Logger.Log($"MON 503B [DVINST]: OUT: Read {bytesRead} bytes, wrote to 0x{bufferAddr:X8}", Logger.LogLevel.Debug);
                Logger.Log($"MON 503B [DVINST]:     Content: \"{content}\"{suffix}", Logger.LogLevel.Debug);

                // Hex dump of first 32 bytes
                int hexCount = (int)Math.Min(bytesRead, 32);
                string hex = BitConverter.ToString(buffer, 0, hexCount).Replace("-", " ");
                Logger.Log($"MON 503B [DVINST]:     Hex: {hex}", Logger.LogLevel.Debug);
            }
            else
            {
                Logger.Log($"MON 503B [DVINST]: OUT: Read 0 bytes", Logger.LogLevel.Debug);
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Check if character is a break character based on strategy.
        /// </summary>
        private bool IsBreakCharEx(byte ch, int strategy, TerminalState termState, bool eightBitIO)
        {
            // 8-bit I/O mode special handling for chars >= 128
            if (eightBitIO && ch >= 128)
            {
                if (termState?.UserBreakTable.TestBit(7) == true)
                    return true;  // All high-bit chars break
                return false;
            }

            switch (strategy)
            {
                case BreakStrategy.None:
                    return false;

                case BreakStrategy.All:
                    return true;

                case BreakStrategy.Control:
                    return ch < 32;

                case BreakStrategy.Mac:
                    return ch == TerminalState.BreakCR || ch == TerminalState.BreakLF ||
                           ch == TerminalState.BreakESC || ch == TerminalState.BreakEOF ||
                           ch == TerminalState.BreakEND;

                case BreakStrategy.System3:
                case BreakStrategy.System4:
                case BreakStrategy.System5:
                case BreakStrategy.System6:
                    // PLACEHOLDER: use MAC as fallback
                    return ch == TerminalState.BreakCR || ch == TerminalState.BreakLF ||
                           ch == TerminalState.BreakESC || ch == TerminalState.BreakEOF ||
                           ch == TerminalState.BreakEND;

                case BreakStrategy.User:
                case BreakStrategy.LastUser:
                    // Strategy 7 and 8 both use same user table
                    return termState?.UserBreakTable.TestBit(ch) ?? false;

                case BreakStrategy.MaxOnly:
                    // Strategy 9: No character breaks - only count-based
                    return false;

                default:
                    // Unknown - use MAC
                    return ch == TerminalState.BreakCR || ch == TerminalState.BreakLF ||
                           ch == TerminalState.BreakESC || ch == TerminalState.BreakEOF ||
                           ch == TerminalState.BreakEND;
            }
        }

        /// <summary>
        /// Check if character should be echoed based on strategy.
        /// IMPORTANT: Echo table has INVERTED semantics - bit=0 means echo!
        /// </summary>
        private bool ShouldEchoCharEx(byte ch, int strategy, TerminalState termState, bool eightBitIO)
        {
            // 8-bit I/O mode special handling for chars >= 128
            if (eightBitIO && ch >= 128)
            {
                if (termState?.UserEchoTable.TestBit(7) == true)
                    return true;  // All high-bit chars echoed
                return false;
            }

            switch (strategy)
            {
                case EchoStrategy.None:
                    return false;

                case EchoStrategy.All:
                    return true;

                case EchoStrategy.NoControl:
                    return ch >= 32 && ch < 127;

                case EchoStrategy.Mac:
                    return (ch >= 32 && ch < 127) ||
                           ch == TerminalState.BreakCR || ch == TerminalState.BreakLF;

                case EchoStrategy.System3:
                case EchoStrategy.System4:
                case EchoStrategy.System5:
                case EchoStrategy.System6:
                    // PLACEHOLDER: use "echo all except control"
                    return ch >= 32 && ch < 127;

                case EchoStrategy.User:
                case EchoStrategy.LastUser:
                    // INVERTED: bit=0 means echo, bit=1 means don't echo
                    if (termState?.UserEchoTable != null)
                        return !termState.UserEchoTable.TestBit(ch);
                    return true;

                default:
                    return true;
            }
        }
    }
}

#endif
