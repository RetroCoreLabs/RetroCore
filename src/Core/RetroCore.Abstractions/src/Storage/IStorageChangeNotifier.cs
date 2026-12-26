//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Storage
{
    /// <summary>
    /// Named delegate raised when a machine's storage surface changes — a slot
    /// is registered or removed, or media is mounted or unmounted.
    /// </summary>
    /// <remarks>
    /// House style: a purpose-built named delegate, never <c>EventArgs</c> or
    /// <c>event Action</c>. It carries no payload on purpose — a change is a
    /// signal to <b>re-query</b> the machine (<c>GetStorageSlots</c> /
    /// <c>GetMountInfo</c>), which is always authoritative. Passing a diff would
    /// invite subscribers to trust a stale snapshot.
    /// </remarks>
    public delegate void StorageChangedHandler();

    /// <summary>
    /// Optional capability a machine implements so hosts (the Avalonia
    /// <c>StorageWindow</c>, the CLI, an interactive overlay) can refresh
    /// automatically when the storage surface changes, instead of only
    /// re-querying on an explicit user action.
    /// </summary>
    /// <remarks>
    /// Before this interface the storage model was purely pull-based: a host
    /// only learned about a mount / unmount / dynamic-slot change when it
    /// happened to re-query. Dynamic IEC device attach (a drive appearing on
    /// the Commodore serial bus at runtime) needs a push so any open view
    /// updates. <c>MachineBase</c> implements this and forwards the event its
    /// <c>StorageSlotRegistry</c> raises, so every machine gets it for free.
    /// </remarks>
    public interface IStorageChangeNotifier
    {
        /// <summary>
        /// Raised after the storage surface changes. Handlers should re-query
        /// the machine rather than trust any cached snapshot.
        /// </summary>
        event StorageChangedHandler StorageChanged;
    }
}
