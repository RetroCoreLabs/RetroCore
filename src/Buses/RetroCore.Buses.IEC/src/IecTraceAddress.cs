//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.IEC
{
    /// <summary>
    /// What the Address of an IEC trace record means. Line changes have the line's bit number (0 to 7)
    /// and the shortcut notes the device number; everything else has one of these.
    /// </summary>
    internal static class IecTraceAddress
    {
        /// <summary>A byte on the lines: this plus its <see cref="IecByteDirection"/>.</summary>
        public const uint Byte = 8;

        /// <summary>A command byte under ATN.</summary>
        public const uint CommandByte = Byte + (uint)IecByteDirection.Command;

        /// <summary>A data byte on the lines, to a device.</summary>
        public const uint ByteToDevice = Byte + (uint)IecByteDirection.ControllerToDevice;

        /// <summary>A data byte on the lines, from a device.</summary>
        public const uint ByteFromDevice = Byte + (uint)IecByteDirection.DeviceToController;

        /// <summary>A fast serial byte handed over whole, to a device.</summary>
        public const uint FastByteToDevice = 12;

        /// <summary>A fast serial byte handed over whole, from a device.</summary>
        public const uint FastByteFromDevice = 13;

        /// <summary>Traffic that is not the standard byte protocol starts.</summary>
        public const uint OtherStart = 16;

        /// <summary>That traffic ends.</summary>
        public const uint OtherEnd = 17;

        /// <summary>Nobody answered a call.</summary>
        public const uint NoAnswer = 18;

        /// <summary>The RESET line was pulled.</summary>
        public const uint Reset = 19;

        /// <summary>A device that was told to talk sent no byte in the time a listener waits for one.</summary>
        public const uint NothingSent = 20;

        /// <summary>In a line record's Value: the device pulls the line; not set, it lets go.</summary>
        public const uint PullsFlag = 1 << 8;

        /// <summary>In a line record's Value: the line itself changed, not only who holds it.</summary>
        public const uint LineChangedFlag = 1 << 9;
    }
}
