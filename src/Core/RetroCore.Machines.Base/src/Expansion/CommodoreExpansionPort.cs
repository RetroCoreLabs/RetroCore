//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Base.Expansion
{
    /// <summary>A processor write into the expansion I/O area <c>$DE00-$DFFF</c>.</summary>
    /// <param name="address">The full address written.</param>
    /// <param name="value">The byte written.</param>
    public delegate void CommodoreExpansionWrite(uint address, byte value);

    /// <summary>A processor read from the expansion I/O area <c>$DE00-$DFFF</c>.</summary>
    /// <param name="address">The full address read.</param>
    /// <returns>The byte the device puts on the bus.</returns>
    public delegate byte CommodoreExpansionRead(uint address);

    /// <summary>
    /// What a device plugged into the expansion port of a Commodore 64 or 128 can do to the
    /// machine. The machine implements this; the device gets it when it is plugged in.
    /// </summary>
    /// <remarks>
    /// Kept as small as the first device needs (a RAM expansion unit): reach the machine's
    /// memory while it holds the bus, pull the IRQ line. The I/O registers and the
    /// <c>$FF00</c> write come the other way, through <see cref="ICommodoreExpansionDevice"/>.
    ///
    /// Two views of the machine's memory:
    ///  - <see cref="ReadDmaRam"/> / <see cref="WriteDmaRam"/> reach RAM only, never a ROM or
    ///    an I/O chip, whatever the processor has banked in.
    ///  - <see cref="ReadDmaBanked"/> / <see cref="WriteDmaBanked"/> reach what the processor
    ///    has banked in at that moment: an I/O chip's register where the I/O chips are banked
    ///    in, a ROM (reads) where a ROM is banked in, RAM everywhere else. This is the view of
    ///    a RAM Expansion Unit. Sources: Commodore 128 Programmer's Reference Guide (1986),
    ///    BASIC 7.0 command FETCH: "The host BANK for the ROM and I/O configuration is selected
    ///    with the BANK command"; the 1750 clone user's guide, programmer's reference:
    ///    "without the FF00 option, I/O space would be enabled when DMA was initiated".
    ///
    /// In both views the RAM of the C128 is that of the 64 KB block MMU register <c>$D506</c>
    /// bits 6-7 select, the same block the VIC chip uses. Source: the same FETCH entry: "The
    /// DMA(VIC) RAM bank is selected by bits 6 and 7 of the RAM configuration register within
    /// the MMU($D506)."
    /// </remarks>
    public interface ICommodoreExpansionPort
    {
        /// <summary>Reads one byte of the machine's RAM as a device that holds the bus (DMA).</summary>
        /// <param name="address">The 16-bit address.</param>
        /// <returns>The RAM byte.</returns>
        byte ReadDmaRam(ushort address);

        /// <summary>Writes one byte of the machine's RAM as a device that holds the bus (DMA).</summary>
        /// <param name="address">The 16-bit address.</param>
        /// <param name="value">The byte to store.</param>
        void WriteDmaRam(ushort address, byte value);

        /// <summary>
        /// Reads one byte as a device that holds the bus (DMA), with the ROMs and I/O chips the
        /// processor has banked in at this moment: a read where an I/O chip is banked in reads
        /// that chip's register (with the side effects a processor read has).
        /// </summary>
        /// <param name="address">The 16-bit address.</param>
        /// <returns>The byte on the bus.</returns>
        byte ReadDmaBanked(ushort address);

        /// <summary>
        /// Writes one byte as a device that holds the bus (DMA), with the I/O chips the processor
        /// has banked in at this moment: a write where an I/O chip is banked in writes that
        /// chip's register; a write where a ROM is banked in goes to the RAM under it, as a
        /// processor write does.
        /// </summary>
        /// <param name="address">The 16-bit address.</param>
        /// <param name="value">The byte to store.</param>
        void WriteDmaBanked(ushort address, byte value);

        /// <summary>
        /// Pulls or lets go of the port's IRQ line. The line is shared with the machine's own
        /// chips: the processor sees an interrupt while anyone pulls it.
        /// </summary>
        /// <param name="asserted">True to pull the line low, false to let go.</param>
        void SetIrq(bool asserted);
    }

    /// <summary>A device for the expansion port of a Commodore 64 or 128.</summary>
    /// <remarks>
    /// Plug one in with the machine's <c>AttachExpansionDevice</c>. The port holds one device.
    /// </remarks>
    public interface ICommodoreExpansionDevice
    {
        /// <summary>The device was plugged in. It keeps <paramref name="port"/> for its RAM and IRQ calls.</summary>
        /// <param name="port">The machine's side of the port.</param>
        void PluggedIn(ICommodoreExpansionPort port);

        /// <summary>The device was pulled out. It must not call the port again.</summary>
        void Unplugged();

        /// <summary>The processor read <c>$DE00-$DFFF</c> with the I/O area banked in.</summary>
        /// <param name="address">The full address, <c>$DE00-$DFFF</c>.</param>
        /// <returns>The byte for the processor; <c>$FF</c> for an address the device does not answer.</returns>
        byte ReadIo(uint address);

        /// <summary>What <see cref="ReadIo"/> would give, for a debugger: nothing in the device changes.</summary>
        /// <param name="address">The full address, <c>$DE00-$DFFF</c>.</param>
        /// <returns>The byte.</returns>
        byte PeekIo(uint address);

        /// <summary>The processor wrote <c>$DE00-$DFFF</c> with the I/O area banked in.</summary>
        /// <param name="address">The full address, <c>$DE00-$DFFF</c>.</param>
        /// <param name="value">The byte written.</param>
        void WriteIo(uint address, byte value);

        /// <summary>
        /// The processor wrote address <c>$FF00</c>, whatever is mapped there (RAM on the C64,
        /// the MMU on the C128). The write itself has gone, or goes, to its normal target.
        /// </summary>
        /// <param name="value">The byte written.</param>
        void FF00Written(byte value);

        /// <summary>The machine was reset (the port's RESET line).</summary>
        void Reset();
    }

    /// <summary>
    /// The expansion port of a Commodore 64 or 128 as both machines share it: the I/O area
    /// <c>$DE00-$DFFF</c> and the one device plugged in.
    /// </summary>
    /// <remarks>
    /// Each machine's I/O block owns one of these and sends every access to
    /// <c>$DE00-$DFFF</c> here (<see cref="Read"/>, <see cref="Write"/>). Two ways to answer:
    ///  - the two hooks <see cref="OnExpansionRead"/> / <see cref="OnExpansionWrite"/>, set by
    ///    hand (the C64's cartridge code does this for bank-switched cartridges);
    ///  - a device, plugged in with <see cref="Attach"/>, which takes both hooks.
    /// With nothing answering, a read returns <see cref="OpenBus"/> and a write is dropped.
    /// </remarks>
    public sealed class CommodoreExpansionIo
    {
        // ── Constants ──

        /// <summary>First address of the expansion I/O area (I/O 1 starts here).</summary>
        public const uint FirstAddress = 0xDE00;

        /// <summary>Last address of the expansion I/O area (I/O 2 ends here).</summary>
        public const uint LastAddress = 0xDFFF;

        /// <summary>
        /// What a read returns with nothing on the port. CHOSEN: the value both machines'
        /// I/O blocks returned before; what a real machine's floating bus shows is not modelled.
        /// </summary>
        public const byte OpenBus = 0xFF;

        /// <summary>The address whose writes a device is told about (<see cref="NotifyFF00Written"/>).</summary>
        public const uint FF00Address = 0xFF00;

        // ── Properties ──

        /// <summary>Called for a write to <c>$DE00-$DFFF</c>; <see langword="null"/> = nobody listens.</summary>
        public CommodoreExpansionWrite? OnExpansionWrite { get; set; }

        /// <summary>Called for a read of <c>$DE00-$DFFF</c>; <see langword="null"/> = open bus.</summary>
        public CommodoreExpansionRead? OnExpansionRead { get; set; }

        /// <summary>
        /// Called for a debugger's look at <c>$DE00-$DFFF</c>; <see langword="null"/> when the read hook changes
        /// nothing and serves for both.
        /// </summary>
        public CommodoreExpansionRead? OnExpansionPeek { get; set; }

        /// <summary>The device plugged in, or <see langword="null"/>.</summary>
        public ICommodoreExpansionDevice? Device { get; private set; }

        // ── Public methods ──

        /// <summary>A processor read of <c>$DE00-$DFFF</c>.</summary>
        /// <param name="address">The full address.</param>
        /// <returns>The hook's byte, or <see cref="OpenBus"/>.</returns>
        public byte Read(uint address)
        {
            return OnExpansionRead != null ? OnExpansionRead(address) : OpenBus;
        }

        /// <summary>A debugger's look at <c>$DE00-$DFFF</c>.</summary>
        /// <param name="address">The full address.</param>
        /// <returns>The byte <see cref="Read"/> would return.</returns>
        public byte Peek(uint address)
        {
            return OnExpansionPeek != null ? OnExpansionPeek(address) : Read(address);
        }

        /// <summary>A processor write to <c>$DE00-$DFFF</c>.</summary>
        /// <param name="address">The full address.</param>
        /// <param name="value">The byte written.</param>
        public void Write(uint address, byte value)
        {
            OnExpansionWrite?.Invoke(address, value);
        }

        /// <summary>
        /// Plugs a device in, or pulls the present one out (<see langword="null"/>). The device
        /// in the port before is told it was pulled out; the new one gets both I/O hooks and the
        /// machine's side of the port.
        /// </summary>
        /// <param name="device">The device, or <see langword="null"/> for an empty port.</param>
        /// <param name="port">The machine's side of the port, handed to the device.</param>
        public void Attach(ICommodoreExpansionDevice? device, ICommodoreExpansionPort port)
        {
            if (port == null)
            {
                throw new ArgumentNullException(nameof(port));
            }

            ICommodoreExpansionDevice? old = Device;
            if (old != null)
            {
                Device = null;
                OnExpansionRead = null;
                OnExpansionPeek = null;
                OnExpansionWrite = null;
                port.SetIrq(false);      // a device that is gone cannot hold the line
                old.Unplugged();
            }

            if (device != null)
            {
                Device = device;
                OnExpansionRead = device.ReadIo;
                OnExpansionPeek = device.PeekIo;
                OnExpansionWrite = device.WriteIo;
                device.PluggedIn(port);
            }
        }

        /// <summary>Tells the device, if there is one, that the processor wrote <c>$FF00</c>.</summary>
        /// <param name="value">The byte written.</param>
        public void NotifyFF00Written(byte value)
        {
            Device?.FF00Written(value);
        }

        /// <summary>Passes a machine reset on to the device, if there is one.</summary>
        public void ResetDevice()
        {
            Device?.Reset();
        }
    }
}
