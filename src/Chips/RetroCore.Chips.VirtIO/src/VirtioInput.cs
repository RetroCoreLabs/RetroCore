//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// References:
//   Virtual I/O Device (VIRTIO), "Input Device" chapter (device ID 18, eventq and statusq,
//   struct virtio_input_config and its select values, struct virtio_input_event, and the
//   device requirements on dropping events), read in the specification's source at revision
//   virtio-v1.4-cs01. Event types and codes are Linux evdev's, which the chapter names as the
//   reference (include/uapi/linux/input-event-codes.h).
//

using System;
using System.Collections.Generic;
using System.Text;

namespace RetroCore.Chips.VirtIO
{
    /// <summary>
    /// Raised when the driver sends a status event (keyboard LEDs and the like) on statusq.
    /// </summary>
    /// <param name="type">
    /// The evdev event type, for example EV_LED.
    /// </param>
    /// <param name="code">
    /// The event code, for example LED_CAPSL.
    /// </param>
    /// <param name="value">
    /// The value.
    /// </param>
    public delegate void VirtioInputStatus(ushort type, ushort code, uint value);

    /// <summary>
    /// The virtio-input device: one input device (a keyboard, a mouse or a tablet) that sends
    /// evdev events to the driver on eventq and takes status events back on statusq.
    /// </summary>
    /// <remarks>
    /// <para><b>Configuration</b></para>
    /// What the device reports is set when it is built: its name, serial, IDs, property bits,
    /// the codes it sends for each event type, and the range of each absolute axis. The driver
    /// writes select (byte 0) and subsel (byte 1) and reads size (byte 2) and the 128-byte union
    /// from byte 8. A select and subsel the device does not have give size 0.
    /// <para><b>Events</b></para>
    /// The host adds an update with <see cref="Send"/> calls and ends it with
    /// <see cref="Commit"/>, which adds EV_SYN SYN_REPORT. An update waits in a ring of
    /// <see cref="EventSlots"/> events until the driver has eventq buffers; each buffer takes one
    /// event, as Linux posts them. An update that does not fit in the ring is dropped whole, as
    /// the spec asks: a device should not drop single events out of one update.
    /// </remarks>
    public sealed class VirtioInput : IVirtioDevice
    {
        private readonly byte[] _name;
        private readonly byte[] _serial;
        private readonly byte[] _ids = new byte[8];
        private readonly byte[] _properties;
        private readonly Dictionary<int, byte[]> _eventBits = new Dictionary<int, byte[]>();
        private readonly Dictionary<int, byte[]> _absInfo = new Dictionary<int, byte[]>();
        private readonly ushort[] _types = new ushort[EventSlots];
        private readonly ushort[] _codes = new ushort[EventSlots];
        private readonly uint[] _values = new uint[EventSlots];
        private readonly ushort[] _openTypes = new ushort[EventSlots];
        private readonly ushort[] _openCodes = new ushort[EventSlots];
        private readonly uint[] _openValues = new uint[EventSlots];
        private readonly byte[] _event = new byte[EventSize];
        private byte _select;
        private byte _subsel;
        private byte[] _current = Array.Empty<byte>();
        private int _head;
        private int _count;
        private int _open;
        private bool _openOverflow;

        /// <summary>
        /// Device ID of an input device.
        /// </summary>
        public const uint InputDeviceId = 18;

        /// <summary>
        /// eventq: events from the device to the driver.
        /// </summary>
        public const int EventQueue = 0;

        /// <summary>
        /// statusq: status events from the driver to the device.
        /// </summary>
        public const int StatusQueue = 1;

        /// <summary>
        /// VIRTIO_INPUT_CFG_UNSET.
        /// </summary>
        public const byte SelectUnset = 0x00;

        /// <summary>
        /// VIRTIO_INPUT_CFG_ID_NAME.
        /// </summary>
        public const byte SelectName = 0x01;

