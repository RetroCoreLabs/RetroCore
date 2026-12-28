//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.ATA
{
    /// <summary>
    /// A drive on an ATA channel, as the <see cref="AtaBus"/> sees it: the task-file
    /// registers, the 16-bit data port, the resets, and the interrupt request.
    /// </summary>
    /// <remarks>
    /// <para>Two kinds of drive sit on an ATA channel. A disk (<see cref="AtaDevice"/>)
    /// takes its commands in the task-file registers and moves 512-byte sectors. A drive
    /// that implements the PACKET command feature set, such as a CD-ROM drive, takes most of
    /// its commands as 12-byte command packets through the data port and answers the resets
    /// with a signature of its own (ATA/ATAPI-4, T13/1153D revision 18, 6.5 and 9.1). The
    /// channel treats both the same way, so it holds this type.</para>
    /// <para>Added 2026-11-10 for the CD-ROM drive; until then the channel held disks only.</para>
    /// </remarks>
    public abstract class AtaBusDevice
    {
        private readonly int _deviceId; // 0 = master, 1 = slave

        /// <summary>
        /// Construct a drive on channel position <paramref name="deviceId"/>.
        /// </summary>
        /// <param name="deviceId">
        /// Channel position: 0 (master) or 1 (slave).
        /// </param>
        protected AtaBusDevice(int deviceId)
        {
            _deviceId = deviceId & 1;
        }

        /// <summary>
        /// Channel position: 0 (master) or 1 (slave).
        /// </summary>
        public int DeviceId => _deviceId;

        /// <summary>
        /// Current Status register value.
        /// </summary>
        public abstract AtaStatus StatusRegister { get; }

        /// <summary>
        /// <c>true</c> while this device is asserting its interrupt request (cleared when the host reads the Status register).
        /// </summary>
        public abstract bool InterruptPending { get; }

        /// <summary>
        /// <c>true</c> while the drive is busy with a command it has not carried out yet.
        /// </summary>
        public abstract bool CommandBusy { get; }

        /// <summary>
        /// Power-on or hardware reset: the drive drops any command and leaves its reset
        /// signature in the task file.
        /// </summary>
        public abstract void Reset();

        /// <summary>
        /// Complete a software reset (the SRST high-to-low edge on the Device Control register).
        /// </summary>
        public abstract void SoftReset();

        /// <summary>
        /// Enter the software-reset state: the drive asserts BSY for as long as the host holds
        /// SRST in the Device Control register.
        /// </summary>
        public abstract void BeginSoftReset();

        /// <summary>
        /// Gets the channel clocks until the command the drive is busy with is carried out; 0 when it is
        /// busy with none.
        /// </summary>
        internal abstract int BusyClocksLeft { get; }

        /// <summary>
        /// Let <paramref name="clocks"/> channel clocks (<see cref="AtaBus.ClockHz"/>) pass.
        /// </summary>
        /// <param name="clocks">
        /// The number of channel clocks that passed, 1 or more.
        /// </param>
        internal abstract void ClockCommand(long clocks);

        /// <summary>
        /// Read a task-file register; reading Status clears the interrupt request.
        /// </summary>
        /// <param name="register">
        /// The register to read.
        /// </param>
        /// <returns>
        /// The register byte.
        /// </returns>
        internal abstract byte ReadRegister(AtaRegister register);

        /// <summary>
        /// Read the Status register without clearing the interrupt (the Alternate Status register).
        /// </summary>
        /// <returns>
        /// The Status byte.
        /// </returns>
        internal abstract byte ReadAltStatus();

        /// <summary>
        /// Write a task-file register; a write to Command starts a command.
        /// </summary>
        /// <param name="register">
        /// The register to write.
        /// </param>
        /// <param name="value">
        /// The byte to store.
        /// </param>
        internal abstract void WriteRegister(AtaRegister register, byte value);

        /// <summary>
        /// Read the next 16-bit word from the data port.
        /// </summary>
        /// <returns>
        /// The little-endian data word; <c>0xFFFF</c> when the drive has nothing to send.
        /// </returns>
        internal abstract ushort ReadDataWord();

        /// <summary>
        /// The word <see cref="ReadDataWord"/> would return, without moving the transfer on.
        /// </summary>
        /// <returns>
        /// The data word, or <c>0xFFFF</c> when the drive has nothing to send.
        /// </returns>
        internal abstract ushort PeekDataWord();

        /// <summary>
        /// Write the next 16-bit word to the data port.
        /// </summary>
        /// <param name="value">
        /// The little-endian data word from the host.
        /// </param>
        internal abstract void WriteDataWord(ushort value);
    }
}
