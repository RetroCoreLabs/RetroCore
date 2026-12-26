//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Chips.Apple.Tests.Harness
{
    /// <summary>
    /// Raised when a transceiver OUTPUT pin changes level.
    /// </summary>
    /// <param name="level">The new pin level (<see langword="true"/> = high).</param>
    public delegate void PinLevelChanged(bool level);

    /// <summary>
    /// Implementation-agnostic, PIN-LEVEL contract for an Apple ADB transceiver
    /// (Apple 342S0440-B, a PIC1654S). It exposes exactly the signals the silicon
    /// presents to the host (VIA1) and the ADB bus, so the cross-validation harness can
    /// drive ANY transceiver model — a future hand-written HLE, the future LLE PIC1654S
    /// core adapter, or a captured-trace reference — through the SAME scenario and
    /// compare their output waveforms.
    /// </summary>
    /// <remarks>
    /// <para>Pin mapping (from the firmware disassembly + the reference ADB-modem device model):</para>
    /// <list type="bullet">
    ///   <item>
    ///     <description><c>RA0/RA1</c> ← VIA1 <c>PB4/PB5</c> = the 2-bit "newaction" (input).</description>
    ///   </item>
    ///   <item>
    ///     <description><c>RA2</c> = ADB data line OUT (output); <c>RA3</c> = ADB data line IN (input).</description>
    ///   </item>
    ///   <item>
    ///     <description><c>RB2</c> = VIA <c>CB1</c> shift CLOCK (output — the modem is the clock master).</description>
    ///   </item>
    ///   <item>
    ///     <description><c>RB3</c> = VIA <c>CB2</c> shift DATA (bidirectional — driven on shift-out, sampled on shift-in).</description>
    ///   </item>
    ///   <item>
    ///     <description><c>RB4</c> = IRQ OUT → VIA1 <c>PB3</c> (output).</description>
    ///   </item>
    /// </list>
    /// <para>This interface lives in the TEST project on purpose: it is validation
    /// scaffolding, not production code. When a real implementation (HLE or the LLE
    /// adapter) lands, a thin test adapter maps it onto this contract — no production
    /// type is forced to depend on the harness.</para>
    /// </remarks>
    public interface IAdbTransceiverPins
    {
        /// <summary>
        /// The host writes the 2-bit "newaction" value (VIA1 PB4/PB5 → RA0/RA1).
        /// </summary>
        /// <param name="newAction">The newaction value; only the low 2 bits are significant.</param>
        void WriteNewAction(byte newAction);

        /// <summary>
        /// The host drives the CB2 (shift-data) line that the modem samples during a
        /// shift-IN (host → modem byte transfer).
        /// </summary>
        /// <param name="level">The CB2 line level (<see langword="true"/> = high).</param>
        void WriteCb2(bool level);

        /// <summary>
        /// Drive the ADB data line level INTO the modem (RA3), e.g. an ADB device
        /// response on the open-collector bus.
        /// </summary>
        /// <param name="level">The ADB line level (<see langword="true"/> = high/released).</param>
        void WriteAdbLineIn(bool level);

        /// <summary>
        /// Advance the transceiver by ONE of its own ticks (one instruction cycle for
        /// the LLE core; one step for an HLE). The harness counts these to timestamp
        /// recorded output events.
        /// </summary>
        void Tick();

        /// <summary>CB1 (shift clock, RB2) output level changed.</summary>
        event PinLevelChanged Cb1Changed;

        /// <summary>CB2 (shift data, RB3) output level changed (while the modem drives it).</summary>
        event PinLevelChanged Cb2OutChanged;

        /// <summary>IRQ (RB4 → VIA1 PB3) output level changed.</summary>
        event PinLevelChanged IrqChanged;

        /// <summary>ADB data line drive (RA2) output level changed.</summary>
        event PinLevelChanged AdbLineOutChanged;
    }
}
