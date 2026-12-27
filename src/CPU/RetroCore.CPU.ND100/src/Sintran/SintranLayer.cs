//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

//--
#define ENABLE_DEBUG_TRACE // Enables debug output when MON is called with details
//#define ENABLE_OUTBT_TRACE // Dumps OUTBT immediately to Console, doesnt wait for terminal to print it (for debugging crashed SINTRAN kernels)

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using RetroCore.CPU.Base; using RetroCore.CPU.Base.Registers; using RetroCore.Abstractions; using RetroCore.Abstractions.Bus; using RetroCore.Debugger.Abstractions; using RetroCore.Debugger.Symbols; using RetroCore.CPU.ND100.OldFramework.CPU;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;
using static RetroCore.CPU.ND100.Sintran.SintranLayer;

namespace RetroCore.CPU.ND100.Sintran
{

    /// <summary>
    /// A Sintran Emulator layer implemented ref "ND-60.128.03_SINTRAN_III_Reference_Manual_February_1983_ocr"
    /// </summary>
    public partial class SintranLayer
    {
        // Cached typed references (zero overhead!)
        private CpuND100 _ndcpu;
        private Registers _regs;
        private ISystemBus _bus;
        private IOPorts _ports;

        public delegate bool MonoitorDelegate();
        internal Dictionary<ushort, MonitorFunction> _MontorDictionary = new Dictionary<ushort, MonitorFunction>();


        public SintranLayer(CpuContext context)
        {
            this._ndcpu = (CpuND100)context.Cpu;
            this._regs = (Registers)context.Registers;
            this._bus = context.SystemBus;
            this._ports = context.Cpu.IOPort;

            InitializeLayer();
        }

