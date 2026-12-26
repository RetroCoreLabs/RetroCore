//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Devices.S370.Ctc
{
    /// <summary>
    /// The commands of the System/370 channel-to-channel adapter (GA22-6983-0 Figure 1, "Valid
    /// Adapter Commands", page 6, read from the page image). Bit 0 is the high bit of the command
    /// byte; "M" bits are modifiers the other side can read with sense command byte.
    /// </summary>
    public enum CtcCommandKind
    {
        /// <summary>Write, 0MMMMM01 (in compatibility mode also 1xxxxx01).</summary>
        Write,

        /// <summary>Write end-of-file, 1-----01, extended mode only.</summary>
        WriteEndOfFile,

        /// <summary>Read, MMMMMM10.</summary>
        Read,

        /// <summary>Read backward, MMMM1100.</summary>
        ReadBackward,

        /// <summary>No-operation, -0---011.</summary>
        NoOperation,

        /// <summary>Modified no-operation, disable compatibility (sets this side's inhibit latch), 11---011.</summary>
        DisableCompatibility,

        /// <summary>Modified no-operation, enable compatibility (resets this side's inhibit latch), 01---011.</summary>
        EnableCompatibility,

        /// <summary>Control, MMMMM111.</summary>
        Control,

        /// <summary>Sense adapter state, ---00100, extended mode only.</summary>
        SenseAdapterState,

        /// <summary>Sense command byte, ---10100 (in compatibility mode also ---00100).</summary>
        SenseCommandByte,
    }

    /// <summary>The command decode of GA22-6983-0 Figure 1 and its notes 2 and 3.</summary>
    public static class CtcCommand
    {
        /// <summary>
        /// Decode a command byte.
        /// </summary>
        /// <param name="command">The CCW command code.</param>
        /// <param name="extended">True in extended mode (either inhibit compatibility latch set).</param>
        /// <returns>The command.</returns>
        /// <exception cref="ArgumentException">
        /// The code ends in 0000 (test I/O, never in a CCW: Figure 1 note 1) or 1000 (transfer in
        /// channel, which the channel itself carries out); neither reaches a device.
        /// </exception>
        public static CtcCommandKind Decode(byte command, bool extended)
        {
            switch (command & 0x03)
            {
                case 0x01:
                    // Note 2: "In compatibility mode, this command decodes as a normal write command."
                    return extended && (command & 0x80) != 0 ? CtcCommandKind.WriteEndOfFile : CtcCommandKind.Write;

                case 0x02:
                    return CtcCommandKind.Read;

                case 0x03:
                    if ((command & 0x04) != 0)
                    {
                        return CtcCommandKind.Control;
                    }

                    // xxxxx011: bit 1 zero is no-operation; bit 1 one is a modified no-operation,
                    // bit 0 choosing disable (1) or enable (0) compatibility.
                    if ((command & 0x40) == 0)
                    {
                        return CtcCommandKind.NoOperation;
                    }

                    return (command & 0x80) != 0 ? CtcCommandKind.DisableCompatibility : CtcCommandKind.EnableCompatibility;
            }

            // Low two bits 00.
            switch (command & 0x0F)
            {
                case 0x04:
                    // ---10100 sense command byte; ---00100 sense adapter state, which note 3 makes
                    // a sense command byte in compatibility mode.
                    return (command & 0x10) != 0 || !extended ? CtcCommandKind.SenseCommandByte : CtcCommandKind.SenseAdapterState;

                case 0x0C:
                    return CtcCommandKind.ReadBackward;

                default:
                    throw new ArgumentException("Command X'" + command.ToString("X2") + "' ends in 0000 or 1000 and never reaches a channel-to-channel adapter.", nameof(command));
            }
        }
    }
}
