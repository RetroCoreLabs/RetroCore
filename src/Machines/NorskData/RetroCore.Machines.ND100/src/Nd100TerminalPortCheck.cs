//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Globalization;
using RetroCore.Abstractions.Machines;

namespace RetroCore.Machines.ND100
{
    /// <summary>Reads one line of the ND-100's terminal setting: <c>5:9005</c> is terminal 5 on TCP port 9005.</summary>
    public sealed class Nd100TerminalPortCheck : IMachineOptionValueCheck
    {
        /// <inheritdoc/>
        public bool Check(string value, out string error)
        {
            return TryParse(value, out _, out _, out error);
        }

        /// <summary>Reads one line of the setting.</summary>
        /// <param name="text">The line.</param>
        /// <param name="number">The terminal's number, 2 to 51.</param>
        /// <param name="port">The TCP port, 1 to 65535.</param>
        /// <param name="error">What is wrong with the line, or an empty text.</param>
        /// <returns>True when the line is right.</returns>
        public static bool TryParse(string text, out byte number, out int port, out string error)
        {
            number = 0;
            port = 0;
            string line = (text ?? string.Empty).Trim();
            int colon = line.IndexOf(':');
            if (colon < 0
                || !byte.TryParse(line.AsSpan(0, colon).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number)
                || !int.TryParse(line.AsSpan(colon + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port)
                || number < 2 || number > ND100Machine.LastTerminalNumber || port < 1 || port > 65535)
            {
                error = "'" + line + "' is not a terminal and its port; write the terminal's number (2 to 51), a colon and a TCP port, for example 5:9005.";
                return false;
            }

            error = string.Empty;
            return true;
        }
    }
}
