//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
using System;

namespace RetroCore.Abstractions.Diagnostics
{
    /// <summary>Puts the numbers of a <see cref="BusTransferStore"/> into the words of one bus.</summary>
    public interface IBusTransferWords
    {
        /// <summary>
        /// Fills in what a transfer is, how it went, its result and its cause. The numbers, the steps and
        /// the bytes are in place already.
        /// </summary>
        /// <param name="head">The transfer as it is kept.</param>
        /// <param name="transfer">The transfer to fill in.</param>
        void TransferInWords(in BusTransferHead head, BusTransfer transfer);

        /// <summary>Says what one step is.</summary>
        /// <param name="head">The transfer it belongs to.</param>
        /// <param name="mark">The step as it is kept.</param>
        /// <param name="bytes">Its bytes; none when they are no longer kept.</param>
        /// <returns>The words.</returns>
        string StepInWords(in BusTransferHead head, in BusTransferMark mark, ReadOnlySpan<byte> bytes);
    }
}
