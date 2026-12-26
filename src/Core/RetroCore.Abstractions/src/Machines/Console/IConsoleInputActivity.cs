//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Optional, additive surface on an <see cref="IMachineConsole"/> that announces each byte the
    /// host delivers INTO the port (host → machine), mirroring the chip-side
    /// <see cref="IMachineConsole.OnByteOutput"/>. Lets the framework light a serial RX activity LED
    /// off real traffic without polling.
    /// </summary>
    /// <remarks>
    /// Kept as a <b>separate</b> interface (not a member of <see cref="IMachineConsole"/>) so it does
    /// not break the many existing console implementations / test doubles — only the ports that want
    /// to surface RX activity implement it. Consumers should feature-detect with
    /// <c>port is IConsoleInputActivity</c>.
    /// </remarks>
    public interface IConsoleInputActivity
    {
        /// <summary>
        /// Raised once per byte accepted by <see cref="IMachineConsole.TryWriteByte"/> /
        /// <see cref="IMachineConsole.TryWriteBytes"/> (host → machine). Not raised for bytes that are
        /// rejected by back-pressure (a full RX queue).
        /// </summary>
        event ConsoleByteInput? OnByteInput;
    }
}
