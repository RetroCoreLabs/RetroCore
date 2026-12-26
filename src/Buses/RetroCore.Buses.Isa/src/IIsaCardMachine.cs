//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Buses.Isa
{
    /// <summary>
    /// A machine whose ISA cards are set up by the user: which card is in which numbered slot,
    /// with which jumpers, and what each card's serial ports are connected to.
    /// </summary>
    /// <remarks>
    /// <para>A host (the configuration window, the command line) works through this interface
    /// only, so every front end shows and saves the same card list (ISA design, phase 2).</para>
    /// <para>The card list reaches the machine as its own arguments, the lines
    /// <see cref="IsaCardSetup.ToArgs"/> writes: <c>--isa3=ne2000,io=320,irq=3</c>,
    /// <c>--isa1=empty</c> and <c>--isa3.port1=tcp-server:2323</c>. The same arguments are a line
    /// of a machine's .ini startup script (<c>machine.start ID --args "..."</c>).</para>
    /// </remarks>
    public interface IIsaCardMachine
    {
        /// <summary>
        /// Gets the cards this machine can build, for the slot dropdowns.
        /// </summary>
        IsaCardCatalogue CardCatalogue { get; }

        /// <summary>
        /// Gets the names of the machine's older settings that the card list replaces (for the
        /// PC/AT <c>serial-ports</c>, <c>adlib</c>, <c>ne2000</c>, <c>ne2000-io</c>,
        /// <c>ne2000-irq</c> and <c>tty0</c> to <c>tty3</c>). They are only read from settings
        /// saved before the slots became the only place that says what is fitted, turned into
        /// cards once (<see cref="IsaCardSetup.TakeOldSettings"/>) and never written again; a
        /// window that shows the card list leaves out any of them the machine still declares.
        /// </summary>
        IReadOnlyList<string> OptionsCoveredByCards { get; }

        /// <summary>
        /// Gets the name of a machine setting whose choices are what a serial port can be
        /// connected to (for the PC/AT <c>tty0</c>). A window draws every serial port of every
        /// card with that setting's choices and fields, so the ports offer exactly what the
        /// machine takes.
        /// </summary>
        string SerialConnectionOptionName { get; }

        /// <summary>
        /// Gets what a serial port is connected to when nothing is set for it (for the PC/AT
        /// <c>terminal</c>, a terminal tab).
        /// </summary>
        string DefaultSerialConnection { get; }

        /// <summary>
        /// Gets the card list a new machine starts with, before anything is saved.
        /// </summary>
        /// <returns>
        /// A new copy, which the caller may change.
        /// </returns>
        IsaCardSetup DefaultCardSetup();

        /// <summary>
        /// Turns the machine's older settings (<see cref="OptionsCoveredByCards"/>) into cards in a
        /// card list: a card each setting asks for goes in a free slot, one it takes away comes
        /// out. A card only ever takes one slot.
        /// </summary>
        /// <param name="setup">
        /// The card list to change.
        /// </param>
        /// <param name="settings">
        /// The older settings by name (without <c>--</c>), with their saved values.
        /// </param>
        /// <returns>
        /// In plain words, each setting or part of one that was left out and why (no free slot, a
        /// value the machine does not take, a card it clashes with); empty when everything fitted.
        /// </returns>
        List<string> ApplyOldSettings(IsaCardSetup setup, IReadOnlyDictionary<string, string> settings);

        /// <summary>
        /// Gets the cards in the slots now, with their jumpers and port connections.
        /// </summary>
        /// <returns>
        /// A new copy, which the caller may change.
        /// </returns>
        IsaCardSetup CurrentCardSetup();

        /// <summary>
        /// Gets a card of a type, so its <see cref="IIsaCard.GetResources"/> and
        /// <see cref="IIsaCard.GetSerialPorts"/> can be asked about jumper settings that are not
        /// fitted yet. The card may be one that is in a slot now; the caller must not install it.
        /// </summary>
        /// <param name="cardId">
        /// The card's id.
        /// </param>
        /// <returns>
        /// The card, or null when the machine cannot build a card with that id.
        /// </returns>
        IIsaCard? GetCardForPlanning(string cardId);

        /// <summary>
        /// Gets what the machine could not do the last time it set up its cards, in plain words
        /// (for example a 16-bit card in an 8-bit slot, which it leaves empty). Empty when it did
        /// everything.
        /// </summary>
        /// <returns>
        /// The problems, in slot order.
        /// </returns>
        IReadOnlyList<string> CardSetupProblems();

        /// <summary>
        /// Gets what a person should know about the card a list puts in a slot that its jumpers
        /// do not say, in plain words: for the PC/AT NE2000 its station (MAC) address.
        /// </summary>
        /// <param name="setup">
        /// The card list, fitted or only planned.
        /// </param>
        /// <param name="slot">
        /// The slot's number, from 1.
        /// </param>
        /// <returns>
        /// The text, or empty when there is nothing to add (or the slot is empty).
        /// </returns>
        string CardDetails(IsaCardSetup setup, int slot);
    }
}
