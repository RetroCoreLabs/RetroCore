//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using System.Text;
using RetroCore.CPU.Base;
using RetroCore.Abstractions.Input;
using RetroCore.CPU.RiscV;
using RetroCore.Machines.RiscV;
using NUnit.Framework;

namespace RetroCore.Machines.RiscV.Tests;

/// <summary>
/// Gate for plan Phase 4: OpenSBI and Linux boot to a BusyBox shell on the riscv64-linux machine.
/// </summary>
/// <remarks>
/// The images are the media root's <c>RiscV/opensbi/fw_jump-rv64.bin</c> and
/// <c>RiscV/linux/Image</c> (build-guests.ps1 -Only opensbi, -Only linux). The same images
/// boot to "retrocore login:" on QEMU 11 (-machine virt, the same hart, -m 256M, -dtb the tree
/// this machine builds). The kernel log carries timestamps, so the console is checked by its
/// milestones, not byte for byte.
/// </remarks>
[TestFixture(false)]
[TestFixture(true)]
[Explicit("Each test boots Linux under OpenSBI: 30 to 40 seconds apiece from a Release build (2026-10-31). Run by name: dotnet test --filter FullyQualifiedName~RiscVLinuxTests")]
public class RiscVLinuxTests
{
    private readonly bool _jit;

    /// <summary>
    /// Creates the fixture; every test runs twice, with the JIT off and with it on.
    /// </summary>
    /// <param name="jit">
    /// True to run with the JIT on and a block made at the first entry of its start (threshold 1),
    /// so every decoded run goes through generated code. x86-64 Windows and Linux only.
    /// </param>
    public RiscVLinuxTests(bool jit)
    {
        _jit = jit;
    }

    [Test]
    public void Linux_BootsToTheLoginPrompt()
    {
        RiscV64LinuxMachine machine = NewMachine();
        StringBuilder text = Capture(machine);

        bool reached = RunUntil(machine, text, "retrocore login: ", 6000);

        Assert.That(reached, Is.True, "console so far (last 6000 characters):\n" + Tail(text, 6000) + "\n" + Hart(machine));
        string boot = text.ToString();
        Assert.That(boot, Does.Contain("OpenSBI v1.7"));
        Assert.That(boot, Does.Contain("Linux version 6.19.14"));
        Assert.That(boot, Does.Contain("10000000.serial: ttyS0 at MMIO 0x10000000"));
        Assert.That(boot, Does.Contain("Run /init as init process"));
        Assert.That(boot, Does.Contain("Welcome to RetroCore RISC-V Linux"));
        if (_jit)
            Assert.That(machine.RiscVCpu.JitBlockCalls, Is.GreaterThan(0), "no generated block was called");
    }

    // The answers below are QEMU 11's to the same commands, same images and device tree.
    private const string ForkExpected = "forked 200\r\n";
    private const string PageFaultExpected = "58f06dd588d8ffb3beb46ada6309436b  -\r\n";
    private const string CpuinfoExpected =
        "processor\t: 0\r\n" +
        "hart\t\t: 0\r\n" +
        "isa\t\t: rv64imac_zicntr_zicsr_zifencei_zihpm_zaamo_zalrsc_zca\r\n" +
        "mmu\t\t: sv39\r\n" +
        "mvendorid\t: 0x0\r\n" +
        "marchid\t\t: 0x0\r\n" +
        "mimpid\t\t: 0x0\r\n" +
        "hart isa\t: rv64imac_zicntr_zicsr_zifencei_zihpm_zaamo_zalrsc_zca\r\n" +
        "\r\n";

    // /proc entries that are not process numbers, as QEMU lists them.
    private static readonly string[] s_procNames =
    {
        "buddyinfo", "bus", "cgroups", "cmdline", "config.gz", "consoles", "cpuinfo", "device-tree",
        "devices", "diskstats", "driver", "execdomains", "fb", "filesystems", "fs", "interrupts",
        "iomem", "ioports", "irq", "kallsyms", "key-users", "keys", "kmsg", "kpagecgroup", "kpagecount",
        "kpageflags", "loadavg", "locks", "meminfo", "misc", "modules", "mounts", "mtd", "net",
        "pagetypeinfo", "partitions", "scsi", "self", "slabinfo", "softirqs", "stat", "swaps", "sys",
        "sysvipc", "thread-self", "timer_list", "tty", "uptime", "version", "vmallocinfo", "vmstat",
        "zoneinfo",
    };

