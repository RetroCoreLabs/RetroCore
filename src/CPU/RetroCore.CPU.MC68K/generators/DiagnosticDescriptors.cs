// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs

using Microsoft.CodeAnalysis;

namespace RetroCore.CPU.MC68K.Generators
{
    /// <summary>
    /// Diagnostic descriptors for the MC68K source generator.
    /// </summary>
    internal static class DiagnosticDescriptors
    {
        private const string Category = "MC68KGenerator";

        /// <summary>
        /// MC68K001: Method with [Opcode] must be static.
        /// </summary>
        public static readonly DiagnosticDescriptor MethodMustBeStatic = new DiagnosticDescriptor(
            id: "MC68K001",
            title: "Opcode handler must be static",
            messageFormat: "Method '{0}' has [Opcode] attribute but is not static",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// MC68K002: Method with [Opcode] must have signature void(ref CpuState, ushort).
        /// </summary>
        public static readonly DiagnosticDescriptor InvalidSignature = new DiagnosticDescriptor(
            id: "MC68K002",
            title: "Opcode handler has invalid signature",
            messageFormat: "Method '{0}' must have signature: void(ref CpuState cpu, ushort opcode)",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// MC68K003: Match value has bits set outside the mask.
        /// </summary>
        public static readonly DiagnosticDescriptor MatchOutsideMask = new DiagnosticDescriptor(
            id: "MC68K003",
            title: "Match bits outside mask",
            messageFormat: "Method '{0}': Match 0x{1:X4} has bits set outside Mask 0x{2:X4}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true);

        /// <summary>
        /// MC68K004: Two handlers have identical mask/match/cpu — ambiguous overlap.
        /// </summary>
        public static readonly DiagnosticDescriptor AmbiguousOverlap = new DiagnosticDescriptor(
            id: "MC68K004",
            title: "Ambiguous opcode overlap",
            messageFormat: "Methods '{0}' and '{1}' have identical Mask=0x{2:X4} Match=0x{3:X4} for CPU level {4}",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        /// <summary>
        /// MC68K005: Mask is zero — handler will match all opcodes.
        /// </summary>
        public static readonly DiagnosticDescriptor ZeroMask = new DiagnosticDescriptor(
            id: "MC68K005",
            title: "Zero mask matches all opcodes",
            messageFormat: "Method '{0}' has Mask=0x0000 — it will match all opcodes as the lowest-priority fallback",
            category: Category,
            defaultSeverity: DiagnosticSeverity.Info,
            isEnabledByDefault: true);
    }
}