        void InitializeLayer()
        {
            _MontorDictionary.Clear();
            AddMonitorFunction("0", "LEAVE", "ExitFromProgram", MonitorFunctionType.Unknown, "Terminate program", "brf"); //COMMONLY-USED MONITOR CALLS

            AddMonitorFunction("1", "INBT", "InByte", MonitorFunctionType.DeviceHandling, "Read one byte from a device or a file", "nrf", INBT);
#if ENABLE_OUTBT_TRACE
			AddMonitorFunction("2", "OUTBT", "OutByte", MonitorFunctionType.FileOperations, "Write one byte to a device or a file", "brf", OUTBT, OUTBT_TRACE);
#else
            AddMonitorFunction("2", "OUTBT", "OutByte", MonitorFunctionType.DeviceHandling, "Write one byte to a device or a file", "brf", OUTBT);
#endif
            AddMonitorFunction("3", "ECHOM", "SetEcho", MonitorFunctionType.TerminalHandling, "Set echo for a terminal", "brf");
            AddMonitorFunction("4", "BRKM", "SetBreak", MonitorFunctionType.TerminalHandling, "Set break characters", "brf");
            AddMonitorFunction("5", "RDISK", "ReadScratchFile", MonitorFunctionType.FileOperations, "Read randomly from the scratch file", "b");
            AddMonitorFunction("6", "WDISK", "WriteScratchFile", MonitorFunctionType.FileOperations, "Write randomly to the scratch file", "b");
            AddMonitorFunction("7", "RPAGE", "ReadBlock", MonitorFunctionType.FileOperations, "Read random blocks from a file", "br");

            AddMonitorFunction("10", "WPAGE", "WriteBlock", MonitorFunctionType.FileOperations, "Write random blocks to a file", "br");
            AddMonitorFunction("11", "TIME", "GetBasicTime", MonitorFunctionType.RTProgramExecution, "Gets the internal time", "brf");
            AddMonitorFunction("12", "SETCM", "SetCommandBuffer", MonitorFunctionType.TerminalHandling, "Set command input buffer", "b");
            AddMonitorFunction("13", "CIBUF", "ClearInBuffer", MonitorFunctionType.DeviceHandling, "Clear a device's input buffer", "brf", CIBUF);
            AddMonitorFunction("14", "COBUF", "ClearOutBuffer", MonitorFunctionType.DeviceHandling, "Clear a device's output buffer", "brf");
            AddMonitorFunction("16", "MGTTY", "GetTerminalType", MonitorFunctionType.TerminalHandling, "Get the terminal type", "brf", MGTTY);
            AddMonitorFunction("17", "MSTTY", "SetTerminalType", MonitorFunctionType.TerminalHandling, "Set terminal type", "brf");
            AddMonitorFunction("20", "WCI", "WCI", MonitorFunctionType.Internal, "Wait for interrupt", "b");
            AddMonitorFunction("21", "M8INB", "InUpTo8Bytes", MonitorFunctionType.DeviceHandling, "Read up to 8 bytes from a device", "br");
            AddMonitorFunction("22", "M8OUT", "OutUpTo8Bytes", MonitorFunctionType.DeviceHandling, "Write up to 8 characters", "br");
            AddMonitorFunction("23", "B8INB", "In8Bytes", MonitorFunctionType.FileOperations, "Read 8 bytes", "br");
            AddMonitorFunction("24", "B8OUT", "Out8Bytes", MonitorFunctionType.FileOperations, "Write 8 bytes", "br");
            AddMonitorFunction("25", "SETW", "", MonitorFunctionType.Unknown, "", "b");
            AddMonitorFunction("26", "LASTC", "GetLastByte", MonitorFunctionType.TerminalHandling, "Get last byte typed on a terminal", "rf");
            AddMonitorFunction("27", "RTDSC", "GetRTDescr", MonitorFunctionType.RTProgramExecution, "Gets an RT description", "rf");
            AddMonitorFunction("30", "GETRT", "GetOwnRTAddress", MonitorFunctionType.RTProgramExecution, "Gets the RT description address of the calling program", "brf");
            AddMonitorFunction("31", "EXIOX", "IOInstruction", MonitorFunctionType.DeviceHandling, "Execute an IOX machine instruction", "brf");
            AddMonitorFunction("32", "MSG", "OutMessage", MonitorFunctionType.InputAndOutput, "Writes a message to a terminal", "br");
            AddMonitorFunction("33", "ALTON", "AltPageTable", MonitorFunctionType.SegmentAdministration, "Switch page table", "brf");
            AddMonitorFunction("34", "ALTOF", "NormalPageTable", MonitorFunctionType.Unknown, "", "brf");
            AddMonitorFunction("35", "IOUT", "OutNumber", MonitorFunctionType.InputAndOutput, "Writes a number to a terminal", "bf");
            AddMonitorFunction("36", "NOWT", "NoWaitSwitch", MonitorFunctionType.Unknown, "", "brf");
            AddMonitorFunction("37", "AIRDW", "ReadADChannel", MonitorFunctionType.DeviceHandling, "Read analog to digital channels", "rf"); //NO LONGER SUPPORTED
            AddMonitorFunction("40", "SPCLO", "CloseSpoolingFile", MonitorFunctionType.PrinterHandling, "Close and print a file", "brf");
            AddMonitorFunction("41", "ROBJE", "ReadObjectEntry", MonitorFunctionType.FileSystemOperations, "Get information about opened files", "brf");
            AddMonitorFunction("42", "OPEN", "", MonitorFunctionType.Unknown, "", "br");
            AddMonitorFunction("43", "CLOSE", "CloseFile", MonitorFunctionType.FileOperations, "Close file after access", "br"); //COMMONLY-USED MONITOR CALLS
            AddMonitorFunction("44", "RUSER", "GetUserEntry", MonitorFunctionType.FileSystemOperations, "Get information about a user", "brf");
            AddMonitorFunction("45", "DBRK", "DefineBreakpoint", MonitorFunctionType.Internal, "Define debug breakpoint", "b");
            AddMonitorFunction("46", "GBRK", "GetBreakpointInfo", MonitorFunctionType.Internal, "Get info. on debug breakpoint", "b");
            AddMonitorFunction("47", "SBRK", "SetBreakpoint", MonitorFunctionType.Internal, "Start program to be debugged", "b"); //NO LONGER SUPPORTED
            AddMonitorFunction("50", "OPEN", "OpenFile", MonitorFunctionType.FileOperations, "Open a file", "br", OPENFILE, OPENFILE_TRACE);
            AddMonitorFunction("51", "DMAC", "DMACBreakpoint", MonitorFunctionType.Internal, "Assembly breakpoints", "b"); //NO LONGER SUPPORTED
            AddMonitorFunction("52", "TERMO", "TerminalMode", MonitorFunctionType.TerminalHandling, "Set terminal mode", "brf");
            AddMonitorFunction("53", "RSEGM", "GetSegmentEntry", MonitorFunctionType.SegmentAdministration, "Get segment information", "r");
            AddMonitorFunction("54", "MDLFI", "DeleteFile", MonitorFunctionType.FileOperations, "Delete a file", "brf"); //COMMONLY-USED MONITOR CALLS
            AddMonitorFunction("55", "RSPQE", "GetSpoolingEntry", MonitorFunctionType.FileSystemOperations, "Get spooling queue information", "br");
            AddMonitorFunction("56", "PASET", "SetUserParam", MonitorFunctionType.ErrorHandling, "Set information about termination", "bf");
            AddMonitorFunction("57", "PAGET", "GetUserParam", MonitorFunctionType.ErrorHandling, "Get information about termination", "bf");
            AddMonitorFunction("60", "N500M", "ND500Function", MonitorFunctionType.Internal, "Control the ND-500 from ND-100", "r");
            AddMonitorFunction("61", "FIXC5", "MemoryAllocation", MonitorFunctionType.SegmentAdministration, "Fix or unfix an ND-100 segment", "r");
            AddMonitorFunction("62", "RMAX", "GetBytesInFile", MonitorFunctionType.FileOperations, "Get the number of bytes in a file", "brf");
            AddMonitorFunction("63", "B41NW", "In4x2Bytes", MonitorFunctionType.DeviceHandling, "Read 4 words from a device", "br");
            AddMonitorFunction("64", "ERMSG", "WarningMessage", MonitorFunctionType.ErrorHandling, "Output error message", "brf");
            AddMonitorFunction("65", "QERMS", "ErrorMessage", MonitorFunctionType.ErrorHandling, "Output error message and stop", "brf");
            AddMonitorFunction("66", "ISIZE", "InBufferSpace", MonitorFunctionType.DeviceHandling, "Get number of bytes in input buffer", "brf");
            AddMonitorFunction("67", "OSIZE", "OutBufferSpace", MonitorFunctionType.DeviceHandling, "Get number of bytes in output buffer", "brf", OSIZE);
            AddMonitorFunction("70", "COMND", "CallCommand", MonitorFunctionType.Unknown, "", "bf");
            AddMonitorFunction("71", "DESCF", "DisableEscape", MonitorFunctionType.TerminalHandling, "Disable the ESCAPE key", "brf");
            AddMonitorFunction("72", "EESCF", "EnableEscape", MonitorFunctionType.TerminalHandling, "Enable the ESCAPE key", "brf");
            AddMonitorFunction("73", "SMAX", "SetMaxBytes", MonitorFunctionType.FileOperations, "Set the size of an opened file", "brf");
            AddMonitorFunction("74", "SETBT", "SetStartByte", MonitorFunctionType.FileOperations, "Set start byte of a file", "brf");
            AddMonitorFunction("75", "REABT", "GetStartByte", MonitorFunctionType.FileOperations, "Get the next byte to access in a file", "brf");
            AddMonitorFunction("76", "SETBS", "SetBlockSize", MonitorFunctionType.FileOperations, "Set block size of files", "brf");
            AddMonitorFunction("77", "SETBL", "SetStartBlock", MonitorFunctionType.FileOperations, "Set start block in a file", "brf");
            AddMonitorFunction("100", "RT", "StartRTProgram", MonitorFunctionType.RTProgramExecution, "A general command to start an RT program", "rf");
            AddMonitorFunction("101", "SET", "DelayStart", MonitorFunctionType.RTProgramExecution, "Starts an RT program after a specified time", "rf");
            AddMonitorFunction("102", "ABSET", "StartupTime", MonitorFunctionType.RTProgramExecution, "Starts an RT program at a specified time", "rf");
            AddMonitorFunction("103", "INTV", "StartupInterval", MonitorFunctionType.RTProgramExecution, "Also for periodic execution of an RT program", "rf");
            AddMonitorFunction("104", "HOLD", "SuspendProgram", MonitorFunctionType.RTProgramExecution, "Suspends execution for a given time", "brf");
            AddMonitorFunction("105", "ABORT", "StopRTProgram", MonitorFunctionType.RTProgramExecution, "Aborts an RT program", "rf");
            AddMonitorFunction("106", "CONCT", "StartOnInterrupt", MonitorFunctionType.RTProgramExecution, "Connects a program to an interrupt, implying it starts upon interrupt", "rf");
            AddMonitorFunction("107", "DSCNT", "NoInterruptStart", MonitorFunctionType.RTProgramExecution, "Disconnects a program from an interrupt", "rf");
            AddMonitorFunction("110", "PRIOR", "SetRTPriority", MonitorFunctionType.RTProgramExecution, "Sets the priority of an RT program", "rf");
            AddMonitorFunction("111", "UPDAT", "SetClock", MonitorFunctionType.Unknown, "", "rf");
            AddMonitorFunction("112", "CLADJ", "AdjustClock", MonitorFunctionType.Unknown, "", "rf");
            AddMonitorFunction("113", "CLOCK", "GetCurrentTime", MonitorFunctionType.Unknown, "", "brf");
            AddMonitorFunction("114", "TUSED", "GetTimeUsed", MonitorFunctionType.Unknown, "", "bf");
            AddMonitorFunction("115", "FIX", "FixScattered", MonitorFunctionType.SegmentAdministration, "Fix a segment in memory", "rf");
            AddMonitorFunction("116", "UNFIX", "UnFixSegment", MonitorFunctionType.SegmentAdministration, "Release a fixed segment", "rf");
            AddMonitorFunction("117", "RFILE", "ReadFromFile", MonitorFunctionType.FileOperations, "Read randomly from a file", "brf", null, MON_117_RFILE_TRACE);
            AddMonitorFunction("120", "WFILE", "WriteToFile", MonitorFunctionType.FileOperations, "Write randomly to a file", "brf");
            AddMonitorFunction("121", "WAITF", "AwaitFileTransfer", MonitorFunctionType.DeviceHandling, "Check data transfer", "rf");
            AddMonitorFunction("122", "RESRV", "ReserveResource", MonitorFunctionType.DeviceHandling, "Reserve a file or device", "brf");
            AddMonitorFunction("123", "RELES", "ReleaseResource", MonitorFunctionType.DeviceHandling, "Release a device or a file", "brf");
            AddMonitorFunction("124", "PRSRV", "ForceReserve", MonitorFunctionType.DeviceHandling, "Force reserve a device", "rf");
            AddMonitorFunction("125", "PRLS", "ForceRelease", MonitorFunctionType.DeviceHandling, "Release another program's device", "rf");
            AddMonitorFunction("126", "DSET", "ExactDelayStart", MonitorFunctionType.RTProgramExecution, "Starts an RT program after a given period", "rf");
            AddMonitorFunction("127", "DABST", "ExactStartup", MonitorFunctionType.RTProgramExecution, "Starts an RT program at a specific time", "rf");
            AddMonitorFunction("130", "DINTV", "ExactInterval", MonitorFunctionType.RTProgramExecution, "Enables periodic execution of an RT program", "rf");
            AddMonitorFunction("131", "ABSTR", "DataTransfer", MonitorFunctionType.DeviceHandling, "Data to and from mass storage", "rf", MON_131_ABSTR, MON_131_ABSTR_TRACE);
            AddMonitorFunction("132", "MCALL", "JumpToSegment", MonitorFunctionType.SegmentAdministration, "Jump to another ND-100 segment", "r"); //NO LONGER SUPPORTED
            AddMonitorFunction("133", "MEXIT", "ExitFromSegment", MonitorFunctionType.SegmentAdministration, "Exchange current segments", "rf"); //NO LONGER SUPPORTED
            AddMonitorFunction("134", "RTEXT", "ExitRTProgram", MonitorFunctionType.RTProgramExecution, "Exits from an RT program", "brf");
            AddMonitorFunction("135", "RTWT", "WaitForRestart", MonitorFunctionType.RTProgramExecution, "Sets an RT program in a wait state", "rf");
            AddMonitorFunction("136", "RTON", "EnableRTStart", MonitorFunctionType.RTProgramExecution, "Enables the start of RT programs", "rf");
            AddMonitorFunction("137", "RTOFF", "DisableRTStart", MonitorFunctionType.RTProgramExecution, "Disables the start of RT programs", "rf");
            AddMonitorFunction("140", "WHDEV", "ReservationInfo", MonitorFunctionType.DeviceHandling, "Check device reservation", "rf");
            AddMonitorFunction("141", "IOSET", "DeviceControl", MonitorFunctionType.DeviceHandling, "Set control information for a device", "brf");
            AddMonitorFunction("142", "ERMON", "ToErrorDevice", MonitorFunctionType.ErrorHandling, "Write to the error device", "rf");
            AddMonitorFunction("143", "RSIO", "ExecutionInfo", MonitorFunctionType.RTProgramExecution, "Gets execution information", "bf", RSIO);
            AddMonitorFunction("144", "MAGTP", "DeviceFunction", MonitorFunctionType.DeviceHandling, "Various device functions", "brf");
            AddMonitorFunction("145", "ACM", "", MonitorFunctionType.NotSupported, "", "brf");
            AddMonitorFunction("146", "IPRIV", "PrivInstruction", MonitorFunctionType.RTProgramExecution, "Executes a privileged instruction", "r");
            AddMonitorFunction("147", "CAMAC", "CAMACFunction", MonitorFunctionType.DeviceHandling, "Operate CAMAC", "rf");
            AddMonitorFunction("150", "GL", "CAMACGLRegister", MonitorFunctionType.DeviceHandling, "Read the CAMAC GL register", "rf");
            AddMonitorFunction("151", "GRTDA", "GetRTAddress", MonitorFunctionType.RTProgramExecution, "Gets an RT description address", "rf");
            AddMonitorFunction("152", "GRTNA", "GetRTName", MonitorFunctionType.RTProgramExecution, "Gets the name of an RT program", "r");
            AddMonitorFunction("153", "IOXN", "CAMACIOInstruction", MonitorFunctionType.DeviceHandling, "Execute an IOX instruction", "rf");
            AddMonitorFunction("154", "ASSIG", "AssignCAMACLAM", MonitorFunctionType.DeviceHandling, "Assign CAMAC LAM", "rf");
            AddMonitorFunction("155", "GRAPHIC", "GraphicFunction", MonitorFunctionType.Unknown, "", "brf");
            AddMonitorFunction("156", "TRACB", "", MonitorFunctionType.NotSupported, "", "br");
            AddMonitorFunction("157", "ENTSG", "SegmentToPageTable", MonitorFunctionType.SegmentAdministration, "Enter a routine as a direct task", "rf");
            AddMonitorFunction("160", "FIXC", "FixContiguous", MonitorFunctionType.SegmentAdministration, "Fix a segment in memory", "rf");
            AddMonitorFunction("161", "INSTR", "InString", MonitorFunctionType.DeviceHandling, "Read a string from a device", "brf");
            AddMonitorFunction("162", "OUTST", "OutString", MonitorFunctionType.DeviceHandling, "Write to a peripheral file", "brf");
            AddMonitorFunction("163", "WRQI", "AwaitRequest", MonitorFunctionType.Internal, "Wait for request via ND-Net", "brf"); //NO LONGER SUPPORTED
            AddMonitorFunction("164", "WSEG", "SaveSegment", MonitorFunctionType.SegmentAdministration, "Save a segment", "rf");
            AddMonitorFunction("165", "DIW", "GetInRegisters", MonitorFunctionType.NotSupported, "", "rf");
            AddMonitorFunction("166", "DOLW", "SetOutRegisters", MonitorFunctionType.Internal, "Set device-interface registers", "rf");
            AddMonitorFunction("167", "REENT", "AttachSegment", MonitorFunctionType.SegmentAdministration, "Attach a reentrant segment", "rf");
            AddMonitorFunction("170", "US0", "UserDef0", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("171", "US1", "UserDef1", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("172", "US2", "UserDef2", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("173", "US3", "UserDef3", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("174", "US4", "UserDef4", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("175", "US5", "UserDef5", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("176", "US6", "UserDef6", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("177", "US7", "UserDef7", MonitorFunctionType.Unknown, "", "r");
            AddMonitorFunction("200", "XMSG", "XMSGFunction", MonitorFunctionType.DataCommunication, "Program to program communication", "br", MON_200_XMSG, MON_200_XMSG_TRACE); //NO LONGER SUPPORTED
            AddMonitorFunction("201", "MHDLC", "HDLCFunction", MonitorFunctionType.DataCommunication, "Operate link to remote computer", "br", MON_201_MHDLC, MON_201_MHDLC_TRACE); //NO LONGER SUPPORTED
            AddMonitorFunction("206", "EDTRM", "TerminationHandling", MonitorFunctionType.ErrorHandling, "Set termination handling", "br");
            AddMonitorFunction("207", "RERRP", "GetErrorInfo", MonitorFunctionType.ErrorHandling, "Get error information", "br");
            AddMonitorFunction("212", "SREEN", "Reentrant Segment", MonitorFunctionType.SegmentAdministration, "Connect reentrant segment", "br");
            AddMonitorFunction("213", "MUIDI", "GetDirUserIndexes", MonitorFunctionType.FileSystemOperations, "Get user and directory indexes", "br");
            AddMonitorFunction("214", "GUSNA", "GetUserName", MonitorFunctionType.FileSystemOperations, "Get current user name", "br");
            AddMonitorFunction("215", "DROBJ", "GetObjectEntry", MonitorFunctionType.FileSystemOperations, "Get file information", "br");
            AddMonitorFunction("216", "DWOBJ", "SetObjectEntry", MonitorFunctionType.FileSystemOperations, "Change file information", "br");
            AddMonitorFunction("217", "GUIOI", "GetAllFileIndexes", MonitorFunctionType.FileSystemOperations, "Get directory, user, and object index", "br");
            AddMonitorFunction("220", "DOPEN", "DirectOpen", MonitorFunctionType.FileOperations, "Gpen file with special access rights", "br");
            AddMonitorFunction("221", "CRALF", "CreateFile", MonitorFunctionType.FileOperations, "Create or allocate a file", "br"); //COMMONLY-USED MONITOR CALLS 
            AddMonitorFunction("222", "GBSIZ", "GetAddressArea", MonitorFunctionType.SegmentAdministration, "Get address area size", "b");
            AddMonitorFunction("227", "MSDAE", "SetEscLocalChars", MonitorFunctionType.TerminalHandling, "Set escape and local characters", "br");
            AddMonitorFunction("230", "MGDAE", "GetEscLocalChars", MonitorFunctionType.DataCommunication, "Get escape and local characters", "br");
            AddMonitorFunction("231", "EXPFI", "ExpandFile", MonitorFunctionType.FileOperations, "Increase the file size", "br");
            AddMonitorFunction("232", "MRNFI", "RenameFile", MonitorFunctionType.FileOperations, "Rename a file", "br");
            AddMonitorFunction("234", "SPEFI", "SetPeripheral Name", MonitorFunctionType.DeviceHandling, "Set a file as peripheral", "br");
            AddMonitorFunction("235", "SCROP", "ScratchOpen", MonitorFunctionType.FileOperations, "Open a file as a scratch file", "br");
            AddMonitorFunction("236", "SPERD", "SetPermanentOpen", MonitorFunctionType.FileOperations, "Set a file permanently open", "br");
            AddMonitorFunction("237", "SFACC", "SetFileAccess", MonitorFunctionType.FileOperations, "Set file access", "br");
            AddMonitorFunction("240", "APSPF", "AppendSpooling", MonitorFunctionType.PrinterHandling, "Print a file", "br");
            AddMonitorFunction("241", "SUSCN", "NewUser", MonitorFunctionType.FileSystemOperations, "Switch user name", "b");
            AddMonitorFunction("242", "RUSCN", "OldUser", MonitorFunctionType.FileSystemOperations, "Reset old user name", "b");
            AddMonitorFunction("243", "FDINA", "GetDirName Index", MonitorFunctionType.FileSystemOperations, "Get directory and name indexes", "br");
            AddMonitorFunction("244", "GDIEN", "GetDirEntry", MonitorFunctionType.FileSystemOperations, "Get directory entry", "br");
            AddMonitorFunction("245", "GNAEN", "GetName Entry", MonitorFunctionType.DeviceHandling, "Get disk information", "br");
            AddMonitorFunction("246", "REDIR", "ReserveDir", MonitorFunctionType.FileSystemOperations, "Reserve directory", "br");
            AddMonitorFunction("247", "RLDIR", "ReleaseDir", MonitorFunctionType.FileSystemOperations, "Release a directory", "br");
            AddMonitorFunction("250", "FDFDI", "GetDefaultDir", MonitorFunctionType.FileSystemOperations, "Get the default directory", "br");
            AddMonitorFunction("251", "COPAG", "CopyPage", MonitorFunctionType.InputAndOutput, "Copies a page for the BACKUP-SYSTEM", "br"); //NO LONGER SUPPORTED
            AddMonitorFunction("252", "BCLOS", "BackupClose", MonitorFunctionType.FileOperations, "Close file for the BACKUP-SYSTEM", "br");
            AddMonitorFunction("253", "CRALN", "NewFileVersion", MonitorFunctionType.FileOperations, "Create new file version", "br");
            AddMonitorFunction("254", "GERDV", "GetErrorDevice", MonitorFunctionType.DeviceHandling, "Find error device", "");
            AddMonitorFunction("255", "PIOCM", "PIOCFunction", MonitorFunctionType.NotSupported, "", "");
            AddMonitorFunction("256", "DEABF", "FullFileName", MonitorFunctionType.FileSystemOperations, "Get file name in full", "br");
            AddMonitorFunction("257", "FOPFN", "OpenFileInfo", MonitorFunctionType.FileSystemOperations, "Get file number", "br");
            AddMonitorFunction("260", "USCNT", "UserControl", MonitorFunctionType.Internal, "Set user control of a device", ""); //NO LONGER SUPPORTED
            AddMonitorFunction("261", "SYCNT", "SystemControl", MonitorFunctionType.Internal, "System control of device", ""); //NO LONGER SUPPORTED
            AddMonitorFunction("262", "CPUST", "GetSystemInfo", MonitorFunctionType.DeviceHandling, "Get information about a device", "");
            AddMonitorFunction("263", "GDEVT", "GetDeviceType", MonitorFunctionType.DeviceHandling, "Get information about a device", "");
            AddMonitorFunction("264", "500RT", "ND500ReadFile", MonitorFunctionType.Internal, "ND-500 read file operation", ""); //NO LONGER SUPPORTED
            AddMonitorFunction("265", "500Wf", "ND500WriteFile", MonitorFunctionType.Internal, "ND-500 write file operation", ""); //NO LONGER SUPPORTED
            AddMonitorFunction("266", "500MT", "ND500MagTape", MonitorFunctionType.Internal, "ND-500 magnetic tape operation", ""); //NO LONGER SUPPORTED
            AddMonitorFunction("267", "TMOUT", "TimeOut", MonitorFunctionType.Unknown, "", "");
            AddMonitorFunction("270", "RDPAG", "ReadDiskPage", MonitorFunctionType.DeviceHandling, "Read a disk page", "br");
            AddMonitorFunction("271", "WDPAG", "WriteDiskPage", MonitorFunctionType.DeviceHandling, "Write to a disk page", "br");
            AddMonitorFunction("272", "DELPG", "DeletePage", MonitorFunctionType.FileOperations, "Delete page(s) from a file", "br");
            AddMonitorFunction("273", "MGFIL", "GetFileName", MonitorFunctionType.FileSystemOperations, "Get file name", "br");
            AddMonitorFunction("274", "FOBJN", "GetFileIndexes", MonitorFunctionType.FileSystemOperations, "Get the file indexes", "br");
            AddMonitorFunction("275", "STEFI", "SetTerminalName", MonitorFunctionType.TerminalHandling, "Set file name for terminals", "r");
            AddMonitorFunction("276", "ELOFU", "EnableLocal", MonitorFunctionType.TerminalHandling, "Enable the local function", "b");
            AddMonitorFunction("277", "DLOFU", "DisableLocal", MonitorFunctionType.TerminalHandling, "Disable the local function", "b");
            AddMonitorFunction("300", "EUSEL", "SetEscapeHandling", MonitorFunctionType.TerminalHandling, "User defined escape handling", "b");
            AddMonitorFunction("301", "DUSEL", "StopEscapeHandling", MonitorFunctionType.TerminalHandling, "Stop user defined escape handling", "b");
            AddMonitorFunction("302", "ELON", "OnEscLocalFunction", MonitorFunctionType.DataCommunication, "Enable escape and local characters", "b");
            AddMonitorFunction("303", "ELOFF", "OffEscLocalFunction", MonitorFunctionType.DataCommunication, "Disable escape and local characters", "b");
            AddMonitorFunction("304", "MAPSIB", "SendSIBASMessage", MonitorFunctionType.Internal, "Send request to SIBAS", "br"); //NO LONGER SUPPORTED
            AddMonitorFunction("305", "MSIBB", "GetSIBASMessage", MonitorFunctionType.Internal, "GetSIBASMessage", "br");
            AddMonitorFunction("306", "GTMOD", "GetTerminal Mode", MonitorFunctionType.TerminalHandling, "Get terminal mode", "br");
            AddMonitorFunction("307", "TNDWAI", "TerminalNoWait", MonitorFunctionType.DeviceHandling, "Switch No Wait on and off", "br");
            AddMonitorFunction("310", "T8INB", "In8AndFlag", MonitorFunctionType.FileOperations, "Read 8 bytes with break checking", "br");
            AddMonitorFunction("311", "WDIEN", "WriteDirEntry", MonitorFunctionType.FileSystemOperations, "Change a directory entry", "r");
            AddMonitorFunction("312", "MOINF", "CheckMonCall", MonitorFunctionType.Unknown, "", "br");
            AddMonitorFunction("313", "IBRSIZ", "InBufferState", MonitorFunctionType.DeviceHandling, "Get input buffer information", "br");
            AddMonitorFunction("314", "SRUSI", "DefaultRemote System", MonitorFunctionType.DataCommunication, "Set default remote system", "br");

            // New since ?
            AddMonitorFunction("315", "MLAMU", "LAMUFunction", MonitorFunctionType.SegmentAdministration, "Operate the LAMU system", "?");
            AddMonitorFunction("316", "SRLMO", "SetRemoteAccess", MonitorFunctionType.DataCommunication, "Set remote file access", "?");
            AddMonitorFunction("317", "UECOM", "ExecuteCommand", MonitorFunctionType.Unknown, "Execute a SINTRAN III command", "?"); //COMMONLY-USED MONITOR CALLS 
            AddMonitorFunction("320", "UELOG", "UELogin", MonitorFunctionType.Internal, "User Environment login", "?"); //NO LONGER SUPPORTED
            AddMonitorFunction("321", "UEADM", "UEAdministrator", MonitorFunctionType.Internal, "Handle User Environment", "?"); //NO LONGER SUPPORTED
            AddMonitorFunction("322", "GSGNO", "GetSegmentNo", MonitorFunctionType.SegmentAdministration, "Get segment number", "?");
            AddMonitorFunction("323", "SPLRE", "SegmentOverlay", MonitorFunctionType.SegmentAdministration, "Create segment overlay systems", "?");
            AddMonitorFunction("324", "OCTO", "OctobusFunction", MonitorFunctionType.NotSupported, "", "?");
            AddMonitorFunction("325", "MBECH", "BatchModeEcho", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("326", "MLOGI", "LogInStart", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("327", "FSMTY", "FileSystemFunction", MonitorFunctionType.FileSystemOperations, "Various file system functions", "?");
            AddMonitorFunction("330", "TERST", "TerminalStatus", MonitorFunctionType.TerminalHandling, "Get terminal status", "?");
            AddMonitorFunction("331", "MSYSU", "DiskMirroring", MonitorFunctionType.Internal, "Disk mirroring operation", "?");
            AddMonitorFunction("332", "TREPP", "TerminalLineInfo", MonitorFunctionType.TerminalHandling, "Get terminal line information", "?");
            AddMonitorFunction("333", "UDMA", "DMAFunction", MonitorFunctionType.DeviceHandling, "Various DMA functions", "?");
            AddMonitorFunction("334", "GETXM", "GetErrorMessage", MonitorFunctionType.ErrorHandling, "Get error message text", "?");
            AddMonitorFunction("335", "EXABS", "TransferData", MonitorFunctionType.DeviceHandling, "Data to and from mass storage", "?");
            AddMonitorFunction("336", "IOMTY", "TerminalFunction", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("337", "SPCHG", "ChangeSegment", MonitorFunctionType.SegmentAdministration, "Change segment and page table", "?");
            AddMonitorFunction("340", "RSREC", "ReadSystemRecord", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("341", "SGMTY", "SegmentFunction", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("342", "ADP", "UELAMUFunction", MonitorFunctionType.Internal, "User Environment LAMU function", "?");
            AddMonitorFunction("343", "CONFG", "Configuration", MonitorFunctionType.Internal, "System configuration", "?");
            AddMonitorFunction("344", "PERFO", "Performance", MonitorFunctionType.Internal, "Performance monitoring", "?");
            AddMonitorFunction("345", "MTAD", "MTADFunction", MonitorFunctionType.Internal, "Magnetic tape AD function", "?");
            AddMonitorFunction("347", "NUCL", "NucleusFunction", MonitorFunctionType.Internal, "Nucleus system function", "?");
            AddMonitorFunction("400", "MACROE", "ErrorReturn", MonitorFunctionType.ErrorHandling, "Error return from program", "?");
            AddMonitorFunction("401", "DISASS", "DisAssemble", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("402", "RFLAG", "GetInputFlags", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("403", "WFLAG", "SetOutputFlags", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("404", "IOFIX", "FixIOArea", MonitorFunctionType.InputAndOutput, "Fixes an area for input and output", "?");
            AddMonitorFunction("405", "USTBRK", "SwitchUserBreak", MonitorFunctionType.TerminalHandling, "Control escape handling", "?");
            AddMonitorFunction("406", "RWRTC", "AccessRTCommon", MonitorFunctionType.RTProgramExecution, "Accesses RT common from ND-500", "?");
            AddMonitorFunction("407", "TPSTRA", "GetStopInfo", MonitorFunctionType.Internal, "Stop process and return info.", "?"); //NO LONGER SUPPORTED
            AddMonitorFunction("410", "FIXMEM", "FixInMemory", MonitorFunctionType.SegmentAdministration, "Fix a shared segment", "?");
            AddMonitorFunction("411", "UNFIXM", "MemoryUnFix", MonitorFunctionType.SegmentAdministration, "Release fixed ND-500 segment", "?");
            AddMonitorFunction("412", "FSCNT", "FileAsSegment", MonitorFunctionType.SegmentAdministration, "Connect file as segment", "?");
            AddMonitorFunction("413", "FSDCNT", "FileNotAsSegment", MonitorFunctionType.SegmentAdministration, "Disconnect file as segment", "?");
            AddMonitorFunction("414", "BCNAF", "BCNAFCAMAC", MonitorFunctionType.DeviceHandling, "CAMAC function on the ND-500", "?");
            AddMonitorFunction("415", "BCNAF1", "BCNAF1CAMAC", MonitorFunctionType.DeviceHandling, "CAMAC function on ND-500", "?");
            AddMonitorFunction("416", "WSEGN", "SaveND500Segment", MonitorFunctionType.SegmentAdministration, "Save a segment in a domain", "?");
            AddMonitorFunction("417", "MXPISG", "MaxPagesInMemory", MonitorFunctionType.SegmentAdministration, "Set maximum pages in memory", "?");
            AddMonitorFunction("420", "GRBLK", "GetUserRegisters", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("421", "GASGM", "GetActiveSegment", MonitorFunctionType.SegmentAdministration, "Get names of active segments", "?");
            AddMonitorFunction("422", "GSWSP", "GetScratchSegment", MonitorFunctionType.SegmentAdministration, "Get scratch segment", "?");
            AddMonitorFunction("423", "CAPCOP", "CopyCapability", MonitorFunctionType.SegmentAdministration, "Copy a capability", "?");
            AddMonitorFunction("424", "CAPCLE", "ClearCapability", MonitorFunctionType.SegmentAdministration, "Clear capability", "?");
            AddMonitorFunction("425", "SPRNAM", "SetProcessName", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("426", "GPRNUM", "GetProcessNo", MonitorFunctionType.RTProgramExecution, "Gets the process number", "?");
            AddMonitorFunction("427", "GPRNAME", "GetOwnProcessInfo", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("430", "ADR100", "TranslateAddress", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("431", "MWAITF", "AwaitTransfer", MonitorFunctionType.DeviceHandling, "Check data transfer", "?");
            AddMonitorFunction("432", "SIBFU", "SIBASFunction", MonitorFunctionType.Internal, "Various SIBAS functions", "?"); //NO LONGER SUPPORTED
            AddMonitorFunction("435", "PRT", "ForceTrap", MonitorFunctionType.NotSupported, "", "?");
            AddMonitorFunction("501", "STOPPR", "StopProcess", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("436", "5PASET", "SetND500Param", MonitorFunctionType.ErrorHandling, "Set information about termination", "?");
            AddMonitorFunction("437", "5PAGET", "GetND500Param", MonitorFunctionType.ErrorHandling, "Get information about termination", "?");
            AddMonitorFunction("440", "AT5SGM", "Attach500Segment", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("500", "STARTP", "StartProcess", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("502", "SWITCHP", "SwitchProcess", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("503", "DVINST", "InputString", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("504", "DVOUTS", "OutputString", MonitorFunctionType.FileOperations, "Write a string to a file", "?");
            AddMonitorFunction("505", "GERRCOD", "GetTrapReason", MonitorFunctionType.ErrorHandling, "Read swapper error", "?");
            AddMonitorFunction("506", "SIBSURV", "AnswerSIBAS", MonitorFunctionType.Internal, "Handle request to SIBAS on ND-500", "?"); //NO LONGER SUPPORTED
            AddMonitorFunction("507", "SPRIO", "SetProcessPriority", MonitorFunctionType.RTProgramExecution, "Sets the ND-500 process priority", "?");
            AddMonitorFunction("510", "SWAPMC", "CallSwapper", MonitorFunctionType.Internal, "Call swapper function", "?"); //NO LONGER SUPPORTED
            AddMonitorFunction("514", "5TM0UT", "ND500TimeOut", MonitorFunctionType.Unknown, "", "?");
            AddMonitorFunction("515", "5MTRANS", "MultipleDataTransfer", MonitorFunctionType.Internal, "Fast disk transfer for ND-500(0)", "?");

        }


        /// <summary>
        /// Read an ND string for a DIAGNOSTIC, never throwing and never disturbing the run.
        /// Returns "" when the address holds nothing printable, so a wrong guess at which
        /// register carries a name reads as empty rather than as garbage.
        /// </summary>
        private string SafeNdString(ushort addr)
        {
            if (addr == 0) return "";
            try
            {
                string s = ReadNDString(addr, CpuND100.PageTable.AlternativePageTable, 40);
                for (int i = 0; i < s.Length; i++)
                    if (s[i] < ' ' || s[i] > '~') return "";   // not a name
                return s;
            }
            catch { return ""; }
        }

        #region HELPER FUNCTIONS FOR API's
        string ReadNDString(ushort start_address, CpuND100.PageTable pt = CpuND100.PageTable.AlternativePageTable, ushort maxlen = 100)
        {
            StringBuilder sb = new StringBuilder();
            ushort offset = 0;

            byte b = 0;
            while (offset < maxlen)
            {
                int data = _ndcpu.ReadVirtualMemory((ushort)(start_address + offset++), pt);
                if (data < 0) break;

                b = (byte)((data >> 8) & 0xFF);
                if (b == 0x00) break;
                if (b == 0x27) break;
                sb.Append((char)b);

                b = (byte)(data & 0xFF);
                if (b == 0x00) break;
                if (b == 0x27) break;

                sb.Append((char)b);
            }


            return sb.ToString();
        }
        #endregion

        /*
		   Sintran III Monitor Calls 
		 
			b - callable from background
			f - callable from FORTRAN
			r - callable from RT programs/foreground
		 */


        public enum MonitorFunctionType
        {
            Unknown,

            /// <summary>
            /// MONITOR CALLS FOR INTERNAL USE
            /// This section tists the monitor calis intended for ND subsystems only.
            /// You are advised not to use these monitor calls, and for this reason,
            /// specific documentation of these calls is not included in this manual.
            /// </summary>
            Internal,

            /// <summary>
            /// FILE OPERATIONS 			
            /// This section lists some common monitor calls for simple file operations. The advanced file system operations are not included.
            /// </summary>
            FileOperations,

            /// <summary>
            /// INPUT AND QUTPUT MONITOR CALLS
            /// This section lists the monitor calls for input and output to files, printers, and terminals.

            /// </summary>
            InputAndOutput,

            /// <summary>
            /// MONITOR CALLS FOR TERMINAL HANDLING
            /// This section lists the monitor calls which handle terminals. See also the monitor calis for input and output
            /// </summary>
            TerminalHandling,

            /// <summary>
            /// MONITOR CALLS FOR PRINTER HANDLING
            /// This section lists the monitor calls which handie printers.
            /// </summary>
            PrinterHandling,

            /// <summary>
            /// MONITOR CALLS FOR ERROR HANDLING
            /// This section lists the monitor calls which relate to error handling.
            /// </summary>
            ErrorHandling,

            /// <summary>
            /// FILE SYSTEM OPERATIONS
            /// This section lists the monitor calls related to the file system structure. 
            /// Section 'FileOperations' describes simple file operations.
            /// </summary>
            FileSystemOperations,

            /// <summary>
            /// RT PROGRAM EXECUTION
            /// This section lists the monitor calls which relate to RT program execution.
            /// </summary>
            RTProgramExecution,

            /// <summary>
            /// Device HANDLING
            /// This section lists the monitor calls which relate to device handling.
            /// </summary>
            DeviceHandling,

            /// <summary>
            /// SEGMENT ADMINISTRATION
            /// This section lists the monitor calls which relate to segment administration. 
            /// You should know the difference between segments on the ND-100 and the ND-500.
            /// </summary>
            SegmentAdministration,

            /// <summary>
            /// DATA COMMUNICATION
            /// This section lists the monitor calls which relate to data communication and networks.
            /// </summary>
            DataCommunication,

            /// <summary>
            /// MONITOR CALL NUMBERS NO LONGER SUPPORTED
            /// 
            /// The following monitor cai? numbers are no longer in use. They are till available, to allow old programs to be used, 
            /// but their use is not recommended. In many instances, the function of these monitor calls has been reptaced by another
            /// 
            /// These monitor calls are not availiable in the monitor cal}y4 t package. 
            /// The monitor call package returns -2Z as error code when these numbers are used.
            /// </summary>
            NotSupported,


        }

        void AddMonitorFunction(string octNum, string name, string longName, MonitorFunctionType functionType, string description, string brf, MonoitorDelegate monitorDelegate = null, MonoitorDelegate monitorTraceDelegate = null)
        {


            int num = Numeric.ParseIntValue(octNum);
            if (num < 0)
                throw new Exception($"Unable to parse octal number {octNum}");

            //Debug.WriteLine($"Adding {octNum} {name} {num}");

#if ENABLE_DEBUG_TRACE
            MonitorFunction mf = new MonitorFunction((ushort)num, name, longName, functionType, description, brf, monitorDelegate, monitorTraceDelegate);
#else
			MonitorFunction mf = new MonitorFunction((ushort)num, name, longName, functionType, description, brf, monitorDelegate, null);
#endif
            _MontorDictionary.Add(mf.id, mf);
        }






        /// <summary>
        /// DIAGNOSTIC: every MON 60B (N500M) call, in order, with the registers that carry its
        /// subfunction. MON 60B is the ONLY ND-100 -> ND-500 door, so this list IS the sequence of
        /// things a monitor command asks the ND-500 to do.
        /// </summary>
        /// <remarks>
        /// Added 2026-07-31 to answer, empirically, what RECOVER-DOMAIN actually requests - the
        /// static route needs the outer dispatch table, which is still an open carve item. The
        /// general trace below cannot serve: it filters to DataCommunication, so MON 60B never
        /// reaches it. Capped so a long run cannot grow it without bound.
        /// </remarks>
        public readonly System.Collections.Generic.List<string> Mon60Calls =
            new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: total MON 60B calls seen, including any past the cap.</summary>
        public int Mon60Count { get; private set; }

        /// <summary>
        /// Record a MON 60B call. Deliberately SEPARATE from <see cref="TraceMonitorCall"/> and
        /// called WITHOUT a log-level gate: the general trace only runs when Device logging is on,
        /// and the boot harness turns that off to keep the long boot quiet - so a MON 60B tally
        /// hung off it would silently record nothing in exactly the runs that matter.
        /// Cheap by construction: one comparison for every other MON number.
        /// </summary>
        /// <summary>
        /// DIAGNOSTIC: every MON 50B (OpenFile) with the file name it was given.
        /// </summary>
        /// <remarks>
        /// The ND-100 System Monitor (segment 030-S3SM5) is what actually places an ND-500
        /// segment - MON 60's ISEGLOAD only copies the segment NAME and enters it via FPT2ENTRY.
        /// S3SM5 contains a full open/seek/read/close set (10x MON 50, 8x MON 117, 15x MON 43),
        /// yet during RECOVER-DOMAIN the floppy is never bulk-read. So: does it ever OPEN the
        /// domain segment? That is one observation, and this is it.
        /// </remarks>
        public readonly System.Collections.Generic.List<string> Mon50Opens =
            new System.Collections.Generic.List<string>();

        /// <summary>DIAGNOSTIC: total MON 50B calls seen, including any past the cap.</summary>
        public int Mon50Count { get; private set; }

        internal void RecordMon60(ushort monitor_number, Registers regs)
        {
            // MON 50B (OPEN FILE). Recorded here rather than in a second hook so both live on the
            // one ungated path - see the remarks on Mon60Calls for why the general trace cannot
            // serve. The name pointer's register is NOT assumed: try the plausible ones and let
            // the readable result identify itself, the same way the MON 60 parameter list did.
            if (monitor_number == 0x28)
            {
                Mon50Count++;
                {
                    var r = regs.currentRegisters;
                    string viaA = SafeNdString(r.A);
                    string viaX = SafeNdString(r.X);
                    string viaT = SafeNdString(r.T);
                    Mon50Opens.Add($"#{Mon50Count} P={Numeric.Num2Str(r.P)} "
                        + $"A={r.A:X4} X={r.X:X4} T={r.T:X4} | [A]=\"{viaA}\" [X]=\"{viaX}\" [T]=\"{viaT}\"");

                    // Keep the MOST RECENT, not the first. SINTRAN opens a great many files while
                    // booting, so a "stop at the cap" list would be full of boot traffic and could
                    // never contain the RECOVER-DOMAIN opens - and an absent segment open would
                    // read as "it never tried" when it only meant "the log ended first". That
                    // exact mistake has already been made twice in this investigation.
                    if (Mon50Opens.Count > 128) Mon50Opens.RemoveAt(0);
                }
                return;
            }

            if (monitor_number != 0x30) return; // 60B = N500M, the only ND-100 -> ND-500 door

            Mon60Count++;
            if (Mon60Calls.Count >= 256) return;

            // MON 60 uses FORTRAN-style parameter passing: "the A-register points to a parameter
            // list ... the first parameter is the function code" (Developer\MON\calls\60B_N500M.yaml).
            // So the subfunction is NOT in a register - it is behind A. Measured registers agree:
            // A/B/X moved in lockstep (B-A=0x7B, X-A=0xD), i.e. three pointers into one block.
            //
            // Fortran passes BY REFERENCE, so list entry 0 may be the function code itself OR the
            // ADDRESS of it. Capture BOTH and let the data decide - guessing which would be
            // exactly the kind of assumption this whole investigation keeps having to undo.
            var c = regs.currentRegisters;
            string p0 = "??", deref = "??";
            try
            {
                int w0 = _ndcpu.ReadVirtualMemory(c.A, CpuND100.PageTable.AlternativePageTable);
                if (w0 >= 0)
                {
                    p0 = ((ushort)w0).ToString("X4");
                    int w1 = _ndcpu.ReadVirtualMemory((ushort)w0, CpuND100.PageTable.AlternativePageTable);
                    if (w1 >= 0) deref = ((ushort)w1).ToString("X4");
                }
            }
            catch { /* a trace must never disturb the run */ }

            Mon60Calls.Add($"#{Mon60Count} P={Numeric.Num2Str(c.P)} "
                + $"A={c.A:X4} B={c.B:X4} X={c.X:X4} T={c.T:X4} D={c.D:X4} L={c.L:X4} "
                + $"| [A]={p0} [[A]]={deref}");
        }

        /// <summary>
        /// When set, <see cref="TraceMonitorCall"/> logs EVERY monitor call rather than only the
        /// DataCommunication ones. Driven by the ND100_MON_TRACE_ALL environment variable and read
        /// once, so the hot path costs a single static bool test. Diagnostic only.
        /// </summary>
        internal static readonly bool s_traceAllMonitorCalls =
            Environment.GetEnvironmentVariable("ND100_MON_TRACE_ALL") == "1";

        /// <summary>
        /// Every ND-100 monitor call, recorded when <see cref="s_traceAllMonitorCalls"/> is on.
        /// <para>
        /// This is a LIST rather than a Logger.Log for one measured reason: the boot harness calls
        /// Logger.SetLogLevel(Logger.LogLevel.Error) to keep the long boot quiet, so anything
        /// written at Device level is discarded before it reaches a file. Widening the
        /// DataCommunication filter alone therefore produced NOTHING - there were two gates, not
        /// one. Collecting into a list and letting the harness print it at the end sidesteps the
        /// log level entirely, which is exactly why Mon60Calls above is built the same way.
        /// </para>
        /// <para>
        /// The entry records A on ENTRY to the call. SINTRAN returns its status in A on RETURN, so
        /// this names WHICH calls happened, never which one failed.
        /// </para>
        /// </summary>
        public readonly System.Collections.Generic.List<string> AllMonCalls =
            new System.Collections.Generic.List<string>();

        /// <summary>Monitor calls seen in total, including those the ring has overwritten.</summary>
        public int AllMonCount;

        /// <summary>Entries held by the ring. The whole run is ~4600 calls, so this keeps all of a
        /// normal boot-plus-domain run while still bounding a runaway one.</summary>
        private const int MonRingSize = 8192;

        /// <summary>Oldest slot once the ring has wrapped; 0 while it is still filling.</summary>
        private int _monRingHead;

        /// <summary>The ring in chronological order, oldest first, wrap handled.</summary>
        public System.Collections.Generic.List<string> AllMonCallsInOrder()
        {
            var outList = new System.Collections.Generic.List<string>(AllMonCalls.Count);
            if (AllMonCalls.Count < MonRingSize)
            {
                outList.AddRange(AllMonCalls);
                return outList;
            }
            for (int i = 0; i < MonRingSize; i++)
                outList.Add(AllMonCalls[(_monRingHead + i) % MonRingSize]);
            return outList;
        }

        internal void TraceMonitorCall(ushort monitor_number, Registers regs)
        {

            if (monitor_number == 1) return; // dont log: MON 1 INBT
            if (monitor_number == 2) return; // dont log: MON 2 OUTBT


            MonitorFunction mf;
            if (!_MontorDictionary.TryGetValue(monitor_number, out mf))
            {
                Logger.Log($"Unknown SINTRAN monitor call {monitor_number}", Logger.LogLevel.Device);
                return;
            }

            // The DataCommunication filter keeps this trace down to xmsg and hdlc, which is what
            // it was built for. It also silently discards EVERY file-system call - OPEN (50B),
            // RFILE (117B), ERMSG (65B) - and that has cost real time twice now: MON 60B has a
            // wholly SEPARATE recorder (see TraceMon60Call above) for no reason other than that
            // this line hid it. Rather than add a third workaround, the filter is now skippable.
            //
            // Set ND100_MON_TRACE_ALL=1 to log every monitor call instead of only DataCommunication.
            // Default behaviour is UNCHANGED, deliberately: this tree is shared with other sessions
            // whose captures must stay byte-identical unless they opt in themselves.
            //
            // NOTE ON WHAT THIS CAN AND CANNOT SHOW: the trace fires when the call is MADE and logs
            // A on ENTRY. SINTRAN returns its error code in A on RETURN, so this names WHICH calls
            // happen, never which one failed. Do not read a logged A as a status.
            if (s_traceAllMonitorCalls)
            {
                // Count EVERY call, then cap only what is stored, so the printed total still says
                // how many were dropped rather than quietly under-reporting.
                AllMonCount++;
                GeneralRegisters c = regs.currentRegisters;
                string entry = $"#{AllMonCount} MON {Numeric.Num2Str(mf.id, trim: true)} [{mf.Name}] "
                    + $"P={Numeric.Num2Str(c.P)} A={c.A:X4} B={c.B:X4} X={c.X:X4} T={c.T:X4} PIL={regs.PIL}";

                // ABSTR's own decoder already resolves the parameter list (unit, function, buffer,
                // sector, count) but logs it at Device level, which the harness throws away.
                // Invoke it here and take the decode from the field, so the ring carries WHICH
                // sectors were asked for - the registers alone only say a list address.
                // 0x59, NOT 131: monitor numbers are OCTAL everywhere in this codebase and in the
                // manuals, so ABSTR's "131" is 0o131 = 89 decimal = 0x59. Writing `== 131` here
                // compiled fine, never matched, and produced an ABSTR trail with no decode on it -
                // which looks exactly like "the decoder returned nothing".
                // MON 317B UECOM (0xCF): A points at the command text the caller hands SINTRAN's
                // command processor. NC-A06's code-generator handoff arrives here through the
                // ND-500 monitor program (P=0xAC0D) and SINTRAN answered '"" AMBIGUOUS FILE NAME'
                // twice; the ND-500 side was proven to deliver "CAT-CAT5-B'" into ND-100 memory,
                // so the open question is what THIS buffer holds. Show 24 words at A as ASCII
                // (both bytes of each word), through the standard page table. [2026-09-09]
                // Also MON 50B OPEN (0x28: A = file-name string) and MON 12B SETCM (0xA: A = command
                // buffer text) - the two calls that follow the ND-500 monitor's UECOM in the trail,
                // so the name the decoder actually opened is visible next to the text it was given.
                if (monitor_number == 0xCF || monitor_number == 0x28 || monitor_number == 0xA)
                {
                    // Both page tables, because a background program's data is reached through the
                    // ALTERNATIVE table at MON time (see the ABSTR/A-pointer read above), and the
                    // first cut read only the standard one and printed instruction words.
                    // Each page table guarded on its own: a fault on the standard table must not
                    // hide the alternative-table read (run 9 lost the OPEN name that way).
                    string DumpText(ushort at, string label)
                    {
                        var sbOut = new System.Text.StringBuilder(160);
                        foreach (var pt in new[] { CpuND100.PageTable.StandardPageTable, CpuND100.PageTable.AlternativePageTable })
                        {
                            try
                            {
                                var txt = new System.Text.StringBuilder(64);
                                var oct = new System.Text.StringBuilder(64);
                                for (int wi = 0; wi < 24; wi++)
                                {
                                    int w = _ndcpu.ReadVirtualMemory((ushort)(at + wi), pt);
                                    if (wi < 8) oct.Append(System.Convert.ToString(w & 0xFFFF, 8).PadLeft(6, '0')).Append(' ');
                                    char c1 = (char)((w >> 8) & 0xFF), c2 = (char)(w & 0xFF);
                                    txt.Append(c1 >= ' ' && c1 < (char)0x7F ? c1 : '.');
                                    txt.Append(c2 >= ' ' && c2 < (char)0x7F ? c2 : '.');
                                }
                                sbOut.Append($" | {label}[{pt}]: {oct}\"{txt}\"");
                            }
                            catch (Exception ex) { sbOut.Append($" | [{label}[{pt}] read threw: {ex.Message}]"); }
                        }
                        return sbOut.ToString();
                    }
                    entry += DumpText(c.A, "text@A");
                    // The kernel's own command buffer (T=144744B in the UECOM upper-case loop):
                    // what the decoder is parsing at the moment it opens a file.
                    if (monitor_number == 0x28) entry += DumpText((ushort)0x51E4, "kbuf@144744B");
                }
                if (monitor_number == 0x59 && mf.MonitorTraceDelegate != null)
                {
                    try
                    {
                        mf.MonitorTraceDelegate.Invoke();
                        if (LastAbstrDecode.Length > 0) entry += " | " + LastAbstrDecode;
                    }
                    catch (Exception ex) { entry += $" | [decode threw: {ex.Message}]"; }
                }
                // MON 117B RFILE: decode the param list (file#, block#, word count) - CONVERT-DOM
                // NO SUCH PAGE debug. Same alt-page-table read as ABSTR. [2026-09-10]
                if (monitor_number == 0x4F && mf.MonitorTraceDelegate != null)
                {
                    try
                    {
                        mf.MonitorTraceDelegate.Invoke();
                        if (LastRfileDecode.Length > 0) entry += " | " + LastRfileDecode;
                    }
                    catch (Exception ex) { entry += $" | [rfile decode threw: {ex.Message}]"; }
                }

                // A RING, keeping the LAST calls - NOT a first-N cap. Measured the hard way: with a
                // cap of 4096 this filled during SINTRAN's boot and the run recorded
                // "4096 shown of 4609", so the 513 calls that were DROPPED were precisely the ones
                // after EXIT that the whole trail exists to show. A first-N cap on a long boot is
                // guaranteed to discard the event you are chasing and to look full while doing it.
                if (AllMonCalls.Count < MonRingSize)
                {
                    AllMonCalls.Add(entry);
                }
                else
                {
                    AllMonCalls[_monRingHead] = entry;
                    _monRingHead = (_monRingHead + 1) % MonRingSize;
                }
            }

            if (!s_traceAllMonitorCalls && mf.FunctionType != MonitorFunctionType.DataCommunication) return; // filter xmsg and hdlc only

            // The per-MON trace decoders read guest memory (message buffers, param blocks)
            // and CAN page-fault / throw during a live run. Tracing must NEVER crash the
            // emulator, so guard the whole decode+log. (Previously this was only reached at
            // CPU log level; now it fires at Device level, so the guard is essential.)
            try
            {
                if (mf.MonitorTraceDelegate != null)
                {
                    mf.MonitorTraceDelegate.Invoke();
                }

                Logger.Log($"[{regs.PIL}] MON {Numeric.Num2Str(mf.id, trim: true)} [{mf.Name}] [{mf.LongName}:{mf.Description}] [P:{Numeric.Num2Str(_regs.currentRegisters.P)}  A:{_regs.currentRegisters.A:X4} B:{_regs.currentRegisters.B:X4}  X:{_regs.currentRegisters.X:X4} T:{_regs.currentRegisters.T:X4}]", Logger.LogLevel.Device);
            }
            catch (Exception ex)
            {
                Logger.Log($"[MON-TRACE] decode of MON {Numeric.Num2Str(mf.id, trim: true)} threw (ignored): {ex.Message}", Logger.LogLevel.Device);
            }
        }


        /// <summary>
        /// Execute SINTRAN MON function
        /// </summary>
        /// <param name="monitor_number">ID</param>
        /// <returns>Returns TRUE if monitor call succeded/SKIP RETURN</returns>
        public bool ExecuteSintranMonitor(byte monitor_number)
        {
            MonitorFunction mf;
            bool blnExecutedOK = false;

            if (!_MontorDictionary.TryGetValue(monitor_number, out mf))
            {
                Logger.Dbg($"Unknown SINTRAN monitor call {monitor_number}");
                Debug.Assert(false);
                return false;
            }

            if (mf.MonitorDelegate != null)
            {
                Logger.Log($"SINTRAN EXEC {mf.Name}", Logger.LogLevel.CPU);
                blnExecutedOK = mf.MonitorDelegate.Invoke();
            }
            else
            {
                Logger.Log($"SINTRAN NOT IMPLEMENTED MON SIMULATION LAYER {mf.Name} {Numeric.Num2Str(mf.id, trim: true)} A:{_regs.currentRegisters.A:X4} B:{_regs.currentRegisters.B:X4}  X:{_regs.currentRegisters.X:X4} T:{_regs.currentRegisters.T:X4}", Logger.LogLevel.CPU);
                return true;
            }



            return blnExecutedOK;

        }
    }

    internal class MonitorFunction
    {
        public ushort id { get; }
        public string Name { get; }
        public string LongName { get; }
        public MonitorFunctionType FunctionType { get; }
        public string Description { get; }
        public string Brf { get; }
        public MonoitorDelegate MonitorDelegate { get; }

        public MonoitorDelegate MonitorTraceDelegate { get; }

        public MonitorFunction(ushort numId, string name, string longName, MonitorFunctionType functionType, string description, string brf, MonoitorDelegate monitorDelegate, MonoitorDelegate monitorTraceDelegate = null)
        {
            id = numId;
            Name = name;
            LongName = longName;
            FunctionType = functionType;
            Description = description;
            Brf = brf;
            MonitorDelegate = monitorDelegate;
            MonitorTraceDelegate = monitorTraceDelegate;
        }
    }
}

