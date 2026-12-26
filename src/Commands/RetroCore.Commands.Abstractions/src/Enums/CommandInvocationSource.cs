//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Abstractions
{
    /// <summary>
    /// Identifies what triggered a command invocation. Handlers and
    /// middleware decorators can inspect this to shape output verbosity,
    /// confirmation prompting, or telemetry tagging.
    /// </summary>
    public enum CommandInvocationSource
    {
        /// <summary>Typed at an interactive REPL prompt.</summary>
        Text,

        /// <summary>Dispatched from a script interpreter (a <c>.ini</c> / <c>.rcs</c> file).</summary>
        Script,

        /// <summary>Triggered by a UI action (menu click, palette selection, button).</summary>
        Ui,

        /// <summary>Invoked programmatically from another component (e.g. an automation harness).</summary>
        Programmatic,
    }
}
