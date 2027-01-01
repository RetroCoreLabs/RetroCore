//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// The keys, their numbers and default values come from QEMU:
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/sparc/sun4m.c
//   Copyright (c) 2003-2005 Fabrice Bellard, MIT licence
//   https://gitlab.com/qemu-project/qemu/-/blob/master/hw/nvram/fw_cfg.c
//   Copyright (c) 2008 Gleb Natapov, MIT licence
// The licence text is in THIRD-PARTY-NOTICES.txt of this package.
//

using System.Text;

namespace RetroCore.Chips.Sun
{
    /*
        Firmware-config (fw_cfg) device — Sun-4m variant.

        The fw_cfg device exposes a small "virtual hardware" port at a known address and
        ASI so guest BIOS / firmware can ask the hypervisor for boot-time
        parameters (signature, RAM size, machine ID, kernel address, boot
        device, command line, ...). OpenBIOS-sparc32's entry.S writes the
        selector and then issues sequential byte reads of the data register
        to stream the bytes the selector represents.

        On Sun-4m the device is reached through SPARC ASI 0x2D
        (`CFG_ASI`):

            0x00000510  selector  — halfword write picks the active field
            0x00000512  data      — sequential byte reads stream the field

        OpenBIOS selects key 0, reads four bytes and expects the letters QEMU. It then
        reads RAM size, machine ID, kernel address and size and the other keys the
        same way.

        The selector indices come from
        `include/arch/common/fw_cfg.h`. We implement enough of them to
        satisfy OpenBIOS's startup probe. Anything we don't model returns
        zero.

        Multi-byte fields are encoded LITTLE-ENDIAN. The SIGNATURE
        is the exception — it's a four-character string returned in file
        order.
    */

    /// <summary>
    /// Firmware-config (fw_cfg) device — virtual hardware port that
    /// OpenBIOS-sparc32 expects to read boot parameters from.
    /// </summary>
    public sealed class Sun4mFwCfg
    {
        // fw_cfg selectors (subset OpenBIOS reads at boot).
        private const ushort FwCfgSignature = 0x00;     // "QEMU" — 4 bytes
        private const ushort FwCfgId = 0x01;            // 4 bytes LE — fw_cfg version (it returns 1; OpenBIOS arch_init freezes if != 1)
        private const ushort FwCfgRamSize = 0x03;       // 4 bytes LE — total RAM in bytes
        private const ushort FwCfgNbCpus = 0x05;        // 2 bytes LE — CPU count
        private const ushort FwCfgMachineId = 0x06;     // 2 bytes LE — sun4m variant ID byte
        private const ushort FwCfgKernelAddr = 0x07;    // 4 bytes LE — 0 = no kernel preloaded
        private const ushort FwCfgKernelSize = 0x08;    // 4 bytes LE
        private const ushort FwCfgKernelCmdline = 0x09; // string — NUL-terminated cmdline
        private const ushort FwCfgInitrdAddr = 0x0A;    // 4 bytes LE
        private const ushort FwCfgInitrdSize = 0x0B;    // 4 bytes LE
        private const ushort FwCfgBootDevice = 0x0C;    // 1 byte — boot disk hint
        // Key 0x0D is the number of NUMA nodes in QEMU's list, not a number of disk heads. The firmware of a Sun-4m does not read it.
        private const ushort FwCfgNbHeads = 0x0D;       // 2 bytes LE
        private const ushort FwCfgMaxCpus = 0x0F;       // 2 bytes LE

        // Sun-4m-specific keys (FW_CFG_ARCH_LOCAL = 0x8000) per
        // OpenBIOS shared fw_cfg.h.
        // OpenBIOS arch_init reads these to size the framebuffer.
        private const ushort FwCfgSun4mDepth = 0x8000;  // 2 bytes LE — bits per pixel
        private const ushort FwCfgSun4mWidth = 0x8001;  // 2 bytes LE — pixels wide
        private const ushort FwCfgSun4mHeight = 0x8002; // 2 bytes LE — pixels tall

        /// <summary>Total RAM size in bytes (set by the host machine).</summary>
        public uint RamSize { get; set; }

        /// <summary>CPU count (typically 1 for SS5; up to 4 for SS10/SS20).</summary>
        public ushort NumCpus { get; set; } = 1;

        /// <summary>Maximum CPUs the machine supports — typically same as <see cref="NumCpus"/> for single-CPU bring-up.</summary>
        public ushort MaxCpus { get; set; } = 1;

        /// <summary>Sun-4m machine-ID byte (low 8 bits used; per SunOS sys/sun4m/machid.h). Defaults to SS5 (0x80).</summary>
        public byte MachineId { get; set; } = 0x80;

        /// <summary>Boot device hint — 'c' = first disk, 'd' = CD-ROM, 'n' = network. Default 'c'.</summary>
        public byte BootDevice { get; set; } = (byte)'c';

