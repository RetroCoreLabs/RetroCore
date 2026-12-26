//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Input
{
    /// <summary>
    /// What a key sends for a given active modifier.
    /// </summary>
    /// <remarks>
    /// A key carries one output per modifier it responds to: the unshifted character
    /// (<see cref="KeyModifier.None"/>), the shifted symbol (<see cref="KeyModifier.Shift"/>), a
    /// Commodore graphic, a Symbol-Shift token, and so on. The on-screen keyboard latches the active
    /// modifier and sends the matching output (falling back to the <see cref="KeyModifier.None"/>
    /// output). Outputs are self-contained — a shifted output already carries the shifted value — so
    /// the controller never has to also assert a modifier on the machine, avoiding double-shift
    /// conflicts with a matrix's own shift synthesis.
    /// </remarks>
    public sealed class KeyOutput
    {
        /// <summary>
        /// Initializes a new <see cref="KeyOutput"/>.
        /// </summary>
        /// <param name="modifier">
        /// The active modifier this output applies to.
        /// </param>
        /// <param name="kind">
        /// The kind of value.
        /// </param>
        /// <param name="character">
        /// The character for a <see cref="KeyOutputKind.Character"/> output.
        /// </param>
        /// <param name="key">
        /// The host key for a <see cref="KeyOutputKind.HostKey"/> output.
        /// </param>
        /// <param name="sequence">
        /// The sequence for a <see cref="KeyOutputKind.Sequence"/> output.
        /// </param>
        /// <param name="code">
        /// The key code for a <see cref="KeyOutputKind.KeyCode"/> output.
        /// </param>
        private KeyOutput(KeyModifier modifier, KeyOutputKind kind, char character, HostKey key, string? sequence, byte code)
        {
            Modifier = modifier;
            Kind = kind;
            Character = character;
            Key = key;
            Sequence = sequence;
            KeyCode = code;
        }

        /// <summary>
        /// Gets the active modifier this output applies to.
        /// </summary>
        /// <value>
        /// The modifier selector.
        /// </value>
        public KeyModifier Modifier { get; }

        /// <summary>
        /// Gets the kind of value this output carries.
        /// </summary>
        /// <value>
        /// The output kind.
        /// </value>
        public KeyOutputKind Kind { get; }

        /// <summary>
        /// Gets the character for a character output.
        /// </summary>
        /// <value>
        /// The character, or the NUL character for non-character outputs.
        /// </value>
        public char Character { get; }

        /// <summary>
        /// Gets the host key for a host-key output.
        /// </summary>
        /// <value>
        /// The host key, or <see cref="HostKey.None"/> for non-host-key outputs.
        /// </value>
        public HostKey Key { get; }

        /// <summary>
        /// Gets the sequence for a sequence output.
        /// </summary>
        /// <value>
        /// The sequence string, or <c>null</c> for non-sequence outputs.
        /// </value>
        public string? Sequence { get; }

        /// <summary>
        /// Gets the key code for a key-code output.
        /// </summary>
        /// <value>
        /// The key code the machine's keyboard sends for the key, or 0 for other kinds of output.
        /// </value>
        public byte KeyCode { get; }

        /// <summary>
        /// Creates a character output.
        /// </summary>
        /// <param name="character">
        /// The character sent.
        /// </param>
        /// <param name="modifier">
        /// The active modifier this output applies to.
        /// </param>
        /// <returns>
        /// A new character <see cref="KeyOutput"/>.
        /// </returns>
        public static KeyOutput Char(char character, KeyModifier modifier = KeyModifier.None)
        {
            return new KeyOutput(modifier, KeyOutputKind.Character, character, HostKey.None, null, 0);
        }

        /// <summary>
        /// Creates a host-key output.
        /// </summary>
        /// <param name="key">
        /// The host key sent as a press and release.
        /// </param>
        /// <param name="modifier">
        /// The active modifier this output applies to.
        /// </param>
        /// <returns>
        /// A new host-key <see cref="KeyOutput"/>.
        /// </returns>
        public static KeyOutput Host(HostKey key, KeyModifier modifier = KeyModifier.None)
        {
            return new KeyOutput(modifier, KeyOutputKind.HostKey, '\0', key, null, 0);
        }

        /// <summary>
        /// Creates a sequence output.
        /// </summary>
        /// <param name="sequence">
        /// The sequence sent.
        /// </param>
        /// <param name="modifier">
        /// The active modifier this output applies to.
        /// </param>
        /// <returns>
        /// A new sequence <see cref="KeyOutput"/>.
        /// </returns>
        public static KeyOutput Seq(string sequence, KeyModifier modifier = KeyModifier.None)
        {
            return new KeyOutput(modifier, KeyOutputKind.Sequence, '\0', HostKey.None, sequence, 0);
        }

        /// <summary>
        /// Creates a key-code output: one byte sent exactly as the machine's own keyboard sends it
        /// for the key, for keyboards whose keys have no host key to stand in for them.
        /// </summary>
        /// <param name="code">
        /// The key code from the keyboard's own table.
        /// </param>
        /// <param name="modifier">
        /// The active modifier this output applies to.
        /// </param>
        /// <returns>
        /// A new key-code <see cref="KeyOutput"/>.
        /// </returns>
        public static KeyOutput Code(byte code, KeyModifier modifier = KeyModifier.None)
        {
            return new KeyOutput(modifier, KeyOutputKind.KeyCode, '\0', HostKey.None, null, code);
        }
    }
}
