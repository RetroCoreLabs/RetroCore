//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Machines.Base.Storage;

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>Named delegate for asserting / releasing an interrupt line from an expansion card.</summary>
    /// <param name="asserted"><c>true</c> to pull the line low (assert the IRQ on real hardware), <c>false</c> to release.</param>
    public delegate void ExpansionInterruptRaiser(bool asserted);

    /// <summary>Named delegate a card uses to register a block-device controller with the machine (mirrors <c>MachineBase.AddController</c>).</summary>
    /// <param name="controllerId">Stable controller id (e.g. <c>"floppy0"</c>).</param>
    /// <param name="controller">The controller chip / object.</param>
    /// <returns><c>true</c> when registered; <c>false</c> when the id already exists.</returns>
    public delegate bool ExpansionAddController(string controllerId, object controller);

    /// <summary>
    /// Machine-provided surface an <see cref="IExpansionCard"/> uses to wire
    /// itself into the live emulator during <see cref="IExpansionCard.Install"/>.
    ///
    /// <para><b>Shape and lifetime:</b> the host is a thin pointer to the
    /// machine's bus, storage registry, and interrupt routers. It is constructed
    /// by the machine (typically via <see cref="DefaultExpansionHost"/>) and
    /// handed to the card; the card holds onto it only until Install returns.
    /// Teardown (if the card supports it) uses the same host to reverse the
    /// installation.</para>
    ///
    /// <para><b>Interrupt raisers are optional.</b> The machine sets only the
    /// lines it actually routes to expansion slots:</para>
    /// <list type="bullet">
    ///   <item><description><b>Dragon 32/64</b> wires <see cref="RaiseFIRQ"/>
    ///     (cartridge CB1 → PIA1 → FIRQ) and <see cref="RaiseNMI"/>; leaves
    ///     <see cref="RaiseIRQ"/> null because PIA0 owns the IRQ line.</description></item>
    ///   <item><description><b>Apple II</b> wires all three — each slot can drive
    ///     IRQ, NMI, and DMA.</description></item>
    ///   <item><description><b>ZX Spectrum edge connector</b> only wires
    ///     <see cref="RaiseNMI"/> (/NMI pin 21).</description></item>
    /// </list>
    /// Cards that try to raise a line the host doesn't support should degrade
    /// gracefully — the null-conditional invocation on the delegate makes that
    /// a no-op.
    /// </summary>
    public interface IExpansionHost
    {
        /// <summary>The machine's system bus — cards install ROM overlays, memory devices, and I/O handlers through this.</summary>
        ISystemBus Bus { get; }

        /// <summary>The machine's storage slot registry — cards add new slots here (Apple II Disk II adds <c>floppy.slot6</c>; Dragon DOS adds <c>dragondos-floppy</c>).</summary>
        StorageSlotRegistry Storage { get; }

        /// <summary>
        /// The machine's block-device backing store. A card mounts media for its
        /// controllers here (<c>StorageManager.MountFromData</c> / <c>Mount</c>) and
        /// the controller chips pull sectors by <c>(controllerId, unit)</c>. Null
        /// when the host wasn't constructed with one (passive ROM-only carts don't
        /// need it).
        /// </summary>
        MachineStorageManager? StorageManager { get; }

        /// <summary>
        /// Register a block-device controller the card brings (e.g. a DOS-cart FDC),
        /// mirroring <c>MachineBase.AddController</c> — wires the controller's
        /// StorageManager callbacks. Returns <c>false</c> when the host doesn't
        /// support controller registration or the id already exists.
        /// </summary>
        /// <param name="controllerId">Stable controller id (e.g. <c>"floppy0"</c>).</param>
        /// <param name="controller">The controller chip / object.</param>
        bool AddController(string controllerId, object controller);

        /// <summary>
        /// The machine's cartridge edge-connector model — the single, generic surface
        /// a card uses to drive interrupt / control lines (see <see cref="IExpansionPort"/>).
        /// The card calls <c>Port.SetFirq(…)</c> / <c>SetNmi(…)</c> on a line transition
        /// and <c>Port.ReleaseAll()</c> on removal; the machine decides what each line does.
        ///
        /// <para>This is the preferred mechanism over the individual
        /// <see cref="RaiseIRQ"/> / <see cref="RaiseFIRQ"/> / <see cref="RaiseNMI"/>
        /// delegates below: it is uniform across Dragon / Commodore / any cartridge
        /// machine, and it guarantees a clean line-release on cartridge removal.</para>
        /// </summary>
        IExpansionPort Port { get; }

        /// <summary>Pull the CPU's IRQ line — null when the machine doesn't route IRQ to expansion slots.</summary>
        ExpansionInterruptRaiser? RaiseIRQ { get; }

        /// <summary>Pull the CPU's fast IRQ line (MC6809 FIRQ, 68000 level-6, etc.) — null when the machine doesn't route it to expansion slots.</summary>
        ExpansionInterruptRaiser? RaiseFIRQ { get; }

        /// <summary>Pull the CPU's non-maskable interrupt line — null when the machine doesn't route NMI to expansion slots.</summary>
        ExpansionInterruptRaiser? RaiseNMI { get; }
    }
}
