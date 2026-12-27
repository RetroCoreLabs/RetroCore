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
    /// Result of a SINTRAN monitor call execution.
    /// Used to communicate results back to the CPU after MON call handling.
    /// </summary>
    public struct MonitorCallResult
    {
        /// <summary>
        /// True if the monitor call completed successfully.
        /// </summary>
        public bool Success { get; }

        /// <summary>
        /// K flag value to set after the call.
        /// K=0 (false) = success, K=1 (true) = error.
        /// Programs check "IF K GO" after MON calls for error handling.
        /// </summary>
        public bool KFlag { get; }

        /// <summary>
        /// Optional output values to write to parameter addresses.
        /// Some monitor calls return data through their parameters.
        /// </summary>
        public uint[] OutputValues { get; }

        /// <summary>
        /// Optional return value to place in a register (usually D or I1).
        /// </summary>
        public uint ReturnValue { get; }

        /// <summary>
        /// If true, halt the CPU (used by MON 0 - LEAVE).
        /// </summary>
        public bool Halt { get; }

        /// <summary>
        /// Reason for halting if Halt is true.
        /// </summary>
        public string HaltReason { get; }

        /// <summary>
        /// If true, the MON call is pending (yielded waiting for I/O).
        /// The CPU should NOT continue to caller until I/O completes.
        /// Used by DVINST and other blocking I/O MON calls.
        /// </summary>
        public bool Pending { get; }

        /// <summary>
        /// Create a simple success/error result.
        /// </summary>
        public MonitorCallResult(bool success, bool kFlag)
        {
            Success = success;
            KFlag = kFlag;
            OutputValues = null;
            ReturnValue = 0;
            Halt = false;
            HaltReason = null;
            Pending = false;
        }

        /// <summary>
        /// Create a result with output values.
        /// </summary>
        public MonitorCallResult(bool success, bool kFlag, uint[] outputValues)
        {
            Success = success;
            KFlag = kFlag;
            OutputValues = outputValues;
            ReturnValue = 0;
            Halt = false;
            HaltReason = null;
            Pending = false;
        }

        /// <summary>
        /// Create a result with return value.
        /// </summary>
        public MonitorCallResult(bool success, bool kFlag, uint returnValue)
        {
            Success = success;
            KFlag = kFlag;
            OutputValues = null;
            ReturnValue = returnValue;
            Halt = false;
            HaltReason = null;
            Pending = false;
        }

        /// <summary>
        /// Create a halt result (for MON 0 - LEAVE).
        /// </summary>
        public static MonitorCallResult CreateHalt(string reason)
        {
            return new MonitorCallResult(true, false, reason, halt: true, pending: false);
        }

        /// <summary>
        /// Create a pending result (MON call yielded waiting for I/O).
        /// The CPU should NOT continue until ResumeIO completes.
        /// </summary>
        public static MonitorCallResult CreatePending()
        {
            return new MonitorCallResult(true, false, null, halt: false, pending: true);
        }

        private MonitorCallResult(bool success, bool kFlag, string haltReason, bool halt, bool pending)
        {
            Success = success;
            KFlag = kFlag;
            OutputValues = null;
            ReturnValue = 0;
            Halt = halt;
            HaltReason = haltReason;
            Pending = pending;
        }
    }
}

#endif
