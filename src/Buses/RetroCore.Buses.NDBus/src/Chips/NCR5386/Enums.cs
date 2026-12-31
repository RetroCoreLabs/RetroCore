//
// SPDX-License-Identifier: BSD-3-Clause
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Ported from MAME:
//   https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5385.cpp
//   license:BSD-3-Clause, copyright-holders:Ryan Holtz
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

/* This is a port of the C++ class ncr5385.cpp from MAME
 * https://github.com/mamedev/mame/blob/master/src/devices/machine/ncr5385.cpp
 * In sync with the git SHA 25066795caded65502be102dd9f181ccae41748b (June 28 2024)
 * 
 * license:BSD-3-Clause
 * copyright-holders:Ryan Holtz
 */

using System;

namespace RetroCore.Chips.Ncr.SCSI.NCR5386
{

    #region SCSI Registers
    public enum SCSIRegisters
    {
        DataRegister = 0,

        /// <summary>
        /// Command Register
        /// Combined of lower 5 bits (4-0) from enum CommandCode and CommandRegisterFlags enum for bits 7-6-5
        /// </summary>
        CommandRegister = 1,

        /// <summary>
        /// Control Register
        /// FLAGS in ControlRegisterFlags enum
        /// </summary>
        ControlRegister = 2,

        /// <summary>
        /// Destination ID in lower 3 bits. (2-0)
        /// Bits 3-7 not used
        /// </summary>
        DestinationID = 3,

        /// <summary>
        /// Auxilary Status Register
        /// </summary>
        AuxilaryStatus = 4,

        /// <summary>
        /// Device ID in lower 3 bits. (2-0)
        /// Bits 3-7 not used
        /// (Own ID)
        /// </summary>
        IDRegister = 5,


        InterruptRegister = 6,

        /// <summary>
        /// Source ID in lower 3 bits (2-0)
        /// Bit 7 - ID valid
        /// </summary>
        SourceID = 7,

        DataRegisterII = 8,
        DiagnosticStatus = 9,
        TransferCounterMSB = 12,
        TransferCounterMiddleByte = 13,
        TransferCounterLSB = 14,
        Reserved = 15,
    }

    #endregion SCSI Registers

    #region SCSI Controller Command codes
    /// <summary>
    /// Command Code used in Command register (bit 0-4)
    ///
    /// There are two types of commands:
    ///
    /// * Immediate
    /// * Interrupting
    ///
    /// The commands 0 - 7 are immediate commands.
    /// The rest, 8 - 1F, are interrupting commands.
    ///
    /// Immediate commands, except for Pause, generate results within three clock cycles from the time the Command Register is loaded.
    /// Reserved comands that are listed as immediate commands are ignored.
    ///
    /// Interrupting commands are not acted on immediately; completion is always flagged by an interrupt.
    /// A second interrupting command should not be loaded into the Command Register until the interrupt of the first command has occured.
    /// An immediate command can be loaded before the interrupt of an Interrupting command occurs.
    ///
    /// Attempting to execute a reserved command that is listed as an interrupting command will result in an Invalid Command interrupt.
    /// </summary>
    public enum CommandCode
    {
        #region  Immediate commands

        /// <summary>
        /// Chip Reset
        /// 
        /// Command type  : Immediate
        ///
        /// Valid state(s): Disconnected, Initiator, Target
        ///
        /// Command Code  : 0
        ///
        /// Description   : This command stops chip operation, and resets all registers and counters on the chip. It performs the same operation as the hardware reset.
        /// </summary>
        ChipReset,

        /// <summary>
        /// Disconnect
        ///
        /// Command type  : Immediate
        ///
        /// Valid state(s): Initiator, Target
        ///
        /// Command Code  : 1 
        ///
        /// Description   : This command causes the chip to release all SCSI bus signals and returns it to a disconnected idle state.
        ///					As a target, this is the normal method of disconnecting from the bus when the transfer is complete.
        ///					As an initiator, this command can be used to release the bus signals when a transfer is complete after at timeeout.
        ///					If used for timeout, the chip ignores the target and is left in the disconnected state.
        /// </summary>
        Disconnect,

        /// <summary>
        /// Pause
        ///
        /// Command type  : Immediate
        ///
        /// Valid state(s): Disconnected, Target
        ///
        /// Command Code  : 2
        ///
        /// Description   : This command causes the chip to halt or abort the current command. The chip indicates that it is halted by setting the paused bit in the Auniliary Status Register.
        /// 
        ///					When connected as target, the Pause command provides the means to halt a Send or Receive command without having to walt for the transfer to complete.
        ///					When Pause is issued, it immediately sets a flag in the chip. Within one byte-transfer cyclic, the chip recognizes the flag, aborting the Send or Receive operation.
        ///					It then sets the paused bit in the Auxiliary Status Register Paused bit and waits for another command.
        ///					
        ///					When ND-100 issues the Pause command to stop the Send or Receive comand it results in:
        ///					* the transfer counter indicates the remaining number of bytes to be transferred
        ///					* no REQ or ACK is asserted on the bus
        ///					* data is left in the chip waiting to be transferred.
        ///
        ///					An operation that is paused can be resumed by reloading the original commaand into the Command Register.
        ///
        ///					NOTE! After issuing the pause while executing send or receive it is neccesary to continue transferring data with the chip (due to double-buffering)
        ///					until the Paused status bit is set or an interrupt occurs.
        ///
        ///					When disconnected, Pause can be used to abort a Select or Reselect command. If the chip has not yet won arbitration, it sets the paused bit and waits for another command.
        ///
        ///					If the chip has won arbitration, it releases the bus by dropping the two ID bits with SELOUT asserted for a minimm of 100us, checks for no BSYIN, and then releases the bus.
        ///					It then sets the paused bit and waits for another command. The paused bit will be set by the chip, provided it has not already detected a selection or reselection.
        /// </summary>
        Pause,

