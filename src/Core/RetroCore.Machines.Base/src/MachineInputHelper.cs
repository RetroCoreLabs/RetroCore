//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Input;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Shared dispatch for "deliver text to the attached machine". One
    /// call site for the matrix-vs-latch decision so every host
    /// (SDL3 right-click paste, SDL_TEXTINPUT, SDL_DROPFILE,
    /// <c>kb.*</c> commands, future Avalonia paste) can stay short
    /// and identical.
    /// </summary>
    /// <remarks>
    /// <para>Two delivery modes — pick by what's being delivered:</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description>
    ///       <see cref="InjectLive"/> — single character from a live keystroke.
    ///       Matrix-keyboard machines route to
    ///       <see cref="IMatrixKeyboardMachine.QueueChar(char)"/>;
    ///       latch-based machines (Apple I / Apple II) route directly to
    ///       <see cref="IInputMachine.TextInput(char)"/>. No drip-feed —
    ///       the guest reads each char before the next host event arrives.
    ///     </description>
    ///   </item>
    ///   <item>
    ///     <description>
    ///       <see cref="InjectBatch"/> — many characters from paste, file
    ///       drop, or scripted input. Matrix machines feed straight into
    ///       the matrix's own scan-paced queue (zero-overhead — already
    ///       paced). Latch machines go through the wall-clock
    ///       <see cref="PasteQueue"/> so the single-byte latch isn't
    ///       overwritten between guest reads.
    ///     </description>
    ///   </item>
    /// </list>
    /// </remarks>
    public static class MachineInputHelper
    {
        /// <summary>
        /// Deliver a single live-typed character to <paramref name="machine"/>.
        /// </summary>
        /// <param name="machine">The attached machine instance, typed as <see cref="object"/> so callers don't have to pre-cast.</param>
        /// <param name="c">The character to inject.</param>
        /// <returns><see langword="true"/> when the machine accepted the character; <see langword="false"/> when <paramref name="machine"/> implements neither <see cref="IMatrixKeyboardMachine"/> nor <see cref="IInputMachine"/>.</returns>
        public static bool InjectLive(object machine, char c)
        {
            if (machine is IMatrixKeyboardMachine mkm)
            {
                mkm.QueueChar(c);
                return true;
            }
            if (machine is IInputMachine im)
            {
                im.TextInput(c);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Deliver a batch of characters to <paramref name="machine"/>.
        /// Matrix machines bypass <paramref name="pasteQueue"/> because
        /// their internal scan-paced queue already handles per-cell timing;
        /// latch machines enqueue into <paramref name="pasteQueue"/> for
        /// wall-clock drip-feed.
        /// </summary>
        /// <param name="machine">The attached machine instance.</param>
        /// <param name="text">Text to deliver. Empty / null is treated as zero characters.</param>
        /// <param name="pasteQueue">Shared wall-clock drip-feed queue used for latch machines. Hosts typically own one queue and reuse it across pastes.</param>
        /// <returns>Number of characters delivered. Zero when <paramref name="machine"/> implements neither input contract.</returns>
        public static int InjectBatch(object machine, string text, PasteQueue pasteQueue)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            if (machine is IMatrixKeyboardMachine mkm)
            {
                for (int i = 0; i < text.Length; i++) mkm.QueueChar(text[i]);
                return text.Length;
            }
            if (machine is IInputMachine)
            {
                pasteQueue.Enqueue(text);
                return text.Length;
            }
            return 0;
        }

        /// <summary>
        /// The key a machine gets for a PC key.
        /// </summary>
        /// <param name="key">
        /// The PC key the host saw.
        /// </param>
        /// <param name="machine">
        /// The attached machine.
        /// </param>
        /// <returns>
        /// <paramref name="key"/>, or <see cref="HostKey.Return"/> for a keypad Enter that the
        /// machine's key list does not claim.
        /// </returns>
        /// <remarks>
        /// The hosts pass the PC keypad Enter on as its own key. Most machines have one Enter key
        /// and their keyboards only know <see cref="HostKey.Return"/>, so a keypad Enter goes to
        /// them as the big Enter, as the hosts always did. A machine with a separate keypad ENTER
        /// (the TDV 2200's set-up menu needs it) says so in its key list: a key whose
        /// <see cref="KeyDefinition.PcKeys"/> names <see cref="HostKey.NumPadEnter"/>. The list is
        /// only read for a keypad Enter, so other keys cost nothing.
        /// </remarks>
        public static HostKey MachineKeyFor(HostKey key, object machine)
        {
            if (key != HostKey.NumPadEnter)
            {
                return key;
            }
            if (machine is IVirtualKeyboardMachine virtualKeyboard
                && virtualKeyboard.GetKeyboardLayout().ClaimsPcKey(HostKey.NumPadEnter))
            {
                return key;
            }
            return HostKey.Return;
        }
    }
}
