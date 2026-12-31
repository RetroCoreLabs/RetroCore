//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Paths;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Console;
using RetroCore.SystemBus;
using RetroCore.Buses.S370Channel;
using RetroCore.CPU.S370;
using RetroCore.Devices.S370.Console;
using RetroCore.Devices.S370.Dasd;
using RetroCore.Devices.S370.Display3270;
using RetroCore.Machines.Base.Help;
using SystemBusType = RetroCore.SystemBus.SystemBus;

namespace RetroCore.Machines.S370
{
    /// <summary>
    /// A generic IBM System/360 or System/370: main storage, the CPU, and the channels and
    /// devices of a configurable device list. Used to load, run, step and debug stand-alone
    /// programs.
    /// </summary>
    /// <remarks>
    /// <para><b>Loading a program.</b> A program image is a raw copy of main storage starting
    /// at address 0. After it is copied in, the PSW is taken from the doubleword at address 0.
    /// That is how an initial program load ends on the real machine (GA22-7000-4 "Initial
    /// Program Loading": the IPL record is read to location 0 and the PSW is then loaded from
    /// location 0); a storage image skips the channel and device part and is copied in
    /// directly. A real IPL from a device on the device list is <see cref="PressLoadKey"/>.</para>
    /// <para><b>I/O.</b> The devices come from the device list, the settings <c>device0</c> to
    /// <c>device15</c> (<see cref="S370DeviceOptions"/>): each names a device type, looked up by
    /// name in <see cref="DeviceTypes"/>, its device address and the type's own values. A
    /// channel is installed for every channel a device uses, of the type the <c>channelN</c>
    /// setting gives. An address with no device answers not operational (condition code 3).
    /// Nothing about one particular installation is built in; the default list (one 3215
    /// console at 009) is a chosen default.</para>
    /// <para><b>Host side.</b> Console printer-keyboards are the machine's console ports
    /// (<see cref="IConsoleHost"/>), so the cli and the window app attach to them like serial
    /// ports; the <c>console-connection</c> setting puts them all on the machine's shared serial
    /// server (<c>console.mux</c>) instead of a terminal tab. A 3270 is by default offered through
    /// that same shared server (registered with <see cref="MachineBase.CharacterDevices"/> as a block
    /// terminal, serial-port-shared-server-design.md "3270 terminals"); a 3270 given a TCP port
    /// instead has its own TN3270 server, which starts the first time the machine runs and stops
    /// when the machine is disposed; a port that cannot be listened on is reported in
    /// <see cref="Problems"/> and the display stays without a station.</para>
    /// <para><b>Operator keys.</b> <see cref="PressInterruptKey"/>, <see cref="PressRestartKey"/>
    /// and <see cref="PressRequestKey"/>; call them on the machine thread.</para>
    /// <para><b>Settings.</b> Storage size (default 16 MB, the most a 24-bit address can
    /// reach), the model number and CPU identification number STIDP reports are machine
    /// settings (<see cref="ConfigureFromArgs"/>); nothing here is fixed to one machine. The bus
    /// always serves 16 MB; the CPU's installed size decides what a program can reach.</para>
    /// </remarks>
    [MachineOption(Name = StorageOption, Kind = MachineOptionKind.Int, Default = "16384", Min = 2, Max = 16384,
        Description = "Main storage in KB: a multiple of 2 KB, up to 16384 (16 MB, the 24-bit address limit). Addresses above it give an addressing exception.")]
    [MachineOption(Name = ModelOption, Kind = MachineOptionKind.Enum, Default = "generic", Values = "generic|115|125|135|138|145|148|155|158|165|168|195|3031|3032|3033|4331|4341|4361|4381",
        Description = "Model number the STORE CPU ID instruction reports (GA22-7000-4 page 111). 'generic' stores 0000. Changes only what the program reads, not how the CPU behaves.")]
    [MachineOption(Name = SerialOption, Kind = MachineOptionKind.Int, Default = "0", Min = 0, Max = 16777215,
        Description = "CPU identification number STORE CPU ID reports (24 bits, the serial number of the machine).")]
    [MachineOption(Name = SpeedOption, Kind = MachineOptionKind.Choice, Default = SpeedFull, Values = SpeedFull + "|" + SpeedLimit,
        ValueLabels = SpeedFull + "=Full speed (as fast as this computer can)|" + SpeedLimit + "=A fixed number of instructions per second",
        ValueParameters = SpeedLimit + "=ips:Instructions per second:int:1000:100000000",
        Description = "How fast the CPU runs. full (the default) = as fast as this computer can, while machine time (the clocks, the CPU timer, disk, tape and printer delays) "
            + "follows real time; a CPU that waits uses almost no host CPU. limit:1000000, or just the number = that many instructions per second of machine time, 1000 to 100000000: "
            + "a program gets that many instructions done while a disk turns once. No figure is an IBM one (no model's timing manual has been read), every instruction counts the same. "
            + "In an .ini script: machine.start s370-generic --args \"--instructions-per-second=full\".")]
    [MachineOption(Name = ConsoleConnectionOption, Tab = MachineOptionTab.Ports, Default = SerialConnectionSetting.Terminal, RequiresReset = false,
        Values = SerialConnectionSetting.TerminalOrSharedValues, ValueLabels = SerialConnectionSetting.TerminalOrSharedLabels,
        ValueDescriptions = SerialConnectionSetting.TerminalOrSharedDescriptions,
        Description = "What the console printer-keyboards of the device list (3215, 3210, 1052) are connected to: " + SerialConnectionSetting.TerminalOrSharedHelp
            + ". In an .ini script: machine.start s370-generic --args \"--console-connection=shared\".")]
    [MachineOption(Name = ConsoleSpeedOption, Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Ports, Default = ConsoleSpeedInstant, RequiresReset = false,
        Values = ConsoleSpeedInstant + "|" + ConsoleSpeedReal,
        Description = "How fast the console printer-keyboards (3215, 3210, 1052) print. instant (the default) = no machine time, so the console keeps up with a fast CPU. "
            + "real = the original's speed (3215: 12 ms a character, 85 a second), which at full CPU speed leaves the console minutes behind MVS at start-up. "
            + "In an .ini script: machine.start s370-generic --args \"--console-speed=real\".")]
    [MachineOption(Name = DiskSpeedOption, Kind = MachineOptionKind.Enum, Tab = MachineOptionTab.Cards, Default = DiskSpeedInstant, RequiresReset = false,
        Values = DiskSpeedInstant + "|" + DiskSpeedReal,
        Description = "How long the disk drives (2311 ... 3390) take for a command. instant (the default) = no machine time: seeks, the wait for a record to come round "
            + "and the transfer cost nothing, with the same status as real. Programs whose fixed waits assume such disks (MVS 3.8J turnkey 5's start-up) need it. "
            + "real = the drives' own seek, rotation and record times (3350: 16.7 ms a turn, 3390: 14.1 ms). "
            + "In an .ini script: machine.start s370-generic --args \"--disk-speed=real\".")]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "0", Kind = MachineOptionKind.Choice, Default = "3215:009", Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "1", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "2", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "3", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "4", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "5", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "6", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "7", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "8", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "9", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "10", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "11", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "12", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "13", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "14", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.DevicePrefix + "15", Kind = MachineOptionKind.Choice, Default = S370DeviceEntry.NoneText, Values = S370DeviceOptions.Values,
        ValueLabels = S370DeviceOptions.Labels, ValueParameters = S370DeviceOptions.Parameters, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.Description)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "0", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "1", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "2", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "3", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "4", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "5", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "6", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "7", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "8", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "9", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "10", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "11", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "12", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "13", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "14", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = S370DeviceOptions.ChannelPrefix + "15", Kind = MachineOptionKind.Enum, Default = S370DeviceOptions.ByteMultiplexer, Values = S370DeviceOptions.ChannelValues, Tab = MachineOptionTab.Cards, Description = S370DeviceOptions.ChannelDescription)]
    [MachineOption(Name = IplDeviceOption, Kind = MachineOptionKind.Text, Default = S370DeviceEntry.NoneText,
        Description = "Device address the load key reads the IPL record from (the load-unit-address switches, GA22-7000-4 page 54 and 245): three hex digits, "
            + "channel then device, such as 190; none leaves it unset. Used by the load key (initial program load). "
            + "In an .ini script: machine.start s370-generic --args \"--device1=3350:190:mvsres.350 --ipl-device=190\".")]
    [MachineOption(Name = IplClearOption, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "The enable-system-clear key during the load key (GA22-7000-4 pages 50 and 53): true clears storage and the storage keys first (system-clear reset), "
            + "false keeps storage (initial program reset). Either way the CPU and the channels are reset before the IPL record is read.")]
    [MachineOption(Name = GreetingOption, Kind = MachineOptionKind.Bool, Default = "true", RequiresReset = false,
        Description = "What a TN3270 client sees on a 3270 display station when it connects, before the system writes to it: true = a greeting screen with "
            + "RetroCore's version, this computer, the date and time, the server and client addresses, the machine and the device number, and below it TK5's "
            + "greeting picture when the tn3270-greeting-file setting finds one; false = an empty screen. The system in the machine sees no difference either way. "
            + "Used at the next connection. In an .ini script: machine.start s370-generic --args \"--tn3270-greeting=false\".")]
    [MachineOption(Name = GreetingFileOption, Kind = MachineOptionKind.File, Default = GreetingFileAuto, RequiresReset = false,
        Description = "The greeting picture file drawn below RetroCore's lines on the greeting screen (herclogo.txt, the file TK5 ships at the root of its folder; "
            + "only read, never changed). auto = herclogo.txt in the folder of the IPL disk image (the ipl-device setting) or the folder above it, as in a TK5 folder "
            + "(dasd\\tk5res.390 and herclogo.txt beside dasd); none = no picture; or the file's path, typed or picked with Browse in the window app (a relative path is taken from the machine's media folder). "
            + "Used at the next connection. In an .ini script: machine.start s370-generic --args \"--tn3270-greeting-file=C:/tk5/herclogo.txt\".")]
    [MachineOption(Name = PanelOption, Kind = MachineOptionKind.Enum, Default = "generic", Values = "generic|360-50|360-65", RequiresReset = false,
        ValueLabels = "generic=System/370, the controls every model has|360-50=System/360 Model 50 (four roller lamp rows)|360-65=System/360 Model 65 (six roller lamp rows)",
        Description = "Which operator panel the window app draws and panel.show prints: generic = the System/370 controls every model has (GA22-7000-4 pages 243-248), "
            + "360-50 or 360-65 = that model's panel with its roller lamp rows. Lamps that showed microcode state on the real machine stay dark. "
            + "In an .ini script: machine.start s370-generic --args \"--panel=360-65\".")]
    [MachineOption(Name = PanelSampleOption, Kind = MachineOptionKind.Int, Default = "1000", Min = 0, Max = 1000000, RequiresReset = false,
        Description = "Instructions between two operator-panel lamp samples while a drawn panel is visible; a lamp glows by the share of samples with its bit on. "
            + "0 = no sampling (lamps show the value at the end of each run slice). In an .ini script: machine.start s370-generic --args \"--panel-sample=1000\".")]
    [MachineOption(Name = PanelRunningAddressOption, Kind = MachineOptionKind.Enum, Default = "show", Values = "show|dark", RequiresReset = false,
        Description = "Panel lamp rows that showed a microcode register while the real machine ran, but the instruction address when it stopped (the Model 50 instruction-address row, "
            + "the Model 65 D register): show = our instruction address while running, only while a drawn panel is visible; dark = dark while running. "
            + "In an .ini script: machine.start s370-generic --args \"--panel-running-address=dark\".")]
    [MachineOption(Name = ClockOption, Kind = MachineOptionKind.Enum, Default = ClockMachine, Values = ClockMachine + "|" + ClockHost, RequiresReset = false,
        ValueLabels = ClockMachine + "=Machine time (stands still while the machine is paused)|" + ClockHost + "=Host time (the computer's real clock)",
        Description = "What the time-of-day clock, clock comparator, CPU timer and interval timer count on (GA22-7000-4 pages 46-50): machine = emulated machine time, "
            + "which keeps its pace however fast the host runs and stands still while the machine is paused (the default); host = the computer's real clock, so the clock "
            + "shows the real date and time. Either way the clock starts at the host's date and time plus time-zone at power-on. A change keeps every timer value. "
            + "On a System/360 (no time-of-day clock) it sets what the interval timer counts on. "
            + "In an .ini script: machine.start s370-generic --args \"--clock=host\".")]
    [MachineOption(Name = TimeZoneOption, Kind = MachineOptionKind.Text, Default = DefaultTimeZone, RequiresReset = false,
        Description = "Time-zone offset added to the host's UTC date and time when the time-of-day clock is started: a sign and four digits hours then minutes, "
            + "-2359 to +2359, such as +0100 (the form of TK5's TZOFFSET). Default +0000 (GMT, the clock's standard, GA22-7000-4 page 47). "
            + "A change starts the clock again from the host's date and time. Not used on a System/360, which has no time-of-day clock. "
            + "In an .ini script: machine.start s370-generic --args \"--time-zone=+0100\".")]
    [MachineOption(Name = ExtensionGeneralOption, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "System/370 only. Later IBM general instructions (ESA/390, z/Architecture: immediate, relative branch, long displacement, compare and trap and more) "
            + "that MVS 3.8J turnkey 5 switches on in System/370 mode. Off = a real System/370 (operation exception). With it on, operation codes 84 and 85 are BRXH and BRXLE "
            + "instead of WRITE DIRECT and READ DIRECT. In an .ini script: machine.start s370-generic --args \"--extension-general=true\".")]
    [MachineOption(Name = ExtensionHexFloatOption, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "System/370 only. Later IBM hexadecimal floating-point instructions (square root, multiply and add, conversions). "
            + "In an .ini script: machine.start s370-generic --args \"--extension-hexfloat=true\".")]
    [MachineOption(Name = ExtensionBinaryFloatOption, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "System/370 only. IBM binary (IEEE) floating-point instructions and the floating-point-control register. "
            + "In an .ini script: machine.start s370-generic --args \"--extension-binaryfloat=true\".")]
    [MachineOption(Name = ExtensionAllOption, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "System/370 only. All three instruction-extension groups at once (general, hex floating point, binary floating point): what MVS 3.8J turnkey 5 asks of its CPU. "
            + "In an .ini script: machine.start s370-generic --args \"--extension-all=true\".")]
    [MachineOption(Name = HostTcpIpOption, Kind = MachineOptionKind.Enum, Default = HostTcpIpOff, Values = HostTcpIpOff + "|" + HostTcpIpSupervisor + "|" + HostTcpIpProblem,
        ValueLabels = HostTcpIpOff + "=Off (a real System/370)|" + HostTcpIpSupervisor + "=Supervisor state only|" + HostTcpIpProblem + "=Every program (problem state too)",
        Description = "System/370 only. Not an IBM instruction: operation code 75 gives programs in the machine this computer's network (host sockets), as the emulator TK5 was built for does. "
            + "Needed by TK5's FTP and HTTP servers and BREXX sockets, which need 'problem'. Any program allowed to use it has this computer's network access. "
            + "In an .ini script: machine.start s370-generic --args \"--host-tcpip=problem\".")]
    [MachineOption(Name = Diagnose8Option, Kind = MachineOptionKind.Bool, Default = "false",
        Description = "System/370 only. Not an IBM function: DIAGNOSE code 8 hands a command line from the machine to the host, which runs it only if diagnose8-command lists it, "
            + "and gives the answer back. Off = DIAGNOSE stops the CPU as not modeled. In an .ini script: machine.start s370-generic --args \"--diagnose8=true\".")]
    [MachineOption(Name = Diagnose8CommandOption, Repeatable = true,
        Description = "A command DIAGNOSE 8 may run: the first word of the command line, case ignored. One per entry; none by default, so every command is refused. "
            + "'none' empties the list. In an .ini script: machine.start s370-generic --args \"--diagnose8=true --diagnose8-command=echo\".")]
    [MachineOption(Name = CoprocessorRunBehindOption, Kind = MachineOptionKind.Int, Default = "0", Min = 0, Max = 1000000, RequiresReset = false,
        Description = CoprocessorRunBehindHelp + " On this machine it reaches the 3705 communications controllers, each at most 32 microseconds "
            + "(the time a control unit may take in a channel signal sequence, GA22-6974-4 page 28, on an interlocked interface, page 8); a larger "
            + "number gives them 32. Seen differently with it: a 3705's requests and status to the channel, and the moment its cycle steals and line "
            + "events show, up to that much later; the CPU, the channels, the timers and every other device are not changed. "
            + "In an .ini script: machine.start s370-generic --args \"--coprocessor-run-behind=32\".")]
    public abstract partial class S370MachineBase : MachineBase, IProgramLoadable, IConfigurableMachine, IConsoleHost, IDisposable
    {
        /// <summary>Setting name: instructions per second of machine time.</summary>
        public const string SpeedOption = "instructions-per-second";

        /// <summary>Speed setting value: as fast as the host can, machine time follows real time (the default).</summary>
        public const string SpeedFull = "full";

        /// <summary>Speed setting value: a fixed number of instructions a second, such as limit:1000000.</summary>
        public const string SpeedLimit = "limit";

        /// <summary>
        /// The scheduler's tick rate at full speed (one tick is one microsecond of real time), and
        /// the usual value of a limit. A chosen value, not from IBM: the CPU counts one unit per
        /// instruction (no timing manual read yet, s370-cpu-plan.md "Cycle timing"), so a limited
        /// machine needs some rate to turn instructions into machine time for device timing.
        /// </summary>
        public const int DefaultInstructionsPerSecond = 1_000_000;

        /// <summary>Most slots run before the operator's requests and the panel are looked at again.</summary>
        private const int MaxBatch = 1024;

        /// <summary>Setting name: main storage in KB.</summary>
        public const string StorageOption = "storage";

        /// <summary>Setting name: the model number STIDP reports.</summary>
        public const string ModelOption = "model";

        /// <summary>Setting name: the CPU identification number STIDP reports.</summary>
        public const string SerialOption = "cpu-id";

        /// <summary>Setting name: the device address the load key reads from (load-unit-address switches).</summary>
        public const string IplDeviceOption = "ipl-device";

        /// <summary>Setting name: the greeting screen a TN3270 client sees on a 3270 when it connects, on or off.</summary>
        public const string GreetingOption = "tn3270-greeting";

        /// <summary>Setting name: the greeting picture file (TK5's herclogo.txt) drawn on the greeting screen.</summary>
        public const string GreetingFileOption = "tn3270-greeting-file";

        /// <summary>tn3270-greeting-file value: look for herclogo.txt beside the IPL disk image (the default).</summary>
        public const string GreetingFileAuto = "auto";

        /// <summary>tn3270-greeting-file value: no picture.</summary>
        public const string GreetingFileNone = "none";

        /// <summary>Setting name: the enable-system-clear key, used by the load key.</summary>
        public const string IplClearOption = "ipl-clear";

        /// <summary>Setting name: what the console printer-keyboards are connected to (terminal or shared).</summary>
        public const string ConsoleConnectionOption = "console-connection";

        /// <summary>Setting name: how fast the console printer-keyboards print.</summary>
        public const string ConsoleSpeedOption = "console-speed";

        /// <summary><see cref="ConsoleSpeedOption"/>: printing takes no machine time.</summary>
        public const string ConsoleSpeedInstant = "instant";

        /// <summary><see cref="ConsoleSpeedOption"/>: the original's printing speed.</summary>
        public const string ConsoleSpeedReal = "real";

        /// <summary>Setting name: how long the disk drives take for a command.</summary>
        public const string DiskSpeedOption = "disk-speed";

        /// <summary><see cref="DiskSpeedOption"/>: disk commands take no machine time.</summary>
        public const string DiskSpeedInstant = "instant";

        /// <summary><see cref="DiskSpeedOption"/>: the drives' real seek, rotation and record times.</summary>
        public const string DiskSpeedReal = "real";

        /// <summary>Setting name: what the clocks count on (machine or host time).</summary>
        public const string ClockOption = "clock";

        /// <summary>Clock setting value: emulated machine time (the default, Ronny 2026-12-02).</summary>
        public const string ClockMachine = "machine";

        /// <summary>Clock setting value: the host's real clock.</summary>
        public const string ClockHost = "host";

        /// <summary>Setting name: the time-zone offset added to the host date when the clock starts.</summary>
        public const string TimeZoneOption = "time-zone";

        /// <summary>The time-zone setting's default: GMT, the clock's standard (GA22-7000-4 page 47).</summary>
        public const string DefaultTimeZone = "+0000";

        /// <summary>The default device list's one entry: a 3215 console at 009. A chosen default.</summary>
        public const string DefaultConsoleEntry = "3215:009";

        /// <summary>Setting name: the general instruction-extension group (OFF by default).</summary>
        public const string ExtensionGeneralOption = "extension-general";

        /// <summary>Setting name: the hexadecimal floating-point extension group (OFF by default).</summary>
        public const string ExtensionHexFloatOption = "extension-hexfloat";

        /// <summary>Setting name: the binary floating-point extension group (OFF by default).</summary>
        public const string ExtensionBinaryFloatOption = "extension-binaryfloat";

        /// <summary>Setting name: all three instruction-extension groups (OFF by default).</summary>
        public const string ExtensionAllOption = "extension-all";

        /// <summary>Setting name: the emulator-only host TCP/IP instruction, operation code 75.</summary>
        public const string HostTcpIpOption = "host-tcpip";

        /// <summary>host-tcpip value: off (the default).</summary>
        public const string HostTcpIpOff = "off";

        /// <summary>host-tcpip value: on, supervisor state only.</summary>
        public const string HostTcpIpSupervisor = "supervisor";

        /// <summary>host-tcpip value: on, problem state too.</summary>
        public const string HostTcpIpProblem = "problem";

        /// <summary>Setting name: the emulator-only DIAGNOSE 8 host commands (OFF by default).</summary>
        public const string Diagnose8Option = "diagnose8";

        /// <summary>Setting name: one command DIAGNOSE 8 may run (repeatable; none by default).</summary>
        public const string Diagnose8CommandOption = "diagnose8-command";

        /// <summary>Main storage size of the generic machines: the 24-bit address limit.</summary>
        public const uint GenericStorageSize = 16 * 1024 * 1024;

        /// <summary>The CPU.</summary>
        private readonly S370Cpu _cpu;

        /// <summary>Emulated machine time for the clocks; told before every scheduler restart so it keeps going forward.</summary>
        private readonly S370MachineTimeSource _machineTime;

        /// <summary>The host's real clock for the clocks.</summary>
        private readonly S370HostTimeSource _hostTime = new S370HostTimeSource();

        /// <summary>The time-of-day clock (System/370); null on a System/360, which has none.</summary>
        private readonly S370TodClock? _tod;

        /// <summary>True while the clocks count on the host's real clock.</summary>
        private bool _hostClock;

        /// <summary>The time-zone offset added when the clock is started.</summary>
        private TimeSpan _timeZone;

        /// <summary>The channels and their devices; made again when the device list changes.</summary>
        private S370ChannelSubsystem _channels;

        /// <summary>The device types the device list can name.</summary>
        private readonly S370DeviceRegistry _registry = S370DeviceRegistry.CreateStandard();

        /// <summary>The device list, one position per <c>deviceN</c> setting; null = empty.</summary>
        private readonly S370DeviceEntry?[] _entries = new S370DeviceEntry?[S370DeviceOptions.Positions];

        /// <summary>The type of each channel, used when a device is on it.</summary>
        private readonly S370ChannelType[] _channelTypes = new S370ChannelType[S370ChannelSubsystem.MaxChannels];

        /// <summary>The devices built from the list, in list order.</summary>
        private readonly List<S370InstalledDevice> _installed = new List<S370InstalledDevice>();

        /// <summary>The host-side consoles of the installed devices, in list order.</summary>
        private readonly List<IMachineConsole> _consoles = new List<IMachineConsole>();

        /// <summary>Plain-words problems met while starting host services.</summary>
        private readonly List<string> _problems = new List<string>();

        /// <summary>
        /// The <c>console-connection</c> setting as last given, or null when it was never given
        /// (then the consoles' connections are left as the host set them).
        /// </summary>
        private SerialConnectionSetting? _consoleConnection;

        /// <summary>The <c>console-speed</c> setting: true = instant.</summary>
        private bool _consoleInstant = true;

        /// <summary>The <c>disk-speed</c> setting: true = instant (the default, Ronny 2026-12-05).</summary>
        private bool _diskInstant = true;

        /// <summary>The load-unit-address setting: the IPL device address, or -1 when none is set.</summary>
        private int _iplDevice = -1;

        /// <summary>The enable-system-clear setting used by the load key.</summary>
        private bool _iplClear;

        /// <summary>
        /// The greeting screen every 3270 display station of the machine shows a TN3270 client that
        /// connects (tn3270-greeting, tn3270-greeting-file); one object, given to each display when
        /// the device list is built, and kept up to date by <see cref="UpdateGreeting"/>.
        /// </summary>
        private readonly Ibm3270Greeting _greeting = new Ibm3270Greeting { Enabled = true };

        /// <summary>The tn3270-greeting-file setting as written: auto, none or a path.</summary>
        private string _greetingFile = GreetingFileAuto;

        /// <summary>The OFF-by-default CPU groups and extras the settings switch on (S370Facility.Optional bits).</summary>
        private S370Facility _optional;

        /// <summary>The load indicator (GA22-7000-4 page 245): on from the load key until the IPL PSW is loaded.</summary>
        private bool _loadIndicator;

        /// <summary>Why the last initial program load did not complete, in plain words; null when none failed.</summary>
        private string? _loadFailure;

        /// <summary>True from the load key until the channel reports the end of the IPL I/O operation.</summary>
        private bool _iplInProgress;

        /// <summary>The host services have been started (first run); new ones start at once.</summary>
        private bool _servicesStarted;

        /// <summary>The machine has been disposed.</summary>
        private bool _disposed;

        /// <summary>How file fields (and the operator commands' file names) become full paths.</summary>
        private readonly S370HostFiles _files;

        /// <summary>
        /// Problems the host services report on their own threads (a refused deck on a card
        /// reader port, a CTC link problem), waiting for the machine thread to move them to
        /// <see cref="Problems"/>. A thread-safe queue: <see cref="_problems"/> is a plain list
        /// owned by the machine thread.
        /// </summary>
        private readonly ConcurrentQueue<string> _postedProblems = new ConcurrentQueue<string>();

        /// <summary>The bus holding main storage.</summary>
        private readonly SystemBusType _bus;

        /// <summary>Main storage, also behind the bus.</summary>
        private readonly byte[] _storage;

        /// <summary>Build the machine.</summary>
        /// <param name="model">System/360 or System/370.</param>
        /// <param name="storageSize">Main storage size in bytes.</param>
        protected S370MachineBase(S370Model model, uint storageSize)
            : this(BuildComponents(model, storageSize))
        {
        }

        /// <summary>Second stage of construction, after the parts exist.</summary>
        /// <param name="parts">Bus, CPU and storage.</param>
        private S370MachineBase((SystemBusType Bus, S370Cpu Cpu, byte[] Storage) parts)
            : base(parts.Bus, parts.Cpu)
        {
            _bus = parts.Bus;
            _cpu = parts.Cpu;
            _storage = parts.Storage;

            // Channels and devices come from the device list. Their timing runs on the scheduler,
            // whose clock is the CPU's instruction count at the instructions-per-second rate.
            EnableDeviceScheduler(DefaultInstructionsPerSecond);
            for (int c = 0; c < _channelTypes.Length; c++) _channelTypes[c] = S370ChannelType.ByteMultiplexer;

            // The clocks (CPU README "Timing"): machine time by default (Ronny 2026-12-02). A
            // System/370 gets a time-of-day clock, started at the host's date and time (the
            // RetroCore power-on, S370TodClock.PowerOnFromHostDate); the interval timer then counts
            // on the clock's source. A System/360 has no time-of-day clock, so its interval
            // timer gets the source itself (S370Cpu.IntervalTimerSource).
            _machineTime = new S370MachineTimeSource(MachineNanoseconds, MachineTicks, MachineTickRate);
            if (_cpu.Model.Model == S370Model.System370)
            {
                _tod = new S370TodClock(_machineTime);
                _tod.PowerOnFromHostDate(TimeSpan.Zero);
                _cpu.TodClock = _tod;
            }
            else
            {
                _cpu.IntervalTimerSource = _machineTime;
            }

            // The disk types need the machine time (the same the scheduler ticks carry, so a
            // disk's seek ends on the channel's clock) and the media folder for relative paths.
            string folder = RetroCorePaths.GetMachineFolderName(GetType());
            S370HostFiles files = new S370HostFiles(RetroCorePaths.GetMachineMediaRoot(folder), RetroCorePaths.BuildVariables(folder));
            _files = files;
            _files = files;
            S370DasdDeviceType.RegisterAll(_registry, MachineNanoseconds, files.MediaRoot, RetroCorePaths.BuildVariables(folder));

            // Tape, unit record, 3287 and CTC: the same clock and the same file rule.
            S370TapeDeviceType.RegisterAll(_registry, MachineNanoseconds, files);
            _registry.Register(new S370CardReaderDeviceType(false, MachineNanoseconds, files));
            _registry.Register(new S370CardPunchDeviceType(false, MachineNanoseconds, files));
            _registry.Register(new S370CardReaderDeviceType(true, MachineNanoseconds, files));
            _registry.Register(new S370CardPunchDeviceType(true, MachineNanoseconds, files));
            _registry.Register(new S370PrinterDeviceType(false, MachineNanoseconds, files));
            _registry.Register(new S370PrinterDeviceType(true, MachineNanoseconds, files));
            _registry.Register(new S370Printer3287DeviceType(files));
            _registry.Register(new S370CtcDeviceType());
            _registry.Register(new S370Comm3705DeviceType(files));
            _registry.Register(new S370Tcu2703DeviceType());

            // The default list: one 3215 console at 009. A chosen default (the console manuals
            // give 009 and 01F as usual console addresses); the setting's Default says the same.
            _entries[0] = S370DeviceEntry.Parse(DefaultConsoleEntry, _registry);
            _channels = new S370ChannelSubsystem(_bus, _cpu);
            ApplyDeviceList();
            UpdateGreeting();
            LogPowerOn();
            Reset();
        }

        /// <summary>
        /// Gets the channel subsystem. The device list installs channels and attaches devices
        /// here; a test may attach more. A change of the device list replaces it with a new one.
        /// </summary>
        public S370ChannelSubsystem Channels => _channels;

        /// <summary>Gets the device types the device list can name. Register more before applying a list that uses them.</summary>
        public S370DeviceRegistry DeviceTypes => _registry;

        /// <summary>Gets the devices built from the device list, in list order.</summary>
        public IReadOnlyList<S370InstalledDevice> InstalledDevices => _installed;

        /// <summary>Gets the problems met while starting host services (a TCP port in use, for example), in plain words.</summary>
        public IReadOnlyList<string> Problems => _problems;

        /// <summary>
        /// Gets the first console of the device list.
        /// </summary>
        /// <exception cref="InvalidOperationException">When the device list has no console device.</exception>
        public IMachineConsole PrimaryConsole => _consoles.Count > 0
            ? _consoles[0]
            : throw new InvalidOperationException("This machine's device list has no console device (3215, 3210 or 1052).");

        /// <summary>Gets the host-side consoles of the device list, in list order (empty when it has none).</summary>
        public IReadOnlyList<IMachineConsole> Consoles => _consoles;

        /// <summary>Gets the CPU.</summary>
        public S370Cpu S370 => _cpu;

        /// <summary>
        /// Gets the IPL device address set by the <c>ipl-device</c> setting (the load-unit-address
        /// switches), or -1 when none is set.
        /// </summary>
        public int IplDevice => _iplDevice;

        /// <summary>
        /// Gets a value indicating whether the load indicator is on: from the load key until the
        /// IPL PSW is loaded; it stays on when the load did not complete, and the CPU then idles
        /// (GA22-7000-4 pages 55 and 245).
        /// </summary>
        public bool LoadIndicator => _loadIndicator;

        /// <summary>Gets why the last initial program load did not complete, in plain words, or null.</summary>
        public string? LoadFailure => _loadFailure;

        /// <summary>
        /// Gets the OFF-by-default CPU groups and emulator-only extras the settings have switched
        /// on (extension-*, host-tcpip, diagnose8).
        /// </summary>
        public S370Facility OptionalFacilities => _optional;

        /// <summary>
        /// Gets or sets where DIAGNOSE 8 sends a command its list allows (the CPU's
        /// <see cref="S370Cpu.HostCommands"/>). A host connects its command dispatcher here; with
        /// none attached an allowed command answers that no handler is attached.
        /// </summary>
        public IS370HostCommands? HostCommands
        {
            get => _cpu.HostCommands;
            set => _cpu.HostCommands = value;
        }

        /// <summary>Gets a value indicating whether the clocks count on the host's real clock (<c>clock=host</c>) rather than machine time.</summary>
        public bool HostClock => _hostClock;

        /// <summary>Gets the time-zone offset added when the time-of-day clock is started.</summary>
        public TimeSpan TimeZone => _timeZone;

        /// <summary>Gets the time-of-day clock, or null on a System/360.</summary>
        public S370TodClock? TodClock => _tod;

        /// <summary>Gets main storage (the same bytes the bus serves).</summary>
        public byte[] MainStorage => _storage;

        /// <inheritdoc/>
        public string[] ProgramFileExtensions => new[] { ".core", ".bin" };

        /// <summary>
        /// Copy a storage image to address 0 and load the PSW from address 0.
        /// </summary>
        /// <param name="data">The image; at least 8 bytes (the PSW) and no larger than storage.</param>
        /// <param name="autoRun">
        /// Ignored: the machine never starts by itself; the user starts it (or steps it in the debugger).
        /// </param>
        /// <returns>False when the image is too small or too large.</returns>
        public bool LoadProgram(byte[] data, bool autoRun)
        {
            if (data == null || data.Length < 8 || data.Length > _storage.Length) return false;
            Reset();
            Array.Clear(_storage);

            // A fresh image starts like a system-clear reset: storage and storage keys zero
            // (GA22-7000-4 "System-Clear Reset").
            _cpu.StorageKeys.Clear();
            Buffer.BlockCopy(data, 0, _storage, 0, data.Length);
            ulong psw = 0;
            for (int n = 0; n < 8; n++) psw = (psw << 8) | data[n];

            // The image ends like an IPL: the PSW is loaded from location 0 and the CPU is in the
            // operating state (GA22-7000-4 page 55); power-on above left it stopped (page 51).
            if (!_cpu.LoadIplPsw(psw))
            {
                // A PSW with a format error: an IPL would leave the load indicator on, but an image
                // is a host convenience, so the PSW goes in as it is and START is pressed, as an
                // operator could, and the CPU reports the error at its first instruction.
                _cpu.Registers.Psw = psw;
                _cpu.Start();
            }

            return true;
        }

        /// <summary>
        /// <c>machine.load PATH</c> in retrocore-cli (and a dropped file): load a .core or .bin
        /// storage image the same way as <see cref="LoadProgram"/>.
        /// </summary>
        /// <param name="path">Absolute path to the file.</param>
        /// <returns>True when the file was a storage image and was loaded.</returns>
        public override bool TryLoadFile(string path)
        {
            string ext = System.IO.Path.GetExtension(path);
            if (!string.Equals(ext, ".core", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ext, ".bin", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return ((IProgramLoadable)this).LoadProgramFile(path, false);
        }

        /// <summary>
        /// Apply the machine settings (<c>--storage=KB</c>, <c>--model=NNNN</c>,
        /// <c>--cpu-id=N</c>). A storage change clears storage and the storage keys, as a
        /// system-clear reset does. Arguments for other settings are left alone.
        /// </summary>
        /// <param name="args">The arguments.</param>
        /// <exception cref="ArgumentException">When a value is not valid.</exception>
        public void ConfigureFromArgs(string[] args)
        {
            if (args == null) return;
            S370CpuIdentity id = _cpu.Identity;

            // The OFF-by-default CPU groups and extras, and the DIAGNOSE 8 command list (null =
            // no diagnose8-command argument: the list stays as it is).
            S370Facility optional = _optional;
            List<string>? commands = null;

            // The device list is read into copies and checked whole before anything changes.
            S370DeviceEntry?[] entries = (S370DeviceEntry?[])_entries.Clone();
            S370ChannelType[] channelTypes = (S370ChannelType[])_channelTypes.Clone();
            bool listChanged = false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (TryIndexed(a, S370DeviceOptions.DevicePrefix, S370DeviceOptions.Positions, out int position, out string text))
                {
                    entries[position] = S370DeviceEntry.Parse(text, _registry);
                    listChanged = true;
                }
                else if (TryIndexed(a, S370DeviceOptions.ChannelPrefix, S370ChannelSubsystem.MaxChannels, out int channel, out text))
                {
                    if (string.Equals(text, S370DeviceOptions.ByteMultiplexer, StringComparison.OrdinalIgnoreCase)) channelTypes[channel] = S370ChannelType.ByteMultiplexer;
                    else if (string.Equals(text, S370DeviceOptions.BlockMultiplexer, StringComparison.OrdinalIgnoreCase)) channelTypes[channel] = S370ChannelType.BlockMultiplexer;
                    else throw new ArgumentException(S370DeviceOptions.ChannelPrefix + channel.ToString(CultureInfo.InvariantCulture) + " must be "
                        + S370DeviceOptions.ByteMultiplexer + " or " + S370DeviceOptions.BlockMultiplexer + ", not '" + text + "'.", nameof(args));
                    listChanged = true;
                }
                else if (TryOptionalSetting(a, ref optional, ref commands))
                {
                    // extension-*, host-tcpip, diagnose8, diagnose8-command: read below.
                }
                else if (TryValue(a, IplDeviceOption, out text))
                {
                    _iplDevice = string.Equals(text, S370DeviceEntry.NoneText, StringComparison.OrdinalIgnoreCase) || text.Length == 0
                        ? -1
                        : S370DeviceEntry.ParseAddress(text.ToUpperInvariant());
                }
                else if (TryValue(a, GreetingOption, out text))
                {
                    if (!bool.TryParse(text, out bool greeting))
                    {
                        throw new ArgumentException(GreetingOption + " must be true or false, not '" + text + "'.", nameof(args));
                    }

                    _greeting.Enabled = greeting;
                }
                else if (TryValue(a, GreetingFileOption, out text))
                {
                    if (text.Length == 0)
                    {
                        throw new ArgumentException(GreetingFileOption + " must be auto, none or a file path, not empty.", nameof(args));
                    }

                    _greetingFile = text;
                }
                else if (TryValue(a, IplClearOption, out text))
                {
                    if (!bool.TryParse(text, out bool clear))
                    {
                        throw new ArgumentException(IplClearOption + " must be true or false, not '" + text + "'.", nameof(args));
                    }

                    _iplClear = clear;
                }
                else if (TryValue(a, ConsoleConnectionOption, out text))
                {
                    if (!SerialConnectionSetting.TryParseTerminalOrShared(text, out SerialConnectionSetting? setting, out string? error) || setting == null)
                    {
                        throw new ArgumentException(ConsoleConnectionOption + ": " + error, nameof(args));
                    }

                    _consoleConnection = setting;
                    ApplyConsoleConnections();
                }
                else if (TryValue(a, ConsoleSpeedOption, out text))
                {
                    bool instant = string.Equals(text, ConsoleSpeedInstant, StringComparison.OrdinalIgnoreCase);
                    if (!instant && !string.Equals(text, ConsoleSpeedReal, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException(ConsoleSpeedOption + " must be instant or real, not '" + text + "'.", nameof(args));
                    }

                    _consoleInstant = instant;
                    ApplyConsoleSpeed();
                }
                else if (TryValue(a, DiskSpeedOption, out text))
                {
                    bool instant = string.Equals(text, DiskSpeedInstant, StringComparison.OrdinalIgnoreCase);
                    if (!instant && !string.Equals(text, DiskSpeedReal, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException(DiskSpeedOption + " must be instant or real, not '" + text + "'.", nameof(args));
                    }

                    _diskInstant = instant;
                    ApplyDiskSpeed();
                }
                else if (TryValue(a, ClockOption, out text))
                {
                    if (string.Equals(text, ClockMachine, StringComparison.OrdinalIgnoreCase)) SetClockSource(false);
                    else if (string.Equals(text, ClockHost, StringComparison.OrdinalIgnoreCase)) SetClockSource(true);
                    else throw new ArgumentException(ClockOption + " must be " + ClockMachine + " or " + ClockHost + ", not '" + text + "'.", nameof(args));
                }
                else if (TryValue(a, TimeZoneOption, out text))
                {
                    TimeSpan zone = ParseTimeZone(text);
                    if (zone != _timeZone)
                    {
                        _timeZone = zone;
                        _tod?.PowerOnFromHostDate(zone);
                    }
                }
                else if (TryValue(a, StorageOption, out text))
                {
                    if (!uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out uint kb)
                        || kb < 2 || kb > 16384 || (kb & 1) != 0)
                    {
                        throw new ArgumentException("storage must be a multiple of 2 KB from 2 to 16384, not '" + text + "'.", nameof(args));
                    }

                    if (kb * 1024 != _cpu.StorageSize)
                    {
                        _cpu.ConfigureStorage(kb * 1024);
                        Array.Clear(_storage);
                        Reset();
                    }
                }
                else if (TryValue(a, ModelOption, out text))
                {
                    S370CpuModelNumber model;
                    if (string.Equals(text, "generic", StringComparison.OrdinalIgnoreCase)) model = S370CpuModelNumber.Generic;
                    else if (!Enum.TryParse("Model" + text, true, out model) || !Enum.IsDefined(model))
                    {
                        throw new ArgumentException("model '" + text + "' is not a known System/360 or System/370 model.", nameof(args));
                    }

                    id = S370CpuIdentity.ForModel(model, id.IdentificationNumber);
                }
                else if (TryValue(a, SpeedOption, out text))
                {
                    bool full = string.Equals(text, SpeedFull, StringComparison.OrdinalIgnoreCase);
                    string number = text.StartsWith(SpeedLimit + ":", StringComparison.OrdinalIgnoreCase) ? text.Substring(SpeedLimit.Length + 1) : text;
                    int ips = DefaultInstructionsPerSecond;
                    if (!full && (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out ips) || ips < 1000 || ips > 100_000_000))
                    {
                        throw new ArgumentException("instructions-per-second must be full, or a number from 1000 to 100000000, not '" + text + "'.", nameof(args));
                    }

                    SetHostSpeed(full);
                    DeviceScheduler!.UpdateCpuClockSpeed(ips);

                    // The new rate scaled the devices' interval with it; every instruction again,
                    // so their events are seen on the first instruction after they are due.
                    ScheduleEveryInstruction();
                    _cpu.TickRateChanged();

                    // The host runs the CPU at CpuClockHz. Without this the devices and clocks
                    // counted at the new rate while the CPU still got the old number of
                    // instructions a second, so a higher rate made the machine slower.
                    CpuClockHz = ips;
                }
                else if (TryValue(a, CoprocessorRunBehindOption, out text))
                {
                    // MachineBase: the scheduler's run-behind time for the 3705s (IRunBehindDevice).
                    ApplyCoprocessorRunBehind(text);
                }
                else if (TryPanelSetting(a))
                {
                    // panel, panel-sample, panel-running-address: S370MachineBase.OperatorPanel.cs.
                }
                else if (TryValue(a, SerialOption, out text))
                {
                    if (!uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out uint serial) || serial > 0xFFFFFF)
                    {
                        throw new ArgumentException("cpu-id must be a number from 0 to 16777215, not '" + text + "'.", nameof(args));
                    }

                    id = new S370CpuIdentity(id.VersionCode, serial, id.ModelNumber, id.MaximumMcelLength);
                }
            }

            _cpu.Identity = id;
            if (optional != _optional)
            {
                // Throws for a System/360 (the extensions are System/370 only) before anything changes.
                _cpu.ConfigureOptionalFacilities(optional);
                _optional = optional;
            }

            if (commands != null) _cpu.AllowedHostCommands = commands.ToArray();
            if (listChanged)
            {
                CheckDeviceList(entries, channelTypes);
                Array.Copy(entries, _entries, entries.Length);
                Array.Copy(channelTypes, _channelTypes, channelTypes.Length);
                ApplyDeviceList();
            }

            // The model, CPU id, IPL device or greeting settings may have changed.
            UpdateGreeting();
        }

        /// <summary>
        /// Bring the greeting's machine facts and picture file up to date: the machine's name, the
        /// CPU model number and identification number STORE CPU ID gives, one processor (the machine
        /// has one CPU), and the greeting file the tn3270-greeting-file setting names or finds.
        /// </summary>
        private void UpdateGreeting()
        {
            MachineAttribute? described = GetDescription();
            _greeting.MachineName = described != null ? described.DisplayName : GetType().Name;
            S370CpuIdentity id = _cpu.Identity;
            _greeting.CpuModel = id.ModelNumber.ToString("X4", CultureInfo.InvariantCulture);
            _greeting.CpuSerial = id.IdentificationNumber.ToString("X6", CultureInfo.InvariantCulture);
            _greeting.Processors = 1;
            _greeting.File = GreetingFilePath();
        }

        /// <summary>
        /// The greeting picture file: none for <see cref="GreetingFileNone"/>; for
        /// <see cref="GreetingFileAuto"/> TK5's herclogo.txt in the folder of the IPL device's disk
        /// image or the folder above it (a TK5 folder holds dasd\tk5res.390 and herclogo.txt beside
        /// dasd), the first that exists, else none; otherwise the path as given, resolved like a
        /// device list file (it may not exist: the display then says so when a client connects).
        /// </summary>
        /// <returns>The full path, or an empty string for none.</returns>
        private string GreetingFilePath()
        {
            if (string.Equals(_greetingFile, GreetingFileNone, StringComparison.OrdinalIgnoreCase)) return string.Empty;
            if (!string.Equals(_greetingFile, GreetingFileAuto, StringComparison.OrdinalIgnoreCase)) return _files.Resolve(_greetingFile);
            if (_iplDevice < 0) return string.Empty;
            for (int i = 0; i < _entries.Length; i++)
            {
                S370DeviceEntry? e = _entries[i];
                if (e == null || e.Address != _iplDevice || e.Parameters.Length < 2) continue;
                if (!_registry.TryFind(e.TypeName, out IS370DeviceType? type) || type is not S370DasdDeviceType) return string.Empty;
                string? folder = Path.GetDirectoryName(_files.Resolve(e.Parameters[1]));
                for (int up = 0; up < 2 && !string.IsNullOrEmpty(folder); up++)
                {
                    string candidate = Path.Combine(folder, Ibm3270GreetingFile.FileName);
                    if (File.Exists(candidate)) return candidate;
                    folder = Path.GetDirectoryName(folder);
                }

                return string.Empty;
            }

            return string.Empty;
        }

        /// <summary>
        /// The operator pressed the load key: initial program loading from the device the
        /// <c>ipl-device</c> setting names (GA22-7000-4 "Initial Program Loading", pages 54-55).
        /// Call on the machine thread; the IPL I/O operation then runs in machine time during
        /// <see cref="Run"/>.
        /// </summary>
        /// <remarks>
        /// <para>The load key first performs system-clear reset (<c>ipl-clear</c> true) or
        /// initial program reset: initial CPU reset, and I/O system reset in the channels, which
        /// signals system reset to every device (pages 50-53, 195). Then the channel subsystem
        /// runs the IPL I/O operation (<see cref="S370ChannelSubsystem.StartInitialProgramLoad"/>):
        /// the implied read IPL CCW into locations 0-23, chaining on to the CCWs at 8 and 16.
        /// When it ends without exceptional conditions the PSW is loaded from location 0, the
        /// I/O address is stored (2-3 for a BC-mode PSW; 185 zero and 186-187 for an EC-mode
        /// PSW), and the load indicator goes off.</para>
        /// <para>Otherwise "the CPU idles, and the load indicator remains on" (page 55): the
        /// device is not operational (no device at the address), the device or channel signaled
        /// anything other than channel end, device end or status modifier, or the PSW at 0 has a
        /// format error. The I/O address is not stored then. <see cref="LoadFailure"/> says
        /// which, in plain words.</para>
        /// </remarks>
        /// <exception cref="InvalidOperationException">When no IPL device is set.</exception>
        public void PressLoadKey()
        {
            if (_iplDevice < 0)
            {
                throw new InvalidOperationException("No IPL device is set: give the " + IplDeviceOption + " setting a device address first, such as --" + IplDeviceOption + "=190.");
            }

            ushort address = (ushort)_iplDevice;
            LogLoadKey(address);

            // The reset the load key performs (pages 50, 53): system-clear reset with the
            // enable-system-clear key on, else initial program reset. Both do initial CPU reset
            // and I/O system reset; system-clear also zeroes storage and the storage keys.
            // General and floating-point registers are kept: the manual lets a model clear them
            // or not ("In most models the contents of the registers are cleared to zeros, but in
            // some the contents may be left unchanged"), and this generic machine leaves them.
            if (_iplClear)
            {
                Array.Clear(_storage);
                _cpu.StorageKeys.Clear();
            }

            _cpu.InitialCpuReset();
            _channels.IoSystemReset();
            _loadIndicator = true;
            _loadFailure = null;
            _iplInProgress = false;

            // Page 55: "the CPU idles, and the load indicator remains on. This occurs when the
            // device designated by the address set up on the load-unit-address switches is not
            // operational ... The address of the I/O device used in the IPL operation is not
            // stored."
            if (_channels.StartInitialProgramLoad(address, IplEnded) == 3)
            {
                _loadFailure = "The IPL device " + address.ToString("X3", CultureInfo.InvariantCulture)
                    + " is not operational (no device at that address): the CPU idles with the load indicator on (GA22-7000-4 page 55).";
                LogLoadFailed();
                return;
            }

            _iplInProgress = true;
            LogIplStarted(address);
        }

        /// <summary>
        /// The operator pressed the start key: the stopped state becomes the operating state
        /// (GA22-7000-4 page 31, <see cref="S370Cpu.Start"/>); no effect when the CPU is not
        /// stopped. Call on the machine thread.
        /// </summary>
        public void PressStartKey()
        {
            LogKey("start");
            _cpu.Start();
        }

        /// <summary>
        /// The operator pressed the stop key: the CPU's stop function (GA22-7000-4 pages 31 and
        /// 247). The CPU enters the stopped state at the end of the current instruction, after
        /// taking the pending interruptions it is enabled for. Call on the machine thread.
        /// </summary>
        /// <returns>True when the stop function started; false (no effect) when the CPU is already stopped.</returns>
        public bool PressStopKey()
        {
            LogKey("stop");
            return _cpu.PressStopKey();
        }

        /// <summary>
        /// The operator pressed the store-status key (GA22-7000-4 pages 54 and 247): the CPU's
        /// status goes to the save area at absolute 216-511, only in the stopped state. Call on the
        /// machine thread.
        /// </summary>
        /// <returns>True when status was stored; false (nothing done) when the CPU is not stopped.</returns>
        /// <exception cref="InvalidOperationException">When the model has no store-status facility (a System/360).</exception>
        public bool PressStoreStatusKey()
        {
            LogKey("store-status");
            return _cpu.StoreStatus();
        }

        /// <summary>
        /// The operator pressed the interrupt key: an external-interruption request
        /// (GA22-7000-4 page 86). A CPU stopped in a wait it is enabled for leaves the wait at
        /// the next run. Call on the machine thread.
        /// </summary>
        public void PressInterruptKey()
        {
            LogKey("interrupt");
            _cpu.PressInterruptKey();
        }

        /// <summary>
        /// The operator pressed the restart key: a restart interruption (GA22-7000-4 page 88),
        /// which also ends a wait. Call on the machine thread.
        /// </summary>
        /// <exception cref="InvalidOperationException">On System/360, which has no restart key function.</exception>
        public void PressRestartKey()
        {
            LogKey("restart");
            _cpu.Restart();
        }

        /// <summary>
        /// The operator pressed the REQUEST key of the console printer-keyboard at an address:
        /// attention status from that device (GA24-3557-3 page 17). Call on the machine thread.
        /// </summary>
        /// <param name="address">The console's device address.</param>
        /// <exception cref="ArgumentException">When no console printer-keyboard is at that address.</exception>
        public void PressRequestKey(ushort address)
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_installed[i].Entry.Address == address && _installed[i].Device is S370ConsolePrinterKeyboard console)
                {
                    console.PressRequestKey();
                    return;
                }
            }

            throw new ArgumentException("No console printer-keyboard is at device address " + address.ToString("X3", CultureInfo.InvariantCulture) + ".", nameof(address));
        }

        /// <summary>
        /// Start the host services of the devices (TCP servers). Run does this the first time
        /// the machine runs; a host may call it earlier. A service that cannot start is added to
        /// <see cref="Problems"/> in plain words and left off; the machine goes on.
        /// </summary>
        public void StartHostServices()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_servicesStarted) return;
            _servicesStarted = true;
            for (int i = 0; i < _installed.Count; i++) StartService(_installed[i]);
        }

        /// <summary>Stop every host service (TCP servers close). The machine cannot run its services again after this.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            // The host TCP/IP instruction's host sockets.
            _cpu.HostTcpIp?.Dispose();
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_installed[i].Service is IS370ProblemSource source) source.ProblemReported -= PostProblem;
                _installed[i].Service?.Dispose();
                TakeOffSharedServer(_installed[i]);
                _installed[i].Owned?.Dispose();
            }

            GC.SuppressFinalize(this);
        }

        /// <inheritdoc/>
        public override void Reset()
        {
            LogReset();
            _cpu.Reset();

            // Power-on reset includes initial CPU reset, and so CPU reset, which leaves the CPU in
            // the stopped state (GA22-7000-4 pages 50-52): nothing runs until LOAD or START. The
            // CPU package's Reset sets the registers only and leaves the CPU operating, so before
            // this the machine ran from zeroed storage at power-on and took a program
            // interruption with a zero new PSW over and over (TK5 log, 2026-12-02).
            _cpu.CpuReset();
            _channels?.Reset();

            // The scheduler's time starts again from zero; the machine time source must be told
            // first so the clocks keep going forward (S370MachineTimeSource.BeforeTimeRestart).
            _machineTime?.BeforeTimeRestart();
            DeviceScheduler?.ResetScheduling();
            _loadIndicator = false;
            _iplInProgress = false;
            GuestPoweredOff = false;
            RunState = MachineRunState.Stopped;
        }

        /// <summary>
        /// Gets a value indicating whether the CPU stopped as a debugger break: a breakpoint
        /// (PAUSED), a halt or a crash. The CPU's stopped state (STOP) is not one: it is the
        /// operator state the LOAD, START and manual keys work in (GA22-7000-4 "Stopped State").
        /// </summary>
        public override bool IsCpuAtDebugStop =>
            (_cpu.StopMode & (StopMode.PAUSED | StopMode.HALT | StopMode.CRASHED)) != 0;

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            if (maxInstructions <= 0)
            {
                RunState = MachineRunState.Stopped;
                return 0;
            }

            // Before the early return below: a problem posted while the load had failed was not
            // shown until the next load.
            ApplyPostedProblems();
            if (_loadIndicator && !_iplInProgress)
            {
                // A load that did not complete: the CPU idles with the load indicator on and
                // executes nothing until the next load or reset (GA22-7000-4 page 55).
                LogIdle("the load did not complete, the CPU idles with the load indicator on");
                RunState = MachineRunState.Stopped;
                if (_hostSpeed) RestAndForgetTime();
                return 0;
            }

            if (!_servicesStarted && !_disposed) StartHostServices();
            if (IsHeldByDebugger(_cpu)) return 0;
            EnterRunning();
            long executed = 0;
            long startedAt = _hostSpeed ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            _sliceWaited = 0;
            try
            {
                // The IPL I/O operation: the CPU executes nothing while it runs, machine time
                // goes on one CPU step per slot (as in an idle wait) so the channel and the
                // device can work. Each slot counts against the run's budget.
                int slots = 0;
                if (_hostSpeed)
                {
                    BeginHostTime();
                    if (_iplInProgress) RestWhile(true, maxInstructions);
                }

                while (!_hostSpeed && _iplInProgress && slots < maxInstructions && !StopRequested)
                {
                    // Nothing but a device can end the IPL, so the slots up to the next one that
                    // is due go by in one step.
                    int gap = IdleSlots(Math.Min(MaxBatch, maxInstructions - slots));
                    DeviceScheduler!.ProcessTicks(gap);
                    slots += gap;
                }

                if (_loadIndicator)
                {
                    // Still loading, or the load did not complete (page 55).
                    return 0;
                }

                maxInstructions -= slots;

                // The CPU's stopped state (CPU reset, power-on, SYSTEM RESET, a SIGNAL PROCESSOR
                // stop) is an operator state, not a fault: the CPU executes no instructions, but
                // the channels, the devices and the timers go on and the operator keys work
                // (GA22-7000-4 "Stopped State"). Machine time goes on one step per slot, as during
                // the IPL above; the machine is not halted. Halting it here stopped the engine from
                // ever running the machine again, so a LOAD pressed after power-on never got its
                // IPL done and the console never printed (TK5, 2026-12-02).
                if (_cpu.Stopped)
                {
                    LogIdle("the CPU is in the stopped state (channels, devices and timers go on; START or LOAD leaves it)");
                    if (_hostSpeed)
                    {
                        RestWhile(false, maxInstructions);
                        return 0;
                    }

                    int idle = 0;
                    while (_cpu.Stopped && !_iplInProgress && idle < maxInstructions && !StopRequested)
                    {
                        // Only a device or the operator ends it: the slots up to the next device
                        // that is due go by in one step (the operator is looked at every batch).
                        int gap = IdleSlots(Math.Min(MaxBatch, maxInstructions - idle));
                        DeviceScheduler!.ProcessTicks(gap);
                        idle += gap;
                    }

                    return 0;
                }

                LogRunning();
                _cpu.TakeIdleWait();
                _cpu.NoteTick(_machineTime!.Ticks);
                if (_hostSpeed)
                {
                    executed = RunAtHostSpeed(maxInstructions);
                    return executed;
                }

                while (executed < maxInstructions && !StopRequested)
                {
                    // The batch ends at the next operator-panel lamp sample, so sampling costs
                    // nothing inside the per-instruction loop (PanelBatch returns the batch
                    // unchanged while no drawn panel is visible or panel-sample is 0).
                    int batch = PanelBatch(Math.Min(MaxBatch, maxInstructions - (int)executed));
                    for (int i = 0; i < batch; i++)
                    {
                        int ticks = _cpu.ExecuteOne();
                        if (_cpu.TakeIdleWait())
                        {
                            // An enabled wait with nothing to take: the steps up to the next
                            // device that is due or the next timer event would do nothing, so
                            // they go by at once. Each one still counts as a slot.
                            ticks = WaitSlots(batch - i);
                            i += ticks - 1;
                            executed += ticks - 1;
                        }

                        DeviceScheduler!.ProcessTicks(ticks);
                        _cpu.NoteTick(_machineTime!.Ticks);
                        if (_cpu.StopMode != StopMode.NONE)
                        {
                            // The stopped state is the operator state above, not a halt: the next
                            // slice keeps the channels and devices going.
                            if (_cpu.Stopped) return executed;
                            LogCpuHalt();
                            EnterStoppedByCpu(_cpu.StopMode, _cpu.LastStopReason);
                            return executed;
                        }

                        executed++;
                    }

                    PanelBatchDone(batch);
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running) EnterStopped();
                if (startedAt != 0) HostSpeedMeter.SliceEnded(startedAt, _sliceWaited, _cpu.TotalInstructionsExecuted);

                // The operator panel: the status lamps the strip reads are brought up to date every
                // slice; a drawn panel, when one is visible, gets a snapshot (one display tick).
                if (_panelValues.Watched) PublishPanel();
                else FillPanelNow();
            }

            return executed;
        }

        /// <summary>
        /// The channel reports the end of the IPL I/O operation (GA22-7000-4 page 54-55): load the
        /// PSW from location 0, store the I/O address, turn the load indicator off; or idle with
        /// the load indicator on.
        /// </summary>
        /// <param name="ioAddress">The IPL device address.</param>
        /// <param name="completed">True when the operation ended without exceptional conditions.</param>
        /// <param name="unit">The unit status it ended with.</param>
        /// <param name="channel">The channel status it ended with.</param>
        private void IplEnded(ushort ioAddress, bool completed, S370UnitStatus unit, S370ChannelStatus channel)
        {
            _iplInProgress = false;
            string device = ioAddress.ToString("X3", CultureInfo.InvariantCulture);
            if (!completed)
            {
                // Page 55: "when the device or channel signals any condition other than channel
                // end, device end, or status modifier ... The address of the I/O device used in
                // the IPL operation is not stored."
                _loadFailure = "The IPL I/O operation from " + device + " did not complete: unit status "
                    + ((byte)unit).ToString("X2", CultureInfo.InvariantCulture) + ", channel status "
                    + ((byte)channel).ToString("X2", CultureInfo.InvariantCulture)
                    + ". The CPU idles with the load indicator on (GA22-7000-4 page 55).";
                LogLoadFailed();
                return;
            }

            // Location 0 is absolute here: initial CPU reset made the prefix zero (page 51).
            ulong psw = 0;
            for (uint n = 0; n < 8; n += 4) psw = (psw << 32) | Bus.ReadMemory32(n);
            if (!_cpu.LoadIplPsw(psw))
            {
                _loadFailure = "The PSW read into location 0 by the IPL from " + device + " ("
                    + psw.ToString("X16", CultureInfo.InvariantCulture)
                    + ") has a format error: the CPU idles with the load indicator on (GA22-7000-4 page 55).";
                LogLoadFailed();
                return;
            }

            // Page 54: "When this PSW specifies the BC mode, the I/O address that was used for the
            // IPL operation is stored at locations 2 and 3; when the EC mode is specified, the I/O
            // address is stored at locations 186-187, and zeros are stored at location 185."
            if (_cpu.ExtendedControlMode)
            {
                Bus.WriteMemory(185, 0);
                Bus.WriteMemory(186, (byte)(ioAddress >> 8));
                Bus.WriteMemory(187, (byte)ioAddress);
            }
            else
            {
                Bus.WriteMemory(2, (byte)(ioAddress >> 8));
                Bus.WriteMemory(3, (byte)ioAddress);
            }

            _loadIndicator = false;
            LogIplDone(ioAddress);
        }

        /// <summary>
        /// Read one of the OFF-by-default CPU settings: extension-general, extension-hexfloat,
        /// extension-binaryfloat, extension-all (true/false), host-tcpip (off/supervisor/problem),
        /// diagnose8 (true/false) and diagnose8-command (one name per argument; none empties).
        /// </summary>
        /// <param name="arg">One argument.</param>
        /// <param name="optional">The groups and extras, changed by the argument.</param>
        /// <param name="commands">The DIAGNOSE 8 command list read so far in this call; made on the first diagnose8-command.</param>
        /// <returns>True when the argument was one of these settings.</returns>
        /// <exception cref="ArgumentException">When a value is not valid.</exception>
        private static bool TryOptionalSetting(string arg, ref S370Facility optional, ref List<string>? commands)
        {
            if (TryValue(arg, ExtensionGeneralOption, out string text)) optional = Switch(optional, S370Facility.InstructionExtension, ExtensionGeneralOption, text);
            else if (TryValue(arg, ExtensionHexFloatOption, out text)) optional = Switch(optional, S370Facility.HexFloatExtension, ExtensionHexFloatOption, text);
            else if (TryValue(arg, ExtensionBinaryFloatOption, out text)) optional = Switch(optional, S370Facility.BinaryFloatingPoint, ExtensionBinaryFloatOption, text);
            else if (TryValue(arg, ExtensionAllOption, out text)) optional = Switch(optional, S370Facility.TurnkeyInstructionExtensions, ExtensionAllOption, text);
            else if (TryValue(arg, Diagnose8Option, out text)) optional = Switch(optional, S370Facility.HostCommandDiagnose, Diagnose8Option, text);
            else if (TryValue(arg, HostTcpIpOption, out text))
            {
                optional &= ~(S370Facility.HostTcpIp | S370Facility.HostTcpIpProblemState);
                if (string.Equals(text, HostTcpIpSupervisor, StringComparison.OrdinalIgnoreCase)) optional |= S370Facility.HostTcpIp;
                else if (string.Equals(text, HostTcpIpProblem, StringComparison.OrdinalIgnoreCase)) optional |= S370Facility.HostTcpIp | S370Facility.HostTcpIpProblemState;
                else if (!string.Equals(text, HostTcpIpOff, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException(HostTcpIpOption + " must be " + HostTcpIpOff + ", " + HostTcpIpSupervisor + " or " + HostTcpIpProblem + ", not '" + text + "'.", nameof(arg));
                }
            }
            else if (TryValue(arg, Diagnose8CommandOption, out text))
            {
                commands ??= new List<string>();
                if (text.Length == 0 || text.IndexOf(' ', StringComparison.Ordinal) >= 0)
                {
                    throw new ArgumentException(Diagnose8CommandOption + " must be one command name without spaces, not '" + text + "'.", nameof(arg));
                }

                if (!string.Equals(text, S370DeviceEntry.NoneText, StringComparison.OrdinalIgnoreCase)) commands.Add(text);
            }
            else
            {
                return false;
            }

            return true;
        }

        /// <summary>Turn a group on or off from a true/false value.</summary>
        /// <param name="optional">The groups now.</param>
        /// <param name="group">The group or groups.</param>
        /// <param name="name">The setting name, for the error.</param>
        /// <param name="text">The value.</param>
        /// <returns>The groups after the change.</returns>
        /// <exception cref="ArgumentException">When the value is not true or false.</exception>
        private static S370Facility Switch(S370Facility optional, S370Facility group, string name, string text)
        {
            if (!bool.TryParse(text, out bool on))
            {
                throw new ArgumentException(name + " must be true or false, not '" + text + "'.", nameof(text));
            }

            return on ? optional | group : optional & ~group;
        }

        /// <summary>
        /// Read <c>--name=value</c> (the leading dashes optional).
        /// </summary>
        /// <param name="arg">One argument.</param>
        /// <param name="name">The setting name.</param>
        /// <param name="value">The text after the equals sign.</param>
        /// <returns>True when the argument names the setting.</returns>
        private static bool TryValue(string arg, string name, out string value)
        {
            string a = arg.StartsWith("--", StringComparison.Ordinal) ? arg.Substring(2) : arg;
            if (a.Length > name.Length && a[name.Length] == '=' && a.StartsWith(name, StringComparison.OrdinalIgnoreCase))
            {
                value = a.Substring(name.Length + 1).Trim();
                return true;
            }

            value = string.Empty;
            return false;
        }

        /// <summary>
        /// Read <c>--PREFIXn=value</c> (the leading dashes optional), such as <c>device3=3215:01F</c>.
        /// </summary>
        /// <param name="arg">One argument.</param>
        /// <param name="prefix">The setting name before the number.</param>
        /// <param name="count">Numbers allowed: 0 to count - 1.</param>
        /// <param name="index">The number.</param>
        /// <param name="value">The text after the equals sign.</param>
        /// <returns>True when the argument names one of the settings.</returns>
        private static bool TryIndexed(string arg, string prefix, int count, out int index, out string value)
        {
            index = -1;
            value = string.Empty;
            string a = arg.StartsWith("--", StringComparison.Ordinal) ? arg.Substring(2) : arg;
            int equals = a.IndexOf('=');
            if (equals <= prefix.Length || !a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            if (!int.TryParse(a.AsSpan(prefix.Length, equals - prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return false;
            if (n >= count)
            {
                throw new ArgumentException(prefix + n.ToString(CultureInfo.InvariantCulture) + " is not a setting: the numbers run from 0 to "
                    + (count - 1).ToString(CultureInfo.InvariantCulture) + ".", nameof(arg));
            }

            index = n;
            value = a.Substring(equals + 1).Trim();
            return true;
        }

        /// <summary>How many device addresses an entry takes (a 2703 line set takes one per line).</summary>
        /// <param name="e">The entry.</param>
        /// <returns>1 or more.</returns>
        private int AddressCountOf(S370DeviceEntry e)
            => _registry.TryFind(e.TypeName, out IS370DeviceType? type) && type is IS370DeviceTypeAddressCount span ? span.AddressCount(e) : 1;

        /// <summary>
        /// Check a whole device list: no two devices at one address, and no block-multiplexer
        /// channel on a System/360 (it has none: GA22-7000-4 page 206 gives the block
        /// multiplexer as a System/370 channel type).
        /// </summary>
        /// <param name="entries">The list.</param>
        /// <param name="channelTypes">The channel types.</param>
        /// <exception cref="ArgumentException">With a plain-words message.</exception>
        private void CheckDeviceList(S370DeviceEntry?[] entries, S370ChannelType[] channelTypes)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                S370DeviceEntry? e = entries[i];
                if (e == null) continue;
                int count = AddressCountOf(e);
                if ((e.Address & 0xFF) + count > 0x100)
                {
                    throw new ArgumentException(S370DeviceOptions.DevicePrefix + i.ToString(CultureInfo.InvariantCulture) + " takes "
                        + count.ToString(CultureInfo.InvariantCulture) + " device addresses from " + e.AddressText + ", which run past the end of channel "
                        + e.Channel.ToString(CultureInfo.InvariantCulture) + ".");
                }

                for (int j = i + 1; j < entries.Length; j++)
                {
                    if (entries[j] == null) continue;
                    int other = AddressCountOf(entries[j]!);
                    if (entries[j]!.Address < e.Address + count && e.Address < entries[j]!.Address + other)
                    {
                        throw new ArgumentException(S370DeviceOptions.DevicePrefix + i.ToString(CultureInfo.InvariantCulture) + " and "
                            + S370DeviceOptions.DevicePrefix + j.ToString(CultureInfo.InvariantCulture) + " are both at device address " + Math.Max(e.Address, entries[j]!.Address).ToString("X3", CultureInfo.InvariantCulture) + ".");
                    }
                }

                if (channelTypes[e.Channel] == S370ChannelType.BlockMultiplexer && _cpu.Model.Model == S370Model.System360)
                {
                    throw new ArgumentException("Channel " + e.Channel.ToString(CultureInfo.InvariantCulture)
                        + " is set to block-multiplexer, which a System/360 does not have.");
                }
            }
        }

        /// <summary>
        /// Build the devices of the list and put them on a new channel subsystem. Every device is
        /// built first, so a device that fails to build leaves the old configuration in place;
        /// then the old devices' services stop, their scheduler entries go, and the new ones take
        /// over.
        /// </summary>
        private void ApplyDeviceList()
        {
            List<S370InstalledDevice> built = new List<S370InstalledDevice>();

            // Types that keep something across the entries (the named tape controls) start afresh.
            _registry.BeginDeviceList();
            try
            {
                for (int i = 0; i < _entries.Length; i++)
                {
                    S370DeviceEntry? e = _entries[i];
                    if (e == null) continue;
                    _registry.TryFind(e.TypeName, out IS370DeviceType? type);
                    built.Add(type!.Create(e));
                }
            }
            catch
            {
                // One entry could not be built (a disk image of the wrong device type, for
                // example): close what the others opened; the old configuration stays.
                for (int i = 0; i < built.Count; i++) built[i].Owned?.Dispose();
                throw;
            }

            // Take the old configuration down.
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_installed[i].Service is IS370ProblemSource source) source.ProblemReported -= PostProblem;
                _installed[i].Service?.Dispose();
                TakeOffSharedServer(_installed[i]);
                if (_installed[i].Schedulable != null) DeviceScheduler!.UnregisterDevice(_installed[i].Schedulable!);
                _installed[i].Owned?.Dispose();
            }

            DeviceScheduler!.UnregisterDevice(_channels);
            _installed.Clear();
            _consoles.Clear();

            // A new channel subsystem: the channel package has no way to take a device off.
            S370ChannelSubsystem channels = new S370ChannelSubsystem(_bus, _cpu);
            for (int i = 0; i < built.Count; i++)
            {
                S370InstalledDevice d = built[i];
                int channel = d.Entry.Channel;
                channels.InstallChannel(channel, _channelTypes[channel]);
                channels.Attach(d.Entry.Address, d.Device);
                for (int m = 0; m < d.MoreDevices.Length; m++) channels.Attach((ushort)(d.Entry.Address + 1 + m), d.MoreDevices[m]);
                if (d.Schedulable != null)
                {
                    // Every instruction, like the channels: the device's own timing is in
                    // machine nanoseconds, so the interval only sets how soon its events are seen.
                    DeviceScheduler!.RegisterDeviceByInterval(d.Schedulable, 1, d.Entry.TypeName + " at " + d.Entry.AddressText);
                }

                if (d.Console != null) _consoles.Add(d.Console);

                // A shared 3270: offered through the machine's one shared serial server.
                if (d.BlockTerminal != null) CharacterDevices.RegisterBlockTerminal(d.BlockTerminal);
                for (int t = 0; t < d.MoreBlockTerminals.Length; t++) CharacterDevices.RegisterBlockTerminal(d.MoreBlockTerminals[t]);

                // Problems the service reports on its own thread are posted, not added.
                if (d.Service is IS370ProblemSource source) source.ProblemReported += PostProblem;
                if (d.Device is Ibm3270Display display)
                {
                    // The machine's greeting screen for a TN3270 client that connects.
                    display.Greeting = _greeting;

                    // A refused key or a record the display cannot carry out (machine thread).
                    string name = d.Entry.TypeName + " at " + d.Entry.AddressText + ": ";
                    display.Problem += message => PostProblem(name + message);
                }

                _installed.Add(d);
            }

            _channels = channels;
            _cpu.Channels = channels;
            DeviceScheduler!.RegisterDeviceByInterval(channels, 1, "S/370 channels");

            // The host's console list follows the device list (a no-op before the host wired it).
            RefreshConsolePorts();
            ApplyConsoleConnections();
            ApplyConsoleSpeed();
            ApplyDiskSpeed();
            if (_servicesStarted && !_disposed)
            {
                for (int i = 0; i < _installed.Count; i++) StartService(_installed[i]);
            }
        }

        /// <summary>
        /// Put the devices and the channels on every scheduler tick again, in the order
        /// <see cref="ApplyDeviceList"/> gives them (the channels last), after the instruction
        /// rate changed and the scheduler scaled their intervals with it.
        /// </summary>
        private void ScheduleEveryInstruction()
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                S370InstalledDevice d = _installed[i];
                if (d.Schedulable == null) continue;
                DeviceScheduler!.UnregisterDevice(d.Schedulable);
                DeviceScheduler.RegisterDeviceByInterval(d.Schedulable, 1, d.Entry.TypeName + " at " + d.Entry.AddressText);
            }

            DeviceScheduler!.UnregisterDevice(_channels);
            DeviceScheduler.RegisterDeviceByInterval(_channels, 1, "S/370 channels");
        }

        /// <summary>
        /// Slots that go by before a device is due: the CPU runs nothing in them and no device
        /// is called, so they may go by in one step that ends where the device is called.
        /// </summary>
        /// <param name="most">The most slots to give.</param>
        /// <returns>1 to <paramref name="most"/>.</returns>
        private int IdleSlots(int most)
        {
            long gap = DeviceScheduler!.NextDueTick - DeviceScheduler.CurrentTick;
            if (gap >= most) return most;
            return gap < 1 ? 1 : (int)gap;
        }

        /// <summary>
        /// <see cref="IdleSlots"/> for the CPU's enabled wait, ended also by the next timer event
        /// the CPU would see. On the host's clock the event is looked for again every batch.
        /// </summary>
        /// <param name="most">The most slots to give.</param>
        /// <returns>1 to <paramref name="most"/>.</returns>
        private int WaitSlots(int most)
        {
            int slots = IdleSlots(most);
            if (slots == 1) return 1;
            long clocks = WakeClocks.Until(0, _cpu.NanosecondsToTimerEvent(), DeviceScheduler!.CpuClockSpeed);
            return clocks < slots - 1 ? (int)clocks + 1 : slots;
        }

        /// <summary>Gives every console printer-keyboard of the device list the <c>console-speed</c> setting.</summary>
        private void ApplyConsoleSpeed()
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_installed[i].Device is S370ConsolePrinterKeyboard console) console.InstantPrinting = _consoleInstant;
            }
        }

        /// <summary>Gives every disk drive of the device list the <c>disk-speed</c> setting.</summary>
        private void ApplyDiskSpeed()
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                if (_installed[i].Device is S370Dasd disk) disk.InstantTiming = _diskInstant;
            }
        }

        /// <summary>
        /// Gives every console printer-keyboard of the device list the <c>console-connection</c>
        /// setting, when it was given: <c>shared</c> marks them for the shared serial server,
        /// <c>terminal</c> takes them off it. The shared mechanism of every machine
        /// (<see cref="CharacterDeviceManager.SetConnection"/>); it works by name, so it holds also
        /// for a console the host registers later.
        /// </summary>
        private void ApplyConsoleConnections()
        {
            if (_consoleConnection == null) return;
            for (int i = 0; i < _consoles.Count; i++)
            {
                CharacterDevices.SetConnection(_consoles[i].Name, _consoleConnection.TransportSpec);
            }
        }

        /// <summary>
        /// Takes a device's shared 3270 off the shared serial server and ends the client on it, if
        /// any: the device is going away with the old device list.
        /// </summary>
        /// <param name="device">The device.</param>
        private void TakeOffSharedServer(S370InstalledDevice device)
        {
            for (int t = 0; t < device.MoreBlockTerminals.Length; t++)
            {
                CharacterDevices.UnregisterBlockTerminal(device.MoreBlockTerminals[t]);
                (device.MoreBlockTerminals[t] as IDisposable)?.Dispose();
            }

            if (device.BlockTerminal == null) return;
            CharacterDevices.UnregisterBlockTerminal(device.BlockTerminal);
            (device.BlockTerminal as IDisposable)?.Dispose();
        }

        /// <summary>Start one device's host service, if it has one; a failure becomes a problem in plain words.</summary>
        /// <param name="device">The device.</param>
        private void StartService(S370InstalledDevice device)
        {
            if (device.Service == null) return;
            try
            {
                device.Service.Start();
            }
            catch (SocketException ex)
            {
                // The port is taken or the address is not this computer's: say so, do not pick
                // another port, and go on without the service.
                AddProblem(device.Service.Name + " could not listen: " + ex.Message);
            }
            catch (InvalidOperationException ex) when (ex.InnerException is SocketException)
            {
                // The card reader port says the same thing this way (S370CardReaderSocket.Start).
                AddProblem(device.Service.Name + " could not listen: " + ex.Message);
            }
        }

        /// <summary>
        /// Put the clocks on machine time or on the host's real clock, keeping every timer value
        /// (<see cref="S370Cpu.ChangeTimeSource"/>, or the interval timer's source on a System/360).
        /// </summary>
        /// <param name="host">True for the host's clock.</param>
        private void SetClockSource(bool host)
        {
            if (host == _hostClock) return;
            _hostClock = host;
            IS370TimeSource source = host ? _hostTime : _machineTime;
            if (_tod != null) _cpu.ChangeTimeSource(source);
            else _cpu.IntervalTimerSource = source;
        }

        /// <summary>Read a time-zone offset: a sign and four digits, hours then minutes, -2359 to +2359.</summary>
        /// <param name="text">The text, such as <c>+0100</c>.</param>
        /// <returns>The offset.</returns>
        /// <exception cref="ArgumentException">When the text is not in that form.</exception>
        private static TimeSpan ParseTimeZone(string text)
        {
            if (text.Length != 5 || (text[0] != '+' && text[0] != '-')
                || !int.TryParse(text.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int hours)
                || !int.TryParse(text.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
                || hours > 23 || minutes > 59)
            {
                throw new ArgumentException(TimeZoneOption + " must be a sign and four digits, hours then minutes, from -2359 to +2359 (such as +0100), not '" + text + "'.");
            }

            TimeSpan zone = new TimeSpan(hours, minutes, 0);
            return text[0] == '-' ? -zone : zone;
        }

        /// <summary>The machine time in nanoseconds, the same the scheduler ticks carry (a disk's clock).</summary>
        /// <returns>The machine time.</returns>
        private long MachineNanoseconds() => DeviceScheduler!.CurrentTime.Nanoseconds;

        /// <summary>The machine's tick count: one tick an instruction.</summary>
        /// <returns>Ticks since the last reset.</returns>
        private long MachineTicks() => DeviceScheduler!.CurrentTick;

        /// <summary>The machine's tick rate.</summary>
        /// <returns>Ticks a second of machine time.</returns>
        private double MachineTickRate() => DeviceScheduler!.CpuClockSpeed;

        /// <summary>True when a device of the list is at an address (the channel answers operational).</summary>
        /// <param name="address">The device address.</param>
        /// <returns>True when a device is there.</returns>
        private bool HasDevice(ushort address)
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                S370InstalledDevice d = _installed[i];
                if (address >= d.Entry.Address && address <= d.Entry.Address + d.MoreDevices.Length) return true;
            }

            return false;
        }

        /// <summary>Main storage on a bus and the CPU on top.</summary>
        /// <param name="model">The model.</param>
        /// <param name="storageSize">Storage size in bytes.</param>
        /// <returns>The parts.</returns>
        private static (SystemBusType Bus, S370Cpu Cpu, byte[] Storage) BuildComponents(S370Model model, uint storageSize)
        {
            byte[] storage = new byte[storageSize];
            SystemBusType bus = new MachineBuilder()
                .Memory()
                    .Ram(0, storageSize - 1, storage, "Main storage")
                .Build();
            return (bus, new S370Cpu(bus, model, storageSize), storage);
        }
    }

    /// <summary>A generic System/360 with configurable main storage (16 MB by default) and devices.</summary>
    [Machine(
        FolderName = "S370",
        WindowTitle = "Generic IBM System/360",
        Description = "IBM System/360 CPU with main storage set by the storage setting (16 MB by default) and a configurable device list (by default one 3215 console at 009). Load a storage image (.core/.bin, PSW at address 0) to run and debug a stand-alone program.",
        Id = "s360-generic",
        DisplayName = "IBM System/360 (generic)",
        Family = "IBM System/360",
        Vendor = "IBM",
        Tags = new[] { "ibm", "mainframe", "system360", "s360", "cpu-validation" })]
    [MachineHelp("S370")]
    public sealed class System360Machine : S370MachineBase
    {
        /// <summary>Parameterless constructor for the machine catalogue.</summary>
        public System360Machine()
            : base(S370Model.System360, GenericStorageSize)
        {
        }
    }

    /// <summary>A generic System/370 with configurable main storage (16 MB by default) and devices.</summary>
    [Machine(
        FolderName = "S370",
        WindowTitle = "Generic IBM System/370",
        Description = "IBM System/370 CPU with main storage set by the storage setting (16 MB by default) and a configurable device list (by default one 3215 console at 009). Load a storage image (.core/.bin, PSW at address 0) to run and debug a stand-alone program.",
        Id = "s370-generic",
        DisplayName = "IBM System/370 (generic)",
        Family = "IBM System/370",
        Vendor = "IBM",
        Tags = new[] { "ibm", "mainframe", "system370", "s370", "cpu-validation" })]
    [MachineHelp("S370")]
    public sealed class System370Machine : S370MachineBase
    {
        /// <summary>Parameterless constructor for the machine catalogue.</summary>
        public System370Machine()
            : base(S370Model.System370, GenericStorageSize)
        {
        }
    }
}
