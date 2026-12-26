//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;

namespace RetroCore.Abstractions.Machines.OperatorPanel
{
    /// <summary>
    /// A machine with operator panel keys and lamps the hosts should offer.
    /// </summary>
    /// <remarks>
    /// <para>The machine only describes its panel; the window app shows it in its standard
    /// "Operator panel" strip (not when the drawn panel is its main display) and both hosts offer it as <c>panel.keys</c> and
    /// <c>panel.press &lt;key&gt; [argument]</c>. A machine without this interface (or with an
    /// empty list) shows no panel.</para>
    /// <para>A machine that also implements <see cref="IOperatorPanelLiveMachine"/> has its panel
    /// drawn with live lamps and clickable keys and switches (<c>panel.show</c>, <c>panel.read</c>
    /// and <c>panel.set</c> in both hosts); its
    /// <see cref="IOperatorPanelLiveMachine.PanelIsMainDisplay"/> says whether that drawing is the
    /// window app's Display tab.</para>
    /// <para>The list is fixed for the life of the machine object: build it once.</para>
    /// <para>Added 2026-12-02 for the IBM System/360 and System/370 keys; the reset, NMI and
    /// interrupt buttons other machines have can move onto it later.</para>
    /// </remarks>
    [MachineOption(Name = ToolbarPanelOption.OptionName, Default = ToolbarPanelOption.Auto,
        Values = ToolbarPanelOption.Auto + "|" + ToolbarPanelOption.None + "|" + ToolbarPanelOption.Usual, RequiresReset = false,
        Description = "What the window's toolbar shows of the machine's operator panel. 'auto' shows the usual keys and lamps, but nothing when the drawn panel is the Display tab. 'none' shows nothing. 'usual' always shows the usual keys and lamps. retrocore-cli shows the lamps (not the keys) in a row under the picture, by the same rule.")]
    public interface IOperatorPanelMachine
    {
        /// <summary>Gets the panel's elements in the order they are shown.</summary>
        IReadOnlyList<OperatorPanelElement> OperatorPanel { get; }
    }
}