        /// <summary>
        ///
        ///
        /// Command type  : Immediate
        ///
        /// Valid state(s): Initiator
        ///
        /// Command Code  : 3
        ///
        /// Description   : This command causes the ATN signal to be asserted immediately.
        ///
        ///					ATN is negated by the Message-out phase when:			
        ///					* the transfer becomes ZERO or
        ///					* a byte has been transferred (in a single bute transfer command) during the execution of a Transfer Info command
        ///
        ///					The chip sets ATN automatically if:
        ///					* a Select with ATN command is issued and arbitration is won.
        ///					* a parity error is detected on an input byte during execution of a Transfer Info Command
        /// </summary>
        SetATN,

        /// <summary>
        /// Message Accepted
        ///
        /// Command type  : Immediate
        ///
        /// Valid state(s): Initiator
        ///
        /// Command Code  : 4
        ///
        /// Description   : This comand is used after a Transfer Info or Transfer Pad command to indicate to the chip that ACK can be negated for the last byte.
        /// 
        ///					When an initiator receives a message, a Transfer command is used. If the transfer is input (I/O=1) and the information is a message (MSG=1,C/D=1),
        ///					the chip issues a Function Complete interrupt after receiving the last byte. In this particular case, the chip will also leave ACK asserted on the bus.
        ///					By interrupting and leaving ACK asserted, the chip gives the ND-100 a chance to interpret the message and set ATN, prior to ACK being negated.
        ///					This lets the chip request a Message Out phase if the initiator wants to send a Reject Message to the target.
        ///					
        ///					Message Accepted must always be issued after a Transfer Info comnarnd for the Message in phase, whether or not Set ATN is issued,
        ///					in order to have the chip negate ACK. If the Initiator wants to reject the message, SET ATN is issued followed by Message Accepted.
        ///					If the message is not to bs rejected, only Message Accepted is issued.
        ///
        ///					NOTE: Until Message Accepted is issued, the target will not send another REQ since ACT is still asserted.
        /// </summary>
        MessageAccepted,

        /// <summary>
        /// Chip Disable
        ///
        /// Command type  : Immediate
        ///
        /// Valid state(s): Disconnected, Initiator, Target
        ///
        /// Command Code  : 5
        ///
        /// Description   : This command stops all chip operations and disconnects the chip logically fron the circuit.
        ///
        ///					All outputs are placed in a high-impedance state and the chip will not respond to any commands (Other than Chip Reset) or activity on the SCSI bus.
        ///
        ///					The only way to exit this condition is to activate the Reset Input, or issue a Reset
        /// </summary>
        ChipDisable,

        /// <summary>
        /// Reserved, command 6
        /// </summary>
        Reserved6,

        /// <summary>
        /// Reserved, command 7
        /// </summary>
        Reserved7,
        #endregion Immediate commands


        #region Interrupting commands

        /// <summary>
        /// Select w/ATN
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Disconnected
        ///
        /// Command Code  : 8 
        ///
        /// Description   : This command causes the chip to try to select a target.
        ///
        ///					Before issuing this command, the ND-100 must:
        ///					* Load the transfer counter with a timeout values for the target's response. This value is calculated using the following formula:
        ///
        ///						transfer counter = desired timeout / (1024 x clock period)
        ///
        ///						For example, using a clock period of 100 ns	gives us:
        ///						transfer counert = desired timeout / (0.1024 * 10^-3)
        ///
        ///					  If the transfer counter is loaded with the value zero, the chip will wait indefinitely for a response from the target being Selected.
        ///
        ///					* Load the Destionation ID register with the three-bit code of the target to be selected before issuing then Select W/ATN command.
        ///
        ///					When the chip detects the Select w/ATN command, it begins to arbitrate for control of the SCSI bus.
        ///					If, at any time during arbitreticn, the chip becomes selected or reselected, the command is aborted and forgotten and the chip will
        ///					interrupt with one of the following conditions:
        ///					
        ///					* Selected
        ///					* Selected and Bus Service
        ///					* Reselected
        ///
        ///					If arbitration is won, the chip places the SCSI bus in the Selection phase with ATN asserted, using the Destination ID Register to identify the desired target.
        ///					At the same time, the chip begins a timer based on the value placed in the transfer counter (see above). If the target does not respond within this period,
        ///					the chip disconnects from the bus and interrupts with the disconnected flag set in the Interrupt Register.
        ///
        ///					NOTE! The ND-100 should never monitor the Transfer Zero flag in the Auxiliary Status Register to determine when a timeout has occured
        ///
        ///					If the target responds within the timeout period, the chip generates a function complete interrupt. Control of the SCSI bus then belongs to the selected target.
        ///					Once the interrupt register has been read, another interrupt may occur indicating either that the target has disconnected or is requesting a transfer.
        ///
        ///					If the timeout is disabled and the target does not respond, or if arbitration is not won, the only way to abort the Select w/ATN command is to issue the Pause command.
        ///					After Pause is issued, it is still possible that the Function Complete or Disconnect interrupt may occur.
        ///					This happens if one of the interrupts is set before the chip detects the Pause command, or if the target responds while the chip is sequencing off the SCSI bus in a timeout condition.
        ///
        ///					If the chip does not set either interrupt, it will set the paused bit in the Auxiliary Status Register. If the ND-100 detects this bit after issuing the Pause command,
        ///					then it is assured that the chip aborted the Select w/ATN command and no connection exists.
        /// </summary>
        SelectWithATN,


