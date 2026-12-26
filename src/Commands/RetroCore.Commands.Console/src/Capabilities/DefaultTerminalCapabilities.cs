//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Console.Capabilities
{
    /// <summary>
    /// Default <see cref="ITerminalCapabilities"/> that consults the
    /// <see cref="System.Console"/> static APIs. Works on Windows, Linux, and
    /// macOS — no OS-specific probes beyond those.
    /// </summary>
    public sealed class DefaultTerminalCapabilities : ITerminalCapabilities
    {
        /// <summary>Shared stateless instance.</summary>
        public static readonly DefaultTerminalCapabilities Instance = new DefaultTerminalCapabilities();

        /// <inheritdoc/>
        public bool IsOutputRedirected => System.Console.IsOutputRedirected;

        /// <inheritdoc/>
        public bool IsInputRedirected => System.Console.IsInputRedirected;

        /// <inheritdoc/>
        public bool IsInteractive => !System.Console.IsInputRedirected && !System.Console.IsOutputRedirected;

        /// <inheritdoc/>
        public int Width
        {
            get
            {
                try { return System.Console.BufferWidth; }
                catch (System.IO.IOException) { return 80; }
            }
        }
    }
}
