//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// Partial class containing monitor call definitions.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983
    ///
    /// Monitor call codes (octal):
    ///   b - callable from background
    ///   f - callable from FORTRAN
    ///   r - callable from RT programs/foreground
    /// </summary>
    public partial class SintranEmulation
    {
        /// <summary>
        /// Initialize all SINTRAN monitor call definitions.
        /// Handlers are added for implemented calls; others remain null.
        /// </summary>
        private void InitializeMonitorCalls()
        {
            _monitorDictionary.Clear();

            // ===========================================
            // COMMONLY-USED MONITOR CALLS
            // ===========================================
            AddMonitorFunctionEx("0", "LEAVE", "ExitFromProgram", MonitorFunctionType.Unknown,
                "Terminates the program. Returns to SINTRAN III. Batch jobs continues with the next command.",
                "brf", MonImplStatus.Validated, 0, "", LEAVE);
            AddMonitorFunctionEx("1", "INBT", "InByte", MonitorFunctionType.DeviceHandling,
                "Read one byte from a device or a file. Suspends your program until the byte is received.",
                "brf", MonImplStatus.Validated, 2,
                "[I] DeviceNumber (INTEGER): Logical device number\\n[O] Byte (INTEGER): The byte received",
                INBT);
            AddMonitorFunctionEx("2", "OUTBT", "OutByte", MonitorFunctionType.DeviceHandling,
                "Write one byte to a device or a file.",
                "brf", MonImplStatus.Validated, 2,
                "[I] DeviceNumber (INTEGER): Logical device number\\n[I] Byte (INTEGER): The byte to write",
                OUTBT);
            AddMonitorFunction("3", "ECHOM", "SetEcho", MonitorFunctionType.TerminalHandling, "Set echo for a terminal", "brf", ECHOM);
            AddMonitorFunction("4", "BRKM", "SetBreak", MonitorFunctionType.TerminalHandling, "Set break characters", "brf", BRKM);
            AddMonitorFunction("5", "RDISK", "ReadScratchFile", MonitorFunctionType.FileOperations, "Read randomly from the scratch file", "b", RDISK);
            AddMonitorFunction("6", "WDISK", "WriteScratchFile", MonitorFunctionType.FileOperations, "Write randomly to the scratch file", "b", WDISK);
            AddMonitorFunction("7", "RPAGE", "ReadBlock", MonitorFunctionType.FileOperations, "Read random blocks from a file", "br", RPAGE);

            AddMonitorFunction("10", "WPAGE", "WriteBlock", MonitorFunctionType.FileOperations, "Write random blocks to a file", "br", WPAGE);
            AddMonitorFunctionEx("11", "TIME", "GetBasicTime", MonitorFunctionType.RTProgramExecution,
                "Gets the current internal time. The internal time is specified in basic time units. There are 50 basic time units per second.",
                "brf", MonImplStatus.Validated, 1,
                "[O] BasicTime (LONGINT): Internal time in basic time units (1/50s). Output returned in W1 register.",
                TIME);
            AddMonitorFunction("12", "SETCM", "SetCommandBuffer", MonitorFunctionType.TerminalHandling, "Set command input buffer", "b", SETCM);
            AddMonitorFunction("13", "CIBUF", "ClearInBuffer", MonitorFunctionType.DeviceHandling, "Clear a device's input buffer", "brf", CIBUF);
            AddMonitorFunction("14", "COBUF", "ClearOutBuffer", MonitorFunctionType.DeviceHandling, "Clear a device's output buffer", "brf", COBUF);
            AddMonitorFunction("16", "MGTTY", "GetTerminalType", MonitorFunctionType.TerminalHandling, "Get the terminal type", "brf", MGTTY);
            AddMonitorFunction("17", "MSTTY", "SetTerminalType", MonitorFunctionType.TerminalHandling, "Set terminal type", "brf", MSTTY);
            AddMonitorFunction("20", "WCI", "WCI", MonitorFunctionType.Internal, "Wait for interrupt", "b");
            AddMonitorFunction("21", "M8INB", "InUpTo8Bytes", MonitorFunctionType.DeviceHandling, "Read up to 8 bytes from a device", "br", M8INB);
            AddMonitorFunction("22", "M8OUT", "OutUpTo8Bytes", MonitorFunctionType.DeviceHandling, "Write up to 8 characters", "br", M8OUT);
            AddMonitorFunction("23", "B8INB", "In8Bytes", MonitorFunctionType.FileOperations, "Read 8 bytes", "br", B8INB);
            AddMonitorFunction("24", "B8OUT", "Out8Bytes", MonitorFunctionType.FileOperations, "Write 8 bytes", "br", B8OUT);
            AddMonitorFunction("25", "SETW", "", MonitorFunctionType.Unknown, "", "b");
            AddMonitorFunction("26", "LASTC", "GetLastByte", MonitorFunctionType.TerminalHandling, "Get last byte typed on a terminal", "rf", LASTC);
            AddMonitorFunction("27", "RTDSC", "GetRTDescr", MonitorFunctionType.RTProgramExecution, "Gets an RT description", "rf", RTDSC);
            AddMonitorFunction("30", "GETRT", "GetOwnRTAddress", MonitorFunctionType.RTProgramExecution, "Gets the RT description address of the calling program", "brf", GETRT);
            AddMonitorFunction("31", "EXIOX", "IOInstruction", MonitorFunctionType.DeviceHandling, "Execute an IOX machine instruction", "brf", EXIOX);
            AddMonitorFunctionEx("32", "MSG", "OutMessage", MonitorFunctionType.InputAndOutput,
                "Writes a message to the user's terminal. This is convenient for error messages in background programs.",
                "br", MonImplStatus.InProgress, 1,
                "[I] Message (STRING): String message to write to user's terminal (max 512 characters).",
                MSG);
            AddMonitorFunction("33", "ALTON", "AltPageTable", MonitorFunctionType.SegmentAdministration, "Switch page table", "brf", ALTON);
            AddMonitorFunction("34", "ALTOFF", "NormalPageTable", MonitorFunctionType.Unknown, "", "brf", ALTOFF);
            AddMonitorFunction("35", "IOUT", "OutNumber", MonitorFunctionType.InputAndOutput, "Writes a number to a terminal", "bf", IOUT);
            AddMonitorFunction("36", "NOWT", "NoWaitSwitch", MonitorFunctionType.Unknown, "", "brf", NOWT);
            AddMonitorFunction("37", "AIRDW", "ReadADChannel", MonitorFunctionType.DeviceHandling, "Read analog to digital channels", "rf", AIRDW);
            AddMonitorFunction("40", "SPCLO", "CloseSpoolingFile", MonitorFunctionType.PrinterHandling, "Close and print a file", "brf", SPCLO);
            AddMonitorFunction("41", "ROBJE", "ReadObjectEntry", MonitorFunctionType.FileSystemOperations, "Get information about opened files", "brf", ROBJE);
            AddMonitorFunction("42", "OPEN", "", MonitorFunctionType.Unknown, "", "br");
            AddMonitorFunction("43", "CLOSE", "CloseFile", MonitorFunctionType.FileOperations, "Close file after access", "br", CLOSE);
            AddMonitorFunction("44", "RUSER", "GetUserEntry", MonitorFunctionType.FileSystemOperations, "Get information about a user", "brf", RUSER);
            // 45B: native ND-100 meaning is DBRK (DefineBreakpoint), but the ND-500 FraTor tools
            // emit 45B with GTYPR's 4-arg signature and consume the returned SINTRAN file number.
            // We service it as GTYPR to make those tools run (mirrors nd500x decision 2026-07-30).
            AddMonitorFunction("45", "GTYPR", "GetTypeRing", MonitorFunctionType.FileOperations, "Get type/ring of an open file or device (ND-500 tools)", "brf", GTYPR);
            AddMonitorFunction("46", "GBRK", "GetBreakpointInfo", MonitorFunctionType.Internal, "Get info. on debug breakpoint", "b");
            AddMonitorFunction("47", "SBRK", "SetBreakpoint", MonitorFunctionType.Internal, "Start program to be debugged", "b");
            AddMonitorFunction("50", "OPEN", "OpenFile", MonitorFunctionType.FileOperations, "Open a file", "br", OPEN);
            AddMonitorFunction("51", "DMAC", "DMACBreakpoint", MonitorFunctionType.Internal, "Assembly breakpoints", "b");
            AddMonitorFunction("52", "TERMO", "TerminalMode", MonitorFunctionType.TerminalHandling, "Set terminal mode", "brf", TERMO);
            AddMonitorFunction("53", "RSEGM", "GetSegmentEntry", MonitorFunctionType.SegmentAdministration, "Get segment information", "r", RSEGM);
            AddMonitorFunction("54", "MDLFI", "DeleteFile", MonitorFunctionType.FileOperations, "Delete a file", "brf", MDLFI);
            AddMonitorFunction("55", "RSQPE", "GetSpoolingEntry", MonitorFunctionType.FileSystemOperations, "Get spooling queue information", "br", RSQPE);
            AddMonitorFunction("56", "PASET", "SetUserParam", MonitorFunctionType.ErrorHandling, "Set information about termination", "bf", PASET);
            AddMonitorFunction("57", "PAGET", "GetUserParam", MonitorFunctionType.ErrorHandling, "Get information about termination", "bf", PAGET);
            AddMonitorFunction("60", "N500M", "ND500Function", MonitorFunctionType.Internal, "Control the ND-500 from ND-100", "r");
            AddMonitorFunction("61", "FIXC5", "MemoryAllocation", MonitorFunctionType.SegmentAdministration, "Fix or unfix an ND-100 segment", "r", FIXCS);
            AddMonitorFunction("62", "RMAX", "GetBytesInFile", MonitorFunctionType.FileOperations, "Get the number of bytes in a file", "brf", RMAX);
            AddMonitorFunction("63", "B41NW", "In4x2Bytes", MonitorFunctionType.DeviceHandling, "Read 4 words from a device", "br", B41NW);
            AddMonitorFunctionEx("64", "ERMSG", "WarningMessage", MonitorFunctionType.ErrorHandling,
                "Outputs a file system error message. The message is output to the terminal. In batch/mode/RT jobs it is output to the error device. Error code 0 is illegal. The program continues after the message.",
                "brf", MonImplStatus.InProgress, 1,
                "[I] ErrCode (INTEGER): Error code number. Error code 0 is illegal. See SINTRAN III appendix A.",
                ERMSG);
            AddMonitorFunction("65", "QERMS", "ErrorMessage", MonitorFunctionType.ErrorHandling, "Output error message and stop", "brf", QERMS);
            AddMonitorFunction("66", "ISIZE", "InBufferSpace", MonitorFunctionType.DeviceHandling, "Get number of bytes in input buffer", "brf", ISIZE);
            AddMonitorFunction("67", "OSIZE", "OutBufferSpace", MonitorFunctionType.DeviceHandling, "Get number of bytes in output buffer", "brf", OSIZE);
            AddMonitorFunction("70", "COMMND", "CallCommand", MonitorFunctionType.Unknown, "", "bf", COMMND);
            AddMonitorFunction("71", "DESCF", "DisableEscape", MonitorFunctionType.TerminalHandling, "Disable the ESCAPE key", "brf", DESCF);
            AddMonitorFunction("72", "EESCF", "EnableEscape", MonitorFunctionType.TerminalHandling, "Enable the ESCAPE key", "brf", EESCF);
            AddMonitorFunction("73", "SMAX", "SetMaxBytes", MonitorFunctionType.FileOperations, "Set the size of an opened file", "brf", SMAX);
            AddMonitorFunction("74", "SETBT", "SetStartByte", MonitorFunctionType.FileOperations, "Set start byte of a file", "brf", SETBT);
            AddMonitorFunction("75", "REABT", "GetStartByte", MonitorFunctionType.FileOperations, "Get the next byte to access in a file", "brf", REABT);
            AddMonitorFunction("76", "SETBS", "SetBlockSize", MonitorFunctionType.FileOperations, "Set block size of files", "brf", SETBS);
            AddMonitorFunction("77", "SETBL", "SetStartBlock", MonitorFunctionType.FileOperations, "Set start block in a file", "brf", SETBL);

            // ===========================================
            // RT PROGRAM EXECUTION
            // ===========================================
            AddMonitorFunction("100", "RT", "StartRTProgram", MonitorFunctionType.RTProgramExecution, "A general command to start an RT program", "rf", RT);
            AddMonitorFunction("101", "SET", "DelayStart", MonitorFunctionType.RTProgramExecution, "Starts an RT program after a specified time", "rf", SET);
            AddMonitorFunction("102", "ABSET", "StartupTime", MonitorFunctionType.RTProgramExecution, "Starts an RT program at a specified time", "rf", ABSET);
            AddMonitorFunction("103", "INTV", "StartupInterval", MonitorFunctionType.RTProgramExecution, "Also for periodic execution of an RT program", "rf", INTV);
            AddMonitorFunction("104", "HOLD", "SuspendProgram", MonitorFunctionType.RTProgramExecution, "Suspends execution for a given time", "brf", HOLD);
            AddMonitorFunction("105", "ABORT", "StopRTProgram", MonitorFunctionType.RTProgramExecution, "Aborts an RT program", "rf", ABORT);
            AddMonitorFunction("106", "CONCT", "StartOnInterrupt", MonitorFunctionType.RTProgramExecution, "Connects a program to an interrupt, implying it starts upon interrupt", "rf", CONCT);
            AddMonitorFunction("107", "DSCNT", "NoInterruptStart", MonitorFunctionType.RTProgramExecution, "Disconnects a program from an interrupt", "rf", DSCNT);
            AddMonitorFunction("110", "PRIOR", "SetRTPriority", MonitorFunctionType.RTProgramExecution, "Sets the priority of an RT program", "rf", PRIOR);
            AddMonitorFunction("111", "UPDAT", "SetClock", MonitorFunctionType.Unknown, "", "rf", UPDAT);
            AddMonitorFunction("112", "CLADJ", "AdjustClock", MonitorFunctionType.Unknown, "", "rf", CLADJ);
            AddMonitorFunction("113", "CLOCK", "GetCurrentTime", MonitorFunctionType.Unknown, "", "brf", CLOCK);
            AddMonitorFunctionEx("114", "TUSED", "GetTimeUsed", MonitorFunctionType.RTProgramExecution,
                "Gets the time you have used the CPU since you logged in. In batch jobs, you get the time since you entered the job. CPU time is in basic time units (1/50th second).",
                "bf", MonImplStatus.Validated, 1,
                "[O] TimeUsed (LONGINT): CPU time used in basic time units (1/50s). Output returned in W1 register.",
                TUSED);
            AddMonitorFunction("115", "FIX", "FixScattered", MonitorFunctionType.SegmentAdministration, "Fix a segment in memory", "rf", FIX);
            AddMonitorFunction("116", "UNFIX", "UnFixSegment", MonitorFunctionType.SegmentAdministration, "Release a fixed segment", "rf", UNFIX);
            AddMonitorFunction("117", "RFILE", "ReadFromFile", MonitorFunctionType.FileOperations, "Read randomly from a file", "brf", RFILE);
            AddMonitorFunction("120", "WFILE", "WriteToFile", MonitorFunctionType.FileOperations, "Write randomly to a file", "brf", WFILE);
            AddMonitorFunction("121", "WAITF", "AwaitFileTransfer", MonitorFunctionType.DeviceHandling, "Check data transfer", "rf", WAITF);
            AddMonitorFunction("122", "RESRV", "ReserveResource", MonitorFunctionType.DeviceHandling, "Reserve a file or device", "brf", RESRV);
            AddMonitorFunction("123", "RELES", "ReleaseResource", MonitorFunctionType.DeviceHandling, "Release a device or a file", "brf", RELES);
            AddMonitorFunction("124", "PRSRV", "ForceReserve", MonitorFunctionType.DeviceHandling, "Force reserve a device", "rf", PRSRV);
            AddMonitorFunction("125", "PRLRS", "ForceRelease", MonitorFunctionType.DeviceHandling, "Release another program's device", "rf", PRLRS);
            AddMonitorFunction("126", "DSET", "ExactDelayStart", MonitorFunctionType.RTProgramExecution, "Starts an RT program after a given period", "rf", DSET);
            AddMonitorFunction("127", "DABST", "ExactStartup", MonitorFunctionType.RTProgramExecution, "Starts an RT program at a specific time", "rf", DABST);
            AddMonitorFunction("130", "DINTV", "ExactInterval", MonitorFunctionType.RTProgramExecution, "Enables periodic execution of an RT program", "rf", DINTV);
            AddMonitorFunction("131", "ABSTR", "DataTransfer", MonitorFunctionType.DeviceHandling, "Data to and from mass storage", "rf", ABSTR);
            AddMonitorFunction("132", "MCALL", "JumpToSegment", MonitorFunctionType.SegmentAdministration, "Jump to another ND-100 segment", "r", MCALL);
            AddMonitorFunction("133", "MEXIT", "ExitFromSegment", MonitorFunctionType.SegmentAdministration, "Exchange current segments", "rf", MEXIT);
            AddMonitorFunction("134", "RTEXT", "ExitRTProgram", MonitorFunctionType.RTProgramExecution, "Exits from an RT program", "brf", RTEXT);
            AddMonitorFunction("135", "RTWT", "WaitForRestart", MonitorFunctionType.RTProgramExecution, "Sets an RT program in a wait state", "rf", RTWT);
            AddMonitorFunction("136", "RTON", "EnableRTStart", MonitorFunctionType.RTProgramExecution, "Enables the start of RT programs", "rf", RTON);
            AddMonitorFunction("137", "RTOFF", "DisableRTStart", MonitorFunctionType.RTProgramExecution, "Disables the start of RT programs", "rf", RTOFF);
            AddMonitorFunction("140", "WHDEV", "ReservationInfo", MonitorFunctionType.DeviceHandling, "Check device reservation", "rf", WHDEV);
            AddMonitorFunction("141", "IOSET", "DeviceControl", MonitorFunctionType.DeviceHandling, "Set control information for a device", "brf", IOSET);
            AddMonitorFunctionEx("142", "ERMON", "ToErrorDevice", MonitorFunctionType.ErrorHandling,
                "Outputs a user-defined, real-time error. The error message is output on the error device (normally the console). Example output: 'HH.MM.SS ERROR nn, USER ERROR, SUBERROR m'.",
                "rf", MonImplStatus.InProgress, 2,
                "[I] ErrorNumber (INTEGER): Error number (50-69). This number is output following 'ERROR'.\\n[I] SubErrorNumber (INTEGER): Suberror number.",
                ERMON);
            AddMonitorFunctionEx("143", "RSIO", "ExecutionInfo", MonitorFunctionType.RTProgramExecution,
                "Gets information about the execution of the calling program. Returns execution mode, terminal numbers, and user/directory index.",
                "bf", MonImplStatus.Validated, 4,
                "[O] ExecutionMode (INTEGER): 0=interactive, 1=batch, 2=mode, 3=RT\\n[O] InputDev (INTEGER): Logical device number for command input\\n[O] OutputDev (INTEGER): Logical device number for command output\\n[O] UserIndex (INTEGER): Directory index (bits 8-15) + User index (bits 0-7)",
                RSIO);
            AddMonitorFunction("144", "MAGTP", "DeviceFunction", MonitorFunctionType.DeviceHandling, "Various device functions", "brf", MAGTP);
            AddMonitorFunction("145", "ACM", "", MonitorFunctionType.NotSupported, "", "brf");
            AddMonitorFunction("146", "IPRIV", "PrivInstruction", MonitorFunctionType.RTProgramExecution, "Executes a privileged instruction", "r", IPRIV);
            AddMonitorFunction("147", "CAMAC", "CAMACFunction", MonitorFunctionType.DeviceHandling, "Operate CAMAC", "rf", CAMAC);
            AddMonitorFunction("150", "GL", "CAMACGLRegister", MonitorFunctionType.DeviceHandling, "Read the CAMAC GL register", "rf", GL);
            AddMonitorFunction("151", "GRTDA", "GetRTAddress", MonitorFunctionType.RTProgramExecution, "Gets an RT description address", "rf", GRTDA);
            AddMonitorFunction("152", "GRTNA", "GetRTName", MonitorFunctionType.RTProgramExecution, "Gets the name of an RT program", "r", GRTNA);
            AddMonitorFunction("153", "IOXN", "CAMACIOInstruction", MonitorFunctionType.DeviceHandling, "Execute an IOX instruction", "rf", IOXIN);
            AddMonitorFunction("154", "ASSIG", "AssignCAMACLAM", MonitorFunctionType.DeviceHandling, "Assign CAMAC LAM", "rf", ASSIG);
            AddMonitorFunction("155", "GRAPH", "GraphicFunction", MonitorFunctionType.Unknown, "", "brf", GRAPH);
            AddMonitorFunction("156", "TRACB", "", MonitorFunctionType.NotSupported, "", "br");
            AddMonitorFunction("157", "ENTSG", "SegmentToPageTable", MonitorFunctionType.SegmentAdministration, "Enter a routine as a direct task", "rf", ENTSG);
            AddMonitorFunction("160", "FIXC", "FixContiguous", MonitorFunctionType.SegmentAdministration, "Fix a segment in memory", "rf", FIXC);
            AddMonitorFunction("161", "INSTR", "InString", MonitorFunctionType.DeviceHandling, "Read a string from a device", "brf", INSTR);
            AddMonitorFunction("162", "OUTST", "OutString", MonitorFunctionType.DeviceHandling, "Write to a peripheral file", "brf", OUTST);
            AddMonitorFunction("163", "WRQI", "AwaitRequest", MonitorFunctionType.Internal, "Wait for request via ND-Net", "brf");
            AddMonitorFunction("164", "WSEG", "SaveSegment", MonitorFunctionType.SegmentAdministration, "Save a segment", "rf", WSEG);
            AddMonitorFunction("165", "DIW", "GetInRegisters", MonitorFunctionType.NotSupported, "", "rf", DIW);
            AddMonitorFunction("166", "DOLW", "SetOutRegisters", MonitorFunctionType.Internal, "Set device-interface registers", "rf");
            AddMonitorFunction("167", "REENT", "AttachSegment", MonitorFunctionType.SegmentAdministration, "Attach a reentrant segment", "rf", REENT);
            AddMonitorFunction("170", "US0", "UserDef0", MonitorFunctionType.Unknown, "", "r", US0);
            AddMonitorFunction("171", "US1", "UserDef1", MonitorFunctionType.Unknown, "", "r", US1);
            AddMonitorFunction("172", "US2", "UserDef2", MonitorFunctionType.Unknown, "", "r", US2);
            AddMonitorFunction("173", "US3", "UserDef3", MonitorFunctionType.Unknown, "", "r", US3);
            AddMonitorFunction("174", "US4", "UserDef4", MonitorFunctionType.Unknown, "", "r", US4);
            AddMonitorFunction("175", "US5", "UserDef5", MonitorFunctionType.Unknown, "", "r", US5);
            AddMonitorFunction("176", "US6", "UserDef6", MonitorFunctionType.Unknown, "", "r", US6);
            AddMonitorFunction("177", "US7", "UserDef7", MonitorFunctionType.Unknown, "", "r", US7);

            // ===========================================
            // DATA COMMUNICATION
            // ===========================================
            AddMonitorFunction("200", "XMSG", "XMSGFunction", MonitorFunctionType.DataCommunication, "Program to program communication", "br", XMSG);
            AddMonitorFunction("201", "MHDLC", "HDLCFunction", MonitorFunctionType.DataCommunication, "Operate link to remote computer", "br", MHDLC);
            AddMonitorFunction("206", "EDTRM", "TerminationHandling", MonitorFunctionType.ErrorHandling, "Set termination handling", "br", EDTMP);
            AddMonitorFunction("207", "RERRP", "GetErrorInfo", MonitorFunctionType.ErrorHandling, "Get error information", "br", RERRP);
            AddMonitorFunction("212", "SREEN", "Reentrant Segment", MonitorFunctionType.SegmentAdministration, "Connect reentrant segment", "br", SREEN);
            AddMonitorFunction("213", "MUIDI", "GetDirUserIndexes", MonitorFunctionType.FileSystemOperations, "Get user and directory indexes", "br", MUIDI);
            AddMonitorFunction("214", "GUSNA", "GetUserName", MonitorFunctionType.FileSystemOperations, "Get current user name", "br", GUSNA);
            AddMonitorFunction("215", "DROBJ", "GetObjectEntry", MonitorFunctionType.FileSystemOperations, "Get file information", "br", DROBJ);
            AddMonitorFunction("216", "DWOBJ", "SetObjectEntry", MonitorFunctionType.FileSystemOperations, "Change file information", "br", DWOBJ);
            AddMonitorFunction("217", "GUIOI", "GetAllFileIndexes", MonitorFunctionType.FileSystemOperations, "Get directory, user, and object index", "br", GUIOI);
            AddMonitorFunction("220", "DOPEN", "DirectOpen", MonitorFunctionType.FileOperations, "Open file with special access rights", "br", DOPEN);
            AddMonitorFunction("221", "CRALF", "CreateFile", MonitorFunctionType.FileOperations, "Create or allocate a file", "br", CRALF);
            AddMonitorFunction("222", "GBSIZ", "GetAddressArea", MonitorFunctionType.SegmentAdministration, "Get address area size", "b", GBSIZ);
            AddMonitorFunction("227", "MSDAE", "SetEscLocalChars", MonitorFunctionType.TerminalHandling, "Set escape and local characters", "br", MSDAE);
            AddMonitorFunction("230", "MGDAE", "GetEscLocalChars", MonitorFunctionType.DataCommunication, "Get escape and local characters", "br", MGDAE);
            AddMonitorFunction("231", "EXPFI", "ExpandFile", MonitorFunctionType.FileOperations, "Increase the file size", "br", EXPFI);
            AddMonitorFunction("232", "MRNFI", "RenameFile", MonitorFunctionType.FileOperations, "Rename a file", "br", MRNFI);
            AddMonitorFunction("234", "SPEFI", "SetPeripheral Name", MonitorFunctionType.DeviceHandling, "Set a file as peripheral", "br", SPEFI);
            AddMonitorFunction("235", "SCROP", "ScratchOpen", MonitorFunctionType.FileOperations, "Open a file as a scratch file", "br", SCROP);
            AddMonitorFunction("236", "SPERD", "SetPermanentOpen", MonitorFunctionType.FileOperations, "Set a file permanently open", "br", SPERD);
            AddMonitorFunction("237", "SFACC", "SetFileAccess", MonitorFunctionType.FileOperations, "Set file access", "br", SFACC);
            AddMonitorFunction("240", "APSPE", "AppendSpooling", MonitorFunctionType.PrinterHandling, "Print a file", "br", APSPE);
            AddMonitorFunction("241", "SUSCN", "NewUser", MonitorFunctionType.FileSystemOperations, "Switch user name", "b", SUSCN);
            AddMonitorFunction("242", "RUSCN", "OldUser", MonitorFunctionType.FileSystemOperations, "Reset old user name", "b", RUSCN);
            AddMonitorFunction("243", "FDINA", "GetDirName Index", MonitorFunctionType.FileSystemOperations, "Get directory and name indexes", "br", FDINA);
            AddMonitorFunction("244", "GDIEN", "GetDirEntry", MonitorFunctionType.FileSystemOperations, "Get directory entry", "br", GDIEN);
            AddMonitorFunction("245", "GNAEN", "GetName Entry", MonitorFunctionType.DeviceHandling, "Get disk information", "br", GNAEN);
            AddMonitorFunction("246", "REDIR", "ReserveDir", MonitorFunctionType.FileSystemOperations, "Reserve directory", "br", REDIR);
            AddMonitorFunction("247", "RLDIR", "ReleaseDir", MonitorFunctionType.FileSystemOperations, "Release a directory", "br", RLDIR);
            AddMonitorFunction("250", "FDFDI", "GetDefaultDir", MonitorFunctionType.FileSystemOperations, "Get the default directory", "br", FDFDI);
            AddMonitorFunction("251", "COPAG", "CopyPage", MonitorFunctionType.InputAndOutput, "Copies a page for the BACKUP-SYSTEM", "br", COPAG);
            AddMonitorFunction("252", "BCLOS", "BackupClose", MonitorFunctionType.FileOperations, "Close file for the BACKUP-SYSTEM", "br", BCLOS);
            AddMonitorFunction("253", "CRALN", "NewFileVersion", MonitorFunctionType.FileOperations, "Create new file version", "br", CRALN);
            AddMonitorFunction("254", "GERDV", "GetErrorDevice", MonitorFunctionType.DeviceHandling, "Find error device", "", GERDV);
            AddMonitorFunction("255", "PIOCM", "PIOCFunction", MonitorFunctionType.NotSupported, "", "", PIOCM);
            AddMonitorFunction("256", "DEABF", "FullFileName", MonitorFunctionType.FileSystemOperations, "Get file name in full", "br", DEABF);
            AddMonitorFunction("257", "FOPEN", "OpenFileInfo", MonitorFunctionType.FileSystemOperations, "Get file number", "br", FOPEN);
            AddMonitorFunction("260", "USCNT", "UserControl", MonitorFunctionType.Internal, "Set user control of a device", "");
            AddMonitorFunction("261", "SYCNT", "SystemControl", MonitorFunctionType.Internal, "System control of device", "");
            AddMonitorFunction("262", "CPUST", "GetSystemInfo", MonitorFunctionType.DeviceHandling, "Get information about a device", "", CPUST);
            AddMonitorFunction("263", "GDEVT", "GetDeviceType", MonitorFunctionType.DeviceHandling, "Get information about a device", "", GDEVT);
            AddMonitorFunction("264", "500RF", "ND500ReadFile", MonitorFunctionType.Internal, "ND-500 read file operation", "");
            AddMonitorFunction("265", "500WF", "ND500WriteFile", MonitorFunctionType.Internal, "ND-500 write file operation", "");
            AddMonitorFunction("266", "500MT", "ND500MagTape", MonitorFunctionType.Internal, "ND-500 magnetic tape operation", "");
            AddMonitorFunction("267", "TMOUT", "TimeOut", MonitorFunctionType.Unknown, "", "", TMOUT);
            AddMonitorFunction("270", "RDPAG", "ReadDiskPage", MonitorFunctionType.DeviceHandling, "Read a disk page", "br", RDPAG);
            AddMonitorFunction("271", "WDPAG", "WriteDiskPage", MonitorFunctionType.DeviceHandling, "Write to a disk page", "br", WDPAG);
            AddMonitorFunction("272", "DELPG", "DeletePage", MonitorFunctionType.FileOperations, "Delete page(s) from a file", "br", DELPG);
            AddMonitorFunction("273", "MGFIL", "GetFileName", MonitorFunctionType.FileSystemOperations, "Get file name", "br", MGFIL);
            AddMonitorFunction("274", "FOBJN", "GetFileIndexes", MonitorFunctionType.FileSystemOperations, "Get the file indexes", "br", FOBJN);
            AddMonitorFunction("275", "STRFI", "SetTerminalName", MonitorFunctionType.TerminalHandling, "Set file name for terminals", "r", STRFI);
            AddMonitorFunction("276", "ELOFU", "EnableLocal", MonitorFunctionType.TerminalHandling, "Enable the local function", "b", ELOFU);
            AddMonitorFunction("277", "DLOFU", "DisableLocal", MonitorFunctionType.TerminalHandling, "Disable the local function", "b", DLOFU);
            // 300B/301B are the ND-100 form of the facility MON 405B USTBRK provides on the
            // ND-500: 405B is these two combined behind an on/off flag, and all three drive ONE
            // per-terminal handler state. The manual's overview tables have the architectures
            // backwards; the body pages (p.442, p.490, p.500) are the specific statements.
            // InProgress for the same reason as 405B - the state is recorded, the asynchronous
            // ESCAPE-to-handler transfer is not delivered.
            AddMonitorFunctionEx("300", "EUSEL", "SetEscapeHandling", MonitorFunctionType.TerminalHandling,
                "Enables user-defined escape handling: pressing ESCAPE continues at the given program address instead of terminating the program.",
                "b", MonImplStatus.InProgress, 1,
                "[I] EscapeHandler (INTEGER): address of the user escape handler routine.",
                EUSEL);
            AddMonitorFunctionEx("301", "DUSEL", "StopEscapeHandling", MonitorFunctionType.TerminalHandling,
                "Switches user-defined escape handling off again. Takes no parameters; the stored handler address survives, so a later on without an address reuses it.",
                "b", MonImplStatus.InProgress, 0,
                "(none)",
                DUSEL);
            AddMonitorFunction("302", "ELON", "OnEscLocalFunction", MonitorFunctionType.DataCommunication, "Enable escape and local characters", "b", ELON);
            AddMonitorFunction("303", "ELOFF", "OffEscLocalFunction", MonitorFunctionType.DataCommunication, "Disable escape and local characters", "b", ELOFF);
            AddMonitorFunction("304", "MAPSIB", "SendSIBASMessage", MonitorFunctionType.Internal, "Send request to SIBAS", "br");
            AddMonitorFunction("305", "MSIBB", "GetSIBASMessage", MonitorFunctionType.Internal, "GetSIBASMessage", "br");
            AddMonitorFunction("306", "GTMOD", "GetTerminal Mode", MonitorFunctionType.TerminalHandling, "Get terminal mode", "br", GTMOD);
            AddMonitorFunction("307", "TNOWAI", "TerminalNoWait", MonitorFunctionType.DeviceHandling, "Switch No Wait on and off", "br", TNOWAI);
            AddMonitorFunction("310", "TBIN8", "In8AndFlag", MonitorFunctionType.FileOperations, "Read 8 bytes with break checking", "br", TBIN8);
            AddMonitorFunction("311", "WDIEN", "WriteDirEntry", MonitorFunctionType.FileSystemOperations, "Change a directory entry", "r", WDIEN);
            AddMonitorFunction("312", "MOINF", "CheckMonCall", MonitorFunctionType.Unknown, "", "br", MOINF);
            AddMonitorFunction("313", "IBRISZ", "InBufferState", MonitorFunctionType.DeviceHandling, "Get input buffer information", "br", IBRISZ);
            AddMonitorFunction("314", "SRUSI", "DefaultRemote System", MonitorFunctionType.DataCommunication, "Set default remote system", "br", SRUSI);
            AddMonitorFunction("315", "MLAMU", "LAMUFunction", MonitorFunctionType.SegmentAdministration, "Operate the LAMU system", "?", MLAMU);
            AddMonitorFunction("316", "SRLMO", "SetRemoteAccess", MonitorFunctionType.DataCommunication, "Set remote file access", "?", SRLMO);
            AddMonitorFunction("317", "UECOM", "ExecuteCommand", MonitorFunctionType.Unknown, "Execute a SINTRAN III command", "?", UECOM);
            AddMonitorFunction("320", "UELOG", "UELogin", MonitorFunctionType.Internal, "User Environment login", "?", UELOG);
            // 321B UEADM is a LIVE, implemented call on real SINTRAN L / VSX-500 (C-side carved
            // it from N500-SYMBOLS: named worker @126111B, present in 026-S3IMPIT and 030-S3SM5;
            // 312B MOINF MCTAB reports every populated slot as a named L07 symbol, and UEADM is
            // such a symbol). NC A06's feature-detect (0x08029092: 312B MOINF for 321B) therefore
            // expects a NON-ZERO entry ("available"); returning 0 made NC take the no-UEADM
            // fallback that walks a NULL list -> the 0x080241FC crash. Wiring the UEADM handler
            // here flips its MonImplStatus to InProgress so 312B MOINF reports 321B available.
            AddMonitorFunction("321", "UEADM", "UEAdministrator", MonitorFunctionType.Internal, "Handle User Environment", "?", UEADM);
            AddMonitorFunction("322", "GSGNO", "GetSegmentNo", MonitorFunctionType.SegmentAdministration, "Get segment number", "?", GSGNO);
            AddMonitorFunction("323", "SPLRE", "SegmentOverlay", MonitorFunctionType.SegmentAdministration, "Create segment overlay systems", "?", SPLRE);
            AddMonitorFunction("324", "OCTIO", "OctobusFunction", MonitorFunctionType.NotSupported, "", "?", OCTIO);
            AddMonitorFunction("325", "MBECH", "BatchModeEcho", MonitorFunctionType.Unknown, "", "?", MBECH);
            AddMonitorFunction("326", "MLOGI", "LogInStart", MonitorFunctionType.Unknown, "", "?", MLOGI);
            AddMonitorFunction("327", "FSMTY", "FileSystemFunction", MonitorFunctionType.FileSystemOperations, "Various file system functions", "?", FSMTY);
            AddMonitorFunction("330", "TERST", "TerminalStatus", MonitorFunctionType.TerminalHandling, "Get terminal status", "?", TERST);
            AddMonitorFunction("331", "MSYSU", "DiskMirroring", MonitorFunctionType.Internal, "Disk mirroring operation", "?");
            AddMonitorFunction("332", "TREPP", "TerminalLineInfo", MonitorFunctionType.TerminalHandling, "Get terminal line information", "?", TREPP);
            AddMonitorFunction("333", "UDMA", "DMAFunction", MonitorFunctionType.DeviceHandling, "Various DMA functions", "?", UDMA);
            AddMonitorFunction("334", "GETXM", "GetErrorMessage", MonitorFunctionType.ErrorHandling, "Get error message text", "?", GETXM);
            AddMonitorFunction("335", "EXABS", "TransferData", MonitorFunctionType.DeviceHandling, "Data to and from mass storage", "?", EXABS);
            AddMonitorFunction("336", "IOMTY", "TerminalFunction", MonitorFunctionType.TerminalHandling, "Terminal/TAD I/O multifunction call", "?", IOMTY);
            AddMonitorFunction("337", "SPCHG", "ChangeSegment", MonitorFunctionType.SegmentAdministration, "Change segment and page table", "?", SPCHG);
            AddMonitorFunction("340", "RSREC", "ReadSystemRecord", MonitorFunctionType.Unknown, "", "?", RSREC);
            AddMonitorFunction("341", "SGMTY", "SegmentFunction", MonitorFunctionType.Unknown, "", "?", SGMTY);
            AddMonitorFunction("342", "ADP", "UELAMUFunction", MonitorFunctionType.Internal, "User Environment LAMU function", "?");
            AddMonitorFunction("343", "CONFG", "Configuration", MonitorFunctionType.Internal, "System configuration", "?");
            AddMonitorFunction("344", "PERFO", "Performance", MonitorFunctionType.Internal, "Performance monitoring", "?");
            AddMonitorFunction("345", "MTAD", "MTADFunction", MonitorFunctionType.Internal, "Magnetic tape AD function", "?");
            AddMonitorFunction("347", "NUCL", "NucleusFunction", MonitorFunctionType.Internal, "Nucleus system function", "?");
            AddMonitorFunction("400", "MACROE", "ErrorReturn", MonitorFunctionType.ErrorHandling, "Error return from program", "?", MACROE);
            AddMonitorFunction("401", "DISASS", "DisAssemble", MonitorFunctionType.Unknown, "", "?", DISASS);
            AddMonitorFunction("402", "RFLAG", "GetInputFlags", MonitorFunctionType.Unknown, "", "?", RFLAG);
            AddMonitorFunction("403", "WFLAG", "SetOutputFlags", MonitorFunctionType.Unknown, "", "?", WFLAG);
            AddMonitorFunction("404", "IOFIX", "FixIOArea", MonitorFunctionType.InputAndOutput, "Fixes an area for input and output", "?", IOFIX);
            AddMonitorFunctionEx("405", "USTRK", "SwitchUserBreak", MonitorFunctionType.TerminalHandling,
                "Switches user-defined escape handling on and off. When on, pressing the ESCAPE key transfers control to the given program address instead of terminating the program.",
                // InProgress, not Validated: the handler records the on/off flag and the address and
                // returns success, but the asynchronous ESCAPE->transfer is not delivered. Matches
                // ndmonlib mon_registry.c, which registers 405B as MON_STATUS_IN_PROGRESS.
                "brf", MonImplStatus.InProgress, 2,
                "[I] OnOffFlag (INTEGER): 1 = user escape handling on, 0 = off.\\n[I] Address (INTEGER): program address to continue at when ESCAPE is pressed (used when on).",
                USTRK);
            AddMonitorFunction("406", "RWRTC", "AccessRTCommon", MonitorFunctionType.RTProgramExecution, "Accesses RT common from ND-500", "?", RWRTC);
            AddMonitorFunction("407", "TPSTRA", "GetStopInfo", MonitorFunctionType.Internal, "Stop process and return info.", "?");
            AddMonitorFunction("410", "FIXMEM", "FixInMemory", MonitorFunctionType.SegmentAdministration, "Fix a shared segment", "?", FIXMEM);
            AddMonitorFunction("411", "UNFIXM", "MemoryUnFix", MonitorFunctionType.SegmentAdministration, "Release fixed ND-500 segment", "?", UNFIXM);
            AddMonitorFunction("412", "FSCNT", "FileAsSegment", MonitorFunctionType.SegmentAdministration, "Connect file as segment", "?", FSCNT);
            // 413B: short name is FSCDNT (all three authoritative sources agree - registry,
            // YAML, mon-calls.json; decimal 267). The old registration misspelled it "FSDCNT"
            // AND bound no delegate, so the fully-implemented MON_413_FSCDNT.cs (97 lines) was
            // dead code the guest could never reach. Fixed spelling and wired the handler.
            AddMonitorFunction("413", "FSCDNT", "FileNotAsSegment", MonitorFunctionType.SegmentAdministration, "Disconnect file as segment", "?", FSCDNT);
            AddMonitorFunction("414", "BCNAF", "BCNAFCAMAC", MonitorFunctionType.DeviceHandling, "CAMAC function on the ND-500", "?", BCNAF);
            AddMonitorFunction("415", "BCNAF1", "BCNAF1CAMAC", MonitorFunctionType.DeviceHandling, "CAMAC function on ND-500", "?", BCNAF1);
            AddMonitorFunction("416", "WSEGN", "SaveND500Segment", MonitorFunctionType.SegmentAdministration, "Save a segment in a domain", "?", WSEGN);
            AddMonitorFunction("417", "MXPISG", "MaxPagesInMemory", MonitorFunctionType.SegmentAdministration, "Set maximum pages in memory", "?", MXPISG);
            AddMonitorFunction("420", "GRBLK", "GetUserRegisters", MonitorFunctionType.Unknown, "", "?", GRBLK);
            AddMonitorFunction("421", "GASGM", "GetActiveSegment", MonitorFunctionType.SegmentAdministration, "Get names of active segments", "?", GASGM);
            AddMonitorFunctionEx("422", "GSWSP", "GetScratchSegment", MonitorFunctionType.SegmentAdministration,
                "Connects an empty data segment to the user's domain and reserves space for it on the swap file. The segment is assigned the default name 'SCRATCH-SEGMENT:DSEG'.",
                "brf", MonImplStatus.InProgress, 3,
                "[I] SizeInBytes (INTEGER): Segment size in bytes.\\n[I] LogSegmentNo (INTEGER): Logical segment number to use. Use 0 for system to select first available free segment.\\n[O] RetLogSegmentNo (INTEGER): Returns the logical segment number actually selected.",
                GSWSP);
            AddMonitorFunction("423", "CAPCOP", "CopyCapability", MonitorFunctionType.SegmentAdministration, "Copy a capability", "?", CAPCOP);
            AddMonitorFunction("424", "CAPCLE", "ClearCapability", MonitorFunctionType.SegmentAdministration, "Clear capability", "?", CAPCLE);
            AddMonitorFunction("425", "SPRNAM", "SetProcessName", MonitorFunctionType.Unknown, "", "?", SPRNAM);
            AddMonitorFunction("426", "GPRNAM", "GetProcessNo", MonitorFunctionType.RTProgramExecution, "Gets the process number", "?", GPRNAM);
            AddMonitorFunction("427", "GPRNME", "GetOwnProcessInfo", MonitorFunctionType.Unknown, "", "?", GPRNME);
            AddMonitorFunction("430", "ADR100", "TranslateAddress", MonitorFunctionType.Unknown, "", "?", ADRIOO);
            AddMonitorFunction("431", "MWAITF", "AwaitTransfer", MonitorFunctionType.DeviceHandling, "Check data transfer", "?", MWAITF);
            AddMonitorFunction("432", "SIBFU", "SIBASFunction", MonitorFunctionType.Internal, "Various SIBAS functions", "?");
            AddMonitorFunction("435", "PRT", "ForceTrap", MonitorFunctionType.NotSupported, "", "?", PRT);
            AddMonitorFunction("501", "STOPPR", "StopProcess", MonitorFunctionType.Unknown, "", "?", STOPPR);
            AddMonitorFunction("436", "5PASET", "SetND500Param", MonitorFunctionType.ErrorHandling, "Set information about termination", "?", _5PASET);
            AddMonitorFunction("437", "5PAGET", "GetND500Param", MonitorFunctionType.ErrorHandling, "Get information about termination", "?", _5PAGET);
            AddMonitorFunction("440", "AT5SGM", "Attach500Segment", MonitorFunctionType.Unknown, "", "?", ATSGM);
            AddMonitorFunction("500", "STARTP", "StartProcess", MonitorFunctionType.Unknown, "", "?", STARTP);
            AddMonitorFunction("502", "SWITCHP", "SwitchProcess", MonitorFunctionType.Unknown, "", "?", SWITCHP);
            AddMonitorFunction("503", "DVINST", "InputString", MonitorFunctionType.Unknown, "", "?", DVINST);
            AddMonitorFunction("504", "DVOUTS", "OutputString", MonitorFunctionType.FileOperations, "Write a string to a file", "?", DVOUTS);
            AddMonitorFunction("505", "GERRCOD", "GetTrapReason", MonitorFunctionType.ErrorHandling, "Read swapper error", "?", GERRCOD);
            AddMonitorFunction("506", "SIBSURV", "AnswerSIBAS", MonitorFunctionType.Internal, "Handle request to SIBAS on ND-500", "?");
            AddMonitorFunction("507", "SPRIO", "SetProcessPriority", MonitorFunctionType.RTProgramExecution, "Sets the ND-500 process priority", "?", SPRIO);
            AddMonitorFunction("510", "SWAPMC", "CallSwapper", MonitorFunctionType.Internal, "Call swapper function", "?");
            AddMonitorFunction("511", "DVIO", "DeviceInputOutput", MonitorFunctionType.DeviceHandling, "Write a prompt to a device and read a line back (504B + 503B fused)", "?", DVIO);
            AddMonitorFunction("514", "5TMOUT", "ND500TimeOut", MonitorFunctionType.Unknown, "", "?", _5TMOUT);
            AddMonitorFunction("515", "5MTRANS", "MultipleDataTransfer", MonitorFunctionType.Internal, "Fast disk transfer for ND-500(0)", "?");

            // NDIX extension - not standard SINTRAN. See MON_600_NDIX.cs: the handler logs the
            // feinit response but does NOT write the response packet, exactly as the nd500x
            // reference does today.
            AddMonitorFunction("600", "NDIX", "NDIXFrontEndCall", MonitorFunctionType.Internal, "NDIX front-end call (ND-500 kernel <-> ND-100 I/O processor)", "?", NDIX);

        }
    }
}

#endif
