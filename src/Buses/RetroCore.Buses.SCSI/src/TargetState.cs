//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// One of the small types a SCSI target is built from: a store of bytes, the stores a target can send
// from and take into, the line of steps that answer a command, and the working state of a target.
//
// Sources, by the short names used in the comments below:
//   S1 = ANSI X3.131-1986, Small Computer System Interface.
//   S2 = ANSI X3.131-1994, Small Computer System Interface - 2.

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// The working state of a target: where it is in a connection, and the line of steps that
    /// answer the present command.
    /// </summary>
    public sealed class TargetState
    {
        /// <summary>
        /// The most steps a target can have lined up at one time.
        /// </summary>
        internal const int MaxSteps = 32;

        // Fields and not properties from here on: the target looks at them at every line change.

        /// <summary>
        /// The number of bytes of the present command.
        /// </summary>
        internal int CommandLength;

        /// <summary>
        /// The number of command bytes that have come.
        /// </summary>
        internal int CommandPosition;

        /// <summary>
        /// The IDENTIFY message of this connection, or 0 when none has come. An IDENTIFY message
        /// always has bit 7 set (S2 6.6.7, p.57), so 0 cannot be one.
        /// </summary>
        internal byte IdentifyMessage;

        /// <summary>
        /// Where the target is: a place in the connection in the low byte, a step of the REQ/ACK
        /// handshake in the high byte.
        /// </summary>
        internal SCSIFullDevice.ConnectionState Connection;

        /// <summary>
        /// The SCSI ID of the initiator of this connection, or -1 when the initiator did not put
        /// its own ID on the data lines at selection (S1 5.1.3.4, p.33 allows that for an initiator
        /// that is alone on the bus).
        /// </summary>
        internal int InitiatorId = -1;

        /// <summary>
        /// The store of the data step that is running.
        /// </summary>
        internal TargetStore DataStore;

        /// <summary>
        /// The number of bytes of the data step that is running.
        /// </summary>
        internal int DataLength;

        /// <summary>
        /// The number of bytes of the data step that have been moved.
        /// </summary>
        internal int DataPosition;

        /// <summary>
        /// The line of steps. Steps wait between <see cref="NextStepIndex"/> and
        /// <see cref="StepsEndIndex"/>.
        /// </summary>
        internal readonly TargetStep[] Steps = new TargetStep[MaxSteps];

        /// <summary>
        /// The position of the next step to take.
        /// </summary>
        internal int NextStepIndex;

        /// <summary>
        /// The position the next lined-up step goes to.
        /// </summary>
        internal int StepsEndIndex;

        /// <summary>
        /// The bus clocks still to pass before the target goes on, or 0 when it waits for no clock.
        /// </summary>
        internal long WaitClocks;

        /// <summary>
        /// Makes the state of a target that is not connected, with an empty line.
        /// </summary>
        public TargetState()
        {
            for (int i = 0; i < Steps.Length; i++)
            {
                Steps[i] = new TargetStep();
            }
        }

        /// <summary>
        /// Puts a step at the end of the line.
        /// </summary>
        /// <param name="action">
        /// The kind of step.
        /// </param>
        /// <param name="param1">
        /// The store, the status byte or the message byte.
        /// </param>
        /// <param name="param2">
        /// The number of bytes of a data step.
        /// </param>
        /// <exception cref="InvalidOperationException">
        /// The line is full.
        /// </exception>
        internal void PushStep(StepKind action, int param1, int param2)
        {
            if (NextStepIndex == StepsEndIndex)
            {
                // An empty line starts again at its first place, so the positions never run away.
                NextStepIndex = 0;
                StepsEndIndex = 0;
            }

            if (StepsEndIndex == Steps.Length)
            {
                throw new InvalidOperationException(
                    "A SCSI target lined up more than " + MaxSteps + " steps for one command.");
            }

            TargetStep step = Steps[StepsEndIndex++];
            step.Kind = action;
            step.Value = param1;
            step.Length = param2;
        }

        /// <summary>
        /// Takes the first step out of the line.
        /// </summary>
        /// <returns>
        /// The step, or null when the line is empty.
        /// </returns>
        internal TargetStep? PopStep()
        {
            if (NextStepIndex == StepsEndIndex)
            {
                return null;
            }

            return Steps[NextStepIndex++];
        }

        /// <summary>
        /// Empties the line.
        /// </summary>
        internal void ClearSteps()
        {
            NextStepIndex = 0;
            StepsEndIndex = 0;
        }
    }
}
