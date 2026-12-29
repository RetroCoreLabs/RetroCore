//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;

namespace RetroCore.Machines.ND100
{
    /// <content>
    /// The old <c>controller add</c> and <c>controller remove</c>: a storage controller put into,
    /// or taken out of, the machine's list of controllers.
    /// </content>
    public sealed partial class ND100CommandModule
    {
        /// <summary>
        /// Add a controller to the machine.
        /// Command: controller add &lt;type&gt; &lt;id&gt;
        /// </summary>
        /// <param name="type">The controller type; the ND-100 takes <c>smd</c> and <c>floppy</c>.</param>
        /// <param name="id">The name the controller gets in the machine's list.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// As in the old program this puts the controller in the machine's list of storage
        /// controllers, so images can be mounted on it. It does not put a card on the ND-100's
        /// I/O bus; <c>device add</c> does that.
        /// </remarks>
        [Command("device.controller.add", Category = CommandCategories.Media, Description = "Add a storage controller to the ND-100's list of controllers: 'device.controller.add TYPE ID'.", RequiresMachineThread = true)]
        public void ControllerAdd(
            [Arg(Name = "type", Description = "The controller type: smd or floppy.", Required = false)] string? type,
            [Arg(Name = "id", Description = "The name the controller gets.", Required = false)] string? id,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(id))
            {
                ctx.Output.WriteLine("Usage: device.controller.add <type> <id>");
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Available controller types depend on machine architecture:");
                ctx.Output.WriteLine("  ND-100/500: scsi, smb, floppy, winchester, papertape, terminal");
                ctx.Output.WriteLine("  PDP-11:     rk11, rl11, rh11, tm11, dl11");
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Examples:");
                ctx.Output.WriteLine("  device.controller.add scsi scsi1       - Add second SCSI controller");
                ctx.Output.WriteLine("  device.controller.add smb smb0         - Add SMB (SMD) disk controller");
                ctx.Output.WriteLine("  device.controller.add floppy floppy1   - Add second floppy controller");
                ctx.Output.WriteLine("");
                ctx.Output.WriteLine("Note: Controller type must be supported by the current machine");
                return;
            }

            string controllerType = type.Trim().ToLowerInvariant();
            string controllerId = id.Trim();

            // Check if controller already exists
            if (machine.HasController(controllerId))
            {
                ctx.Output.WriteError($"Error: Controller '{controllerId}' already exists");
                ctx.Output.WriteLine("Use 'device.controller.remove' first, or choose a different ID");
                return;
            }

            // Create controller using machine-specific factory
            object controller = machine.CreateController(controllerType, controllerId);

            if (controller == null)
            {
                ctx.Output.WriteError($"Error: Failed to create controller of type '{controllerType}'");
                ctx.Output.WriteLine($"Controller type may not be supported by {machine.GetType().Name}");
                ctx.Output.WriteLine("Use 'device.controller.add' without parameters to see available types");
                return;
            }

            // Add controller to machine
            bool success = machine.AddController(controllerId, controller);

            if (success)
            {
                machine.RefreshDriveSlots();
                ctx.Output.WriteLine($"Added controller: {controllerId} (type: {controllerType})");
                ctx.Output.WriteLine($"Use 'mount {controllerId} <device> <file>' to mount devices");
            }
            else
            {
                ctx.Output.WriteError($"Error: Failed to add controller '{controllerId}'");
            }
        }

        /// <summary>
        /// Remove a controller from the machine (hot-unplug).
        /// Command: controller remove &lt;id&gt;
        /// </summary>
        /// <param name="id">The controller's name in the machine's list.</param>
        /// <param name="ctx">Context.</param>
        /// <remarks>
        /// The old machine took the images out itself when a controller was removed. The machine
        /// base of this repository does not, so the command does it before it removes the
        /// controller. Only a controller put in with <c>controller add</c> can be removed; one
        /// that belongs to a card answers "Failed to remove".
        /// </remarks>
        [Command("device.controller.remove", Category = CommandCategories.Media, Description = "Take a storage controller out of the ND-100's list of controllers: 'device.controller.remove ID'. Its images are taken out first.", RequiresMachineThread = true)]
        public void ControllerRemove(
            [Arg(Name = "id", Description = "The controller's name.", Required = false)] string? id,
            ICommandContext ctx)
        {
            ND100Machine? machine = Machine(ctx);
            if (machine == null) return;

            if (string.IsNullOrWhiteSpace(id))
            {
                ctx.Output.WriteLine("Usage: device.controller.remove <controller>");
                return;
            }

            string controllerId = id.Trim();

            if (!machine.HasController(controllerId))
            {
                ctx.Output.WriteError($"Error: Controller '{controllerId}' not found");
                return;
            }

            // Check if any devices are mounted
            int[] mountedDevices = machine.StorageManager.GetMountedDevices(controllerId);
            if (mountedDevices.Length > 0)
            {
                ctx.Output.WriteLine($"Warning: Controller '{controllerId}' has {mountedDevices.Length} mounted device(s)");
                ctx.Output.WriteLine("All devices will be unmounted automatically");
            }

            // Remove controller
            bool success = machine.RemoveController(controllerId);

            if (success)
            {
                // Unmount all devices for this controller
                machine.StorageManager.UnmountAll(controllerId);
                machine.RefreshDriveSlots();
                ctx.Output.WriteLine($"Removed controller: {controllerId}");
            }
            else
            {
                ctx.Output.WriteError($"Error: Failed to remove controller '{controllerId}'");
            }
        }
    }
}
