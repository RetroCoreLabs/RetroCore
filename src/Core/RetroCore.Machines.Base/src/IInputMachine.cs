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
    /// Opt-in capability interface for machines that accept keyboard input from
    /// the host. The generic runner forwards keyboard events through these
    /// three methods using UI-neutral <see cref="HostKey"/> identifiers; the
    /// machine translates to its own scancode / latch / matrix format.
    /// </summary>
    /// <remarks>
    /// <para>The full set of moving parts in the keyboard-input pipeline:</para>
    /// <list type="bullet">
    ///   <item><description><see cref="IInputMachine"/> — this interface. Everyone who takes keyboard input implements it.</description></item>
    ///   <item><description><see cref="IMatrixKeyboardMachine"/> — orthogonal opt-in for scanned-matrix keyboards (Dragon, C64, ZX Spectrum, TIKI-100). When implemented, the host paste path uses <c>QueueChar</c> instead of <c>TextInput</c>.</description></item>
    /// </list>
    /// <para>Live SDL events: <c>SDL_KEYDOWN</c>/<c>SDL_KEYUP</c> → <see cref="KeyDown"/> / <see cref="KeyUp"/>; <c>SDL_TEXTINPUT</c> → <see cref="TextInput"/>. To avoid SDL's "fires both for one keystroke" double-typing, the host runner suppresses <see cref="KeyDown"/> for char-producing keys whenever <c>SDL_TEXTINPUT</c> pass-through is enabled. Machines do not need their own mode-gate logic.</para>
    /// <para>Programmatic injection (<c>kb.queue</c>, <c>kb.paste</c>, <c>kb.load</c>, file-drop fallback) goes through <see cref="PasteQueue"/> which drip-feeds <see cref="TextInput"/>. Matrix machines bypass it and feed directly into <see cref="IMatrixKeyboardMachine.QueueChar"/>.</para>
    /// </remarks>
    public interface IInputMachine
    {
        /// <summary>Signal that the host user has pressed <paramref name="key"/>. The host suppresses this for char-producing keys when text-input is enabled, so machines emit unconditionally — no mode check.</summary>
        void KeyDown(HostKey key);

        /// <summary>Signal that the host user has released <paramref name="key"/>. Symmetric to <see cref="KeyDown"/>.</summary>
        void KeyUp(HostKey key);

        /// <summary>
        /// Deliver a layout-correct character. Receives both live SDL_TEXTINPUT
        /// events (host pass-through is on) and programmatic injection from
        /// <c>kb.queue</c> / <c>kb.paste</c> / <see cref="PasteQueue"/>. Default
        /// implementation is a no-op — machines override to feed the char to
        /// their keyboard latch (Apple I/II), scancode emitter (Sun-3,
        /// MacClassic, AtariST, Mac IIci), or serial RX (Machine68000).
        /// Implementations must NOT gate on mode — that's the host's job.
        /// </summary>
        /// <param name="c">Unicode codepoint as typed. Machines may fold case, clamp to ASCII, or drop non-representable codepoints as appropriate.</param>
        void TextInput(char c) { }

        /// <summary>
        /// Tell the machine which input-routing mode the host is in: <see langword="true"/>
        /// for text-input (ASCII) mode, <see langword="false"/> for raw matrix mode.
        /// </summary>
        /// <remarks>
        /// The host calls this from its <c>input.mode</c> toggle. Most machines do
        /// not care (default no-op). Scanned-matrix machines that ignore the physical
        /// Shift cell while typing layout-resolved characters (Dragon, CoCo — see
        /// <c>MatrixKeyboardBase.PhysicalShiftReachesMatrix</c>) forward this to the
        /// matrix so the suppression applies in text mode only, and raw matrix mode
        /// still honours the physical Shift key.
        /// </remarks>
        /// <param name="textInputActive"><see langword="true"/> in text mode, <see langword="false"/> in raw matrix mode.</param>
        void SetTextInputMode(bool textInputActive) { }
    }
}
