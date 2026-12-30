//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The text of a <c>LogMasked</c> message. The compiler hands an interpolated string to it piece
    /// by piece, and it takes the pieces only when the mask of the message is switched on.
    /// </summary>
    /// <remarks>
    /// A disk logs several messages for each byte on the bus, and nearly always the masks are off.
    /// Putting those texts together only to drop them slowed down every machine that read a SCSI disk.
    /// </remarks>
    [InterpolatedStringHandler]
    public ref struct ScsiLogText
    {
        private DefaultInterpolatedStringHandler _text;

        /// <summary>
        /// Begins the text of a message from a device. The compiler calls this.
        /// </summary>
        /// <param name="literalLength">
        /// The number of characters outside the values.
        /// </param>
        /// <param name="valueCount">
        /// The number of values.
        /// </param>
        /// <param name="device">
        /// The device the message is from.
        /// </param>
        /// <param name="mask">
        /// The category of the message.
        /// </param>
        /// <param name="wanted">
        /// False when the message is not logged: the compiler then works out none of the values.
        /// </param>
        public ScsiLogText(int literalLength, int valueCount, SCSIDevice device, SCSIDevice.LogMask mask, out bool wanted)
        {
            wanted = device.Logs(mask);
            _text = wanted ? new DefaultInterpolatedStringHandler(literalLength, valueCount) : default;
        }

        /// <summary>
        /// Begins the text of a message from a bus. The compiler calls this.
        /// </summary>
        /// <param name="literalLength">
        /// The number of characters outside the values.
        /// </param>
        /// <param name="valueCount">
        /// The number of values.
        /// </param>
        /// <param name="bus">
        /// The bus the message is from.
        /// </param>
        /// <param name="mask">
        /// The category of the message.
        /// </param>
        /// <param name="wanted">
        /// False when the message is not logged: the compiler then works out none of the values.
        /// </param>
        public ScsiLogText(int literalLength, int valueCount, SCSIBus bus, SCSIDevice.LogMask mask, out bool wanted)
        {
            wanted = bus.Logs(mask);
            _text = wanted ? new DefaultInterpolatedStringHandler(literalLength, valueCount) : default;
        }

        /// <summary>
        /// Adds the characters between two values.
        /// </summary>
        /// <param name="value">
        /// The characters.
        /// </param>
        public void AppendLiteral(string value) => _text.AppendLiteral(value);

        /// <summary>
        /// Adds a value.
        /// </summary>
        /// <typeparam name="T">
        /// The type of the value.
        /// </typeparam>
        /// <param name="value">
        /// The value.
        /// </param>
        public void AppendFormatted<T>(T value) => _text.AppendFormatted(value);

        /// <summary>
        /// Adds a value in a format, as <c>{value:X2}</c> asks for.
        /// </summary>
        /// <typeparam name="T">
        /// The type of the value.
        /// </typeparam>
        /// <param name="value">
        /// The value.
        /// </param>
        /// <param name="format">
        /// The format.
        /// </param>
        public void AppendFormatted<T>(T value, string? format) => _text.AppendFormatted(value, format);

        /// <summary>
        /// Gives the finished text.
        /// </summary>
        /// <returns>
        /// The text.
        /// </returns>
        internal string Take() => _text.ToStringAndClear();
    }
}
