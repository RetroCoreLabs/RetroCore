//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Types
{
    /// <summary>
    /// Capabilities the debug adapter advertises to the client in the
    /// <c>initialize</c> response and in any subsequent <c>capabilities</c>
    /// event. Matches the DAP 1.62 spec capability set plus the flags
    /// <c>libdap</c> exposes.
    /// </summary>
    /// <remarks>
    /// Every field is nullable on the wire — absent means "not supported"
    /// exactly like <c>false</c>, but per DAP convention some clients treat
    /// absent differently (e.g., show "unknown" instead of "no"). We use
    /// <see cref="bool"/> here because the <see cref="DapJsonOptions"/> default
    /// omits <c>false</c>/default values; absent and <c>false</c> are
    /// indistinguishable on the wire after round-trip, which is the behaviour
    /// every consumer expects.
    /// </remarks>
    [DapWireType("Type")]
    public class Capabilities
    {
        /// <summary>Adapter supports <c>configurationDone</c>.</summary>
        [JsonPropertyName("supportsConfigurationDoneRequest")]
        public bool SupportsConfigurationDoneRequest { get; set; }

        /// <summary>Adapter supports function breakpoints.</summary>
        [JsonPropertyName("supportsFunctionBreakpoints")]
        public bool SupportsFunctionBreakpoints { get; set; }

        /// <summary>Adapter supports conditional breakpoints.</summary>
        [JsonPropertyName("supportsConditionalBreakpoints")]
        public bool SupportsConditionalBreakpoints { get; set; }

        /// <summary>Adapter supports hit-count breakpoints.</summary>
        [JsonPropertyName("supportsHitConditionalBreakpoints")]
        public bool SupportsHitConditionalBreakpoints { get; set; }

        /// <summary>Adapter supports a <c>hover</c> evaluation context.</summary>
        [JsonPropertyName("supportsEvaluateForHovers")]
        public bool SupportsEvaluateForHovers { get; set; }

        /// <summary>Adapter has exception filters (used by <c>setExceptionBreakpoints</c>).</summary>
        [JsonPropertyName("exceptionBreakpointFilters")]
        public List<ExceptionBreakpointFilter>? ExceptionBreakpointFilters { get; set; }

        /// <summary>Adapter supports single-step-back.</summary>
        [JsonPropertyName("supportsStepBack")]
        public bool SupportsStepBack { get; set; }

        /// <summary>Adapter supports <c>setVariable</c>.</summary>
        [JsonPropertyName("supportsSetVariable")]
        public bool SupportsSetVariable { get; set; }

        /// <summary>Adapter supports <c>restartFrame</c>.</summary>
        [JsonPropertyName("supportsRestartFrame")]
        public bool SupportsRestartFrame { get; set; }

        /// <summary>Adapter supports <c>goto</c> requests (and <c>gotoTargets</c>).</summary>
        [JsonPropertyName("supportsGotoTargetsRequest")]
        public bool SupportsGotoTargetsRequest { get; set; }

        /// <summary>Adapter supports <c>stepInTargets</c>.</summary>
        [JsonPropertyName("supportsStepInTargetsRequest")]
        public bool SupportsStepInTargetsRequest { get; set; }

        /// <summary>Adapter supports <c>completions</c>.</summary>
        [JsonPropertyName("supportsCompletionsRequest")]
        public bool SupportsCompletionsRequest { get; set; }

        /// <summary>Completion trigger characters the client should consider.</summary>
        [JsonPropertyName("completionTriggerCharacters")]
        public List<string>? CompletionTriggerCharacters { get; set; }

        /// <summary>Adapter supports <c>modules</c>.</summary>
        [JsonPropertyName("supportsModulesRequest")]
        public bool SupportsModulesRequest { get; set; }

        /// <summary>Exception categories supported by <c>setExceptionBreakpoints</c>.</summary>
        [JsonPropertyName("additionalModuleColumns")]
        public List<ColumnDescriptor>? AdditionalModuleColumns { get; set; }

        /// <summary>Supported checksum algorithms (for breakpoint verification).</summary>
        [JsonPropertyName("supportedChecksumAlgorithms")]
        public List<string>? SupportedChecksumAlgorithms { get; set; }

        /// <summary>Adapter supports <c>restart</c>.</summary>
        [JsonPropertyName("supportsRestartRequest")]
        public bool SupportsRestartRequest { get; set; }

        /// <summary>Adapter supports passing options to <c>setExceptionBreakpoints</c>.</summary>
        [JsonPropertyName("supportsExceptionOptions")]
        public bool SupportsExceptionOptions { get; set; }

        /// <summary>Adapter supports a <c>valueFormat</c> on inspection requests.</summary>
        [JsonPropertyName("supportsValueFormattingOptions")]
        public bool SupportsValueFormattingOptions { get; set; }

        /// <summary>Adapter supports <c>exceptionInfo</c>.</summary>
        [JsonPropertyName("supportsExceptionInfoRequest")]
        public bool SupportsExceptionInfoRequest { get; set; }

        /// <summary>Adapter supports <c>terminateDebuggee</c> on <c>disconnect</c>.</summary>
        [JsonPropertyName("supportTerminateDebuggee")]
        public bool SupportTerminateDebuggee { get; set; }

        /// <summary>Adapter supports <c>suspendDebuggee</c> on <c>disconnect</c>.</summary>
        [JsonPropertyName("supportSuspendDebuggee")]
        public bool SupportSuspendDebuggee { get; set; }

        /// <summary>Adapter supports delayed <c>stackTrace</c> loading (totalFrames = -1).</summary>
        [JsonPropertyName("supportsDelayedStackTraceLoading")]
        public bool SupportsDelayedStackTraceLoading { get; set; }

        /// <summary>Adapter supports <c>loadedSources</c>.</summary>
        [JsonPropertyName("supportsLoadedSourcesRequest")]
        public bool SupportsLoadedSourcesRequest { get; set; }

        /// <summary>Adapter supports log points.</summary>
        [JsonPropertyName("supportsLogPoints")]
        public bool SupportsLogPoints { get; set; }

        /// <summary>Adapter supports <c>terminateThreads</c>.</summary>
        [JsonPropertyName("supportsTerminateThreadsRequest")]
        public bool SupportsTerminateThreadsRequest { get; set; }

        /// <summary>Adapter supports <c>setExpression</c>.</summary>
        [JsonPropertyName("supportsSetExpression")]
        public bool SupportsSetExpression { get; set; }

        /// <summary>Adapter supports <c>terminate</c>.</summary>
        [JsonPropertyName("supportsTerminateRequest")]
        public bool SupportsTerminateRequest { get; set; }

        /// <summary>Adapter supports data breakpoints (watchpoints).</summary>
        [JsonPropertyName("supportsDataBreakpoints")]
        public bool SupportsDataBreakpoints { get; set; }

        /// <summary>Adapter supports <c>readMemory</c>.</summary>
        [JsonPropertyName("supportsReadMemoryRequest")]
        public bool SupportsReadMemoryRequest { get; set; }

        /// <summary>Adapter supports <c>writeMemory</c>.</summary>
        [JsonPropertyName("supportsWriteMemoryRequest")]
        public bool SupportsWriteMemoryRequest { get; set; }

        /// <summary>Adapter supports <c>disassemble</c>.</summary>
        [JsonPropertyName("supportsDisassembleRequest")]
        public bool SupportsDisassembleRequest { get; set; }

        /// <summary>Adapter supports <c>cancel</c>.</summary>
        [JsonPropertyName("supportsCancelRequest")]
        public bool SupportsCancelRequest { get; set; }

        /// <summary>Adapter supports <c>breakpointLocations</c>.</summary>
        [JsonPropertyName("supportsBreakpointLocationsRequest")]
        public bool SupportsBreakpointLocationsRequest { get; set; }

        /// <summary>Adapter honours <c>clipboard</c> context on <c>evaluate</c>.</summary>
        [JsonPropertyName("supportsClipboardContext")]
        public bool SupportsClipboardContext { get; set; }

        /// <summary>Adapter supports step granularity (statement / line / instruction).</summary>
        [JsonPropertyName("supportsSteppingGranularity")]
        public bool SupportsSteppingGranularity { get; set; }

        /// <summary>Adapter supports instruction-address breakpoints.</summary>
        [JsonPropertyName("supportsInstructionBreakpoints")]
        public bool SupportsInstructionBreakpoints { get; set; }

        /// <summary>Adapter supports filter options on <c>setExceptionBreakpoints</c>.</summary>
        [JsonPropertyName("supportsExceptionFilterOptions")]
        public bool SupportsExceptionFilterOptions { get; set; }

        /// <summary>Adapter supports single-thread execution requests (<c>continue</c> / step with <c>singleThread</c>).</summary>
        [JsonPropertyName("supportsSingleThreadExecutionRequests")]
        public bool SupportsSingleThreadExecutionRequests { get; set; }

        /// <summary>Adapter supports data-breakpoint introspection (<c>dataBreakpointInfo</c>).</summary>
        [JsonPropertyName("supportsDataBreakpointInfoRequest")]
        public bool SupportsDataBreakpointInfoRequest { get; set; }

        /// <summary>Adapter supports the <c>memory</c> event.</summary>
        [JsonPropertyName("supportsMemoryEvent")]
        public bool SupportsMemoryEvent { get; set; }

        /// <summary>Adapter supports the <c>loadedSource</c> event.</summary>
        [JsonPropertyName("supportsLoadedSourceEvent")]
        public bool SupportsLoadedSourceEvent { get; set; }

        /// <summary>Adapter supports the <c>instructionBytes</c> field in <c>DisassembledInstruction</c>.</summary>
        [JsonPropertyName("supportsDisassembleInstructionBytes")]
        public bool SupportsDisassembleInstructionBytes { get; set; }

        /// <summary>Adapter supports ANSI colour escapes in <c>output</c> events.</summary>
        [JsonPropertyName("supportsANSIStyling")]
        public bool SupportsANSIStyling { get; set; }

        /// <summary>Adapter supports per-frame <c>locals</c> view details (DAP 1.63).</summary>
        [JsonPropertyName("supportsLocalsView")]
        public bool SupportsLocalsView { get; set; }

        /// <summary>
        /// RetroCore-custom: an instruction break point takes an address space, as text (<c>phys:</c>) or in its
        /// field <c>addressSpace</c>.
        /// </summary>
        [JsonPropertyName("supportsBreakpointAddressSpace")]
        public bool SupportsBreakpointAddressSpace { get; set; }

        /// <summary>
        /// RetroCore-custom: a break point can name the processor it is for.
        /// </summary>
        [JsonPropertyName("supportsBreakpointProcessor")]
        public bool SupportsBreakpointProcessor { get; set; }

        /// <summary>
        /// RetroCore-custom: a break point can name the program it stops in.
        /// </summary>
        [JsonPropertyName("supportsBreakpointProgram")]
        public bool SupportsBreakpointProgram { get; set; }

        /// <summary>
        /// RetroCore-custom: the request <c>listProcessors</c> is answered.
        /// </summary>
        [JsonPropertyName("supportsListProcessorsRequest")]
        public bool SupportsListProcessorsRequest { get; set; }
    }

    /// <summary>
    /// Placeholder for <c>ColumnDescriptor</c> referenced by
    /// <see cref="Capabilities.AdditionalModuleColumns"/>. Full shape ported
    /// once modules support lands.
    /// </summary>
    public class ColumnDescriptor
    {
        /// <summary>Name of the attribute this column exposes.</summary>
        [JsonPropertyName("attributeName")]
        public string AttributeName { get; set; } = "";

        /// <summary>Human-readable header for the column.</summary>
        [JsonPropertyName("label")]
        public string Label { get; set; } = "";

        /// <summary>Optional printf-style format string.</summary>
        [JsonPropertyName("format")]
        public string? Format { get; set; }

        /// <summary>Type of the column (<c>"string"</c>, <c>"number"</c>, <c>"boolean"</c>, <c>"unixTimestampUTC"</c>).</summary>
        [JsonPropertyName("type")]
        public string? Type { get; set; }

        /// <summary>Preferred width in characters.</summary>
        [JsonPropertyName("width")]
        public int? Width { get; set; }
    }

    /// <summary>
    /// Exception breakpoint filter advertised in <see cref="Capabilities.ExceptionBreakpointFilters"/>.
    /// Clients show one UI toggle per filter.
    /// </summary>
    public class ExceptionBreakpointFilter
    {
        /// <summary>Stable filter id used by <c>setExceptionBreakpoints</c>.</summary>
        [JsonPropertyName("filter")]
        public string Filter { get; set; } = "";

        /// <summary>Human-readable name shown in the UI.</summary>
        [JsonPropertyName("label")]
        public string Label { get; set; } = "";

        /// <summary>Optional tooltip description.</summary>
        [JsonPropertyName("description")]
        public string? Description { get; set; }

        /// <summary>Whether this filter is on by default.</summary>
        [JsonPropertyName("default")]
        public bool Default { get; set; }

        /// <summary>Whether the adapter supports a condition expression on this filter.</summary>
        [JsonPropertyName("supportsCondition")]
        public bool SupportsCondition { get; set; }

        /// <summary>Description of the condition syntax (shown as tooltip in the UI).</summary>
        [JsonPropertyName("conditionDescription")]
        public string? ConditionDescription { get; set; }
    }
}
