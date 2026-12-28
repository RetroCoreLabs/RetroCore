//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Machines
{
    /// <summary>
    /// A machine that has a disk of its own in a drive when it is switched on, such as a hard disk that is
    /// always connected.
    /// </summary>
    /// <remarks>
    /// The host's session calls it, not the machine's constructor, for two reasons. The disk's file has one
    /// writer: when a machine is started again the new one is made before the old one's files are
    /// closed, and would find its own disk in use. And a test that only makes a machine must not open the
    /// user's disk.
    /// </remarks>
    public interface IDefaultMediaMachine
    {
        /// <summary>
        /// Mounts the machine's own disks. Called once, after the files of the machine before it are closed
        /// and before the user's own settings and mounts, which may replace them.
        /// </summary>
        void MountDefaultMedia();
    }
}
