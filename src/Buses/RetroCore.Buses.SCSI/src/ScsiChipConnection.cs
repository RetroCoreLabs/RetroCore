//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Buses.SCSI
{
    /// <summary>
    /// What a SCSI controller chip answers to the bus it is on. The bus calls come in through the
    /// chip's <see cref="ScsiChipConnection"/>.
    /// </summary>
    /// <remarks>
    /// The members are those of <see cref="SCSIDevice"/> a device has to fill in, with the same meaning.
    /// </remarks>
    internal interface IScsiBusChip
    {
        /// <summary>
        /// See <see cref="SCSIDevice.DeviceStart"/>.
        /// </summary>
        void DeviceStart();

        /// <summary>
        /// See <see cref="SCSIDevice.DeviceReset"/>.
        /// </summary>
        void DeviceReset();

        /// <summary>
        /// Another device has changed a control line the chip watches; see
        /// <see cref="SCSIDevice.ControlLinesChanged"/>.
        /// </summary>
        void LinesChanged();

        /// <summary>
        /// One bus clock; see <see cref="SCSIDevice.Clock"/>.
        /// </summary>
        void Clock();

        /// <summary>
        /// See <see cref="SCSIDevice.ClocksUntilStep"/>.
        /// </summary>
        /// <returns>
        /// The number of clocks, counting the one that does the work.
        /// </returns>
        long ClocksUntilStep();

        /// <summary>
        /// See <see cref="SCSIDevice.SkipClocks"/>.
        /// </summary>
        /// <param name="clocks">
        /// The number of clocks, always less than <see cref="ClocksUntilStep"/> answered.
        /// </param>
        void SkipClocks(long clocks);
    }

    /// <summary>
    /// The SCSI bus pins of a controller chip: the part of the chip that is the device on the bus.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A chip class is built on the chip base class, so it cannot be a <see cref="SCSIDevice"/> as well.
    /// It makes one of these in its constructor and holds it. The connection takes the chip's place on
    /// the bus, drives the chip's own set of lines there, and hands line changes, bus clocks, sleep and
    /// wake on to the chip. It decides nothing by itself.
    /// </para>
    /// <para>
    /// The bus clocks the connection and the connection clocks the chip, so a chip whose bus is clocked
    /// is not clocked from anywhere else.
    /// </para>
    /// </remarks>
    internal sealed class ScsiChipConnection : SCSIDevice
    {
        private readonly IScsiBusChip _chip;

        /// <summary>
        /// Puts a chip on a bus, behind the devices that are there already.
        /// </summary>
        /// <param name="bus">
        /// The bus.
        /// </param>
        /// <param name="id">
        /// The SCSI ID of the chip, 0 to 7.
        /// </param>
        /// <param name="clockSpeed">
        /// The speed of the bus clock in clocks a second, or 0 when it is not known.
        /// </param>
        /// <param name="chip">
        /// The chip. It is not called before the constructor is done.
        /// </param>
        public ScsiChipConnection(SCSIBus bus, byte id, int clockSpeed, IScsiBusChip chip)
            : base(bus, id, clockSpeed)
        {
            _chip = chip;
        }

        /// <inheritdoc/>
        public override void DeviceStart() => _chip.DeviceStart();

        /// <inheritdoc/>
        public override void DeviceReset() => _chip.DeviceReset();

        /// <inheritdoc/>
        public override void ControlLinesChanged() => _chip.LinesChanged();

        /// <summary>
        /// Reads the control lines; see <see cref="SCSIBus.ControlRead"/>.
        /// </summary>
        /// <returns>
        /// The OR of what all devices drive, as bits of <see cref="SCSIControl"/>.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal uint ControlRead() => Bus.ControlRead();

        /// <summary>
        /// Reads the eight data lines; see <see cref="SCSIBus.DataRead"/>.
        /// </summary>
        /// <returns>
        /// The OR of what all devices drive.
        /// </returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal byte DataRead() => Bus.DataRead();

        /// <summary>
        /// Changes control lines of the chip; see <see cref="SCSIBus.ControlWrite"/>.
        /// </summary>
        /// <param name="lines">
        /// The new values of the lines in <paramref name="mask"/>: a set bit drives the line.
        /// </param>
        /// <param name="mask">
        /// The lines that change. The chip's other lines stay as they are.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void ControlWrite(SCSIControl lines, SCSIControl mask) => Bus.ControlWrite(BusSlot, lines, mask);

        /// <summary>
        /// Sets the eight data lines of the chip; see <see cref="SCSIBus.DataWrite"/>.
        /// </summary>
        /// <param name="data">
        /// The data lines the chip drives. Nobody is told.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void DataWrite(byte data) => Bus.DataWrite(BusSlot, data);

        /// <summary>
        /// Says which control lines the chip wants to be told about; see <see cref="SCSIBus.ControlWait"/>.
        /// </summary>
        /// <param name="lines">
        /// The new choice for the lines in <paramref name="mask"/>: a set bit means "tell me".
        /// </param>
        /// <param name="mask">
        /// The lines whose choice changes.
        /// </param>
        internal void ControlWait(SCSIControl lines, SCSIControl mask) => Bus.ControlWait(BusSlot, lines, mask);

        /// <inheritdoc/>
        internal override void Clock() => _chip.Clock();

        /// <inheritdoc/>
        internal override long ClocksUntilStep() => _chip.ClocksUntilStep();

        /// <inheritdoc/>
        internal override void SkipClocks(long clocks) => _chip.SkipClocks(clocks);
    }
}