        /// <summary>Kernel image load address (0 = no kernel preloaded; OpenBIOS will run the OBP prompt).</summary>
        public uint KernelAddr { get; set; }

        /// <summary>Kernel image size.</summary>
        public uint KernelSize { get; set; }

        /// <summary>Kernel command line (NUL-terminated).</summary>
        public string KernelCmdline { get; set; } = string.Empty;

        /// <summary>Initial ramdisk load address.</summary>
        public uint InitrdAddr { get; set; }

        /// <summary>Initial ramdisk size.</summary>
        public uint InitrdSize { get; set; }

        /// <summary>Number of heads — 1 for SS5 disk geometry..</summary>
        public ushort NumHeads { get; set; } = 1;

        /// <summary>Framebuffer depth in bits-per-pixel. default = 8 (cgthree-class).</summary>
        public ushort GraphicDepth { get; set; } = 8;

        /// <summary>Framebuffer width in pixels. Sun-4m default = 1024.</summary>
        public ushort GraphicWidth { get; set; } = 1024;

        /// <summary>Framebuffer height in pixels. Sun-4m default = 768.</summary>
        public ushort GraphicHeight { get; set; } = 768;

        /// <summary>Human-readable name for trace / debugger UIs.</summary>
        public string Name { get; set; } = "Sun4mFwCfg";

        // Internal state: current selector + cursor into the selector's data stream.
        private ushort _selector;
        private int _cursor;

        /// <summary>Construct a fresh fw_cfg device.</summary>
        public Sun4mFwCfg()
        {
            Reset();
        }

        /// <summary>Hardware reset — clears the selector and rewinds the read cursor.</summary>
        public void Reset()
        {
            _selector = FwCfgSignature;
            _cursor = 0;
        }

        /// <summary>Write the selector register (halfword write to <c>CFG_ADDR</c> at PA 0x510 via ASI 0x2D).</summary>
        public void WriteSelector(ushort selector)
        {
            _selector = selector;
            _cursor = 0;
        }

        /// <summary>Read the next byte of the currently-selected field's data stream. Returns 0 past the end of the field.</summary>
        public byte ReadDataByte()
        {
            byte b = SelectorByte(_selector, _cursor);
            _cursor++;
            return b;
        }

        /// <summary>
        /// Reads the byte the next <see cref="ReadDataByte"/> returns and leaves the cursor on it: a
        /// debugger looking at the data port must not eat a byte of the field.
        /// </summary>
        /// <returns>
        /// The byte, or 0 past the end of the field.
        /// </returns>
        public byte PeekDataByte() => SelectorByte(_selector, _cursor);

        // ── Selector → byte stream ──────────────────────────────────────

        private byte SelectorByte(ushort selector, int cursor)
        {
            switch (selector)
            {
                case FwCfgSignature:
                    return cursor switch
                    {
                        0 => (byte)'Q',
                        1 => (byte)'E',
                        2 => (byte)'M',
                        3 => (byte)'U',
                        _ => 0,
                    };
                case FwCfgId:
                    // OpenBIOS arch_init (openbios.c line 875-883) reads this
                    // and freezes if not == 1. It is the fw_cfg API
                    // version, always 1.
                    return LeByte(1u, cursor, 4);
                case FwCfgRamSize: return LeByte(RamSize, cursor, 4);
                case FwCfgNbCpus: return LeByte(NumCpus, cursor, 2);
                case FwCfgMaxCpus: return LeByte(MaxCpus, cursor, 2);
                case FwCfgMachineId: return LeByte(MachineId, cursor, 2);
                case FwCfgKernelAddr: return LeByte(KernelAddr, cursor, 4);
                case FwCfgKernelSize: return LeByte(KernelSize, cursor, 4);
                case FwCfgInitrdAddr: return LeByte(InitrdAddr, cursor, 4);
                case FwCfgInitrdSize: return LeByte(InitrdSize, cursor, 4);
                case FwCfgBootDevice: return cursor == 0 ? BootDevice : (byte)0;
                case FwCfgNbHeads: return LeByte(NumHeads, cursor, 2);
                case FwCfgSun4mDepth: return LeByte(GraphicDepth, cursor, 2);
                case FwCfgSun4mWidth: return LeByte(GraphicWidth, cursor, 2);
                case FwCfgSun4mHeight: return LeByte(GraphicHeight, cursor, 2);
                case FwCfgKernelCmdline:
                {
                    if (cursor >= KernelCmdline.Length) return 0;
                    return (byte)KernelCmdline[cursor];
                }
                default:
                    return 0;
            }
        }

        private static byte LeByte(uint value, int cursor, int byteCount)
            => cursor < byteCount ? (byte)((value >> (cursor * 8)) & 0xFF) : (byte)0;
    }
}
