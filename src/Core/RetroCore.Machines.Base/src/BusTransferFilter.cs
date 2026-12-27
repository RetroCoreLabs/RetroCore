//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Diagnostics;

namespace RetroCore.Machines.Base
{
    /// <summary>Which transfers of a bus a list shows.</summary>
    public readonly struct BusTransferFilter
    {
        /// <summary>The number that means every device or every channel.</summary>
        public const int Every = -1;

        /// <summary>Builds a filter.</summary>
        /// <param name="device">Only this device; <see cref="Every"/> for all.</param>
        /// <param name="channel">Only this channel; <see cref="Every"/> for all.</param>
        /// <param name="errorsOnly">Only transfers that went wrong.</param>
        public BusTransferFilter(int device, int channel, bool errorsOnly)
        {
            Device = device;
            Channel = channel;
            ErrorsOnly = errorsOnly;
        }

        /// <summary>Gets a filter that shows everything.</summary>
        public static BusTransferFilter None => new BusTransferFilter(Every, Every, false);

        /// <summary>Gets the device shown; <see cref="Every"/> for all.</summary>
        public int Device { get; }

        /// <summary>Gets the channel shown; <see cref="Every"/> for all.</summary>
        public int Channel { get; }

        /// <summary>Gets whether only transfers that went wrong are shown.</summary>
        public bool ErrorsOnly { get; }

        /// <summary>Says whether a transfer is shown.</summary>
        /// <param name="transfer">The transfer.</param>
        /// <returns>True when it is.</returns>
        public bool Shows(BusTransfer transfer)
        {
            return Shows(transfer.Member, transfer.Channel, transfer.IsFailed);
        }

        /// <summary>Says whether a copy of a transfer is shown.</summary>
        /// <param name="transfer">The copy.</param>
        /// <returns>True when it is.</returns>
        public bool Shows(BusTransferRow transfer)
        {
            return Shows(transfer.Member, transfer.Channel, transfer.IsFailed);
        }

        private bool Shows(int device, int channel, bool failed)
        {
            return (Device == Every || device == Device)
                && (Channel == Every || channel == Channel)
                && (!ErrorsOnly || failed);
        }
    }
}
