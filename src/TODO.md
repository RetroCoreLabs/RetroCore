# RetroCore NuGet - global to-do

Outstanding work that belongs to no single package. Finished items are deleted.

**Next:** item 8 is done except its ND-100 part, which waits for that machine.
Left of item 9 (PC/XT): the board chips as cards or in the shared base.

## Cross-package work, in priority order (Ronny, 2026-11-12)

Design only so far; each line points at its design. Done steps are deleted.

4. **Sound Blaster 2.0** as an ISA card (PC/AT plan item 10). Built 2026-11-16: card `sb20` in
   `RetroCore.Chips.Creative`, running Creative's DSP 2.02 program on the MCS-51 core (timer 2
   is not needed: the program never touches it). The program is not shipped;
   `src/eng/scripts/build-sb-dsp-rom.ps1` builds it on the user's machine. Heard under Windows
   3.11 (2026-11-18): its own "Creative Labs Sound Blaster 1.5" driver from disks 4 and 5 plays
   the start sound through the card (explicit test `PcAtWin311SoundBlasterTests`, recording in
   the PC/AT machine folder, Recordings/win311-sb20-chimes.wav). Heard under Windows 95 too
   (2026-11-19): its own driver from the CD plays the start sound at 22 222 Hz (explicit test
   `PcAtWin95SoundBlasterTests`, Recordings/win95-sb20-start.wav). Recording (the microphone
   comparator), the MIDI port and the empty C/MS sockets are built; the factory IRQ 7 is read
   from the 1.5 manual. Heard under OS/2 Warp 3 too (explicit test `PcAtOs2SoundBlasterTests`):
   after Selective Install adds the card's driver, the startup sound STARTUP.WAV plays at
   11 111 Hz, matching the file sample for sample, until the desktop's "Opening window" sound
   takes over (Recordings/os2-sb20-start.wav).
   Host devices built 2026-11-19, shared by both hosts and every machine: `audio.midi.out`
   sends the card's MIDI OUT to a host MIDI device (Windows MIDI service), `audio.input` feeds
   its microphone from a host recording device (PortAudio in the desktop app, SDL in
   retrocore-cli); startup script lines and the settings window's Sound section.
   Low priority (Ronny 2026-11-20: MIDI and the microphone were not asked for; come back
   only if there are tokens left): a host MIDI input device for the card's MIDI IN, and host
   MIDI output on Linux and macOS (BUGS row "Sound Blaster 2.0, MIDI"). The SAA1099 C/MS
   chips, the microphone amplifier and the analog side wait on documents (see the BUGS rows
   for what is missing).
   Decided by Ronny 2026-11-17: the YM3812 (the AdLib card and the Sound Blaster's music chip)
   gets no sleep; it runs exactly every sample period.
5. **Network card: Novell NE2000** on the AT (ISA design section 5b). The DP8390 chip
   (`RetroCore.Chips.NationalSemi`) and the card (`Ne2000Card` in Machines.PCAT, option
   `ne2000`, in the default card set since 2026-11-16) are built, with the PROM read and a frame
   round trip tested. Proven (2026-11-16): PC-DOS 3.30 with the Crynwr packet driver and MINIX
   2.0.4 with its own driver both ping a test gateway and get replies (`PcAtNe2000OsTests`,
   Explicit). Proven 2026-11-18: ELKS 0.9.2 on the 286 (`ne0=9,0x300,,0x80` in `/bootopts`,
   `net start ne0`, ping) and Slackware 3.3 from its installed hard disk (`modprobe ne`, the
   TCP/IP programs from disk N6, ping) both get three replies, and so does Windows 95 from its
   installed disk (Network control panel: NE2000 Compatible at IRQ 9 and 300h, TCP/IP, ping).
   Proven 2026-11-19: Windows for Workgroups 3.11 (Setup finds the card, TCP/IP-32 added, ping in
   an MS-DOS Prompt, `PcAtNe2000WfwTests`). The NE1000 (card `ne1000`) pings on the PC/XT
   (machine pcxt; `XtNe1000Tests`) and in the AT's 8-bit slot 7.
   Left:
   - QNX 4.25 (full CD found: archive.org item unix_x86, `QNX_4.25.rar`; in `Media/CD/qnx-4.25.iso`
     and `Media/Disks/qnx-4.25-boot.img`): the installer finds the NE2000 at 300h IRQ 9, but
     stops with "Error reading archive" on the OS patch and then "Write Error" (the CD data is
     right; the hard-disk writes are next to check), and the TCP/IP licence key on the media is
     refused (also on a second PC implementation: a media problem), so no QNX ping is possible
     with this CD (BUGS.md row "QNX 4.25 install").
   - OS/2 Warp Connect (media found: archive.org item `ibm-os2-warp-connect-version-3`, in the
     PC/AT Downloads folder; MPTS and TCP/IP on its CD, `NE2000.OS2` in `CID\NIFS`): explicit test
     `PcAtNe2000Os2Tests` installs MPTS + TCP/IP unattended and the NE2000 driver now loads (a chip
     fix: remote read ends with RDC when the byte count reaches zero). RED: the TCP/IP stack never
     opens the card, so there is no lan0 and ping says "Network is unreachable" (BUGS.md row
     "OS/2 Warp Connect NE2000: TCP/IP has no lan0").
5b. **Host networking on Windows, Linux, macOS and FreeBSD**
   (`docs/architecture/host-networking-design.md`; the owner's decisions are in its
   "Decisions" list). Built: the pcap fixes (phase 0), the NAT core (phase 1, section 7.13),
   the links between emulators (section 12) and TAP on Linux (`net=tap:IFNAME`, 2026-11-22).
   Every NuGet card uses the one shared path; each backend drops its own echoed frames (pcap
   and UDP multicast; the others never echo) and pcap repairs offloaded checksums
   (`IpChecksumRepair`). Network code is tested locally, with no CI job (Ronny, 2026-11-22).
   Left, in the design's phase order:
   - port forwarding (phase 2): the rules, `net.forward add/remove/list` and the TCP and UDP
     relays are built, and a host telnet client logs in to SunOS on the Sun-3 through a
     forward (design section 7.14, 2026-11-22); left: the table in the machine settings window;
   - outside ping per OS, IP fragments both ways, small-MTU guests (phase 3);
   - several guests on one NAT network (phase 4), RARP and TFTP for diskless Sun boot (phase 5);
   - TAP on FreeBSD, and the helper script that makes the TAP device once (phase 6);
   - the macOS hand checklist (phase 7); GitHub build machines later (phase 8);
   - the legacy ND-100 card moves onto the shared path when the ND-100 moves to NuGet.
5a. **Printers on every machine** (`docs/architecture/printer-emulation-plan.md`, decided 2026-11-16):
   the layers, the raw-file and PDF-folder outputs, the drawn printer window, the Epson FX-80 and
   the HP LaserJet II models are built, and printer ports on the TDV-2215, the PC/AT serial ports,
   the Dragon 32/64, the BBC Model B and ttyb of the Sun-2, -3, -4c and -4m, all on one shared
   settings path and shared port code (checked 2026-11-17, see the plan). Left: the other
   machines' ports listed in the plan's order of work (the Sun-4m Centronics port, the BBC B+,
   Master and Atari ST printer ports, and the Mac modem and printer ports are built, 2026-11-18).
   Mac left: a real Mac application printing through the System's ImageWriter driver (the
   ImageWriter II model is built, 2026-11-18); the ImageWriter's own font from the manual's
   appendix C, proportional text and colour ribbon (BUGS.md). The Windows 3.11 driver captures are in; one printer question
   they raised is open in BUGS.md (FX-80 `ESC t`, no Epson document found that answers it).
