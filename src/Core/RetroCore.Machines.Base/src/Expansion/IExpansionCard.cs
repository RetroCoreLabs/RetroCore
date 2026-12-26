//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>
    /// Contract for any active expansion card / cartridge that installs chips,
    /// overlays, or storage slots into a live machine after construction.
    ///
    /// <para><b>Passive carts vs. active carts</b></para>
    /// <list type="bullet">
    ///   <item><description><b>Passive ROM cart</b> — just a ROM blob mapped into the
    ///     machine's address space. Use <see cref="RomCartridge"/> (or drop the bytes
    ///     directly onto the bus via <c>InstallOverlay</c>) — no custom implementation
    ///     needed.</description></item>
    ///   <item><description><b>Active cart / expansion card</b> — brings its own chip
    ///     bundle (WD1793 FDC, REU, Action Replay freezer) and/or registers new
    ///     storage slots (Apple II Disk II's <c>floppy.slot6</c>). Implement this
    ///     interface to get uniform Install / Uninstall semantics.</description></item>
    /// </list>
    ///
    /// <para><b>v1 ships Install-only.</b> <see cref="Uninstall"/> is a no-op for cards
    /// that declare themselves non-hot-swappable (<c>SupportsHotSwap = false</c> on
    /// the host machine's <c>[CartridgeSupport]</c> attribute). Proper uninstall
    /// support lands when the first hot-swap-capable machine (likely C64 Action
    /// Replay freezer) needs it — at that point the contract will gain an explicit
    /// "teardown everything I installed" guarantee and <c>SystemBus</c> will grow
    /// symmetric detach verbs.</para>
    ///
    /// <para><b>Lifecycle</b></para>
    /// <list type="number">
    ///   <item><description>The machine's cartridge slot's <c>mountHandler</c>
    ///     sniffs the inserted image, constructs a matching
    ///     <see cref="IExpansionCard"/> subtype (<see cref="RomCartridge"/>,
    ///     <c>DragonDosCartridge</c>, etc.), and calls
    ///     <see cref="Install"/>.</description></item>
    ///   <item><description>The card calls host-provided verbs to wire itself
    ///     up: <c>host.Bus.InstallOverlay</c>, <c>host.Bus.AttachMemoryDevice</c>,
    ///     <c>host.Storage.RegisterSlot</c>, and the interrupt raisers on the
    ///     host.</description></item>
    ///   <item><description>When the user unmounts the cart (or the machine is
    ///     disposed), the slot's <c>unmountHandler</c> calls
    ///     <see cref="Uninstall"/> — a no-op on non-hot-swap machines, a symmetric
    ///     teardown on hot-swap machines.</description></item>
    /// </list>
    /// </summary>
    public interface IExpansionCard
    {
        /// <summary>Diagnostic identifier — shown in UI and logs (<c>"Dragon DOS 1.0"</c>, <c>"Disk II (Slot 6)"</c>, <c>"Action Replay VI"</c>).</summary>
        string Name { get; }

        /// <summary>
        /// Wire the card into the live machine by reaching into <paramref name="host"/>
        /// to attach chips, install memory overlays, register storage slots, and hook
        /// the machine's interrupt lines. Called exactly once by the cart slot's
        /// mountHandler after the card is constructed.
        /// </summary>
        /// <param name="host">Machine-provided surface exposing bus, storage, and interrupt raisers.</param>
        void Install(IExpansionHost host);

        /// <summary>
        /// Best-effort teardown of everything <see cref="Install"/> installed.
        /// Default implementation for non-hot-swap machines: no-op. Cards
        /// supporting hot-swap must implement symmetric detach here.
        /// </summary>
        void Uninstall();
    }
}