    [Test]
    public void Linux_Shell_RunsTheGateCommands_AsOnQemu()
    {
        RiscV64LinuxMachine machine = NewMachine();
        StringBuilder text = Capture(machine);
        Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text, 6000) + "\n" + Hart(machine));
        text.Clear();
        Type(machine, "root\r");
        Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text + "\n" + Hart(machine));

        // ls /proc: every named entry is there (process numbers may differ from run to run).
        // BusyBox ls colours its output on a terminal (ESC [ ... m), on QEMU as here.
        string ls = Command(machine, text, "ls /proc");
        Assert.That(ls, Does.Contain("\u001b[0;0mbuddyinfo\u001b[m"), "colour codes as on QEMU");
        ls = System.Text.RegularExpressions.Regex.Replace(ls, "\u001b\\[[0-9;]*m", "");
        string[] words = ls.Split(new[] { ' ', '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < s_procNames.Length; i++)
        {
            Assert.That(System.Array.IndexOf(words, s_procNames[i]), Is.GreaterThanOrEqualTo(0), "missing /proc/" + s_procNames[i] + " in:\n" + ls);
        }

        // 200 fork and exec of /bin/true from the shell.
        Assert.That(Command(machine, text, "n=0; while [ $n -lt 200 ]; do /bin/true; n=$((n+1)); done; echo forked $n"),
                    Is.EqualTo(ForkExpected));
        // dd's 8 MiB buffer, touched four times: page faults, then the pipe into md5sum.
        Assert.That(Command(machine, text, "dd if=/dev/zero bs=8M count=4 2>/dev/null | md5sum"), Is.EqualTo(PageFaultExpected));
        Assert.That(Command(machine, text, "cat /proc/cpuinfo"), Is.EqualTo(CpuinfoExpected));
    }

    // QEMU 11's answers with -netdev user and virtio-net-device in the second virtio-mmio slot,
    // MAC 52:54:00:12:34:56, same images and device tree.
    private const string LinkExpected =
        "2: eth0: <BROADCAST,MULTICAST> mtu 1500 qdisc noop qlen 1000\r\n" +
        "    link/ether 52:54:00:12:34:56 brd ff:ff:ff:ff:ff:ff\r\n";
    private const string AddressExpected = "52:54:00:12:34:56\r\n";

    [Test]
    public void Linux_Network_PingsTheGateway_AsOnQemu()
    {
        RiscV64LinuxMachine machine = NewMachine();
        GatewayResponder gateway = new GatewayResponder();
        machine.Ethernet.SetBackend(gateway);
        machine.Ethernet.Start();
        StringBuilder text = Capture(machine);
        Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text, 6000) + "\n" + Hart(machine));
        text.Clear();
        Type(machine, "root\r");
        Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text + "\n" + Hart(machine));

        // The driver found the card and read its MAC from the configuration space.
        Assert.That(Command(machine, text, "ip link show eth0"), Is.EqualTo(LinkExpected));
        Assert.That(Command(machine, text, "cat /sys/class/net/eth0/address"), Is.EqualTo(AddressExpected));
        Assert.That(Command(machine, text, "ip link set eth0 up"), Is.EqualTo(""));
        Assert.That(Command(machine, text, "ip addr add 10.0.2.15/24 dev eth0"), Is.EqualTo(""));

        // Three echo requests out through the transmit queue, three replies in through the
        // receive queue. The round-trip times differ from run to run, so those lines are
        // checked by their fixed part.
        string ping = Command(machine, text, "ping -c 3 10.0.2.2");
        string[] lines = ping.Split("\r\n");
        Assert.That(lines.Length, Is.EqualTo(9), ping);
        Assert.That(lines[0], Is.EqualTo("PING 10.0.2.2 (10.0.2.2): 56 data bytes"), ping);
        for (int seq = 0; seq < 3; seq++)
        {
            Assert.That(lines[1 + seq], Does.StartWith("64 bytes from 10.0.2.2: seq=" + seq + " ttl=255 time="), ping);
        }
        Assert.That(lines[4], Is.EqualTo(""), ping);
        Assert.That(lines[5], Is.EqualTo("--- 10.0.2.2 ping statistics ---"), ping);
        Assert.That(lines[6], Is.EqualTo("3 packets transmitted, 3 packets received, 0% packet loss"), ping);
        Assert.That(lines[7], Does.StartWith("round-trip min/avg/max = "), ping);
        Assert.That(lines[8], Is.EqualTo(""), ping);
        Assert.That(gateway.EchoReplies, Is.EqualTo(3));
        Assert.That(machine.Net.DroppedFrames, Is.EqualTo(0));
    }

    // QEMU 11's answers with virtio-rng-device in the third virtio-mmio slot, same images.
    private const string RngAvailableExpected = "virtio_rng.0 none\r\n";
    private const string RngCurrentExpected = "virtio_rng.0\r\n";
    private const string RtcNameExpected = "goldfish_rtc 101000.rtc\r\n";

    [Test]
    public void Linux_FindsTheRtcAndTheRng_AsOnQemu()
    {
        RiscV64LinuxMachine machine = NewMachine();
        StringBuilder text = Capture(machine);
        Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text, 6000) + "\n" + Hart(machine));
        string boot = text.ToString();
        Assert.That(boot, Does.Contain("goldfish_rtc 101000.rtc: registered as rtc0"));
        Assert.That(boot, Does.Contain("goldfish_rtc 101000.rtc: setting system clock to "));
        text.Clear();
        Type(machine, "root\r");
        Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text + "\n" + Hart(machine));

        Assert.That(Command(machine, text, "cat /sys/class/misc/hw_random/rng_available"), Is.EqualTo(RngAvailableExpected));
        Assert.That(Command(machine, text, "cat /sys/class/misc/hw_random/rng_current"), Is.EqualTo(RngCurrentExpected));
        // Sixteen bytes from the device; their values are random, so only the shape is checked.
        long before = machine.Rng.BytesSupplied;
        string hex = Command(machine, text, "head -c 16 /dev/hwrng | od -An -tx1");
        Assert.That(hex, Does.Match("^( [0-9a-f]{2}){16}\r\n$"));
        Assert.That(machine.Rng.BytesSupplied, Is.GreaterThan(before), "read through the device");

        Assert.That(Command(machine, text, "cat /sys/class/rtc/rtc0/name"), Is.EqualTo(RtcNameExpected));
        Assert.That(Command(machine, text, "cat /proc/interrupts"), Does.Contain("SiFive PLIC  11 Edge      101000.rtc"));
        // The time Linux reads from the RTC is the device's own, to the second.
        long since = long.Parse(Command(machine, text, "cat /sys/class/rtc/rtc0/since_epoch").Trim());
        long now = (long)(machine.Rtc.Now / 1_000_000_000ul);
        Assert.That(since, Is.InRange(now - 2, now));
    }

    // What QEMU 11 answers with virtio-gpu, a virtio keyboard and a virtio tablet on
    // virtio-mmio buses 3, 4 and 5 and -global virtio-mmio.force-legacy=false (with QEMU's
    // default legacy transport Linux binds none of the three). The device names and IDs, the
    // keyboard's key bitmap and the tablet's buttons are each emulator's own; QEMU offers EDID
    // (+edid) and so lists more modes, ours does not (-edid). The rest is the same. With the
    // virtio-gpu driver built into the Image, QEMU prints the GPU lines in its boot log too
    // (checked on QEMU 11, 30 October 2026).
    private const string FbExpected = "1280,800\r\n32\r\n5120\r\n";

    private static readonly string[] s_inputExpected =
    {
        "H: Handlers=kbd event0 \r\nB: PROP=0\r\nB: EV=120003\r\n",
        "B: LED=7\r\n",
        "H: Handlers=mouse0 event1 \r\nB: PROP=0\r\nB: EV=f\r\n",
        "B: REL=100\r\nB: ABS=3\r\n",
    };

    private static readonly string[] s_gpuExpected =
    {
        "[drm] features: -context_init\r\n",
        "[drm] number of scanouts: 1\r\n",
        "[drm] number of cap sets: 0\r\n",
        "[drm] Initialized virtio_gpu 0.1.0 for 10004000.virtio_mmio on minor 0\r\n",
        "Console: switching to colour frame buffer device 160x50\r\n",
        "virtio-mmio 10004000.virtio_mmio: [drm] fb0: virtio_gpudrmfb frame buffer device\r\n",
    };

    // Something done to the machine while a guest command waits for it.
    private delegate void InputAction();

    [Test]
    public void Linux_FindsTheDesktopDevices_AsOnQemu()
    {
        LinuxDesktop machine = new LinuxDesktop();
        StringBuilder text = Capture(machine);
        Assert.That(RunUntil(machine, text, "retrocore login: ", 6000), Is.True, Tail(text, 6000) + "\n" + Hart(machine));
        // The Image has the virtio-gpu driver built in (retrocore_riscv64_linux.fragment), so it
        // binds the GPU at boot and its lines are in the boot log on the UART.
        string boot = text.ToString();
        for (int i = 0; i < s_gpuExpected.Length; i++) Assert.That(boot, Does.Contain(s_gpuExpected[i]));
        text.Clear();
        Type(machine, "root\r");
        Assert.That(RunUntil(machine, text, "# ", 500), Is.True, "login:\n" + text + "\n" + Hart(machine));

        Command(machine, text, "cd /sys/bus/virtio/devices");
        string drivers = Command(machine, text, "for d in *; do echo $d $(cat $d/device) $(readlink $d/driver); done");
        Command(machine, text, "cd /");
        Assert.That(drivers, Does.Contain("virtio4 0x0012 ../../../../../bus/virtio/drivers/virtio_input\r\n"));
        Assert.That(drivers, Does.Contain("virtio5 0x0012 ../../../../../bus/virtio/drivers/virtio_input\r\n"));
        Assert.That(drivers, Does.Contain("virtio3 0x0010 ../../../../../bus/virtio/drivers/virtio_gpu\r\n"));

        string input = Command(machine, text, "cat /proc/bus/input/devices");
        for (int i = 0; i < s_inputExpected.Length; i++) Assert.That(input, Does.Contain(s_inputExpected[i]));

        Assert.That(Command(machine, text, "cat /sys/class/drm/card*-Virtual-1/modes"), Does.StartWith("1280x800\r\n"), "the preferred mode first");
        Command(machine, text, "cd /sys/class/graphics/fb0");
        Assert.That(Command(machine, text, "cat virtual_size bits_per_pixel stride"), Is.EqualTo(FbExpected));
        Command(machine, text, "cd /");

        // The frame buffer console has drawn into the scanout.
        Assert.That(machine.Gpu!.ScanoutResource, Is.Not.EqualTo(0u));
        uint[] screen = machine.Gpu.GetDisplayBuffer()!;
        int lit = 0;
        for (int i = 0; i < screen.Length; i++) if ((screen[i] & 0xFFFFFF) != 0) lit++;
        Assert.That(lit, Is.GreaterThan(0), "pixels on the screen");

        // A host key reaches the guest as an evdev event: the last four 16-bit words of the
        // 24-byte rv64 input_event are type, code and value (EV_KEY, KEY_A = 30, pressed).
        string key = CommandWhile(machine, text, "dd if=/dev/input/event0 bs=24 count=1 2>/dev/null | od -An -tx2", () => machine.KeyDown(HostKey.A));
        Assert.That(key, Does.EndWith(" 0001 001e 0001 0000\r\n"));
        machine.KeyUp(HostKey.A);
        // The tablet: the bottom-right pixel is ABS_X at the top of the range.
        string pointer = CommandWhile(machine, text, "dd if=/dev/input/event1 bs=24 count=1 2>/dev/null | od -An -tx2",
            () => machine.MovePointerAbsolute(RiscVVirt.ScreenWidth - 1, RiscVVirt.ScreenHeight - 1, false, false));
        Assert.That(pointer, Does.EndWith(" 0003 0000 7fff 0000\r\n"));
    }

    // Types a command that waits for input, lets it start, does what it waits for, and returns
    // what it printed. dd asks for exactly one 24-byte event, the read size evdev wants.
    private static string CommandWhile(RiscVVirt machine, StringBuilder text, string line, InputAction action)
    {
        text.Clear();
        Type(machine, line + "\r");
        RunUntil(machine, text, line + "\r\n", 500);
        for (int i = 0; i < 50; i++) machine.Run(1_000_000);   // od opens the device and waits
        action();
        Assert.That(RunUntil(machine, text, "# ", 500), Is.True, line + ":\n" + Tail(text, 6000) + "\n" + Hart(machine));
        string all = text.ToString();
        string echo = line + "\r\n";
        return all.Substring(echo.Length, all.Length - echo.Length - 2);
    }

    // The riscv64-linux images on a virt machine with the desktop devices.
    private sealed class LinuxDesktop : RiscVVirtDesktop
    {
        public LinuxDesktop()
            : base(Xlen.Rv64, RiscV64LinuxMachine.Extensions, RiscV64LinuxMachine.RamBytes, 1)
        {
            string firmware = RiscV64LinuxMachine.FirmwarePath();
            string kernel = RiscV64LinuxMachine.KernelPath();
            Assert.That(File.Exists(firmware) && File.Exists(kernel), Is.True, "images missing: " + firmware + ", " + kernel);
            LoadImage(File.ReadAllBytes(kernel), RiscV64LinuxMachine.KernelAddress, false);
            LoadImage(File.ReadAllBytes(firmware), RamBase, true);
        }
    }

    // Types one command line and returns what it printed: the text between the echoed line
    // and the next prompt.
    private static string Command(RiscVVirt machine, StringBuilder text, string line)
    {
        text.Clear();
        Type(machine, line + "\r");
        Assert.That(RunUntil(machine, text, "# ", 3000), Is.True, line + ":\n" + Tail(text, 6000) + "\n" + Hart(machine));
        string all = text.ToString();
        string echo = line + "\r\n";
        Assert.That(all.StartsWith(echo, System.StringComparison.Ordinal), Is.True, "echo of " + line + ":\n" + all);
        return all.Substring(echo.Length, all.Length - echo.Length - 2);
    }

    private static void Type(RiscVVirt machine, string line)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(line);
        for (int i = 0; i < bytes.Length; i++)
        {
            Assert.That(machine.PrimaryConsole.TryWriteByte(bytes[i]), Is.True, "console took byte " + i);
        }
    }

    private RiscV64LinuxMachine NewMachine()
    {
        string firmware = RiscV64LinuxMachine.FirmwarePath();
        string kernel = RiscV64LinuxMachine.KernelPath();
        Assert.That(File.Exists(firmware), Is.True, "image missing: " + firmware + " - run src/eng/scripts/riscv/build-guests.ps1 -Only opensbi");
        Assert.That(File.Exists(kernel), Is.True, "image missing: " + kernel + " - run src/eng/scripts/riscv/build-guests.ps1 -Only linux");
        RiscV64LinuxMachine machine = new RiscV64LinuxMachine();
        if (_jit)
        {
            machine.RiscVCpu.Use(new CpuOptions { Jit = CpuJit.On });
            machine.RiscVCpu.JitThreshold = 1;
        }
        return machine;
    }

    private static StringBuilder Capture(RiscVVirt machine)
    {
        StringBuilder text = new StringBuilder();
        machine.PrimaryConsole.OnByteOutput += b => text.Append((char)b);
        return text;
    }

    private static string Tail(StringBuilder text, int length)
    {
        return text.Length <= length ? text.ToString() : text.ToString(text.Length - length, length);
    }

    // Where the hart is, for a failure message.
    private static string Hart(RiscVVirt machine)
    {
        CpuStateRiscV s = machine.RiscVCpu.State;
        return "pc=" + s.PC.ToString("X") + " priv=" + s.PrivMode + " stop=" + s.stopMode +
               " minstret=" + s.Csrs.Minstret +
               " mcause=" + s.Csrs.Mcause.ToString("X") + " mepc=" + s.Csrs.Mepc.ToString("X") + " mtval=" + s.Csrs.Mtval.ToString("X") +
               " scause=" + s.Csrs.Scause.ToString("X") + " sepc=" + s.Csrs.Sepc.ToString("X") + " stval=" + s.Csrs.Stval.ToString("X") +
               " satp=" + s.Csrs.Satp.ToString("X") + " mstatus=" + s.Csrs.Read(0x300).ToString("X") +
               " mip=" + s.Csrs.Read(0x344).ToString("X") + " mie=" + s.Csrs.Read(0x304).ToString("X") +
               " mtime=" + machine.Clint.Mtime +
               " ra=" + s.X1.ToString("X") + " sp=" + s.X2.ToString("X") +
               " plic.s=" + machine.Plic.IsAsserted(1) + " plic.m=" + machine.Plic.IsAsserted(0) +
               " uart.iir=" + machine.Uart.PeekByte(RiscVVirt.UartBase + 2).ToString("X");
    }

    // Runs one million instructions at a time until the text ends with what is expected. The
    // Ethernet manager is polled between slices, as the host's engine does between frames.
    private static bool RunUntil(RiscVVirt machine, StringBuilder text, string expected, int slices)
    {
        for (int slice = 0; slice < slices; slice++)
        {
            machine.Run(1_000_000);
            machine.Ethernet.Poll();
            if (text.Length >= expected.Length && text.ToString(text.Length - expected.Length, expected.Length) == expected) return true;
        }
        return false;
    }
}