        /// <summary>
        /// Select w/o ATN
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Disconnected
        ///
        /// Command Code  : 9 
        ///
        /// Description   : This command acts in a similar way to the Select w/ATN command except that the ATN signal is not asserted during the Selection phase
        /// </summary>
        SelectWithoutATN,

        /// <summary>
        /// Reselect
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Disconnected
        ///
        /// Command Code  : 10 
        ///
        /// Description   : This comand will attempt to reselect an initiator. Before issuing this ocommarxd, the ND-100 must load the transfer counter for a timeout on the initiators response.
        ///					=> See SelectWithATN for more details as they are very similar
        /// </summary>
        Reselect,

        /// <summary>
        /// Diagnostic Data Turnaround
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Disconnected
        ///
        /// Command Code  : 11
        ///
        /// Description   : This command turns a data byte around through the chip's internal paths. When the command is loaded into the Command Register,
        ///					the Data Register Full bit in the Auxiliary Status Register is reset.
        ///
        ///					The ND-100 then writes one byte into the Data Register and the chip carrias cut the following steps:
        ///					
        ///					* The byte is moved to a second register and compared with the contents of the Data Register
        ///					* the byte is moved to a third register (the SCSI output register) and good parity is generated if bit 6 of the command is zero and-bad parity if the bit is set.  
        ///					* the byte is moved back to the Date Register and compared with the contents of the second register.
        ///
        ///					Based on these comparisons ard parity checking, the chip stores a result in the Diagnostic Status Register and sets the Function Complete interrupt.
        ///
        ///					After reading the Interrupt Register, the ND-100 should make sure the Data Register Full bit is set and that the contents of the Data Register have been read.
        ///					If the Data Register Full bit is zero, then an error has occurred
        /// </summary>
        Diagnostic,

        /// <summary>
        /// Receive commands
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Target
        ///
        /// Command Code  : 12-15
        ///
        /// Description   :
        /// </summary>
        ReceiveCommand,
        ReceiveData,
        ReceiveMessageOut,
        ReceiveInfoOut,


        /// <summary>
        /// Send commands
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Target
        ///
        /// Command Code  : 16-19 (0x10-0x13)
        ///
        /// Description   : These commands are used by the target to send status, data and message information from the initiator.
        /// 
        ///					Since the Send command transfers data, the single byte transfer and DMA mode bits in the Command Register are valid for these commands.
        ///					If the singlebyte transfer bit is zero, the transfer counter must be loaded before a Send command is issued to the chip.
        ///					In this case, the transfer counter determines the number of bytes to send.
        ///
        ///					When a Send command is issued, the chip immediately resets the Data Register Full bit in the Auxiliary Status Register.
        ///					Therefore, the first byte of data for the transfer cannot be put into the Data Register until after a Send command is loaded into the Command Register.
        ///
        ///					In executing a Send command , the chip drives the I/O, C/D and MSG artouts for the proper information phase.
        ///					These lines are logically driven for each Send command as follows:
        ///
        ///                 +--------------------------+-----+-----+-----+
        ///					|  Command Name            | I/O | C/D | MSG |
        ///					+--------------------------+-----+-----+-----+
        ///					| Send status              | 1   |  1  |  0  |
        ///					| Send Data                | 1   |  0  |  0  |
        ///					| Send Message In          | 1   |  1  |  1  |
        ///					| Send Unspecified info In | 1   |  0  |  1  |
        ///					+--------------------------+-----+-----+-----+
        ///
        ///					After resetting the Data Register Full bit and Driving I/O, C/D amd MSG, the chip will monitor the Data Register Full bit,
        ///					take data fram the Data Register, and send it to the initiator. The DMA mode bit in the Command Register specifies
        ///					how the data is loaded into the chip.
        ///
        ///					After interrupting, the chip is left connected and ACK and REO are inactive on the bus. When the transfer is complete, the chip generates a
        ///					Function Complete interrupt. If the initiator activated ATN during the transfer, a Bus Service interrupt will also be set by the chip.
        ///
        ///					NOTE! If a Bus Service interrupt cocmurs by itself after issuing a Send command this means that the initiator activated ATN before the chip
        ///					began executing the camnend. In this case, the command is ignored by the chip.
        ///
        ///					A Send command can be stopped priar to an interrupt-generating event by a Pause command. If the initiator fails to respond,
        ///					the chip is left in a state where it cannot respond to a Pause command. The Disconnect command can be used to abort the command and the connecticn
        /// </summary>
        SendStatus,
        SendData,
        SendMessageOut,
        SendInfoIn,

