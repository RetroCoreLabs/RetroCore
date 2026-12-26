//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// What pressing an operator key does. Runs on the machine thread.
    /// </summary>
    /// <param name="argument">The value typed with the key (such as a device address), or null for a key without one.</param>
    /// <returns>One line saying what happened, in plain words.</returns>
    /// <exception cref="ArgumentException">When the argument is wrong; the message says why in plain words.</exception>
    /// <exception cref="InvalidOperationException">When the key cannot work now; the message says why in plain words.</exception>
    public delegate string OperatorKeyAction(string? argument);

    /// <summary>
    /// Gives the value a key's argument starts with in the window app (such as the address of the
    /// first console). Called on the UI thread: it may read only settings, never live machine state.
    /// </summary>
    /// <returns>The value to start with, or null for an empty field.</returns>
    public delegate string? OperatorKeyArgumentDefault();

    /// <summary>
    /// A push key on the operator panel: load, start, interrupt, reset, NMI and the like.
    /// </summary>
    /// <remarks>
    /// The host calls <see cref="Press"/> on the machine thread (<c>panel.press</c> asks for it, and
    /// the window app runs it inside the engine's machine lock). A key may take one argument, such
    /// as the device address of the REQUEST key of a console.
    /// </remarks>
    public sealed class OperatorKey : OperatorPanelElement
    {
        private readonly OperatorKeyAction _action;

        /// <summary>Make a key without an argument.</summary>
        /// <param name="name">The command name, such as <c>load</c>.</param>
        /// <param name="label">The text on the key, such as <c>LOAD</c>.</param>
        /// <param name="help">What the key does, in plain words.</param>
        /// <param name="action">What pressing it does; runs on the machine thread.</param>
        public OperatorKey(string name, string label, string help, OperatorKeyAction action)
            : base(name, label, help)
        {
            _action = action ?? throw new ArgumentNullException(nameof(action));
        }

        /// <summary>
        /// Gets or sets the name of the key's argument, such as <c>address</c>; null when the key
        /// takes none.
        /// </summary>
        public string? ArgumentName { get; init; }

        /// <summary>Gets or sets what the argument is, in plain words.</summary>
        public string? ArgumentHelp { get; init; }

        /// <summary>Gets or sets where the window app gets the argument's starting value; null for none.</summary>
        public OperatorKeyArgumentDefault? ArgumentDefault { get; init; }

        /// <summary>
        /// Gets or sets the colour of the key cap on a drawn panel.
        /// </summary>
        public OperatorKeyColour Colour { get; init; } = OperatorKeyColour.BlueGreen;

        /// <summary>
        /// Gets or sets the panel value whose bit lights the lamp inside the key (a key with a
        /// lamp, such as POWER ON); -1 for a key without a lamp.
        /// </summary>
        public int LampSource { get; init; } = -1;

        /// <summary>
        /// Gets or sets the bit of <see cref="LampSource"/> that lights the key (0 = lowest bit).
        /// </summary>
        public int LampBit { get; init; }

        /// <summary>Gets a value indicating whether the key takes an argument.</summary>
        public bool TakesArgument => !string.IsNullOrEmpty(ArgumentName);

        /// <summary>Press the key. Call on the machine thread.</summary>
        /// <param name="argument">The argument, or null.</param>
        /// <returns>One line saying what happened.</returns>
        /// <exception cref="ArgumentException">When the key needs an argument and none was given, or it is wrong.</exception>
        /// <exception cref="InvalidOperationException">When the key cannot work now.</exception>
        public string Press(string? argument)
        {
            if (TakesArgument && string.IsNullOrWhiteSpace(argument))
            {
                throw new ArgumentException("The " + Name + " key needs a " + ArgumentName + ": " + (ArgumentHelp ?? string.Empty), nameof(argument));
            }

            return _action(TakesArgument ? argument!.Trim() : null);
        }
    }
}
