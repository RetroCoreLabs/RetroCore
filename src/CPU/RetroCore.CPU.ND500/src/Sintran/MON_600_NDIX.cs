//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

#if SINTRAN_EMULATION

using System;
using System.IO;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500.Sintran
{
    /// <summary>
    /// SINTRAN III Monitor Call Emulation Layer for ND-500.
    /// Reference: SINTRAN III Monitor Calls (ND-860228.2 EN)
    /// </summary>
    public partial class SintranEmulation
    {
        // ── feinit response (init_rpk) field layout, byte-packed per if.h ───────────────────
        // completion@0(2) howto@2(4) rootdev@6(4) condev@10(2) spst@12(4) scont@16(4)
        // sndix@20(4) stext@24(4) sdata@28(4) sstack@32(4) sfree@36(4) sbuffer@40(4)
        // sphys@44(4) private@48(4) cputype@52(2) s3_vers@54(2) sharedseg@56(4)
        // contigno@60(2) pageno@62(2) booted@64(256) ; total 320. Big-endian.
        /// <summary>Size of the NDIX feinit response packet (init_rpk), in bytes.</summary>
        private const int InitRpkSize = 320;

        // Physical memory model (D1: full 16 MB MPM5).
        /// <summary>Emulated ND-500 physical memory size: 16 MB.</summary>
        private const uint NdixMemBytes = 0x01000000;
        /// <summary>First free ND-500-relative physical byte (1 MB).</summary>
        private const uint NdixSfreeByte = 0x00100000;

        /// <summary>
        /// The ND-100 physical byte address of ND-500 physical 0.
        /// </summary>
        /// <remarks>
        /// MUST be non-zero: the kernel's _dton (locore.c:1476) treats private==0 as "ND-100 layout
        /// unknown" and returns 0 for every dton(), which zeroes disk DMA physaddr.
        /// scont/sphys/sfree/sbuffer are reported ND-100-ABSOLUTE (base+off) so the kernel's
        /// (x - private) formulas (firstaddr machdep.c:205, mem.c:70) recover the ND-500-relative
        /// value; every memory total is a difference, so the base cancels. Packet/DMA inversion:
        /// ND-500 phys byte = (word &lt;&lt; 1) - private (confirmed by trap.c:1232). Response
        /// seg/phys fields are ND-100 WORD addresses (kernel htob = &lt;&lt;1); `private` itself is
        /// stored in BYTES (machdep.c:827, no htob).
        /// </remarks>
        private const uint NdixPrivateBase = 0x00010000;

        /// <summary>Kernel text segment (virtual KVA).</summary>
        private const uint NdixKernelTextSeg = 0x08000000;
        /// <summary>Kernel data segment (virtual KVA).</summary>
        private const uint NdixKernelDataSeg = 0x10000000;
        /// <summary>Kernel stack segment (virtual KVA).</summary>
        private const uint NdixKernelStackSeg = 0xE8000000;
        /// <summary>Physical Segment Table segment.</summary>
        private const uint NdixKernelPstSeg = 0x30000000;
        /// <summary>NDIX shared segment.</summary>
        private const uint NdixKernelSharedSeg = 0x30000000;
        /// <summary>CPU model reported to the NDIX kernel (5 = ND-500).</summary>
        private const ushort NdixCpuType = 5;
        /// <summary>SINTRAN version reported to the NDIX kernel (III v3.0).</summary>
        private const ushort NdixSintranVersion = 0x0300;

        // NDIX shared-segment console-output global (_cout, locore.s). fewcon() stores the char as
        // a 32-bit long before the FE_WCON call; big-endian low byte = _cout+3.
        /// <summary>Address of the NDIX shared-segment console-output global (_cout).</summary>
        private const uint NdixCoutAddr = 0x30001048;
        /// <summary>Byte holding the character written by fewcon().</summary>
        private const uint NdixCoutCharByte = NdixCoutAddr + 3;

        // Async I/O completion: the real ND-100 signals completion by queuing an int_descr on the
        // shared IPL record's ip_next. int_descr (icb.h:16, byte-packed 22 bytes) lives in the
        // iplrec slack at 0x30001010 (iplrec is 0x30001000..~+10, clockrec starts 0x30001040).
        /// <summary>Shared-segment IPL record.</summary>
        private const uint NdixIplRecVaddr = 0x30001000;
        /// <summary>Interrupt descriptor, in the IPL-record slack.</summary>
        private const uint NdixIntDescrVaddr = 0x30001010;
        /// <summary>Disk interrupt priority level (icb.h:81).</summary>
        private const ushort NdixIplDk = 4;
        /// <summary>Generic device number for DISK; dispatch uses drvtab[gen-1].</summary>
        private const ushort NdixGenDisk = 1;

        /// <summary>Root-disk sector size, DEV_BSIZE (param.h:144).</summary>
        private const uint NdixSectorSize = 1024;

        /// <summary>Backing root-disk image, opened lazily from NDIX_DISK_IMAGE.</summary>
        private FileStream _ndixDiskImage;
        /// <summary>Whether opening the backing image has been attempted.</summary>
        private bool _ndixDiskImageTried;
        /// <summary>Set once FE_INIT has run, as an ordinal fallback if FE-code decode is wrong.</summary>
        private bool _ndixFeinitCompleted;
        /// <summary>Sequence counter for the fecall diagnostic log.</summary>
        private int _ndixFecallSeq;

        /// <summary>
        /// NDIX - NDIX front-end (fecall) support
        /// Code 600B (octal) = 384 decimal
        ///
        /// Services the ND-100 side of the NDIX front-end gateway: the kernel issues
        /// callg $0xf8000180 (0x180 = 600 octal = MON 600B = decimal 384; see kernel locore.c
        /// _fecall / _feinit_fecall / _feexit_fecall). The FE function code in arg[1] selects the
        /// operation.
        ///
        /// Argument order fexxx(dev, req, rpk, cpk):
        ///   arg0 = device  (gen &lt;&lt; 16 | sub)
        ///   arg1 = request (FE_code | qual &lt;&lt; 16)
        ///   arg2 = response packet
        ///   arg3 = command packet
        /// </summary>
        /// <remarks>
        /// <para>
        /// Address models (verified from kernel machine/locore.c + if.h):
        /// FE_INIT via _feinit_fecall does `go fe2`, which SKIPS translation, so its packet
        /// pointers are RAW VIRTUAL BYTE addresses - use the ordinary (MMU) accessors. All other
        /// calls go via _fecall, where pointers are ND-100 WORD addresses and the ND-500 byte
        /// address is (word &lt;&lt; 1) - private - use the PHYSICAL accessors. In both cases the
        /// arguments themselves are passed BY ADDRESS, so the value is read from arg_addresses[i].
        /// </para>
        /// <para>
        /// The full per-code contract (packets, field offsets, sync vs async, valid devices) is in
        /// Reference-Manuals/"List of special commands for communicating with SINTRAN III.md"
        /// (feinit p.12-13, feidev p.9-11, feopen p.14-15, feread p.17-18, fewcon p.19,
        /// feexit p.7-8).
        /// </para>
        /// <para>Ported from nd500x external/ndmonlib mon_600B_NDIX.c.</para>
        /// </remarks>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        internal MonitorCallResult NDIX(uint argCount, uint[] argAddresses)
        {
            if (argCount < 3 || argAddresses == null || argAddresses.Length < 3)
            {
                Logger.Log("MON 600B [NDIX]: ERROR - not enough arguments", Logger.LogLevel.Warning);
                return new MonitorCallResult(success: false, kFlag: true);
            }

            // Decode device + FE code (args by-address; value = deref).
            uint deviceType = 0;
            uint feCode = 0;
            if (argCount >= 2)
            {
                deviceType = (ReadMemory32(argAddresses[0]) >> 16) & 0xFFFF;
                feCode = ReadMemory32(argAddresses[1]) & 0xFFFF;
            }
            NdixLogFecallDetail(argCount, argAddresses, deviceType, feCode);

            // Dispatch. FE_INIT is the very first call; the ordinal guard is a fallback in case
            // decode is ever wrong. Console writes stay on the fast path.
            if (feCode == 0x1 || !_ndixFeinitCompleted)
            {
                _ndixFeinitCompleted = true;
                return NdixFeInit(argAddresses);
            }
            if (feCode == 0x8) return NdixFeWcon(argCount, argAddresses);
            if (feCode == 0x2) return NdixFeIdev(argAddresses, deviceType);
            if (feCode == 0x3) return NdixFeOpen(argAddresses);
            if (feCode == 0x5) return NdixFeRead(argAddresses);

            // Unimplemented FE codes fall through here (Phase C). Per the SINTRAN comms manual the
            // still-missing ones are:
            //   FE_CLOS(0x4): close a sub-device.
            //   FE_RCON(0x6): sync read of 1 console byte (INBT-like).
            //   FE_WRIT(0x7): ND-500 phys mem -> device, async + completion interrupt.
            //   FE_DCTL(0x9): non-I/O control (baud rate / tape spacing / xmsg kick).
            //   FE_EXIT(0xb): shutdown/reboot NDIX - the manual says it NEVER returns and prints
            //                 its message on both consoles. We return success, so the guest runs
            //                 past the callg (benign at boot, wrong at real shutdown).
            //   FE_ERRM(0xe): send an NDIX error code to the ND-100.
            // (FE_IDEV's CLOCK sub-device case only writes completion=0; the manual p.11 requires
            // returning s3_date and starting the 40 ms interrupt tick - not yet done.)
            // Returning success keeps the guest running so the next call is visible.
            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>Store a big-endian 16-bit value into a byte buffer.</summary>
        private static void NdixPut16(byte[] b, int off, ushort v)
        {
            b[off] = (byte)(v >> 8);
            b[off + 1] = (byte)v;
        }

        /// <summary>Store a big-endian 32-bit value into a byte buffer.</summary>
        private static void NdixPut32(byte[] b, int off, uint v)
        {
            b[off] = (byte)(v >> 24);
            b[off + 1] = (byte)(v >> 16);
            b[off + 2] = (byte)(v >> 8);
            b[off + 3] = (byte)v;
        }

        /// <summary>Convert an ND-500 byte address to an ND-100 word address.</summary>
        private static uint NdixW(uint byteAddress) => byteAddress >> 1;

        /// <summary>
        /// FE_INIT (feinit): build and deliver the 320-byte init_rpk the NDIX kernel needs to
        /// bootstrap.
        /// </summary>
        /// <remarks>
        /// This deliberately IGNORES the feinit COMMAND packet (arg[3]) inputs the manual (p.13)
        /// defines - the interrupt vector / error vector fields. The async I/O path
        /// (<see cref="NdixPostDiskInterrupt"/>) instead uses the FIXED shared-segment addresses
        /// NdixIplRecVaddr / NdixIntDescrVaddr, which only works because the NDIX shared-segment
        /// layout is constant. If a build ever relocates that layout, read intvec/errvec from the
        /// command packet here instead.
        /// </remarks>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        private MonitorCallResult NdixFeInit(uint[] argAddresses)
        {
            Logger.Log("MON 600B [NDIX]: FE_INIT (feinit)", Logger.LogLevel.Machine);

            // feinit skips address translation: arg[2] deref = VIRTUAL byte address of init_rpk.
            uint respAddr = ReadMemory32(argAddresses[2]);

            byte[] buf = new byte[InitRpkSize];
            NdixPut16(buf, 0, 0);                                       // completion = OK
            NdixPut32(buf, 2, 0);                                       // howto
            NdixPut32(buf, 6, 0);                                       // rootdev = di0 (maj0 min0)
            NdixPut16(buf, 10, 0);                                      // condev = console
            NdixPut32(buf, 12, NdixW(NdixKernelPstSeg));                // spst
            NdixPut32(buf, 16, NdixW(NdixPrivateBase));                 // scont = ND-100 base
            NdixPut32(buf, 20, 0);                                      // sndix
            NdixPut32(buf, 24, NdixW(NdixKernelTextSeg));               // stext (virtual KVA)
            NdixPut32(buf, 28, NdixW(NdixKernelDataSeg));               // sdata (virtual KVA)
            NdixPut32(buf, 32, NdixW(NdixKernelStackSeg));              // sstack (virtual KVA)
            NdixPut32(buf, 36, NdixW(NdixPrivateBase + NdixSfreeByte)); // sfree   (ND-100 absolute)
            NdixPut32(buf, 40, NdixW(NdixPrivateBase + NdixSfreeByte)); // sbuffer (ND-100 absolute)
            NdixPut32(buf, 44, NdixW(NdixPrivateBase + NdixMemBytes));  // sphys   (ND-100 absolute)
            NdixPut32(buf, 48, NdixPrivateBase);                        // private (BYTES, non-zero)
            NdixPut16(buf, 52, NdixCpuType);                            // cputype
            NdixPut16(buf, 54, NdixSintranVersion);                     // s3_vers
            NdixPut32(buf, 56, NdixW(NdixKernelSharedSeg));             // sharedseg
            NdixPut16(buf, 60, 0);                                      // contigno
            NdixPut16(buf, 62, 0);                                      // pageno

            // booted = "(SYSTEM)VMUNIX"
            const string booted = "(SYSTEM)VMUNIX";
            for (int i = 0; i < booted.Length; i++)
            {
                buf[64 + i] = (byte)booted[i];
            }

            for (int i = 0; i < InitRpkSize; i++)
            {
                WriteMemory8(respAddr + (uint)i, buf[i]);
            }

            Logger.Log($"MON 600B [NDIX]: feinit response -> 0x{respAddr:X8} (realmem={NdixMemBytes / 2048} pages, 16MB, private=0x{NdixPrivateBase:X8})", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// FE_WCON: write one character to the console, taken from the NDIX shared-segment _cout
        /// global rather than from a packet.
        /// </summary>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        private MonitorCallResult NdixFeWcon(uint argCount, uint[] argAddresses)
        {
            byte ch = ReadMemory8(NdixCoutCharByte);
            WriteCharToDevice(1, ch);

            if (argCount >= 3 && argAddresses.Length >= 3)
            {
                uint resp = ReadMemory32(argAddresses[2]);
                WriteMemory16(resp, 0);   // completion = 0 (best effort)
            }

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Physical byte address of the packet whose ND-100 word pointer is arg[<paramref name="index"/>].
        /// </summary>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <param name="index">Argument index holding the packet pointer.</param>
        /// <returns>ND-500 physical byte address of the packet.</returns>
        /// <remarks>
        /// _fecall (locore.c:227) converts each packet pointer to an ND-100 WORD address:
        /// b.28 = (phyladr(*resp) + _private) / 2. So the ND-500 physical byte address of a packet
        /// is (word &lt;&lt; 1) - _private, and feinit reports _private = NdixPrivateBase. The
        /// manual (feinit p.12) says all calls EXCEPT feinit relocate ND-500 phys by 'private'.
        /// </remarks>
        private uint NdixPacketPhys(uint[] argAddresses, int index)
        {
            uint word = ReadMemory32(argAddresses[index]);
            return (word << 1) - NdixPrivateBase;
        }

        /// <summary>Store a big-endian 16-bit value at a PHYSICAL address.</summary>
        private void NdixPhysPut16(uint phys, ushort v)
        {
            _cpu.WritePhysicalByteForMonitor(phys, (byte)(v >> 8));
            _cpu.WritePhysicalByteForMonitor(phys + 1, (byte)v);
        }

        /// <summary>Store a big-endian 32-bit value at a PHYSICAL address.</summary>
        private void NdixPhysPut32(uint phys, uint v)
        {
            _cpu.WritePhysicalByteForMonitor(phys, (byte)(v >> 24));
            _cpu.WritePhysicalByteForMonitor(phys + 1, (byte)(v >> 16));
            _cpu.WritePhysicalByteForMonitor(phys + 2, (byte)(v >> 8));
            _cpu.WritePhysicalByteForMonitor(phys + 3, (byte)v);
        }

        /// <summary>Read a big-endian 16-bit value from a PHYSICAL address.</summary>
        private ushort NdixPhysGet16(uint phys)
        {
            return (ushort)((_cpu.ReadPhysicalByteForMonitor(phys) << 8)
                          | _cpu.ReadPhysicalByteForMonitor(phys + 1));
        }

        /// <summary>Read a big-endian 32-bit value from a PHYSICAL address.</summary>
        private uint NdixPhysGet32(uint phys)
        {
            return ((uint)_cpu.ReadPhysicalByteForMonitor(phys) << 24)
                 | ((uint)_cpu.ReadPhysicalByteForMonitor(phys + 1) << 16)
                 | ((uint)_cpu.ReadPhysicalByteForMonitor(phys + 2) << 8)
                 | _cpu.ReadPhysicalByteForMonitor(phys + 3);
        }

        /// <summary>
        /// FE_IDEV (initialise device).
        /// </summary>
        /// <remarks>
        /// diattach() (di.c:120) requires completion=0 and subdevc&gt;0 before it will set up
        /// ditab[]/format[] for the sub-devices; without it diopen()/diread() run on an
        /// uninitialised sub_device (garbage packets). Response variant is by device type (if.h):
        /// generic/disk idev_rpk_xxxx { short completion@0; short subdevc@2; }; term
        /// idev_rpk_term { short completion@0; long locdevm@2; short remdevc@6; }; clock
        /// idev_rpk_clock { short completion@0; struct s3_date now@2; }. DISK reports 1 sub-device
        /// (root di0); other devices report completion=0 with their variant left zeroed until
        /// needed.
        /// </remarks>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <param name="deviceType">Generic device number from arg0.</param>
        /// <returns>The monitor call result.</returns>
        private MonitorCallResult NdixFeIdev(uint[] argAddresses, uint deviceType)
        {
            uint respPhys = NdixPacketPhys(argAddresses, 2);
            NdixPhysPut16(respPhys + 0, 0);                       // completion = OK
            if (deviceType == 1)                                  // DISK
            {
                NdixPhysPut16(respPhys + 2, 1);                   // subdevc = 1 (di0)
            }

            Logger.Log($"MON 600B [NDIX]: FE_IDEV dev={deviceType} -> completion=0{(deviceType == 1 ? " subdevc=1" : "")}", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// FE_OPEN (disk): report a valid disk-type code so diopen() (di.c:166) succeeds.
        /// </summary>
        /// <remarks>
        /// devsiz is an INDEX into dist[] (disizes.c): 1 = dio70, logical partitions (ptype 0, no
        /// BSD_PART bit). frmsiz/secsiz mirror dist[1].
        /// open_rpk_disk: completion@0(2) devsiz@2(4) frmsiz@6(4) secsiz@10(2).
        /// </remarks>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        private MonitorCallResult NdixFeOpen(uint[] argAddresses)
        {
            uint cmdPhys = NdixPacketPhys(argAddresses, 3);
            uint respPhys = NdixPacketPhys(argAddresses, 2);
            ushort format = NdixPhysGet16(cmdPhys + 0);           // open_cpk_disk.format

            NdixPhysPut16(respPhys + 0, 0);        // completion = OK
            NdixPhysPut32(respPhys + 2, 1);        // devsiz = dist[1] dio70
            NdixPhysPut32(respPhys + 6, 69530);    // frmsiz = dist[1].dsize
            NdixPhysPut16(respPhys + 10, 1024);    // secsiz = 1024

            Logger.Log($"MON 600B [NDIX]: FE_OPEN(disk) cmd@0x{cmdPhys:X8} format={format} -> devsiz=1 frmsiz=69530 secsiz=1024", Logger.LogLevel.Machine);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Close and forget any open root-disk image, so the next <see cref="NdixDiskImage"/> call
        /// re-opens from whatever path is configured now.
        /// </summary>
        /// <remarks>
        /// Called by <c>SetConfigValue("ndix_disk_image", ...)</c>. Without it the one-shot
        /// <c>_ndixDiskImageTried</c> latch would accept a mid-run path change and then silently
        /// keep serving the old file - a setting that appears to apply and does not, which is the
        /// exact failure mode the configuration migration exists to remove.
        /// </remarks>
        private void CloseNdixDiskImage()
        {
            if (_ndixDiskImage != null)
            {
                try
                {
                    _ndixDiskImage.Dispose();
                }
                catch (IOException)
                {
                    // Closing a file we are abandoning anyway must never take the machine down.
                }
                _ndixDiskImage = null;
            }
            _ndixDiskImageTried = false;
        }

        /// <summary>
        /// Backing root-disk image for MON 600B NDIX.
        /// </summary>
        /// <returns>The open image stream, or null when none is configured or it cannot be opened.</returns>
        /// <remarks>
        /// The path comes from the <c>ndix_disk_image</c> configuration key (settable from an .ini
        /// or the command line via <c>Config ndix_disk_image</c> followed by the path), falling back to the
        /// deprecated NDIX_DISK_IMAGE environment variable. See SintranEmulation.Config.cs.
        /// </remarks>
        private FileStream NdixDiskImage()
        {
            if (!_ndixDiskImageTried)
            {
                _ndixDiskImageTried = true;
                string path = ResolveNdixDiskImagePath();
                if (!string.IsNullOrEmpty(path))
                {
                    try
                    {
                        _ndixDiskImage = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
                        Logger.Log($"MON 600B [NDIX]: root disk image = {path}", Logger.LogLevel.Machine);
                    }
                    catch (IOException)
                    {
                        try
                        {
                            _ndixDiskImage = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                            Logger.Log($"MON 600B [NDIX]: root disk image = {path} (read-only)", Logger.LogLevel.Machine);
                        }
                        catch (IOException ex)
                        {
                            Logger.Log($"MON 600B [NDIX]: cannot open ndix_disk_image={path}: {ex.Message}", Logger.LogLevel.Warning);
                        }
                    }
                }
                else
                {
                    // NAME THE FIX, NOT JUST THE SYMPTOM. Serving zeros for every disk read is
                    // indistinguishable from a disk full of zeros, so this warning is the only
                    // thing standing between an unconfigured image and a run that looks like it
                    // worked. Say how to set it.
                    Logger.Log(
                        "MON 600B [NDIX]: no root disk image configured - disk reads serve zeros. "
                        + "Set one with \"Config ndix_disk_image <path>\".",
                        Logger.LogLevel.Warning);
                }
            }
            return _ndixDiskImage;
        }

        /// <summary>
        /// FE_READ (disk): DMA <c>nbytes</c> from the backing image at devaddr*1024 into the guest
        /// physical address given by the ND-100-word physaddr in the command packet.
        /// </summary>
        /// <remarks>
        /// read_cpk_disk: nbytes@0(4) physaddr@4(4, ND-100 word) devaddr@8(4).
        /// read_rpk_xxxx per if.h 3.7: completion@0(2) status@2(2) nbytes@4(4). NOTE: the manual
        /// (feread p.18) shows status as 4 bytes with nbytes@6 - it DISAGREES with if.h. Match
        /// if.h, the ABI the NDIX kernel actually reads back, NOT the manual.
        /// </remarks>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <returns>The monitor call result.</returns>
        private MonitorCallResult NdixFeRead(uint[] argAddresses)
        {
            uint cmdPhys = NdixPacketPhys(argAddresses, 3);
            uint respPhys = NdixPacketPhys(argAddresses, 2);

            uint nbytes = NdixPhysGet32(cmdPhys + 0);
            uint physw = NdixPhysGet32(cmdPhys + 4);
            uint devaddr = NdixPhysGet32(cmdPhys + 8);
            uint dmaPhys = (physw << 1) - NdixPrivateBase;

            FileStream fp = NdixDiskImage();
            uint got = 0;

            if (fp != null && nbytes <= (16u << 20))
            {
                byte[] buf = System.Buffers.ArrayPool<byte>.Shared.Rent((int)(nbytes == 0 ? 1 : nbytes));
                try
                {
                    fp.Seek((long)devaddr * NdixSectorSize, SeekOrigin.Begin);
                    int read = 0;
                    while (read < (int)nbytes)
                    {
                        int n = fp.Read(buf, read, (int)nbytes - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    got = (uint)read;
                }
                catch (IOException ex)
                {
                    Logger.Log($"MON 600B [NDIX]: FE_READ image error: {ex.Message}", Logger.LogLevel.Warning);
                }

                for (uint i = 0; i < nbytes; i++)
                {
                    _cpu.WritePhysicalByteForMonitor(dmaPhys + i, i < got ? buf[i] : (byte)0);
                }
                System.Buffers.ArrayPool<byte>.Shared.Return(buf);
            }
            else
            {
                for (uint i = 0; i < nbytes; i++)
                {
                    _cpu.WritePhysicalByteForMonitor(dmaPhys + i, 0);
                }
            }

            NdixPhysPut16(respPhys + 0, 0);        // completion = OK
            NdixPhysPut16(respPhys + 2, 0);        // status
            NdixPhysPut32(respPhys + 4, nbytes);   // bytes transferred

            Logger.Log($"MON 600B [NDIX]: FE_READ(disk) devaddr={devaddr}(off=0x{(ulong)devaddr * NdixSectorSize:X}) nbytes={nbytes} -> dma_phys=0x{dmaPhys:X8} got={got}", Logger.LogLevel.Machine);

            // Async completion: post the I/O interrupt so diintr() -> biodone() wakes the blocked
            // reader. Sub-device = low 16 bits of the device arg (DISK<<16|sub); response packet
            // word address = the arg[2] value.
            ushort sub = (ushort)(ReadMemory32(argAddresses[0]) & 0xFFFF);
            uint respWord = ReadMemory32(argAddresses[2]);
            NdixPostDiskInterrupt(sub, respWord);

            return new MonitorCallResult(success: true, kFlag: false);
        }

        /// <summary>
        /// Post an async disk-completion interrupt to the ND-500, the way the real ND-100 does.
        /// </summary>
        /// <remarks>
        /// The ND-100 signals async completion by queuing an int_descr on the shared IPL record's
        /// ip_next; the ND-500 kernel's splx() (locore.c:1413) polls ip_next on every ipl change
        /// and, since the idle loop spins on spl0() (swtch.c:183
        /// <c>while(_ffs(whichqs)==-1) spl0();</c>), picks it up almost immediately:
        /// splx4 -&gt; intvec -&gt; dispatch (trap.c:602) -&gt; (*drvtab[gen-1].fr_intr)(sub) =
        /// diintr(sub) (di.c:494) -&gt; biodone(). diintr reads the completion from
        /// ditab[sub].sd_apkt, which FE_READ has already filled.
        /// <para>
        /// We write into the shared segment via the virtual (MMU) accessors, big-endian. ip_next is
        /// an ND-100 word address: intvec converts byte = word&lt;&lt;1 - shseg + sharebase, with
        /// shseg=0x30000800 and sharebase=0x30000000, so word = (byte + 0x800) &gt;&gt; 1.
        /// </para>
        /// </remarks>
        /// <param name="sub">Sub-device number.</param>
        /// <param name="respWord">ND-100 word address of the response packet.</param>
        private void NdixPostDiskInterrupt(ushort sub, uint respWord)
        {
            uint d = NdixIntDescrVaddr;
            WriteMemory32(d + 0, 0xFFFFFFFF);      // id_next = -1 (end)
            WriteMemory16(d + 4, NdixIplDk);       // id_ipl
            WriteMemory16(d + 6, 0);               // id_s3add
            WriteMemory16(d + 8, 0);               // id_s3dev
            WriteMemory16(d + 10, NdixGenDisk);    // id_gen_dev = DISK
            WriteMemory16(d + 12, sub);            // id_sub_dev
            WriteMemory16(d + 14, 0);              // id_flag
            WriteMemory16(d + 16, 0x5);            // id_s3func = FE_READ
            WriteMemory32(d + 18, respWord);       // id_resp_pkt

            // Link it: iplrec.ip_next = ND-100 word address of the int_descr.
            uint ipNextWord = (NdixIntDescrVaddr + 0x800u) >> 1;   // = 0x18000C08
            WriteMemory32(NdixIplRecVaddr + 0, ipNextWord);

            Logger.Log($"MON 600B [NDIX]: posted disk interrupt (sub={sub} ipl={NdixIplDk} ip_next=0x{ipNextWord:X8})", Logger.LogLevel.Machine);
        }

        /// <summary>Human-readable FE function-code name, for the diagnostic log.</summary>
        private static string NdixFeName(uint code)
        {
            switch (code)
            {
                case 0x1: return "FE_INIT";
                case 0x2: return "FE_IDEV";
                case 0x3: return "FE_OPEN";
                case 0x4: return "FE_CLOS";
                case 0x5: return "FE_READ";
                case 0x6: return "FE_RCON";
                case 0x7: return "FE_WRIT";
                case 0x8: return "FE_WCON";
                case 0x9: return "FE_DCTL";
                case 0xb: return "FE_EXIT";
                case 0xe: return "FE_ERRM";
                default: return "FE_???";
            }
        }

        /// <summary>Human-readable generic device name, for the diagnostic log.</summary>
        private static string NdixDevName(uint d)
        {
            switch (d)
            {
                case 0: return "FAULT";
                case 1: return "DISK";
                case 2: return "TAPE";
                case 3: return "TERM_IN";
                case 4: return "TERM_OUT";
                case 5: return "CLOCK";
                case 6: return "GTRAP";
                case 7: return "XMSG";
                case 8: return "SIINTR";
                default: return "DEV?";
            }
        }

        /// <summary>Log one fecall, skipping the very chatty console writes.</summary>
        /// <param name="argCount">Number of arguments supplied by the caller.</param>
        /// <param name="argAddresses">Addresses of the caller's argument words.</param>
        /// <param name="deviceType">Generic device number.</param>
        /// <param name="feCode">FE function code.</param>
        private void NdixLogFecallDetail(uint argCount, uint[] argAddresses, uint deviceType, uint feCode)
        {
            _ndixFecallSeq++;
            if (feCode == 0x8) return;   // skip FE_WCON

            Logger.Log($"FECALL #{_ndixFecallSeq}  dev={deviceType}({NdixDevName(deviceType)}) fe=0x{feCode:x}({NdixFeName(feCode)}) argc={argCount}", Logger.LogLevel.Machine);

            if (argCount >= 4 && argAddresses.Length >= 4)
            {
                uint rp = ReadMemory32(argAddresses[2]);
                uint cp = ReadMemory32(argAddresses[3]);
                Logger.Log($"   respptr=0x{rp:X8} cmdptr=0x{cp:X8}", Logger.LogLevel.Machine);
            }
        }
    }
}

#endif