        /// <summary>
        /// VIRTIO_INPUT_CFG_ID_SERIAL.
        /// </summary>
        public const byte SelectSerial = 0x02;

        /// <summary>
        /// VIRTIO_INPUT_CFG_ID_DEVIDS.
        /// </summary>
        public const byte SelectDeviceIds = 0x03;

        /// <summary>
        /// VIRTIO_INPUT_CFG_PROP_BITS.
        /// </summary>
        public const byte SelectPropertyBits = 0x10;

        /// <summary>
        /// VIRTIO_INPUT_CFG_EV_BITS.
        /// </summary>
        public const byte SelectEventBits = 0x11;

        /// <summary>
        /// VIRTIO_INPUT_CFG_ABS_INFO.
        /// </summary>
        public const byte SelectAbsInfo = 0x12;

        /// <summary>
        /// evdev EV_SYN.
        /// </summary>
        public const ushort EvSyn = 0x00;

        /// <summary>
        /// evdev SYN_REPORT, the code that ends an update.
        /// </summary>
        public const ushort SynReport = 0;

        /// <summary>
        /// evdev EV_KEY: keys and buttons; value 1 down, 0 up.
        /// </summary>
        public const ushort EvKey = 0x01;

        /// <summary>
        /// evdev EV_REL: relative motion.
        /// </summary>
        public const ushort EvRel = 0x02;

        /// <summary>
        /// evdev EV_ABS: absolute position.
        /// </summary>
        public const ushort EvAbs = 0x03;

        /// <summary>
        /// evdev EV_LED: indicator lights.
        /// </summary>
        public const ushort EvLed = 0x11;

        /// <summary>
        /// evdev EV_REP: autorepeat.
        /// </summary>
        public const ushort EvRep = 0x14;

        /// <summary>
        /// evdev BTN_LEFT.
        /// </summary>
        public const ushort BtnLeft = 0x110;

        /// <summary>
        /// evdev BTN_RIGHT.
        /// </summary>
        public const ushort BtnRight = 0x111;

        /// <summary>
        /// evdev BTN_MIDDLE.
        /// </summary>
        public const ushort BtnMiddle = 0x112;

        /// <summary>
        /// evdev ABS_X.
        /// </summary>
        public const ushort AbsX = 0x00;

        /// <summary>
        /// evdev ABS_Y.
        /// </summary>
        public const ushort AbsY = 0x01;

        /// <summary>
        /// evdev REL_WHEEL.
        /// </summary>
        public const ushort RelWheel = 0x08;

        /// <summary>
        /// evdev LED_NUML.
        /// </summary>
        public const ushort LedNumLock = 0x00;

        /// <summary>
        /// evdev LED_CAPSL.
        /// </summary>
        public const ushort LedCapsLock = 0x01;

        /// <summary>
        /// evdev LED_SCROLLL.
        /// </summary>
        public const ushort LedScrollLock = 0x02;

        /// <summary>
        /// BUS_VIRTUAL, the bustype of a virtual input device.
        /// </summary>
        public const ushort BusVirtual = 0x06;

        /// <summary>
        /// The largest X and Y a tablet from <see cref="CreateTablet"/> reports.
        /// </summary>
        public const uint TabletMax = 0x7FFF;

        /// <summary>
        /// How many events can wait for eventq buffers.
        /// </summary>
        public const int EventSlots = 256;

        /// <summary>
        /// Size of struct virtio_input_event: le16 type, le16 code, le32 value.
        /// </summary>
        public const int EventSize = 8;

        private const int UnionOffset = 8;
        private const int UnionSize = 128;
        private const int QueueSize = 64;

        /// <summary>
        /// Raised when an update waits and eventq should be walked again.
        /// </summary>
        public event VirtioQueueWaiting? OnQueueWaiting;

        /// <summary>
        /// Raised for each status event the driver sends.
        /// </summary>
        public event VirtioInputStatus? OnStatus;

