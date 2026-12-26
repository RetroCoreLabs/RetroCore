//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text.Json.Serialization;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Serialization;

namespace RetroCore.Debugger.Dap.Protocol.Responses
{
    /// <summary>Body returned by <c>exceptionInfo</c>.</summary>
    [DapWireType("Response")]
    public class ExceptionInfoResponseBody
    {
        /// <summary>Exception class/id (e.g., <c>"DivisionByZero"</c>).</summary>
        [JsonPropertyName("exceptionId")]
        public string ExceptionId { get; set; } = "";

        /// <summary>Human-readable description.</summary>
        [JsonPropertyName("description")]
        public string? Description { get; set; }

        /// <summary>Break mode the exception was caught under.</summary>
        [JsonPropertyName("breakMode")]
        public ExceptionBreakMode BreakMode { get; set; }

        /// <summary>Optional structured exception details (message, code, stack, fullTypeName).</summary>
        [JsonPropertyName("details")]
        public ExceptionDetails? Details { get; set; }
    }

    /// <summary>
    /// Structured exception detail returned inside
    /// <see cref="ExceptionInfoResponseBody.Details"/>.
    /// </summary>
    public class ExceptionDetails
    {
        /// <summary>Short exception message.</summary>
        [JsonPropertyName("message")]
        public string? Message { get; set; }

        /// <summary>Type name (e.g., <c>"DivideByZero"</c>).</summary>
        [JsonPropertyName("typeName")]
        public string? TypeName { get; set; }

        /// <summary>Fully-qualified type name.</summary>
        [JsonPropertyName("fullTypeName")]
        public string? FullTypeName { get; set; }

        /// <summary>Adapter-specific extra identifier.</summary>
        [JsonPropertyName("evaluateName")]
        public string? EvaluateName { get; set; }

        /// <summary>Captured stack trace (formatted).</summary>
        [JsonPropertyName("stackTrace")]
        public string? StackTrace { get; set; }

        /// <summary>Inner exceptions, if any.</summary>
        [JsonPropertyName("innerException")]
        public System.Collections.Generic.List<ExceptionDetails>? InnerException { get; set; }
    }
}
