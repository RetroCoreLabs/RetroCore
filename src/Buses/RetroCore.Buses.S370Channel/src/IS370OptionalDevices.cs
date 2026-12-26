//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Optional: a device that shows TEST I/O status which is not an interruption condition, for
    /// example an attention that stays on in the device after the program took it (the
    /// channel-to-channel adapter, GA22-6983-0 page 13, "Attention": TEST I/O "clears the
    /// attention as an interruption condition although it does not reset the attention status
    /// bit. Any subsequent test I/O receives the attention status until a match").
    /// </summary>
    /// <remarks>
    /// On the interface a device answers TEST I/O (an all-zero command) with whatever status it
    /// chooses (GA22-6974-4 page 21, "Test I/O"). The channel asks this only when the subchannel
    /// is available and the device holds no <see cref="IS370Device.PendingStatus"/>; a nonzero
    /// answer is stored in the CSW with condition code 1 (GA22-7000-4 page 208, condition 1:
    /// unit status, other fields zero), with busy added when <see cref="IS370Device.Busy"/>. It
    /// never becomes an interruption condition and the channel clears nothing.
    /// </remarks>
    public interface IS370TestStatusDevice
    {
        /// <summary>Gets the status this device gives TEST I/O when it holds no interruption condition.</summary>
        S370UnitStatus TestIoStatus { get; }
    }

    /// <summary>
    /// Optional: a device that answers an initial selection itself while it holds status,
    /// instead of the channel refusing the command with busy and that status (GA22-7000-4 page
    /// 205, condition 4). On the real interface it is the device that answers initial selection
    /// with busy and its pending status (GA22-6974-4 page 25, "Busy"); a device may instead take
    /// the command, as the channel-to-channel adapter does in compatibility mode ("A Read-Write
    /// Match is Always Performed", GA22-6983-0 page 12).
    /// </summary>
    /// <remarks>
    /// When <see cref="SelectsWithPendingStatus"/> returns true the channel does not clear the
    /// pending status and calls <see cref="IS370Device.Select"/> as for a device with nothing
    /// pending; the device's answer decides, and the device clears or keeps its own status.
    /// </remarks>
    public interface IS370StatusSelectingDevice
    {
        /// <summary>The device holds status and is about to be offered a command: should it get the command itself?</summary>
        /// <param name="command">The command code.</param>
        /// <returns>True to have <see cref="IS370Device.Select"/> called; false for busy plus the pending status.</returns>
        bool SelectsWithPendingStatus(byte command);
    }

    /// <summary>
    /// Optional: a device that can be "not operational" at times: "A device appears not
    /// operational when no control unit recognizes the address ... when power is off in the
    /// control unit, or when the control unit has been logically switched off the I/O
    /// interface" (GA22-7000-4 page 193, "Device Not Operational (AAN)").
    /// </summary>
    /// <remarks>
    /// <para>Read each time the channel would select the device. Not operational gives condition
    /// code 3 for START I/O (SIO function, page 205 table), TEST I/O (page 209 table), HALT I/O
    /// and HALT DEVICE (pages 201 and 203 tables, "#": "When a device-not-operational response is
    /// received in selecting the addressed device, a condition code 3 is set"). Initial program
    /// loading does not complete (page 55: "the device ... is not operational"): 3 from
    /// <see cref="S370ChannelSubsystem.StartInitialProgramLoad"/>, or the IPL ends not completed
    /// when the device is not operational when the read is sent.</para>
    /// <para>Left loud ("not modeled yet"): START I/O FAST RELEASE doing the SIOF function (the
    /// deferred condition code 3 interruption: the CSW command-address table on page 237 has no
    /// row for it), and a device not operational at command chaining (interface control check,
    /// page 235 item 3, which comes with a channel logout, page 238; neither is built).</para>
    /// <para>The channel accepts no status from a device while it is not operational (its
    /// control unit cannot ask for service; GA22-6974-4 page 30). Status it holds is accepted
    /// after it calls <see cref="IS370DeviceSignals.StatusPending"/> again once operational.</para>
    /// </remarks>
    public interface IS370OperationalDevice
    {
        /// <summary>Gets a value indicating whether the device answers to its address now.</summary>
        bool Operational { get; }
    }

    /// <summary>
    /// Optional: a device that needs to know whether the channel indicates command chaining. On
    /// the interface, "Command chaining is indicated if 'suppress out' is up when 'service out'
    /// is raised in response to 'status in'", and the indication "is valid until reselection is
    /// made" (GA22-6974-4 page 22, "Command Chaining").
    /// </summary>
    /// <remarks>
    /// <para><see cref="CommandStarting"/> comes just before each
    /// <see cref="IS370Device.Select"/> of a channel program (START I/O, command chaining, the
    /// IPL read): whether the CCW that starts this command has command chaining (CC on, CD
    /// off). A device that must decide its own ending status from it uses this (a 3270 write
    /// whose device end carries unit check when a command is chained after it, GA23-0061-2
    /// Figure 3-6). With data chaining the last CCW of the operation decides whether another
    /// command follows (GA22-7000-4 page 215); the device sees that in
    /// <see cref="StatusTaken"/>.</para>
    /// <para><see cref="StatusTaken"/> comes each time the channel takes status from the device
    /// for a command it started: a nonzero initial status from Select, the ending status, and
    /// the device end a chain waited for. <c>commandChaining</c> is true only when the channel
    /// goes on to the next command after this status (channel end alone with chaining, or device
    /// end with the next CCW already fetched without error). It is not called for status the
    /// device raised on its own, nor for status taken after CLEAR I/O or a selector-channel
    /// HALT I/O let the operation go (no chaining is indicated then).</para>
    /// </remarks>
    public interface IS370CommandChainingDevice
    {
        /// <summary>A command is about to be offered to the device.</summary>
        /// <param name="command">The command code.</param>
        /// <param name="commandChaining">True when its CCW has command chaining on and data chaining off.</param>
        void CommandStarting(byte command, bool commandChaining);

        /// <summary>The channel took status from the device.</summary>
        /// <param name="status">The status taken.</param>
        /// <param name="commandChaining">True when command chaining is indicated with it.</param>
        void StatusTaken(S370UnitStatus status, bool commandChaining);
    }

    /// <summary>
    /// Optional: a device that must know when the channel refused a selection because of the
    /// device's own busy answer. On the interface the device (or its control unit) gives that
    /// answer itself (GA22-6974-4 page 25, "Busy"), so it always knows; this model answers some
    /// of those selections in the channel from <see cref="IS370Device.Busy"/> and
    /// <see cref="IS370Device.PendingStatus"/> without calling <see cref="IS370Device.Select"/>,
    /// and tells the device here instead.
    /// </summary>
    /// <remarks>
    /// <para>Called when START I/O, START I/O FAST RELEASE or the IPL read is refused at
    /// initial selection with busy (GA22-7000-4 page 205, conditions 4 and 5: the device holds
    /// status, or is working), and when TEST I/O stores the busy bit for a working device (page
    /// 208). <c>answer</c> is the unit status given (busy alone, or busy with the held status,
    /// which the channel has then cleared at the device). Not called when
    /// <see cref="IS370Device.Select"/> itself returned busy: the device gave that answer.</para>
    /// <para>What the device does with it is set by its manual: a tape unit signals device end
    /// "when a tape unit becomes not busy after selection was attempted while it was busy"
    /// (GA32-0021-1 page 38, Device End item 6).</para>
    /// </remarks>
    public interface IS370SelectionRefusedDevice
    {
        /// <summary>The channel refused a selection because the device was busy or held status.</summary>
        /// <param name="answer">The unit status the program was given.</param>
        void SelectionRefused(S370UnitStatus answer);
    }

    /// <summary>
    /// Optional: a device that needs to know what kind of channel it is attached to (the
    /// channel-to-channel adapter's high-speed data mode needs block-multiplexer channels,
    /// GA22-6983-0 page 6).
    /// </summary>
    public interface IS370ChannelTypeAwareDevice
    {
        /// <summary>Called once by <see cref="S370ChannelSubsystem.Attach(ushort, IS370Device)"/>, before anything else.</summary>
        /// <param name="type">The type of the channel the device is attached to.</param>
        void ChannelAttached(S370ChannelType type);
    }
}