        /// <summary>
        /// Builds the device.
        /// </summary>
        /// <param name="name">
        /// The name ID_NAME reports; ASCII, at most 128 bytes.
        /// </param>
        /// <param name="serial">
        /// The serial ID_SERIAL reports; ASCII, at most 128 bytes, empty for none.
        /// </param>
        /// <param name="busType">
        /// ID_DEVIDS bustype.
        /// </param>
        /// <param name="vendor">
        /// ID_DEVIDS vendor.
        /// </param>
        /// <param name="product">
        /// ID_DEVIDS product.
        /// </param>
        /// <param name="version">
        /// ID_DEVIDS version.
        /// </param>
        /// <param name="properties">
        /// The INPUT_PROP_* bitmap PROP_BITS reports; empty for none.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when a string or the bitmap is longer than 128 bytes.
        /// </exception>
        public VirtioInput(string name, string serial, ushort busType, ushort vendor, ushort product, ushort version,
                           ReadOnlySpan<byte> properties)
        {
            _name = Ascii(name, nameof(name));
            _serial = Ascii(serial, nameof(serial));
            if (properties.Length > UnionSize) throw new ArgumentException("A bitmap is at most 128 bytes.", nameof(properties));
            _properties = properties.ToArray();
            _ids[0] = (byte)busType;
            _ids[1] = (byte)(busType >> 8);
            _ids[2] = (byte)vendor;
            _ids[3] = (byte)(vendor >> 8);
            _ids[4] = (byte)product;
            _ids[5] = (byte)(product >> 8);
            _ids[6] = (byte)version;
            _ids[7] = (byte)(version >> 8);
        }

        /// <inheritdoc/>
        public uint DeviceId => InputDeviceId;

        /// <inheritdoc/>
        /// <remarks>
        /// The input device has no feature bits of its own.
        /// </remarks>
        public ulong DeviceFeatures => VirtioMmio.FeatureVersion1;

        /// <inheritdoc/>
        public int QueueCount => 2;

        /// <inheritdoc/>
        public ushort QueueSizeMax => QueueSize;

        /// <summary>
        /// Events waiting for eventq buffers.
        /// </summary>
        public int EventsWaiting => _count;

        /// <summary>
        /// Events handed to the driver since the device was built.
        /// </summary>
        public long EventsDelivered { get; private set; }

        /// <summary>
        /// Updates dropped because the ring had no room for them.
        /// </summary>
        public long UpdatesDropped { get; private set; }

        /// <summary>
        /// A keyboard: every key <see cref="EvdevKeyMap"/> knows, autorepeat done by the guest
        /// (EV_REP), and the Num, Caps and Scroll Lock LEDs the guest sets through statusq.
        /// </summary>
        /// <returns>
        /// The device.
        /// </returns>
        public static VirtioInput CreateKeyboard()
        {
            VirtioInput keyboard = new VirtioInput("RetroCore virtio keyboard", "", BusVirtual, 0, 1, 1, ReadOnlySpan<byte>.Empty);
            keyboard.SetEventCodes(EvKey, EvdevKeyMap.AllCodes);
            keyboard.SetEventCodes(EvRep, new ushort[] { 0 });
            keyboard.SetEventCodes(EvLed, new ushort[] { LedNumLock, LedCapsLock, LedScrollLock });
            return keyboard;
        }

        /// <summary>
        /// A tablet: an absolute pointer whose X and Y run from 0 to <see cref="TabletMax"/>
        /// across the whole screen, three buttons and a wheel.
        /// </summary>
        /// <returns>
        /// The device.
        /// </returns>
        public static VirtioInput CreateTablet()
        {
            VirtioInput tablet = new VirtioInput("RetroCore virtio tablet", "", BusVirtual, 0, 2, 1, ReadOnlySpan<byte>.Empty);
            tablet.SetEventCodes(EvKey, new ushort[] { BtnLeft, BtnRight, BtnMiddle });
            tablet.SetEventCodes(EvRel, new ushort[] { RelWheel });
            tablet.SetEventCodes(EvAbs, new ushort[] { AbsX, AbsY });
            tablet.SetAbsInfo(AbsX, 0, TabletMax, 0, 0, 0);
            tablet.SetAbsInfo(AbsY, 0, TabletMax, 0, 0, 0);
            return tablet;
        }

