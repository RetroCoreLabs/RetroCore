//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Debugger.Dap.Protocol.Types;

namespace RetroCore.Debugger.Dap.Server
{
    /// <summary>Tunable options for a <see cref="DapDebugSession"/>.</summary>
    public sealed class DapSessionOptions
    {
        /// <summary>Adapter id advertised during <c>initialize</c>.</summary>
        public string AdapterId { get; set; } = "retrocore";

        /// <summary>Human-readable server name.</summary>
        public string ServerName { get; set; } = "RetroCore DAP";

        /// <summary>
        /// Capabilities the server advertises. Callers may tweak flags before
        /// <see cref="DapDebugSession.Attach"/> is called — e.g., to disable
        /// features the host machine cannot honour.
        /// </summary>
        public Capabilities Capabilities { get; set; } = CreateDefaultCapabilities();

        /// <summary>Build a default capability set covering what the server implements today.</summary>
        public static Capabilities CreateDefaultCapabilities()
        {
            return new Capabilities
            {
                SupportsConfigurationDoneRequest = true,
                SupportsTerminateRequest = true,
                SupportTerminateDebuggee = true,
                SupportSuspendDebuggee = true,
                SupportsRestartRequest = true,
                SupportsInstructionBreakpoints = true,
                SupportsFunctionBreakpoints = true,
                SupportsConditionalBreakpoints = true,
                SupportsHitConditionalBreakpoints = true,
                SupportsLogPoints = true,
                SupportsEvaluateForHovers = true,
                SupportsExceptionInfoRequest = true,
                SupportsDataBreakpoints = true,
                SupportsDataBreakpointInfoRequest = true,
                SupportsSetVariable = true,
                SupportsReadMemoryRequest = true,
                SupportsWriteMemoryRequest = true,
                SupportsDisassembleRequest = true,
                SupportsSteppingGranularity = true,
                SupportsCancelRequest = false,
                SupportsStepBack = false,
                SupportsGotoTargetsRequest = false,
                SupportsRestartFrame = false,
                SupportsModulesRequest = false,
                SupportsLoadedSourcesRequest = true,
                SupportsBreakpointLocationsRequest = true,
                SupportsDelayedStackTraceLoading = false,
                SupportsMemoryEvent = true,
                SupportsLoadedSourceEvent = false,
                SupportsDisassembleInstructionBytes = true,
                SupportsBreakpointAddressSpace = true,
                SupportsBreakpointProcessor = true,
                SupportsBreakpointProgram = true,
                SupportsListProcessorsRequest = true,
                ExceptionBreakpointFilters = new System.Collections.Generic.List<ExceptionBreakpointFilter>
                {
                    // Single "cpu" filter — toggles whether the IDE stops on
                    // CRASHED / HALT transitions (invalid opcode, HLT, system
                    // shutdown). On by default so first-time users see faults
                    // automatically. Per-CPU expansion (privilege violations,
                    // bus errors, divide-by-zero) is left to richer hosts.
                    new ExceptionBreakpointFilter
                    {
                        Filter = "cpu",
                        Label = "CPU exceptions (crash / halt)",
                        Description = "Break when the CPU halts on an invalid opcode or terminates the program (HALT).",
                        Default = true,
                    },
                },
            };
        }
    }
}
