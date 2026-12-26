//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Hosting.Machines.Config
{
    /// <summary>
    /// One controller-to-port binding for a gamepad, as the Joysticks window saved it before
    /// 2026-11-18. Still read, so an old saved choice keeps working; new settings are saved as
    /// <see cref="MachineConfig.Controllers"/> (see <c>LegacyJoystickSettings</c> in the RetroCore window program).
    /// </summary>
    public sealed class JoystickAssignment
    {
        /// <summary>
        /// Gets or sets the XInput controller index (0-3).
        /// </summary>
        /// <value>
        /// The physical controller index.
        /// </value>
        public int Controller { get; set; }

        /// <summary>
        /// Gets or sets the machine joystick port the controller drives (-1 = off).
        /// </summary>
        /// <value>
        /// The assigned port, or -1 when unassigned.
        /// </value>
        public int Port { get; set; }
    }

    /// <summary>
    /// Persisted input bindings. Shared by the global and per-machine layers.
    /// </summary>
    public sealed class InputConfig
    {
        /// <summary>
        /// Gets or sets the old gamepad controller-to-port assignments, or <c>null</c> when unset.
        /// Only read now, for a machine with no saved <see cref="MachineConfig.Controllers"/>.
        /// </summary>
        /// <value>
        /// The persisted joystick bindings.
        /// </value>
        public JoystickAssignment[]? Joysticks { get; set; }
    }

    /// <summary>
    /// One mounted storage image, captured so it can be re-attached on the next run.
    /// </summary>
    public sealed class MountedImage
    {
        /// <summary>
        /// Gets or sets the storage slot id (controller id) the image is mounted on.
        /// </summary>
        /// <value>
        /// The slot/controller id.
        /// </value>
        public string SlotId { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the unit number within the slot.
        /// </summary>
        /// <value>
        /// The device/unit number.
        /// </value>
        public int Unit { get; set; }

        /// <summary>
        /// Gets or sets the absolute path of the mounted image file.
        /// </summary>
        /// <value>
        /// The image path.
        /// </value>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets a value indicating whether the image was mounted read-only.
        /// </summary>
        /// <value>
        /// <c>true</c> when read-only.
        /// </value>
        public bool ReadOnly { get; set; }

        /// <summary>
        /// Gets or sets the device type the unit holds, on a slot whose units take a device of a
        /// chosen type (a SCSI target that can be a disk, a tape drive or a CD-ROM).
        /// </summary>
        /// <value>
        /// A device type id such as <c>"disk"</c> or <c>"tape"</c>; <c>null</c> on other slots, and
        /// on entries saved before device types existed, which then take the type the machine
        /// picks from the file.
        /// </value>
        public string? DeviceType { get; set; }

        /// <summary>
        /// Gets or sets the drive model the unit is, on a slot whose device types come in several
        /// drive models (a SCSI disk that can be a Micropolis, a Seagate or the generic Sun disk).
        /// </summary>
        /// <value>
        /// A drive model id such as <c>"Sun3Disk"</c>; <c>null</c> on other slots, and on entries
        /// saved before drive models existed, which then take the device type's default model.
        /// </value>
        public string? DriveModel { get; set; }
    }

    /// <summary>
    /// Persisted per-machine storage state (the images mounted on each slot).
    /// </summary>
    public sealed class StorageConfig
    {
        /// <summary>
        /// Gets or sets the mounted images, or <c>null</c> when none were captured.
        /// </summary>
        /// <value>
        /// The persisted mounts.
        /// </value>
        public MountedImage[]? Disks { get; set; }
    }

    /// <summary>
    /// One remote Econet station and the <c>host:port</c> it is reached at over AUN/UDP.
    /// </summary>
    /// <remarks>
    /// The <see cref="Port"/> is the UDP envelope port (the AUN standard is 32768); the Econet
    /// service port (e.g. the file server's <c>&amp;99</c>) is not configured here — it travels
    /// inside the AUN packets the machine sends.
    /// </remarks>
    public sealed class EconetPeerConfig
    {
        /// <summary>
        /// Gets or sets the remote Econet station number (1-254).
        /// </summary>
        /// <value>
        /// The peer station address.
        /// </value>
        public int Station { get; set; }

        /// <summary>
        /// Gets or sets the host name or dotted-quad IP address of the peer.
        /// </summary>
        /// <value>
        /// The peer host.
        /// </value>
        public string Host { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the peer's UDP port (the AUN standard is 32768).
        /// </summary>
        /// <value>
        /// The peer UDP port.
        /// </value>
        public int Port { get; set; } = 32768;

        /// <summary>
        /// Gets or sets an optional human label for the peer (for example <c>fileserver</c>), shown in the UI.
        /// </summary>
        /// <value>
        /// The peer label, or <c>null</c>.
        /// </value>
        public string? Label { get; set; }
    }

    /// <summary>
    /// Persisted per-machine Econet networking (Econet carried over AUN/UDP).
    /// </summary>
    /// <remarks>
    /// When <see cref="Enabled"/> is set, the host joins the machine's Econet station to a UDP
    /// network at boot: it binds <see cref="ListenPort"/> locally and maps each <see cref="Peers"/>
    /// entry so the machine can reach those stations (for example an external AUN file server).
    /// </remarks>
    public sealed class EconetConfig
    {
        /// <summary>
        /// Gets or sets a value indicating whether the Econet UDP link is joined at boot.
        /// </summary>
        /// <value>
        /// <c>true</c> to bring the link up.
        /// </value>
        public bool Enabled { get; set; }

        /// <summary>
        /// Gets or sets this machine's own Econet station number (1-254).
        /// </summary>
        /// <value>
        /// The local station address.
        /// </value>
        public int Station { get; set; } = 1;

        /// <summary>
        /// Gets or sets the AUN wire format — <c>Aun</c> (default, talks to RISC OS / BeebEm-AUN /
        /// PiEconetBridge / other emulators) or <c>BeebEmRaw</c> (BeebEm native mode only).
        /// </summary>
        /// <value>
        /// The wire-format name, or <c>null</c> for the default (<c>Aun</c>).
        /// </value>
        public string? WireFormat { get; set; }

        /// <summary>
        /// Gets or sets the local UDP port to bind, or <c>0</c> to use the default
        /// (<c>AunEndpoint.DefaultPort</c>, 25232).
        /// </summary>
        /// <value>
        /// The local UDP listen port.
        /// </value>
        public int ListenPort { get; set; }

        /// <summary>
        /// Gets or sets the remote station map (explicit per-host overrides), or <c>null</c> when none.
        /// </summary>
        /// <value>
        /// The peer mappings.
        /// </value>
        public EconetPeerConfig[]? Peers { get; set; }

        /// <summary>
        /// Gets or sets the AUN subnet base (for example <c>192.168.140.0</c>) so any station not in
        /// <see cref="Peers"/> resolves to <c>&lt;subnet&gt;.&lt;station&gt;</c> — the RISC OS convention —
        /// or <c>null</c> to disable subnet mapping. Lets a whole LAN work without per-host IPs.
        /// </summary>
        /// <value>
        /// The subnet base address, or <c>null</c>.
        /// </value>
        public string? Subnet { get; set; }

        /// <summary>
        /// Gets or sets the UDP port for subnet-mapped stations (the AUN standard is 32768).
        /// </summary>
        /// <value>
        /// The subnet UDP port.
        /// </value>
        public int SubnetPort { get; set; } = 32768;
    }
}