        /// <summary>
        /// Says which codes the device sends for one event type (EV_BITS).
        /// </summary>
        /// <param name="type">
        /// The evdev event type, for example EV_KEY.
        /// </param>
        /// <param name="codes">
        /// The codes; each sets its bit in the bitmap.
        /// </param>
        /// <exception cref="ArgumentException">
        /// Thrown when a code does not fit the 128-byte bitmap.
        /// </exception>
        public void SetEventCodes(ushort type, ReadOnlySpan<ushort> codes)
        {
            int highest = 0;
            for (int i = 0; i < codes.Length; i++)
            {
                if (codes[i] >= UnionSize * 8) throw new ArgumentException("Code " + codes[i] + " is past the 1024-bit bitmap.", nameof(codes));
                if (codes[i] > highest) highest = codes[i];
            }
            byte[] bitmap = new byte[codes.Length == 0 ? 0 : highest / 8 + 1];
            for (int i = 0; i < codes.Length; i++) bitmap[codes[i] / 8] |= (byte)(1 << (codes[i] % 8));
            _eventBits[type] = bitmap;
            Refresh();
        }

        /// <summary>
        /// Gives the range of one absolute axis (ABS_INFO).
        /// </summary>
        /// <param name="axis">
        /// The ABS_* code.
        /// </param>
        /// <param name="min">
        /// Smallest value.
        /// </param>
        /// <param name="max">
        /// Largest value.
        /// </param>
        /// <param name="fuzz">
        /// Noise filter size.
        /// </param>
        /// <param name="flat">
        /// Dead zone size.
        /// </param>
        /// <param name="resolution">
        /// Units per millimetre.
        /// </param>
        public void SetAbsInfo(ushort axis, uint min, uint max, uint fuzz, uint flat, uint resolution)
        {
            byte[] info = new byte[20];
            Put32(info, 0, min);
            Put32(info, 4, max);
            Put32(info, 8, fuzz);
            Put32(info, 12, flat);
            Put32(info, 16, resolution);
            _absInfo[axis] = info;
            Refresh();
        }

        /// <summary>
        /// Adds one event to the update being built.
        /// </summary>
        /// <param name="type">
        /// The evdev event type.
        /// </param>
        /// <param name="code">
        /// The event code.
        /// </param>
        /// <param name="value">
        /// The value; a negative relative motion is passed as its two's complement.
        /// </param>
        public void Send(ushort type, ushort code, uint value)
        {
            if (_open == EventSlots - 1)
            {
                // No room for this and the SYN: the whole update will be dropped.
                _openOverflow = true;
                return;
            }
            _openTypes[_open] = type;
            _openCodes[_open] = code;
            _openValues[_open] = value;
            _open++;
        }