        /// <summary>
        /// Transfer Info
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Initiator
        ///
        /// Command Code  : 20 (0x14)
        ///
        /// Description   : This command is used for all information transfer across the SCSI bus.
        ///					The command is issued by an initiator in restponse to a Bus Service interrupt (see 4.13).
        ///					This is received by the connected initiator when:
        ///					
        ///					* receiving the first REQ from a traget
        ///					* previous command has completed and the target changes phase
        ///					* the target changes phase before termination
        ///					* a previous command has completed and the target is requesting  more information
        ///
        ///					A Transfer Info cammand is invalid without a Bus Service interrupt as the target requests and
        ///					controls all transfers.The chip will permit only one Transfer Info or Transfer Pad command
        ///					per Bus Service Interrupt.
        ///
        ///					After an initiator receives a Bus Service interrupt, and prior to issuing a Transfer Info comand,
        ///					the I/O, C/D and MSG bits from the Auxiliary Status Register (read prior to reading the interrupt)
        ///					should be examined to determine the the type of information phase and the direction of transfer requested
        ///					by the target.The initiator then prepares for the transfer. If the single byte transfer bit is not going to be set
        ///					in the Command Register the transfer counter must be loaded prior to issuing the command so that the chip knows
        ///					the maximum mmber of bytes to be transferred.
        ///
        ///					When a Transfer Info comand is issued, the chip immediately resets the Data Register Full bit in the Auxiliary Status Register.
        ///					For this reason, the first byte of data for an output operation cannot be loaded into the Data Register until after the command is
        ///					loaded into the Command Register. The chip then proceeds with the transfer, expecting data to read from (input) or writen to (output)
        ///					its Data Register indicated by the DMA mode bit in the Command Register.The chip automatically detects the direction of the transfer from the I/O bit
        ///					stored in the Auxilary Status Register.
        ///
        ///					The chip continues a transfer until an interrupt-generating event occurs.The following events cause the chip to terminate and interrupt.
        ///
        ///					* The maximm number of bytes have been transfered and the activated REQ or the Information Phase Changed
        ///					  This event results in a Bus Service interrupt. Either single byte transfer was specified or the transfer counter is zero as indicated by
        ///					  the Auxiliary Status Register. The target may or may not have changed the information phase type.
        ///					  The I/O, C/D and MSG bits in the Auxiliary Status Register need to be examined at the time of the interrupt to determine what phase the target is requesting.
        ///					  
        ///					  NOTE! Due to early notification of the phase change, a phase may be selected spuriously and not transfer any data. The ND-100 should not consider this an error condition.
        ///					  
        ///					* The target changes the information-phase type before the maximum mmber of bytes is transferred. This event also causes a Bus Service interrupt.
        ///					  The new information phase can be determined by examining the I/O, C/D and MSG bits in the Auxilary Status Register. The transfer counter can be read at the time
        ///					  of the interrupt to determine number of bytes remaining to be transfered. When this interrupt occurs for an output transfer, the  chip can take one more byte
        ///					  from the ND-100 than it transfers, because of pre-fetching. However, the transfer counter still reflects the number of bytes remaining to be transferred.
        ///
        ///				   * The target releases the bus by dropping BSY.
        ///
        ///                  This generates a Disconnected interrupt. Following the interrupt, the chip is no longer in the initiator role and remains in the disconnected state.
        ///
        ///                * The last byte of a Message-in phase has been received.
        ///
        ///                  This results in a Function Complete interrupt. In this case, ACK is left active on the bus to allow the ND-100 to set ATN for the purpose of rejecting the message.
        ///                  After this interrupt is received and a Set ATN is issued (if desired), a Message Accepted must be issued to tum off ACK
        ///
        ///                For input transfers (1/0=1), the chip checks the parity of each byte received if the parity enable bit in the Control Register is set.When checking parity
        ///                and the parity error occurs, the chip activates ATN prior to deactivating ACK for the byte that causes the error.
        ///                It also turns on the Parity Error bit in the Auxiliary Status Register. The parity error does not generate an interrupt.
        ///                The chip waits for ome of the four events listed shove before interrupting. Therefore, the Parity Error bit should be examined
        ///                when servicing any interrupt after issuing the Transfer Info command for an input transfer. If ATN is asserted by the chip, either because of parity error or
        ///                because a Set ATN command is issued, ATN remains asserted until the end of the connection, or until a Messageout is transferred.
        ///                Therefore, during each cycle of a Transfer Info operation for output, the chip checks for a message phase (C/D=1, MSG=1) and for either
        ///                a single byte transfer or the transfer counter set at zero.If these conditions exist, the chip turns off ATN prior bo activating ACK for the last byte of the message.
        ///
        ///				   The Transfer Info command normally terminates with an interrupt. If the command has to be aborted, possibly because of a timeout violation,
        ///				   either a chip Reset or a Disconnect command can be used. However, although these commands will force the chip into a discommected state, the target device is left on the bus.
        ///				   A SCSI bus reset, which is not a chip function (see 4.4), is the only way an initiator can force a target to disconnect.
        /// </summary>
        TransferInfo,

