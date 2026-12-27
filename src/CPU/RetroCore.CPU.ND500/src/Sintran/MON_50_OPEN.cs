//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using RetroCore.CPU.ND500.Sintran.FileSystem;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// OPEN - Open a file.
        /// Code 50B (octal) = 40 decimal
        ///
        /// Opens a file. You cannot access a file before you open it.
        /// Specify what kind of access you want.
        ///
        /// Parameters (from MASTER reference ND-860228.2 EN):
        ///   [IO] FileNo (INTEGER) - If 0 on input, returns ND-500 file number. Otherwise specifies file number to use.
        ///   [I]  AccessCode (INTEGER) - Access code 0-9:
        ///        0 = Sequential write
        ///        1 = Sequential read
        ///        2 = Random read or write
        ///        3 = Random read only
        ///        4 = Sequential read or write
        ///        5 = Sequential write append
        ///        6 = Random read or write common on contiguous files
        ///        7 = Random read common on contiguous files
        ///        8 = Random read or write on contiguous files (direct transfer for RT)
        ///        9 = Random read, write append for WriteToFile
        ///   [I]  FileName (STRING) - File name string (up to 64 characters, 0x27 terminated)
        ///   [I]  FileType (STRING) - Default file type string (up to 4 characters, 0x27 terminated)
        ///
        /// Returns:
        ///   File number in W1 (I1) register on success
        ///   K flag set on error, error code in W1:
        ///     46  = No such filename (line 26154)
        ///     68  = No such access code (line 26176)
        ///     69  = File already open (line 26177)
        ///     81  = Attempt to open too many mass storage files (line 26189)
        ///     87  = File number out of range (line 26195)
        ///     111 = Missing parameter (line 26232)
        /// </summary>
        internal MonitorCallResult OPEN(uint argCount, uint[] argAddresses)
        {
            // Defensive check for argument count - need 4 params: FileNo, AccessCode, FileName, FileType
            if (argCount < 4 || argAddresses == null || argAddresses.Length < 4)
            {
                Logger.Log($"MON 50B [OPEN / OpenFile]: argCount={argCount} -> Error: Missing parameters (need 4)", Logger.LogLevel.Warning);
                // Decimal 111 = "Missing parameter" (octal 157). Monitor Calls.md Appendix A, line 26232.
                _regs.I1 = 111;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Parameter order per MASTER reference (ND-860228.2 EN):
            // [0] FileNo (IO) - If 0, returns allocated file number; otherwise use specified number
            // [1] AccessCode (I)
            // [2] FileName (STRING)
            // [3] FileType (STRING)

            // Read FileNo - if 0, allocate new; otherwise use specified
            int fileNoInput = (int)ReadMemory32(argAddresses[0]);

            // Read access code
            uint accessCode = ReadMemory32(argAddresses[1]);
            if (accessCode > 9)
            {
                Logger.Log($"MON 50B [OPEN / OpenFile]: AccessCode={accessCode} -> Error: Invalid access code", Logger.LogLevel.Warning);
                // Decimal 68 = 104B "No such access code"
                // (ND-860228-2-EN SINTRAN III Monitor Calls, Appendix A error list).
                //
                // This is the SPECIFIC documented error for exactly this condition, and it is what
                // the caller needs: "your access code is not one of mine" tells a program which
                // argument to fix, where the generic 174B "illegal parameter" does not.
                //
                // The C reports 174B here (mon_50B_OpenFile.c:41). The C is the side that moves -
                // see DOCS\ND500_MON_PORT_DISAGREEMENTS.md #1.
                _regs.I1 = 68;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Read filename and file type (handles FORTRAN descriptors and SINTRAN strings).
            //
            // THE ARGUMENT IS A BUFFER SIZE, NOT A CHARACTER COUNT. ReadDescriptorString keeps
            // maxLength-1 characters, so 64 yielded 63 and 4 yielded THREE - which silently turned
            // every 4-character SINTRAN file type into a 3-character one: DATA -> DAT, SYMB -> SYM,
            // PROG -> PRO. The open then went looking for the wrong host file and failed with 46
            // "no such file name", or worse, opened a different file that happened to match.
            //
            // The C sizes these buffers 65 and 5 for the same 64 and 4 usable characters
            // (mon_50B_OpenFile.c:65 and :69, "Read file type string (up to 4 chars)"). Match it.
            //
            // Found by TestMON_DeviceOutputChecks, which opens OUTTEST:DATA read-only - the audit
            // read this line and did not spot the off-by-one.
            string filename = ReadDescriptorString(argAddresses[2], 65);
            string filetype = ReadDescriptorString(argAddresses[3], 5);

            Logger.Log($"MON 50B [OPEN / OpenFile]: FileNoIn={fileNoInput}, AccessCode={accessCode}, FileName='{filename}', Type='{filetype}'", Logger.LogLevel.Debug);

            // Open file via OpenFileTable
            // Per MASTER reference: If FileNo is 0, allocate new; otherwise use specified number
            int fileNumber = _openFileTable.Open(filename, filetype, (FileAccessMode)accessCode, fileNoInput);
            if (fileNumber < 0)
            {
                // Map error code. OpenFileTable.Open() returns the true SINTRAN decimal
                // error code, negated, as its sentinel value - see OpenFileTable.cs.
                uint errorCode;
                switch (fileNumber)
                {
                    case -87: errorCode = 87; break;  // File number out of range (line 26195)
                    case -46: errorCode = 46; break;  // No such filename (line 26154)
                    case -69: errorCode = 69; break;  // File already open (line 26177)
                    // Decimal 81 = 121B "Attempt to open too many MASS STORAGE files".
                    //
                    // BOTH candidates are documented in the manual's Appendix A error list:
                    //   107B / 71 - Attempt to open too many files
                    //   121B / 81 - Attempt to open too many mass storage files
                    // MON 50B OPEN opens a file in the file system, which IS a mass-storage open,
                    // so 121B is the one that names the limit actually reached. The C reports 107B
                    // (MON_ERR_TOO_MANY_FILES_OPEN, mon_50B_OpenFile.c:64) and moves to match -
                    // see DOCS\ND500_MON_PORT_DISAGREEMENTS.md #2.
                    case -81: errorCode = 81; break;
                    default: errorCode = 124; break;  // Illegal parameter (octal 174, line 26245) - unmapped negative sentinel
                }

                Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{filename}.{filetype}' -> Error: {errorCode}", Logger.LogLevel.Warning);
                _regs.I1 = errorCode;
                return new MonitorCallResult(success: false, kFlag: true);
            }

            Logger.Log($"MON 50B [OPEN / OpenFile]: FileName='{filename}.{filetype}', AccessCode={accessCode} -> Opened as FileNo={fileNumber}", Logger.LogLevel.Machine);

            // Return file number in I1/W1 register
            _regs.I1 = (uint)fileNumber;

            // Also write file number back to FileNo output parameter (it's IO)
            WriteMemory32(argAddresses[0], (uint)fileNumber);

            return new MonitorCallResult(success: true, kFlag: false);
        }
    }
}

#endif