        /// <summary>
        /// Ends the update with EV_SYN SYN_REPORT and queues it whole, or drops it whole when the
        /// ring has no room for it.
        /// </summary>
        public void Commit()
        {
            Send(EvSyn, SynReport, 0);
            int length = _open;
            bool overflow = _openOverflow;
            _open = 0;
            _openOverflow = false;
            if (overflow || _count + length > EventSlots)
            {
                UpdatesDropped++;
                return;
            }
            for (int i = 0; i < length; i++)
            {
                int slot = (_head + _count) % EventSlots;
                _types[slot] = _openTypes[i];
                _codes[slot] = _openCodes[i];
                _values[slot] = _openValues[i];
                _count++;
            }
            OnQueueWaiting?.Invoke(EventQueue);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Byte 0 select, byte 1 subsel, byte 2 size, bytes 3-7 reserved, then the union.
        /// </remarks>
        public byte ReadConfig(uint offset)
        {
            if (offset == 0) return _select;
            if (offset == 1) return _subsel;
            if (offset == 2) return (byte)_current.Length;
            if (offset < UnionOffset) return 0;
            uint at = offset - UnionOffset;
            return at < _current.Length ? _current[at] : (byte)0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Only select and subsel are writable.
        /// </remarks>
        public void WriteConfig(uint offset, byte value)
        {
            if (offset == 0) _select = value;
            else if (offset == 1) _subsel = value;
            else return;
            Refresh();
        }

        /// <inheritdoc/>
        public void AcceptFeatures(ulong features)
        {
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Waiting events and the update being built are dropped; select and subsel go to 0.
        /// </remarks>
        public void Reset()
        {
            _head = 0;
            _count = 0;
            _open = 0;
            _openOverflow = false;
            _select = SelectUnset;
            _subsel = 0;
            Refresh();
        }

        /// <inheritdoc/>
        public uint Process(int queue, VirtqChain chain)
        {
            return queue == EventQueue ? Deliver(chain) : Status(chain);
        }

        // One eventq buffer takes the oldest waiting event; with none, the buffer waits.
        private uint Deliver(VirtqChain chain)
        {
            if (_count == 0) return VirtioMmio.NotNow;
            if (chain.WritableLength < EventSize) return 0;
            int slot = _head;
            _head = (_head + 1) % EventSlots;
            _count--;
            _event[0] = (byte)_types[slot];
            _event[1] = (byte)(_types[slot] >> 8);
            _event[2] = (byte)_codes[slot];
            _event[3] = (byte)(_codes[slot] >> 8);
            Put32(_event, 4, _values[slot]);
            if (!chain.Write(0, _event)) return 0;
            EventsDelivered++;
            return EventSize;
        }

        // One statusq buffer holds one event from the driver.
        private uint Status(VirtqChain chain)
        {
            if (chain.ReadableLength < EventSize) return 0;
            Span<byte> e = stackalloc byte[EventSize];
            if (!chain.Read(0, e)) return 0;
            ushort type = (ushort)(e[0] | (e[1] << 8));
            ushort code = (ushort)(e[2] | (e[3] << 8));
            uint value = (uint)(e[4] | (e[5] << 8) | (e[6] << 16) | (e[7] << 24));
            OnStatus?.Invoke(type, code, value);
            return 0;
        }

        // The union for the current select and subsel; empty (size 0) when there is nothing.
        private void Refresh()
        {
            switch (_select)
            {
                case SelectName:
                    _current = _subsel == 0 ? _name : Array.Empty<byte>();
                    break;
                case SelectSerial:
                    _current = _subsel == 0 ? _serial : Array.Empty<byte>();
                    break;
                case SelectDeviceIds:
                    _current = _subsel == 0 ? _ids : Array.Empty<byte>();
                    break;
                case SelectPropertyBits:
                    _current = _subsel == 0 ? _properties : Array.Empty<byte>();
                    break;
                case SelectEventBits:
                    _current = _eventBits.TryGetValue(_subsel, out byte[]? bits) ? bits : Array.Empty<byte>();
                    break;
                case SelectAbsInfo:
                    _current = _absInfo.TryGetValue(_subsel, out byte[]? info) ? info : Array.Empty<byte>();
                    break;
                default:
                    _current = Array.Empty<byte>();
                    break;
            }
        }

        private static byte[] Ascii(string text, string parameter)
        {
            byte[] bytes = Encoding.ASCII.GetBytes(text);
            if (bytes.Length > UnionSize) throw new ArgumentException("A string is at most 128 bytes.", parameter);
            return bytes;
        }

        private static void Put32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)value;
            buffer[offset + 1] = (byte)(value >> 8);
            buffer[offset + 2] = (byte)(value >> 16);
            buffer[offset + 3] = (byte)(value >> 24);
        }
    }
}
