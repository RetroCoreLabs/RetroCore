//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines.Console
{
    /// <summary>
    /// Optional, additive surface on an <see cref="IMachineConsole"/> that announces every byte the
    /// port emits (machine to host), no matter who receives it. The mirror of
    /// <see cref="IConsoleInputActivity"/> for the other direction.
    /// </summary>
    /// <remarks>
    /// The delivery events on <see cref="IMachineConsole"/> are not usable for watching:
    /// <see cref="IMachineConsole.OnBytesOutput"/> takes precedence over
    /// <see cref="IMachineConsole.OnByteOutput"/>, so a watcher subscribing to the burst event would
    /// steal bursts from a transport that only subscribes to single bytes, and a watcher subscribing
    /// to single bytes would miss bursts whenever a burst subscriber exists. This event is raised in
    /// addition to delivery, on every emit path, and only observes. Feature-detect with
    /// <c>port is IConsoleOutputActivity</c>.
    /// </remarks>
    public interface IConsoleOutputActivity
    {
        /// <summary>
        /// Raised with every byte or burst the port emits toward the host, in emit order, whether or
        /// not anything is attached to receive it.
        /// </summary>
        event ConsoleBytesOutput? OnBytesEmitted;
    }
}