        /// <summary>
        ///
        ///
        /// Command type  : Interrupting
        ///
        /// Valid state(s): Initiator
        ///
        /// Command Code  : 21 (0x15)
        ///
        /// Description   : This command is used by the initiator transfer information across the SCSI bus.
        ///
        ///					It is similiar to the Transfer Info command except that the data transfer between the chip and ND-100 will be different.
        ///					
        ///					This command can be used by an initiator to continue hanshaking with a target without giving data to, or taking data from, the chip.
        ///					This is useful if the target requests an invalid information transfer phase. The chip operates in the same way as for a Transfer Info command,
        ///					except that for output transfers it takes only one byte of data from the ND-100 and sends the same byte repeatedly until the transfer terminates.
        ///					For input transfers, it accepts data from the SCSI bus but does not check parity or send it to the ND-100. Though data is not exchanged with the ND-100,
        ///					the transfer counter is still used by the chip so that a maximm number of pad bytes can be specified.
        ///
        ///					A Transfer Pad command is used in the same way as a Transfer Info command except that the DMA mode bit has significance only for output transfers.
        ///					The command is terminated by the same four events that cause a Transfer Info command to terminate. Chip Reset and Disconnect can be used to abort the command.
        /// </summary>
        TransferPad,


        // Reserved commands
        Reserved16,
        Reserved17,
        Reserved18,
        Reserved19,
        Reserved1A,
        Reserved1B,
        Reserved1C,
        Reserved1D,
        Reserved1E,
        Reserved1F

        #endregion Interrupting commands
    }

    #endregion SCSI Controller Command codes

    #region Chip information states

    public enum ChipState
    {
        ChipDisabled,
        Disconnected,
        Initiator,
        Target
    }

    public enum Phase
    {
        DataOut,
        DataIn,
        Command,
        Status,
        Unknown4,
        Unknown5,
        MessageOut,
        MessageIn
    }

    /// <summary>
    /// State machine enum
    /// </summary>
    public enum State
    {
        /// <summary>
        /// Bus Free Phase
        /// 
        /// This phase indicates that no SCSI device is actively using the SCSI bus and that it is available for use.
        /// This phase begins after SEL and BSY are both false for at least 400 nanoseconds.
        /// The SCSI devices immediately release all bus signals when the Bus Free phase is entered.
        /// </summary>
        IDLE,

        /// <summary>
        /// Self diagnostic phase
        /// </summary>
        DIAGNOSTIC,



        /// Arbitration Phase
        /// 
        /// This optional phase permits one SCSI device to gain control of the SCSI bus as either an initiator or a target.
        /// When the SCSI device wishes to arbitrate for the bus in order to
        /// select a target or reselect an initiator, it performs the following procedure.

        /// <summary>
        /// Move from bus free to started?
        /// </summary>
        ARBITRATE_BUS_FREE,

        /// <summary>
        /// Arbitrate started
        /// </summary>
        ARBITRATE_STARTED,

        /// <summary>
        /// EValuate the winner of Arbitration
        /// </summary>
        ARBITRATE_EVALUATE,

        /// <summary>
        /// Selection Phase
        /// This phase permits a initiator to select a target to perform a function such as a R ead or Write command.
        /// </summary>
        SELECTION_START,


        SELECTION_DELAY,

        SELECTION_WAIT_BSY,
        SELECTION_COMPLETE,
        SELECTION_WAIT_REQ,

        XFI_START,
        XFI_IN_REQ,
        XFI_IN_DRQ,
        XFI_IN_ACK,
        XFI_OUT_REQ,
        XFI_OUT_DRQ,
        XFI_OUT_ACK,
        XFI_OUT_PAD,
        MESSAGE_OUT_START
    }


    #region Command Register
    /// <summary>
    /// Command Register FLAGS (Register #1)
    /// </summary>
    [Flags]
    public enum CommandRegisterFlags : byte
    {
        /// <summary>
        /// Lo 5 bits is command code from enum "CommandCode"
        /// </summary>
        COMMAND_CODE_MASK = 0x1F,


        /// <summary>
        /// Interrupting
        /// Bit 3
        /// 
        /// </summary>
        Interrupting = 1 << 3,

