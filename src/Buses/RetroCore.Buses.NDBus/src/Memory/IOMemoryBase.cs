//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.SystemBus.Memory;

namespace RetroCore.Buses.NDBus.Memory
{
    /// <summary>
    /// Base class for the two memory-mapped register blocks on the Ethernet II card that are not
    /// chips of this repository: the LANCE chip model that came with the card, and the card's own
    /// register block.
    /// </summary>
    /// <remarks>
    /// Written new for the move. The old base class of the same name (763 lines) was a memory
    /// device, an I/O device, a scheduled device and a debug view in one. Only the members these
    /// two classes use are here: the address window (from this repository's memory base class),
    /// the clock call the card gives them, the two DMA events the card hooks, and the read
    /// without side effects, which is this repository's <see cref="IMemoryDevice.PeekByte"/>.
    /// Not taken, because nothing calls them: the methods that raised the DMA events, the
    /// file attach methods, the interrupt acknowledge, and the debug view built from attributes.
    /// </remarks>
    public abstract class IOMemoryBase : MemoryBase, IMemoryDevice
    {

        #region DMA Delegates, Events and helper functions
        public enum DMA_SIZE
        {
            /// <summary>
            /// 8 bit DMA transfer
            /// </summary>
            BYTE,

            /// <summary>
            /// 16 bit DMA transfer
            /// </summary>
            WORD,

            /// <summary>
            /// 32 bit DMA transfer
            /// </summary>
            LONG
        }

        /// <summary>
        /// Read Word from Machine memory (used for DMA transfer)
        /// Return false if error
        /// </summary>
        /// <param name="address"></param>
        /// <param name="data">Return -1 if error</param>
        /// <param name="size">Width of the transfer.</param>
        public delegate bool ReadDMADelegate(uint address, out uint data, DMA_SIZE size);

        /// <summary>
        /// Write Word to Machine memory (used for DMA transfer)
        ///
        /// Return false on error
        /// </summary>
        /// <param name="address"></param>
        /// <param name="data">Can be word or byte depending on architecture</param>
        /// <param name="size">Width of the transfer.</param>
        public delegate bool WriteDMADelegate(uint address, uint data, DMA_SIZE size);

        // Hooked by the Ethernet II card. Nothing raises them: the LANCE model does its DMA
        // through its own DmaIn / DmaOut callbacks (the card's comment calls these two events
        // "a separate/legacy path").
#pragma warning disable CS0067 // the event is never used
        public event ReadDMADelegate? OnReadDMA;
        public event WriteDMADelegate? OnWriteDMA;
#pragma warning restore CS0067

        #endregion DMA Delegates, Events and helper functions

        protected IOMemoryBase(uint start_address, uint length, string name) : base(start_address, length, name)
        {
        }

        public abstract void Clock(InterruptInfo ii);

        /// <summary>
        /// Safe read that doesn't affect chip state or trigger side effects
        /// Override this method in derived classes for chip-specific debug behavior
        /// </summary>
        /// <param name="address">Register offset</param>
        /// <returns>Current register value without side effects</returns>
        public virtual byte ReadDebug(uint address)
        {
            return Read(address);
        }

        /// <inheritdoc/>
        byte IMemoryDevice.PeekByte(uint address) => ReadDebug(address);
    }
}
