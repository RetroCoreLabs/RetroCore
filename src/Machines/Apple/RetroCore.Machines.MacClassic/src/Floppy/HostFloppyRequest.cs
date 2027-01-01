//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.MacClassic
{
    /// <summary>
    /// What the small disk driver in the ROM asks the host for: the first long word of the call record. See
    /// <see cref="HostFloppyDriver"/>.
    /// </summary>
    internal enum HostFloppyRequest : uint
    {
        /// <summary>
        /// Describe the drive on a connector. The answer is its drive number, or 0 when there is no drive.
        /// </summary>
        Open = 1,

        /// <summary>
        /// A Read or Write call. The answer is its result code.
        /// </summary>
        Transfer = 2,

        /// <summary>
        /// A Control call. The answer is its result code.
        /// </summary>
        Control = 3,

        /// <summary>
        /// A Status call. The answer is its result code.
        /// </summary>
        Status = 4,

        /// <summary>
        /// Name a drive that got a disk. The answer is its drive number, or 0 when there is none.
        /// </summary>
        Poll = 5,
    }

    /// <summary>
    /// The call record: D0, D1, A0 and A1, in the order in which MOVEM.L puts them on the stack.
    /// </summary>
    internal static class HostFloppyCallRecord
    {
        /// <summary>
        /// D0: the request (<see cref="HostFloppyRequest"/>); the host puts the answer here.
        /// </summary>
        public const uint Request = 0;

        /// <summary>
        /// D1: the connector, 0 internal and 1 external. For <see cref="HostFloppyRequest.Open"/> only.
        /// </summary>
        public const uint Connector = 4;

        /// <summary>
        /// A0: the parameter block, or the cleared drive status record for <see cref="HostFloppyRequest.Open"/>.
        /// </summary>
        public const uint Block = 8;

        /// <summary>
        /// A1: the device control entry.
        /// </summary>
        public const uint DeviceControlEntry = 12;

        /// <summary>
        /// Length in bytes.
        /// </summary>
        public const int Length = 16;
    }
}