        /// <summary>
        /// Reserved, must be zero.
        /// Bit 5
        /// </summary>
        Reserved = 1 << 5,

        /// <summary>
        /// Single byte transfer
        /// Bit 6
        /// 
        /// When set, this bit indicates that only one byte of data is to be transferred. In this case the transfer counter is not used,
        /// and does not need to be loaded. When zero, the transfer counter of the NCR 5386 determine the length of the transfer for the command.
        /// </summary>
        SingleByteTransfer = 1 << 6,

        /// <summary>
        /// DMA Mode
        /// Bit 7
        ///
        /// This bit is applicable only for commands that use the Data Register. When set, this bit indicates that data will be transferred to/from the Data Register using DMA.
        /// When zero, the ND-100 must monitor the Data Register Full flag in the Axuilary Status register. Data is then transferred using IOX instructions to read/write data.
        /// </summary>
        DMAMode = 1 << 7
    }

    #endregion Command Register


    #region Control Register #2
    /// <summary>
    /// Control Register FLAGS (Register #2)
    ///
    /// This 8 - bit register is used to enable certain modes of operation for the SCSI Protocol Controller.
    /// </summary>
    [Flags]
    public enum ControlRegisterFlags : byte
    {

        /// <summary>
        /// Select Enable
        /// 
        /// When this bit is one, the chip responds to any attempt to select it as a target.
        /// When it is zero, the chip ignores all selections.
        /// </summary>
        SelectEnanble = 1 << 0,

        /// <summary>
        /// Reselect Enable
        /// 
        /// When this bit is one, the chip responds to any attempt by a target to reselect it.
        /// When the bit is zero, the chip ignores all attempts to reselect it.
        /// </summary>
        ReselectEnanble = 1 << 1,

        /// <summary>
        /// Parity Enable
        /// 
        /// When the parity enable bit is one, the chip generates and checks parity on all transfers on the SCSI bus.
        /// When the parity enable bit is zero, the chip generates but does not check parity on bus transfers.
        /// </summary>
        ParityEnable = 1 << 2,

        /// <summary>
        /// Phase valid on REQ 
        ///
        ///TODO: DOCUMENT!!
        /// The "Phase valid on REQ" setting likely indicates that a certain phase of the SCSI operation (e.g., data transfer, command processing)
        /// is considered valid and should be initiated or continued when a REQ signal is received.
        /// </summary>
        PhaseValidOnREQ = 1 << 3,

        /// <summary>
        /// Reserved for synchronized Operation
        /// </summary>
        ReservedSyncOperation = 1 << 4,

        /// <summary>
        /// Mask for bits allowed to set
        /// </summary>
        CONTROL_REGISTER_MASK = 0x1F
    }

    #endregion Control Register

    #region Auxilary Status Register #4
    /// <summary>
    /// Auxilary Status Register FLAGS (Register #4)
    /// The Auxilary Status Register is an 8-bit readonly register.
    /// 
    /// </summary>
    [Flags]
    public enum AuxilaryStatusRegisterFlags : byte
    {
        NotUsed = 1 << 0,

        /// <summary>
        /// Transfer Counter Zero
        /// 
        /// This bit is provided to indicate the status of the 24-bit transfer counter.
        /// When the bit is set, it indicates that the transfer counter is equal to zero.
        /// 
        /// It is intended to facilitate interrupt servicing.
        /// </summary>
        TransferCounterZero = 1 << 1,

        /// <summary>
        /// Paused
        /// 
        /// When set, this bit indicates that the chip has aborted the command being executed in response to the Pause command.
        /// It is turned off when the interrupting command is loaded into the Command Register.
        /// </summary>
        Paused = 1 << 2,


        /* MSG, C/D and I/O
		These bits indicate the status of the SCSI MSG, C/D and I/O signals at all times.
		They define the information phase type being requested by the target.
		These signals are significant when servicing interrupts and the chip is logically connected to the bus in the initiator role.
		An interrupt occurs with any phase change. This allows the initiator to prepare for the next phase of data transfer. These bits are only held while INT is active.

		The bits are coded as follows:

		+-----+-----+-----+---+--------------+-------------------------+----------------+
		| MSG | C/D | I/O | # | Phase        | Direction of transfer   | Comment        |
		+-----+-----+-----+---+--------------+-------------------------+----------------+
		|  0  |  0  |  0  | 0 | Data out     | Initiator from target   | Data phase     |
		|  0  |  0  |  1  | 1 | Data in      | Initiator to target     | Data phase     |
		|  0  |  1  |  0  | 2 | Command      | Initiator from target   |                |
		|  0  |  1  |  1  | 3 | Status       | Initiator to target     |                |
		|  1  |  0  |  0  | 4 | *            |                         |                |
		|  1  |  0  |  1  | 5 | *            |                         |                |
		|  1  |  1  |  0  | 6 | Message out  | Initiator to target     | Message phase  |
		|  1  |  1  |  1  | 7 | Message in   | Initiator to target     | Message phase  |
		+-----+-----+-----+---+--------------+-------------------------+----------------+

		 */

