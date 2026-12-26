//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Debugger.Dap.Protocol.Constants
{
    /// <summary>
    /// Canonical DAP event names as they appear on the wire. See
    /// <see cref="DapCommands"/> for a parallel set of request-name constants.
    /// </summary>
    public static class DapEventNames
    {
        /// <summary>Adapter signals readiness after <c>initialize</c>.</summary>
        public const string Initialized = "initialized";

        /// <summary>Execution paused (breakpoint, exception, step, pause, entry).</summary>
        public const string Stopped = "stopped";

        /// <summary>Execution resumed.</summary>
        public const string Continued = "continued";

        /// <summary>Debuggee exited (carries exit code).</summary>
        public const string Exited = "exited";

        /// <summary>Debug session ended.</summary>
        public const string Terminated = "terminated";

        /// <summary>A thread was created or exited.</summary>
        public const string Thread = "thread";

        /// <summary>Free-text console/stdout/stderr output.</summary>
        public const string Output = "output";

        /// <summary>A breakpoint's state changed (verified, new location, removed).</summary>
        public const string Breakpoint = "breakpoint";

        /// <summary>A module was loaded, changed, or unloaded.</summary>
        public const string Module = "module";

        /// <summary>A source file was loaded, changed, or removed.</summary>
        public const string LoadedSource = "loadedSource";

        /// <summary>The debuggee process started.</summary>
        public const string Process = "process";

        /// <summary>Adapter capabilities were updated mid-session.</summary>
        public const string Capabilities = "capabilities";

        /// <summary>A long-running operation has started.</summary>
        public const string ProgressStart = "progressStart";

        /// <summary>Progress update on a long-running operation.</summary>
        public const string ProgressUpdate = "progressUpdate";

        /// <summary>A long-running operation has completed.</summary>
        public const string ProgressEnd = "progressEnd";

        /// <summary>Client-cached state was invalidated (threads, stacks, variables).</summary>
        public const string Invalidated = "invalidated";

        /// <summary>Memory region changed (supports memory-watch UI refresh).</summary>
        public const string Memory = "memory";
    }
}
