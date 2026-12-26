//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>
    /// The machine's model of its physical cartridge / expansion edge-connector —
    /// the single place a machine decides what each connector interrupt/control
    /// line actually <i>does</i>.
    ///
    /// <para><b>Why this exists (the architecture).</b> A cartridge knows only
    /// "my /NMI pin just went low" — it does <i>not</i> know, and must not assume,
    /// what that pin is wired to. The same physical pin means different things on
    /// different machines, so the meaning belongs entirely on the machine side:</para>
    /// <list type="bullet">
    ///   <item><description><b>Dragon 32/64</b> — the cartridge /CART (FIRQ) pin is
    ///     wired to <c>PIA1 CB1</c>, NOT straight to the CPU: the PIA latches the
    ///     edge (so the BASIC ROM's autostart / DragonDOS poll of PIA1-CRB bit 7
    ///     works) and, when CB1 interrupts are enabled, generates the CPU FIRQ.
    ///     The /NMI pin goes directly to the CPU NMI line.</description></item>
    ///   <item><description><b>Commodore 64 / 128</b> — the expansion port exposes
    ///     /IRQ → CPU IRQ (wire-OR'd with VIC/CIA), /NMI → CPU NMI (shared with
    ///     RESTORE), and /DMA → BA/AEC (bus tristate). EXROM/GAME banking lines are
    ///     a separate memory-mapping concern, not modelled here.</description></item>
    ///   <item><description><b>VIC-20</b> — /IRQ → CPU IRQ, /NMI → CPU NMI
    ///     (RESTORE key shares the line).</description></item>
    /// </list>
    ///
    /// <para>This mirrors XRoar's cartridge signalling model, where the machine
    /// supplies <c>signal_firq</c> / <c>signal_nmi</c> / <c>signal_halt</c> hooks
    /// the cart calls — see <c>src/dragon.c:cart_firq()</c> routing the cart FIRQ
    /// to <c>mc6821_set_cx1(PIA1-&gt;b, level)</c>.</para>
    ///
    /// <para><b>Direction of control.</b> The card holds the port (handed to it via
    /// <see cref="IExpansionHost.Port"/> during <see cref="IExpansionCard.Install"/>)
    /// and calls <c>Set…</c> on a line transition. The machine's port implementation
    /// translates each call into its concrete routing. Lines a machine does not
    /// route are safe no-ops, so a card may drive any line without checking.</para>
    ///
    /// <para><b>Release on removal.</b> When a cartridge is removed the card MUST
    /// call <see cref="ReleaseAll"/> so any line it left asserted is deasserted —
    /// otherwise a latched /NMI or a held FIRQ edge would outlive the card and hang
    /// the CPU. <see cref="IExpansionCard.Uninstall"/> is the place to do it.</para>
    /// </summary>
    public interface IExpansionPort
    {
        /// <summary>Drive the connector /IRQ line. <paramref name="asserted"/> = line pulled active.</summary>
        /// <param name="asserted"><c>true</c> to assert the interrupt, <c>false</c> to release.</param>
        void SetIrq(bool asserted);

        /// <summary>Drive the connector fast-interrupt line (MC6809 /FIRQ; on Dragon this is the /CART pin into PIA1 CB1).</summary>
        /// <param name="asserted"><c>true</c> to assert, <c>false</c> to release.</param>
        void SetFirq(bool asserted);

        /// <summary>Drive the connector /NMI line (non-maskable; routed straight to the CPU on most machines).</summary>
        /// <param name="asserted"><c>true</c> to assert, <c>false</c> to release.</param>
        void SetNmi(bool asserted);

        /// <summary>Drive the connector /HALT (bus-request / DMA·BA) line. No-op on machines that don't expose it to expansion.</summary>
        /// <param name="asserted"><c>true</c> to assert, <c>false</c> to release.</param>
        void SetHalt(bool asserted);

        /// <summary>
        /// Deassert every connector line this port drives. Called from
        /// <see cref="IExpansionCard.Uninstall"/> on cartridge removal so no line
        /// the card asserted is left latched after the card is gone.
        /// </summary>
        void ReleaseAll();
    }
}