        /// <summary>
        /// SCSI I/O signal
        /// 
        /// INPUT=1 OR OUTPUT=0 : Driven by the Target to indicate the Bus Phase
        /// I/O indicates the bus information transfer direction
        /// 
        /// I/O also determines SELECTION and RESELECTION phase
        /// </summary>
        IO = 1 << 3,

        /// <summary>
        /// SCSI C/D signal
        /// 
        /// Command=1 or Data=0 - Driven by the Target to indicate the Bus Phase.
        /// Indicates whether data is being transfered or "other information" (COMMAND,STATUS, or MESSAGE). 
        /// </summary>
        CD = 1 << 4,

        /// <summary>
        /// SCSI MSG signal
        /// 
        /// MSG=1 (MESSAGE PHASE): Driven by the Target to indicate the Bus Phase.
        /// Indicates whether the "other" information alluded to under C/D is MESSAGE IN, MESSAGE OUT, COMMAND, or STATUS information. 
        /// </summary>
        MSG = 1 << 5,

        /// <summary>
        /// Parity Error
        ///
        /// When this bit is set (1), it indicates that the chip has detected a parity error om a bytes of data received across the SCSO bus.
        /// It can be set when the chip is executing one of the receive commands or the Transfer Info command (when the transfer is an input).
        /// This bit is reset after the Interrupt Register is read.
        /// </summary>
        ParityError = 1 << 6,

        /// <summary>
        /// This bit indicates the status of the Data Register and must be monitored by the ND-100 during non-DMA commands that use the Data Register.
        ///
        /// When the DMA-mode bit in the Command Regiser is off (0) and the command being executed is one of the Send, Receive or Transfer Info commands(see 3.3),
        /// data is transferred to/from the chip by writing/reading the Data Register.
        /// Data Register Full is turned on (1) when data is written, and turned off(0) when data is read.
        /// 
        /// Therefore, Data Register Full should be turned on before taking data from the chip, and off when sending data to the chip.
        /// 
        /// The Data Register Full bit is always reset (to 0) at the time an interupting command is loaded into the Command Register.
        /// Therefore, when issuing such commends, the Command Register should be loaded prior to loading the Data Register and monitoring the Data Register Full flag.
        /// </summary>
        DataRegisterFull = 1 << 7
    }




    #endregion Auxilary Status Register

    #region Interrupt Register #6
    /// <summary>
    /// Interrupt Register FLAGS (Register #6)
    /// 
    /// The Interrupt Register is an 8-bit read-only register.
    /// It is used in conjunction with the Auxiliary Status Register to determine the reason for an interrupt condition.
    /// After campleting reading the Interrupt Register, the chip automatically resets itself and enables itself for a new interrupt comiition.
    /// Since the parity-error bit in the Auxiliary Status Registes is reset after a read of the Interrupt Register, and since 1/0, C/D and MSG are only held while INT is active,
    /// the Auxiliary Status Register should always be read prior to reading the Interrupt Register.
    /// 
    /// If a Selected or  Reselected interrupt occurs after issuing command, this normally causes an interrupt, causing the chip to ignore the last camnand issued.
    /// This allow the ND-100 to service the Selected ar Reselected interrupt prior to proceeding with the other operation.
    /// 
    /// An example of this situation is when the ND-100 issues a command to select a target at about the same time as another Target Reselects the chip.
    /// 
    /// If the chip detects the reselection first, the ND-100 Receives an interrupt for the reselection, and the chip ignores the Select command,
    /// which is invalid since the chip is now logically commacted to another device on the SCSI bus.
    /// 
    /// NOTE! In all cases, an interrupt condition is on, when the corresponding bits is one, and off when zero (0).
    /// </summary>	
    [Flags]
    public enum InterruptRegisterFlags : byte
    {
        /// <summary>
        /// Function Complete
        ///
        /// When this bit is set, it indicates that the last interrupting command has been completed.
        /// It is the normal Successful Completion interrupt for Select, Reselect, Send and Receive commands (see 3.3).
        /// </summary>
        FunctionComplete = 1 << 0,

        /// <summary>
        /// Bus Service
        ///
        /// When the chip is logically connected to the bus in the initiator role, this bit is set whenever the target
        /// sends a REQ that the chip cannot automatically handle.This happens when the first REQ for connection is received or when the
        /// chip is executing a Transfer Info or Transfer Pad command and either the Transfer Counter is zero or the target changes the information phase type.
        ///
        /// A Bus Service interrupt can also be set if a phase change occurs before REQ is seen.
        /// This early notification allows the initiator extra time to prepare for a phase change in some unbuffered systems.
        ///
        /// NOTE! The chip may generate Bus Service interrupts for phases that never request transfers.
        /// 
        /// This is not an error condition, merely transitional status of I/O, C/D and MSG.
        /// If the chip is logically comected in the target role, this bit is set whenever the initiator asserts ATN.
        /// When indicating ATN the Bus Service interrupt can occur by itself, with a Selected interrupt, or with a Function Complete interrupt.
        /// </summary>
        BusService = 1 << 1,

