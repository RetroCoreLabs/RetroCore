//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>
    /// Default <see cref="IExpansionHost"/> implementation — a thin value
    /// holder wiring a card to the machine's bus, storage registry, and
    /// optional interrupt raisers. Machines construct one in their
    /// constructor and pass it to each expansion card's <see cref="IExpansionCard.Install"/>
    /// call.
    /// </summary>
    public sealed class DefaultExpansionHost : IExpansionHost, IExpansionPort
    {
        /// <inheritdoc/>
        public ISystemBus Bus { get; }

        /// <inheritdoc/>
        public StorageSlotRegistry Storage { get; }

        /// <inheritdoc/>
        public ExpansionInterruptRaiser? RaiseIRQ { get; }

        /// <inheritdoc/>
        public ExpansionInterruptRaiser? RaiseFIRQ { get; }

        /// <inheritdoc/>
        public ExpansionInterruptRaiser? RaiseNMI { get; }

        /// <inheritdoc/>
        public MachineStorageManager? StorageManager { get; }

        // The /HALT (bus-request) sink — only Commodore-style ports route it; null
        // on Dragon and other machines that don't expose HALT to the cart slot.
        private readonly ExpansionInterruptRaiser? _raiseHalt;

        private readonly ExpansionAddController? _addController;

        /// <summary>
        /// This host doubles as its own <see cref="IExpansionPort"/> — the port
        /// methods simply fan out to the same interrupt-raiser sinks the machine
        /// supplied, so cards get the generic connector surface for free.
        /// </summary>
        public IExpansionPort Port => this;

        /// <summary>Construct an expansion host with the given bus + storage registry, wiring only the interrupt lines the machine actually routes to its expansion slot(s).</summary>
        /// <param name="bus">The machine's system bus — required.</param>
        /// <param name="storage">The machine's storage slot registry — required.</param>
        /// <param name="raiseIRQ">Routes card IRQ assertions to the CPU. Null when IRQ isn't exposed to expansion.</param>
        /// <param name="raiseFIRQ">Routes card FIRQ assertions to the CPU (MC6809 only, typically). Null otherwise.</param>
        /// <param name="raiseNMI">Routes card NMI assertions to the CPU. Null when NMI isn't exposed to expansion.</param>
        /// <param name="storageManager">The machine's block-device backing store, for cards that bring block-device controllers (DOS-cart FDC). Null for passive ROM carts.</param>
        /// <param name="addController">Delegate (typically <c>MachineBase.AddController</c>) the card uses to register block-device controllers. Null when controller registration isn't offered.</param>
        /// <param name="raiseHalt">Routes card /HALT (bus-request / DMA·BA) assertions. Null when HALT isn't exposed to expansion (Dragon, etc.).</param>
        public DefaultExpansionHost(
            ISystemBus bus,
            StorageSlotRegistry storage,
            ExpansionInterruptRaiser? raiseIRQ = null,
            ExpansionInterruptRaiser? raiseFIRQ = null,
            ExpansionInterruptRaiser? raiseNMI = null,
            MachineStorageManager? storageManager = null,
            ExpansionAddController? addController = null,
            ExpansionInterruptRaiser? raiseHalt = null)
        {
            Bus = bus ?? throw new ArgumentNullException(nameof(bus));
            Storage = storage ?? throw new ArgumentNullException(nameof(storage));
            RaiseIRQ = raiseIRQ;
            RaiseFIRQ = raiseFIRQ;
            RaiseNMI = raiseNMI;
            StorageManager = storageManager;
            _addController = addController;
            _raiseHalt = raiseHalt;
        }

        /// <inheritdoc/>
        public bool AddController(string controllerId, object controller)
            => _addController != null && _addController(controllerId, controller);

        // ── IExpansionPort ──────────────────────────────────────────────────
        // Each line fans out to the machine-supplied sink (null = the machine
        // doesn't route that line to its cart slot, so the call is a no-op).

        /// <inheritdoc/>
        public void SetIrq(bool asserted) => RaiseIRQ?.Invoke(asserted);

        /// <inheritdoc/>
        public void SetFirq(bool asserted) => RaiseFIRQ?.Invoke(asserted);

        /// <inheritdoc/>
        public void SetNmi(bool asserted) => RaiseNMI?.Invoke(asserted);

        /// <inheritdoc/>
        public void SetHalt(bool asserted) => _raiseHalt?.Invoke(asserted);

        /// <inheritdoc/>
        public void ReleaseAll()
        {
            // Deassert every line on cartridge removal so nothing the card left
            // asserted (a latched NMI, a held FIRQ edge) outlives it.
            RaiseIRQ?.Invoke(false);
            RaiseFIRQ?.Invoke(false);
            RaiseNMI?.Invoke(false);
            _raiseHalt?.Invoke(false);
        }
    }
}
