//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// Delegate for monitor call handlers.
    /// Parameters passed from CALLG instruction for ND-500.
    /// </summary>
    /// <param name="argCount">Number of arguments passed</param>
    /// <param name="argAddresses">Effective addresses of arguments (memory locations)</param>
    /// <returns>Result of the monitor call execution</returns>
    public delegate MonitorCallResult MonitorDelegate(uint argCount, uint[] argAddresses);

    /// <summary>
    /// Implementation status of a MON call.
    /// Used to control break/halt behavior and track development progress.
    /// </summary>
    public enum MonImplStatus
    {
        /// <summary>
        /// Stub only - will break/halt if called (depending on settings).
        /// </summary>
        NotImplemented = 0,

        /// <summary>
        /// Partially implemented - may have issues.
        /// </summary>
        InProgress = 1,

        /// <summary>
        /// Fully implemented and tested.
        /// </summary>
        Validated = 2
    }

    /// <summary>
    /// Logging level for MON calls.
    /// Controls verbosity of MON call logging.
    /// </summary>
    public enum MonLogLevel
    {
        /// <summary>No MON logging.</summary>
        Off = 0,

        /// <summary>Errors only (unimplemented MON, failures).</summary>
        Error = 1,

        /// <summary>Warnings (in-progress MON called).</summary>
        Warn = 2,

        /// <summary>Basic MON call entry/exit.</summary>
        Info = 3,

        /// <summary>Parameters and return values.</summary>
        Debug = 4,

        /// <summary>Detailed data (hex dumps, string contents).</summary>
        Trace = 5
    }

    /// <summary>
    /// Behavior when an unimplemented or in-progress MON call is invoked.
    /// </summary>
    public enum MonUnimplBehavior
    {
        /// <summary>Log warning and continue (return error to caller).</summary>
        Continue = 0,

        /// <summary>Break into debugger.</summary>
        Break = 1,

        /// <summary>Halt CPU execution.</summary>
        Halt = 2
    }

    /// <summary>
    /// Parameter I/O direction for MON call parameters.
    /// </summary>
    public enum MonParamIO
    {
        /// <summary>Input parameter [I].</summary>
        In = 0,

        /// <summary>Output parameter [O].</summary>
        Out = 1,

        /// <summary>Input/Output parameter [IO].</summary>
        InOut = 2
    }

    /// <summary>
    /// Parameter types for MON call parameters.
    /// </summary>
    public enum MonParamType
    {
        /// <summary>INTEGER (16-bit on ND-100, 32-bit on ND-500).</summary>
        Integer = 0,

        /// <summary>LONGINT (32-bit).</summary>
        LongInt = 1,

        /// <summary>REAL (single precision float).</summary>
        Real = 2,

        /// <summary>DOUBLE (double precision float).</summary>
        Double = 3,

        /// <summary>String descriptor.</summary>
        String = 4,

        /// <summary>BYTE (8-bit).</summary>
        Byte = 5,

        /// <summary>Pointer/Address.</summary>
        Pointer = 6,

        /// <summary>Array/Buffer.</summary>
        Array = 7
    }

    /// <summary>
    /// Categories of SINTRAN monitor calls.
    /// Reference: ND-60.128.03_SINTRAN_III_Reference_Manual
    /// </summary>
    public enum MonitorFunctionType
    {
        Unknown,

        /// <summary>
        /// Monitor calls for internal use only (ND subsystems).
        /// </summary>
        Internal,

        /// <summary>
        /// File operations (open, close, read, write, etc.).
        /// </summary>
        FileOperations,

        /// <summary>
        /// Input and output to files, printers, terminals.
        /// </summary>
        InputAndOutput,

        /// <summary>
        /// Terminal handling operations.
        /// </summary>
        TerminalHandling,

        /// <summary>
        /// Printer handling operations.
        /// </summary>
        PrinterHandling,

        /// <summary>
        /// Error handling operations.
        /// </summary>
        ErrorHandling,

        /// <summary>
        /// File system structure operations.
        /// </summary>
        FileSystemOperations,

        /// <summary>
        /// RT (Real-Time) program execution.
        /// </summary>
        RTProgramExecution,

        /// <summary>
        /// Device handling operations.
        /// </summary>
        DeviceHandling,

        /// <summary>
        /// Segment administration.
        /// </summary>
        SegmentAdministration,

        /// <summary>
        /// Data communication and networks.
        /// </summary>
        DataCommunication,

        /// <summary>
        /// Monitor calls no longer supported.
        /// </summary>
        NotSupported,
    }

    /// <summary>
    /// Definition of a SINTRAN monitor function.
    /// Contains metadata, implementation status, and optional handler delegate.
    /// </summary>
    public class MonitorFunction
    {
        /// <summary>
        /// Monitor call number (octal value converted to decimal).
        /// </summary>
        public ushort Id { get; }

        /// <summary>
        /// Octal string representation (e.g., "11B", "143B").
        /// </summary>
        public string OctalString { get; }

        /// <summary>
        /// Short mnemonic name (e.g., "INBT", "OUTBT").
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Descriptive long name.
        /// </summary>
        public string LongName { get; }

        /// <summary>
        /// Category of the monitor function.
        /// </summary>
        public MonitorFunctionType FunctionType { get; }

        /// <summary>
        /// Description of what the monitor call does.
        /// </summary>
        public string Description { get; }

        /// <summary>
        /// Callable from: b=background, r=RT programs, f=FORTRAN.
        /// </summary>
        public string Brf { get; }

        /// <summary>
        /// Implementation status (NotImplemented, InProgress, Validated).
        /// </summary>
        public MonImplStatus Status { get; set; }

        /// <summary>
        /// Expected parameter count.
        /// </summary>
        public int ParamCount { get; }

        /// <summary>
        /// Detailed parameter description.
        /// Format: "[I/O] Name (TYPE): Description" per line.
        /// </summary>
        public string ParamsDescription { get; }

        /// <summary>
        /// Handler delegate for executing this monitor call.
        /// Null if not implemented.
        /// </summary>
        public MonitorDelegate Handler { get; }

        /// <summary>
        /// Optional trace delegate for debugging.
        /// </summary>
        public MonitorDelegate TraceHandler { get; }

        /// <summary>
        /// ND-100 compatible.
        /// </summary>
        public bool ND100Compatible { get; }

        /// <summary>
        /// ND-500 compatible.
        /// </summary>
        public bool ND500Compatible { get; }

        /// <summary>
        /// Create a MON function definition (legacy constructor for backward compatibility).
        /// </summary>
        public MonitorFunction(
            ushort id,
            string name,
            string longName,
            MonitorFunctionType functionType,
            string description,
            string brf,
            MonitorDelegate? handler = null,
            MonitorDelegate? traceHandler = null)
        {
            Id = id;
            OctalString = Convert.ToString(id, 8) + "B";
            Name = name;
            LongName = longName;
            FunctionType = functionType;
            Description = description;
            Brf = brf;
            Handler = handler;
            TraceHandler = traceHandler;

            // Infer status from handler presence
            Status = handler != null ? MonImplStatus.InProgress : MonImplStatus.NotImplemented;
            ParamCount = 0;
            ParamsDescription = string.Empty;
            ND100Compatible = brf.Contains('b') || brf.Contains('r') || brf.Contains('f');
            ND500Compatible = true; // Assume all are ND-500 compatible unless specified
        }

        /// <summary>
        /// Create a MON function definition with full metadata.
        /// </summary>
        public MonitorFunction(
            ushort id,
            string octalString,
            string name,
            string longName,
            MonitorFunctionType functionType,
            string description,
            string brf,
            MonImplStatus status,
            int paramCount,
            string paramsDescription,
            MonitorDelegate? handler = null,
            MonitorDelegate? traceHandler = null,
            bool nd100Compatible = true,
            bool nd500Compatible = true)
        {
            Id = id;
            OctalString = octalString;
            Name = name;
            LongName = longName;
            FunctionType = functionType;
            Description = description;
            Brf = brf;
            Status = status;
            ParamCount = paramCount;
            ParamsDescription = paramsDescription ?? string.Empty;
            Handler = handler;
            TraceHandler = traceHandler;
            ND100Compatible = nd100Compatible;
            ND500Compatible = nd500Compatible;
        }

        /// <summary>
        /// Get a formatted string with MON call info.
        /// </summary>
        public string GetInfoString()
        {
            string statusStr = Status switch
            {
                MonImplStatus.NotImplemented => "NOT IMPLEMENTED",
                MonImplStatus.InProgress => "IN PROGRESS",
                MonImplStatus.Validated => "VALIDATED",
                _ => "UNKNOWN"
            };

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.AppendLine($"MON {Id} ({OctalString}) - {Name}");
            sb.AppendLine($"  Long Name: {LongName}");
            sb.AppendLine($"  Category:  {FunctionType}");
            sb.AppendLine($"  Status:    {statusStr}");
            sb.AppendLine($"  Callable:  {Brf}");
            sb.AppendLine($"  Params:    {ParamCount}");
            if (!string.IsNullOrEmpty(Description))
            {
                sb.AppendLine($"  Description: {Description}");
            }
            if (!string.IsNullOrEmpty(ParamsDescription))
            {
                sb.AppendLine($"  Parameters:");
                string[] lines = ParamsDescription.Split(new[] { "\\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < lines.Length; i++)
                {
                    sb.AppendLine($"    {lines[i]}");
                }
            }
            return sb.ToString();
        }
    }
}

#endif