        /// <summary>
        /// Disconnected
        ///
        /// This interrupt is set when the chip is connected to the bus in the initiator role and the target disconnects or when the chip is
        /// executing a Select or Reselect command and the destination device does not respond before the transfer counter times out. (see 3.3.)
        /// </summary>
        Disconnected = 1 << 2,

        /// <summary>
        /// Selected
        /// 
        /// This interrupt is set whenever the chip has been selected by another SCSI device.
        ///
        /// After setting this interrupt, the chip is logically connected to the bus in the target role and is waiting for a
        /// command to be loaded into the Command Register.
        ///
        /// The chip is only selected if the ID data byte put om the SCSI bus during the selection phase has good parity and not more than one ID other than the chip's own ID is set.
        /// </summary>
        Selected = 1 << 3,

        /// <summary>
        /// Reselected
        ///
        /// This interrupt is set when the chip has been reselected by another SCSI device.
        ///
        /// After setting this interrupt, the chip is logically connected to the bus in the initiator role
        /// and is waiting for the target to send REQ or disconnect from the bus.
        ///
        /// The chip is only reselected if the ID data byte put on the SCSI bus during the reselection phase has good parity and not more than one ID other than the chip's own ID is equal to one.
        /// </summary>
        Reselected = 1 << 4,


        /// <summary>
        /// Not used - for testability (??)
        /// </summary>
        Testability = 1 << 5,

        /// <summary>
        /// Invalid Command
        ///
        /// When set, this bit indicates that the last command loaded into the Command Register is not a valid comand.
        /// </summary>
        InvalidCommand = 1 << 6,

        /// <summary>
        /// Not used
        /// </summary>
        NotUsed = 1 << 7,


        /// <summary>
        /// Valid interrupts mask
        /// </summary>
        MASK_VALID_INT = FunctionComplete | BusService | Disconnected | Selected | Reselected | InvalidCommand


    }

    #endregion Interrupt Register


    #region Source ID
    /// <summary>
    /// Source ID FLAGS (Register #7)
    /// 
    /// The Source ID Register is an 8-bit read-only register containing the 3-bit encoded ID of the last device that selected or reselected the chip.
    /// The following is the format of the Source ID Register.
    /// Bits
    ///		O-2  Destination ID
    ///		3-6  not used
    ///		7    ID Valid
    /// 
    ///	The ID valid bit indicates that the source device placed its own ID bit on the SCSI bus during the selection phase.
    /// The chip has encoded the source ID and placed it in bits 0-2.
    /// This information remains valid until the chip disconnects fram the SCSI bus
    /// Then the ID Valid bit is reset.
    /// </summary>
    [Flags]
    public enum SourceIDFlags : byte
    {
        SOURCE_ID_MASK = 0x07,
        IDValid = 1 << 7,
    }
    #endregion SourceID

    #region Diagnostic Status Register
    /// <summary>
    /// Flags for Diagnostic Status Register (Register #9)
    ///
    /// The Diagnostic Status Register is an 8-bit readonly register indicating the result
    /// of self-diagnostics and the last diagnostic command issued to the chip.
    /// </summary>
    [Flags]
    public enum DiagnosticStatusFlags : byte
    {
        /// <summary>
        /// Self-diagnostic Status in bits 2-1-0
        /// Use enum SelfDiagnosticStatus for details.
        /// </summary>
        SELF_DIAGNOSTIC_STATUS_MASK = 0x07,

        // SelfDiagnosticStatus
        // Bits 2-1-0 in DiagnosticStatus register
        SuccessfullCompletion = 0,
        UnconditionalBrancFail = 1,
        DataRegFullFailed = 2,
        InitialConditionsIncorrect = 3,
        InitialCommandBitsIncorrect = 4,
        DiagnosticFlagFailed = 5,
        DataTurnAroundFailed = 6,
        NotUsed = 7,

        /// <summary>
        /// Self-diagnostic Status in bits 5-4-3
        /// Use enum DiagnosticCommandStatus for details.
        /// Shift 3 bits right before applying mask.
        /// </summary>
        DIAGNOSTIC_COMMAND_STATUS_MASK = 0x07 << 3,

        // DiagnosticCommandStatus
        // Bits 5-4-3 in DiagnosticStatus register
        // value 0 not used
        TurnaroundMiscompareInitial = 1 << 3,
        TurnaroundMiscompareFinal = 2 << 3,
        TurnaroundGoodParity = 3 << 3,
        TurnaroundBadParity = 4 << 3,
        // value 5-7 not used

        /// <summary>
        /// Bit 7 = 1 indicates that self-diagnostics have been completed.
        /// </summary>
        SelfDiagnosticComplete = 1 << 7
    }


    #endregion Diagnostic Status Register

    #endregion

    internal enum ErrorCode
    {
        Unknown,
        HardwareError,
        ReservedCommand,
        CommandReceivedNotValidState
    }
}
