//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Chips.Intel.Keyboard.I8042;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The CS4031's decode of the 8042 ports 60h and 64h (84031, p.58: "8042 registers 60 and
    /// 64"), in front of the keyboard controller.
    /// </summary>
    /// <remarks>
    /// The 84031 watches the commands written to the 8042 for its GATEA20 and KBRST# emulation,
    /// and can hold a write back by not issuing IOW# (index 1Ch, p.36, p.57). Reads always reach
    /// the 8042. Port 61h between them is Port B, not this decode, so only 60h and 64h are
    /// mapped. The logic lives in <see cref="Cs4031Chipset"/>; this object is only its port face.
    /// <para>
    /// The register map is the 8042's own (<see cref="I8042Register"/>), because every read is
    /// the 8042's: the data port read takes the output buffer and drops IRQ1, so
    /// <see cref="PeekPort"/> passes the read on as the 8042's peek.
    /// </para>
    /// </remarks>
    [Chip(0,
        Name = "CS4031 8042 decode",
        Description = "CS4031 (84031) decode of the 8042 keyboard controller ports 60h and 64h, which watches the commands for the GATEA20 and KBRST emulation",
        Manufacturer = "Chips and Technologies",
        PartNumber = "F84031",
        Year = 1993)]
    [ChipRegisterMap(typeof(I8042Register))]
    public sealed class Cs4031KeyboardPorts : ChipBase, IIODevice
    {
        private readonly Cs4031Chipset _chipset;

        /// <summary>
        /// Make the port face of <paramref name="chipset"/>'s 8042 decode.
        /// </summary>
        /// <param name="chipset">
        /// The chipset that owns the decode.
        /// </param>
        public Cs4031KeyboardPorts(Cs4031Chipset chipset)
        {
            _chipset = chipset;
            Name = "CS4031 8042 port decode";
        }

        /// <summary>
        /// First port: the 8042 data port 60h.
        /// </summary>
        public uint StartPort => 0x60;

        /// <summary>
        /// Last port: the 8042 command and status port 64h.
        /// </summary>
        public uint EndPort => 0x64;

        /// <summary>
        /// True for 60h and 64h only.
        /// </summary>
        /// <param name="port">
        /// The I/O port.
        /// </param>
        /// <returns>
        /// True when the port is 60h or 64h.
        /// </returns>
        public bool IsMappedPort(uint port) => port == 0x60 || port == 0x64;

        /// <summary>
        /// Read the 8042.
        /// </summary>
        /// <param name="port">
        /// 60h or 64h.
        /// </param>
        /// <returns>
        /// The 8042's byte.
        /// </returns>
        public byte ReadPort(uint port) => _chipset.KeyboardControllerRead(port, false);

        /// <summary>
        /// Read the 8042 without changing it, for the debugger.
        /// </summary>
        /// <param name="port">
        /// 60h or 64h.
        /// </param>
        /// <returns>
        /// The 8042's byte.
        /// </returns>
        public override byte PeekPort(uint port) => _chipset.KeyboardControllerRead(port, true);

        /// <summary>
        /// A write to the 8042, seen by the chipset first.
        /// </summary>
        /// <param name="port">
        /// 60h or 64h.
        /// </param>
        /// <param name="value">
        /// The byte written.
        /// </param>
        public void WritePort(uint port, byte value) => _chipset.KeyboardControllerWrite(port, value);

        /// <summary>
        /// Nothing of its own to reset; the state is the chipset's.
        /// </summary>
        public override void Reset()
        {
        }
    }
}