6. **Cirrus Logic 5428** graphics card (`docs/pcat-cirrus-5428-plan.md`): left are only
   the Cirrus rows in BUGS.md that need a real card or a document not found (CR27 bits 1:0, the
   configuration pins, chain-4 DRAM routing, CR14 in the extended modes, cursor and write-mode
   bit orders, BitBLT speed, hidden DAC power-down).
6a. **Machine setups** (`docs/architecture/machine-setups-design.md`): the OS setups are
   in git (`Machines.PCAT/setups/<board>/`, `Machines.PCXT/setups/pcxt/`, 48 setups, checked by
   `OsSetupsTests`). Left: the OS tests moved onto those setups and each OS page naming its
   setup; the program copying a checked-in setup the user does not have on its first start
   (`MachineSetupStore.CopyMissingSetups` exists, nothing calls it yet; the 48 were copied into
   the user's folder by hand on 2026-11-21); the `.ini` tab line
   `machine.start <board> --setup="<name>"`.
6b. **CD-ROM games** (`docs/pcat-cdrom-games-and-cd-audio-plan.md`): left is only CD
   music (Quake 1.06 installs from its CUE/BIN disc and runs, `Machines.PCAT/docs/quake-1.06.md`).
   CD music is very low priority and comes LAST of everything (Ronny,
   2026-11-18): play commands, the shared CD audio player into the mixer, CloneCD (.ccd/.sub)
   discs, a music CD test (Tempest 2000) and the Quake 1.06 music.
8. **Shared serial server** (`serial-port-shared-server-design.md`): telnet and SSH sides built
   (SSH on FxSsh 1.4.0, Ronny 2026-11-18); `shared` on the PC, Sun and Mac ports; the card slot
   in the port list; the server's settings on the settings window's Ports page and
   `console.mux.save`; the setting on every other machine with a serial port (CP/M Z80, 68000,
   RISC-V, TDV-2215, Tiki 100; 2026-11-22). Carrier on the Sun/Mac ports built 2026-11-22 (Sun-2, Sun-4c and some Sun-4m cables not
   verified, see the design doc). Left: ND-100 when its NuGet machine exists. For the ND-100
   (Ronny, 2026-12-06; detail in the design doc's "Not done yet"): this server's menu, a `B`
   key listing busy lines, never a new connection on a busy line (including a line where
   SINTRAN still has a user logged in), and the TCP connection dropped when SINTRAN logs the
   user out. Where SINTRAN keeps the per-line login must be carved first.
9. **XT machine** (`docs/pc-xt-machine-plan.md`). Its own track.
   The PC/XT (machine pcxt) is on the PC-family base since 2026-11-19:
   eight 8-bit ISA slots, the same card list as the PC/AT, the NE1000 in its default list at 320h
   and IRQ 3 (300h is the XT-IDE adapter's), and PC-DOS 3.30 with the Crynwr NE1000 packet driver
   pings the test gateway (`XtNe1000Tests`). Since 2026-11-20 it has a BIOS choice (IBM 05/09/86
   default), the CGA and MDA cards and the parallel card in its default cards. Left: the board
   chips (8259, 8253, 8237, floppy controller, XT-IDE) as cards or in the shared base, so the XT
   and AT share their wiring and the machine supplies data only.
10. **Containers, low priority** (`containers-and-remote-display-design.md`): `retrocore-cli`
   paced by the shared engine's clock instead of the screen refresh, a no-window switch, Linux
   fixes and a Linux CI job, a Docker image (first a RISC-V machine, then the Sun-3), a
   Kubernetes example; every machine in the end.
11. **Remote screens, low priority**: our own VNC server with the key-position and relative-mouse
    extensions, a browser gateway for public access, direct VNC for local tests.
12. **When the ND-100 and PDP-11 are ported**: their buses as one traced bus object each (ND-100
    interrupt requests recorded where a device raises them; PDP-11 11/70 Unibus in full first).
12b. **QNX 2 networking, later**: QNX 2's own network runs only on Corman ARCnet cards (CT-N108), not on
    the NE1000/NE2000. Needs the card's chip, manual and a boot ROM dump, none found yet (see
    `Machines.PCAT/docs/qnx-2.md`, section Networking).
13. **3Com 3C503 network card** (EtherLink II), later: the same DP8390 chip on another board.
    It is on SCO's own TCP/IP card list for Xenix 386 2.3.2 and later (Usenet notice, 1990-11),
    where the NE2000 is not; QNX 4 has `Net.ether503`; the Slackware 3.3 network kernel has it.
    Build the card's shared-memory mode, not only port I/O: the QNX driver uses shared memory
    only. Not the 3C501: one packet buffer, so it drops packets by design. Not yet confirmed:
    whether OS/2 Warp and Windows 95 ship a 3C503 driver in the box, and the SCO driver name.

14a. **Apple LocalTalk, low priority** (`docs/architecture/apple-localtalk-networking-design.md`):
   its own LocalTalk hub in RetroServer (never the XMSG hub), one shared HDLC framing package
   (RetroIO.Hdlc is the reference and is never changed by accident), printer first.
   Added 2026-11-20: the Macs send their SCC frames byte-stuffed over TCP to RetroServer, which acts
   as file server, printer, and a router between different emulators; hdlcgw extended to carry the
   traffic of real Macs (Ronny's Quadra 610 and Power Macintosh 6100/66).
   Goal (Ronny, 2026-11-22): RetroServer bridges emulated Macs to each other, and real Macs to
   emulated ones, either over HDLC through hdlcgw (LocalTalk) or over IP (EtherTalk / TCP).
   Added 2026-11-22 (still low priority; design doc section "Plan update 2026-11-22"). Order:
   protocol research first, then a test in the emulator, then building.
   - **RetroServer is the LocalTalk/AppleTalk server**: file server (AppleShare: ASP and AFP),
     print server (PAP, into our printer chain) and router between emulators, as its own service.
   - **The protocol code lives in RetroIO packages**, used by RetroServer and, where needed, by
     RetroCore: LLAP (LocalTalk link), DDP (packets), NBP (names, what the Chooser lists), ATP
     (request/answer), ZIP (zones), ASP/AFP (file server), PAP (printing), and for Ethernet
     EtherTalk (AppleTalk in Ethernet frames, Phase 2 = 802.3 frames) with AARP (finding the
     Ethernet address of an AppleTalk node). Framing stays on the one shared HDLC package.
   - **The ESP32 HDLC gateway (hdlcgw) and LocalTalk.** Today it clocks plain synchronous HDLC
     with a separate clock wire (NRZ), does the bit stuffing and flags itself, and passes whole
     frames to the PC byte-stuffed (the PC adds and checks the checksum), 9600-983000 bit/s, so
     230.4 kbit/s is in range. LocalTalk needs what it does not have: FM0 coding (the clock is
     in the data, one wire pair, no clock wire), clock recovery on receive, a shared bus where
     the driver is switched off when not sending, and the LLAP RTS/CTS handshake answered within
     microseconds on the line. Find out by testing in the emulator first: build the Mac SCC's
     SDLC mode, log what the Mac's own LocalTalk driver writes to the SCC and what frames come
     out, and check whether whole frames "as bytes, as today" are enough or the gateway must do
     FM0 and the handshake itself. Only then change the gateway firmware.
   - **Mac Ethernet**, onto the shared network layer (pcap with ND-Loopback by default, or the
     built-in NAT): a NuBus Ethernet card for the IIci (and later the Mac II), and a SCSI-to-
     Ethernet adapter in the style of the Asante EN/SC for the Plus, SE and Classic (System 6.0.7
     or later). Test guests: MacTCP (TCP/IP) and EtherTalk (AppleTalk over Ethernet). Which
     card and which adapter to model is found in the research step (their chips and drivers).
14. **Build hygiene**: RetroCore takes RetroIO's and RetroFrame's packages from GitHub Packages
    (login from two environment variables, BUGS.md) until they are on nuget.org.
    About a dozen packages are not in
    `RetroCore.slnx` at all (Chips.Mullard, Chips.NorskData, Chips.Sinclair, CPU.ND500.Common,
    CPU.Microcode.ND5000UC, CPU.Microcode.ND500UC, CPU.PIC16C5x, Machines.Accp, Machines.BBCMicro, Machines.Generic68K,
    Machines.ZXSpectrum, Transports.Modem), so a solution build can leave their tests stale.
15. **More PC operating systems, and serial logins on each** (in work 2026-11-22):
    COHERENT 4.0.1 (disk 1 installs; the first start hangs because the keyboard rejected the
    101-key keyboard's FD command and ignored scan code sets 2/3 and the 8042 translation bit;
    fix written, then disks 2-5), Novell NetWare 3.12, SCO Unix 3.2.0 floppies. Serial logins
    and a two-users test per OS: FreeBSD 2.2.8, NetBSD 1.3.3, OS/2 Warp 3, SCO Xenix 286 (needs
    its install to keep the disk), and the QNX 2.21 setup (needs a disk where the install ran to
    the end). Open: the Xenix 386 COM1 login after the modem dialer passes on some runs only
    (BUGS.md).
18. **Dial-up to an emulated ISP** (Ronny, 2026-11-22): a new mode on the emulated modem
    where dialling a number reaches our own ISP inside RetroCore. The guest then logs in, as to
    a real 1990s ISP (a login prompt, or PPP PAP/CHAP), and gets internet access through the
    host, behind the built-in NAT of item 5b. First an analysis with options for Ronny:
    - PPP, SLIP or CSLIP, or several;
    - script login against PAP/CHAP;
    - DNS and address handout (IPCP);
    - which guest OSes ship a dialer, and which protocol each one needs: Windows 95 Dial-Up
      Networking, Windows 3.11 with Trumpet Winsock, OS/2 Warp's IBM Internet Connection, Linux
      pppd/dip, FreeBSD and NetBSD ppp and slattach, QNX 4 (the "QNX 4.0 demo" setup starts and
      asks for a modem to dial through, seen by Ronny 2026-11-22: a first guest for this). QNX 2 has no serial networking at
      all (`Machines.PCAT/docs/qnx-2.md`).
    Built once, shared by every machine with a modem.
    Decided (Ronny, 2026-11-22):
    - SLIP first, as the small step; what is learned from it is then used to add PPP.
    - The protocols live in RetroIO, not in RetroCore (which package, and who builds it, is
      being settled with the RetroIO session; no protocol code before that).
    - Both a login prompt and a login inside the protocol.
    - Any dialled number connects to the ISP.
    - First guest: Slackware Linux.
    - A faster modem than the 2400 is a later item.
    Built 2026-11-22: SLIP through `RetroCore.Network.DialUp` (RetroIO.Protocols.Slip, the
    built-in NAT), the tty setting `isp` / `isp-slip` on the PC family. Slackware 3.3 dials it
    with dip and pings and fetches over SLIP (`PcAtSlipDialUpTests`, 2026-11-22). Left: PPP with its PAP/CHAP login (RetroIO.Protocols.Ppp);
    the SPARCstation 1, 1+ and 2 ttyb wiring (BUGS.md, they use the IPX's until it is found); the router
    moving to RetroIO.Network.Router.
    Modem on the SCC ports built 2026-11-23: ttyb of every Sun (2, 3, 4c, 4m) and both ports of
    the Mac Classic and the Mac IIci take `modem` / `modem:PORT` and `isp` / `isp-slip`, the same
    HayesSmartmodem2400 and the same phone book (the `modem-phonebook` setting on those machines
    too). Carrier reaches CTS on the Sun-3 and the Macs, CTS and DCD on the Sun-4m; on the Sun-2
    and Sun-4c the modem's CTS reaches CTS and its carrier DCD (Sun-2/120 CPU board manual
    Table 1-1; SPARCstation IPX Field Service Manual Table E-11);
    the speed the modem sees comes from the SCC registers the guest wrote and each machine's
    documented SCC clocks (Z8530ModemCable).
    Phone book built 2026-11-23: the setting `modem-phonebook` (one row per entry: a telephone
    number and the host and TCP port it calls; empty by default) on every PC-family machine, a
    table on the Ports page, saved with the setup. The PC modem (HayesSmartmodem2400 on
    TcpPhoneLine, Machines.Base) and the console transport HayesModemTransport are two modem
    models; both look the number up in the one shared table, `ModemPhoneBook` (Abstractions).
    The book lives on the machine's character devices, so a console set to `modem` in either
    host gets it too.)
20. **Export and import of a machine setup** (Ronny, 2026-11-22). Needs research, analysis
    and a discussion with Ronny before anything is built. For EVERY machine type, in both hosts.
    - **Export:** one zip file. Inside: a JSON manifest with a format version (so a later
      RetroCore can upgrade old exports), a readme, and folders for what the setup needs to
      start on another PC:
      - the ROM files;
      - the machine and device settings (hard disk, floppy, network, serial and the rest) and
        the saved BIOS settings;
      - the hard-disk images;
      - floppy images, optional.
      The readme is shown in the settings window and can be written and edited there.
    - The export is always a zip file. Optionally the JSON manifest is also written as its own
      file beside the zip, so it is easy to add to the central list of setups.
    - **Import:** from a local file or from a file on an HTTP server. Optionally one global
      place, set in RetroCore's settings, that lists the exports offered for each machine: a
      folder on a local disk, a GitHub repository, Azure storage, or any web address. It is
      built from the side-by-side manifests.
    - **Name clashes on import:**
      - Hard disks: a disk with the same name but other contents is renamed, and the setup is
        changed to point at the new name. If the MD5 matches (the same export imported twice),
        the existing file is used. There is also an option to overwrite the existing disk, for a
        clean start after the imported machine was broken.
      - ROMs: an existing ROM with the same MD5 is kept and the imported one ignored. Other
        contents with the same name: offer to rename.
      - Floppies: the same rules as ROMs.
    - **Import window:** before anything is written, a list of every file in the export with a
      check box (all ticked by default), grouped as ROMs, floppies, hard disks and settings, so
      any group or single file can be left out. Each row shows whether the file already exists
      and, if it does, whether it matches (same MD5) or differs, with the action that will be
      taken (use existing, rename, overwrite).
    - **Open questions for the discussion:**
      - where it sits in the settings window and in `retrocore-cli`;
      - what the remote list looks like;
      - ROM licences (some ROMs may not be shared), and an export without ROMs, with the
        checksums only;
      - very large disks;
      - checking what is downloaded.
21. **Guest power-off** (Ronny, 2026-11-22; analysis done the same day). MINIX's boot monitor `off`
    asks the BIOS for APM power management (INT 15h AH=53h: 5300h install check, 5301h
    connect, 530Eh, 5308h, then 5307h with BX=1 and CX=3 for "off"; the source is
    /usr/src/boot/boot.c on our MINIX disk). The monitor is built without its error messages,
    so a failure returns to `d0p0>` without a word.
    - **pcat286, pcat386, pcat486-cs4031:** their real BIOSes answer AH=53h with "not
      supported" (AH=86h, carry set; checked in the ROM code), and an AT power supply cannot be
      switched off by software. Returning to the prompt is the faithful behaviour; nothing to
      change. APM written in C# would stand in for missing firmware (RULE #0c). Only a real
      board BIOS that contains APM could change this, and none of ours does.
    - **pcat486 (the plain 486 board):** its BIOS has APM 1.2. For "off" it writes the text
      "Shutdown" to I/O port 8900h, then halts. Nothing in the machine listens on 8900h. To
      build: a device on 8900h that turns "Shutdown" into a power-off. It is that BIOS's own
      port, not a real chipset part, and is documented as such ("Suspend" and "Standby" are
      written there too).
    - **Host: done 2026-11-22.** `IGuestPowerOff` with its `GuestPoweredOffHandler` (Abstractions,
      `Machines/IGuestPowerOff.cs`); the shared `GuestPowerOffWatcher` (Cli.Hosts) that both hosts
      use; RISC-V raises it from its test device. Tested: the watcher with a fake machine, the
      desktop app with RISC-V's hello program, RISC-V's own signal.
    - **Left (needs the PC/AT test project, busy with NetWare):**
      - the device on 8900h on pcat486 that turns "Shutdown" into the signal;
      - tests: 8900h "Shutdown" raises the signal once, and other text does not; the 386 and
        CS4031 BIOSes answer 5300h with carry set and AH=86h; explicit: MINIX `shutdown` then
        `off` on pcat486 ends powered off, and on pcat386 the prompt comes back.
    - Not checked against the APM specification document itself.

22. **Network: every way of connecting, and ND-Loopback as the default for pcap** (Ronny, 2026-11-22;
    survey of the old ND-100, Sun-3, NuGet and nd100x done the same day). For most machines pcap
    should use the host's loopback adapter "ND-Loopback" (a KM-TEST loopback adapter,
    192.168.199.1/24), so the guest never touches the main network card, and the host can reach it.
    Nothing is missing in the shared NuGet layer now. TAP on Linux was built 2026-11-22
    (`net=tap:IFNAME`, design section 5.1). Already covered: 60-byte padding, MAC filter, checksum repair, bounded queue, NAT; adapter by
    connection name, ND-Loopback as the default, `select:` prefix, Npcap mintocopy 0; links between
    emulators `net=tcp:HOST:PORT`, `listen:PORT`, `hub:PORT`, `udp:GROUP:PORT` and `net.link`,
    run against nd100x and the old ND-100 (2026-11-22, host-networking-design.md 12.5).

## After all the Norsk Data work, and only when Ronny says go

- **The look of the on-screen keyboards.** Drawn like the real ones, the way RetroTerm draws its keyboards.
  Drawing and colours only; the keyboard data types stay. Each machine gets the colours of its own real keyboard
  from a photo or manual of that exact keyboard; with no source it keeps its look. The end of the Norsk Data work
  is not by itself the go. Plan: `docs/virtual-keyboard-look-plan.md`.

## Maybe come back to it

## Keyboard controller: run the real 8042 ROM on an MCS-48 core

The PC/AT keyboard controller (the Intel 8042) is a small computer of the Intel MCS-48
family running its own 2 KB program from ROM. `RetroCore.Chips.Intel`
(`src/Keyboard/I8042/I8042Controller.cs`) does not run that program: it is a C# imitation
whose commands were matched, one by one, to the IBM PC/AT controller ROM (IBM part 1503033)
on 2026-11-02, after a missing command (E0, Read Test Inputs) made the DTK 386sx BIOS print
"KEYBOARD error user check !" on every boot.

The job, if we come back to it:

- write a CPU core for the MCS-48 family (about 100 simple instructions, two 8-bit I/O
  ports, two test pins T0 and T1, a timer/counter, the UPI-41/42 host data and status
  registers);
- find the controller ROM file (IBM 1503033 for the AT; the DTK board's own controller ROM
  is not known);
- run that ROM, wiring its ports to the keyboard model's clock and data lines, to A20 and
  to CPU reset.

Behaviour then comes from the ROM itself, including commands nobody has listed. Until then
the imitation stays; the parts of the ROM it does not model are marked "NOT MODELLED" in
the source.

References:

- Intel MCS-48 family: https://en.wikipedia.org/wiki/Intel_MCS-48
- IBM AT 8042 ROM 1503033, commented disassembly by A. Tarpai:
  https://www.pcjs.org/machines/pcx86/ibm/keyboard/8042_1503033.TXT
- The same author's notes on the 8042's insides:
  https://www.pcjs.org/machines/pcx86/ibm/keyboard/8042_INTERN.TXT

## OS/2 Warp Connect: TCP/IP, then a 3270 session to the IBM 360 emulator (Ronny, 2026-11-22)

- OS/2 Warp Connect on the PC/AT must talk TCP/IP through its NE2000 card. Today it does
  not: see the BUGS.md row "OS/2 Warp Connect NE2000: TCP/IP has no lan0".
- Then a TN3270 program in OS/2 (a terminal program for IBM mainframes that works over
  TCP/IP, by its own documentation; not one that needs SNA or a 3270 adapter card) connects
  through the emulator's network to the IBM 360 emulator on the host, port 3270.
- A test proves it by the 3270 screen text that comes back from the host's port 3270.
- Never change the host's network settings for this.

## Exact-position pointer for PC guests (Ronny, 2026-11-22)

- PC guests get only relative mouse moves today, so their pointer must be captured. Wanted:
  a pointer that goes to the exact host position, through a real tablet device of the period
  and its original DOS, Windows and OS/2 drivers.
- Find the device and its drivers first; build nothing before they are found.
