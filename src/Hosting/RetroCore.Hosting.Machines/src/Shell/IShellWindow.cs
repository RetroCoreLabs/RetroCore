//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Machines.Base;

namespace RetroCore.Hosting.Machines.Shell
{
    /// <summary>
    /// What the <c>ui.*</c> commands do in a host with a window. The window app gives one of these to
    /// the command stack (<c>CliBootstrapOptions.ExtraServices</c>); retrocore-cli gives none.
    /// </summary>
    /// <remarks>
    /// Called on whatever thread the command runs on; the host moves the work to its UI thread itself
    /// and must not wait for it, because the UI thread may be waiting for the machine lock the
    /// command holds: both would then wait for ever. Each method returns the answer line, or null when the host could not do it.
    /// </remarks>
    public interface IShellWindow
    {
        /// <summary>Sets the side panel.</summary>
        /// <param name="state">"open", "narrow" or "hidden" (already checked).</param>
        /// <returns>The answer line, or null.</returns>
        string? SetSidePanel(string state);

        /// <summary>Moves the side panel to its next state: open, narrow, hidden.</summary>
        /// <returns>The answer line, or null.</returns>
        string? CycleSidePanel();

        /// <summary>Changes how the machine list is grouped.</summary>
        /// <param name="grouping">The grouping.</param>
        /// <returns>The answer line, or null.</returns>
        string? SetGrouping(MachineListGrouping grouping);

        /// <summary>Shows a machine's description, without starting it.</summary>
        /// <param name="machineId">The catalogue id (already checked).</param>
        /// <returns>The answer line, or null.</returns>
        string? SelectMachine(string machineId);

        /// <summary>Starts a machine, or brings it to the front when it already runs.</summary>
        /// <param name="machineId">The catalogue id (already checked).</param>
        /// <returns>The answer line, or null.</returns>
        string? StartMachine(string machineId);

        /// <summary>Opens the Settings tab.</summary>
        /// <param name="section">The section to show, or empty for the last one.</param>
        /// <returns>The answer line, or null.</returns>
        string? OpenSettings(string section);

        /// <summary>Sets the theme and saves it.</summary>
        /// <param name="themeId">A theme id, or "follow" to follow the operating system.</param>
        /// <returns>The answer line, or null for an unknown theme.</returns>
        string? SetTheme(string themeId);

        /// <summary>Switches coloured icons on or off and saves it.</summary>
        /// <param name="coloured">True for coloured icons.</param>
        /// <returns>The answer line, or null.</returns>
        string? SetColouredIcons(bool coloured);

        /// <summary>Stores the changes made in the Settings tab (its Save button).</summary>
        /// <returns>The answer line, or null.</returns>
        string? SaveSettings();

        /// <summary>Throws away the changes made in the Settings tab since the last save (its Cancel button).</summary>
        /// <returns>The answer line, or null.</returns>
        string? CancelSettings();

        /// <summary>Stars a machine or takes its star away, and saves it (the machine row's menu).</summary>
        /// <param name="machineId">The catalogue id (already checked).</param>
        /// <param name="favourite">True to star it.</param>
        /// <returns>The answer line, or null.</returns>
        string? SetFavourite(string machineId, bool favourite);

        /// <summary>Opens the help window, or brings it to the front.</summary>
        /// <param name="machineId">The catalogue id (already checked), or empty for the machine that runs or is chosen.</param>
        /// <param name="chapterKey">The chapter (already checked), or empty for the first one.</param>
        /// <returns>The answer line, or null.</returns>
        string? OpenHelp(string machineId, string chapterKey);

        /// <summary>Opens the window with the help of the commands, or brings it to the front.</summary>
        /// <param name="command">The command to show, or empty for the groups.</param>
        /// <returns>The answer line, or null.</returns>
        string? OpenCommandHelp(string command);

        /// <summary>Closes the help windows: a machine's and the commands'.</summary>
        /// <returns>The answer line, or null.</returns>
        string? CloseHelp();

        /// <summary>Opens the ROM window of the running machine, or brings it to the front.</summary>
        /// <returns>The answer line, or null.</returns>
        string? OpenRomWindow();

        /// <summary>Sets the help window's box "Do not show again", and saves it.</summary>
        /// <param name="on">True when a machine's help shall open by itself at its first start.</param>
        /// <returns>The answer line, or null.</returns>
        string? SetHelpAtStart(bool on);

        /// <summary>The blocking question windows open now, one line each: the question and its buttons.</summary>
        /// <returns>The lines; empty when none is open.</returns>
        IReadOnlyList<string> OpenDialogs();

        /// <summary>Presses a button of the newest open question window by its words, as a person would.</summary>
        /// <param name="words">The words on the button, case not counted.</param>
        /// <param name="pressed">False when no open question window has such a button.</param>
        /// <returns>The answer line, or null when the host has no window.</returns>
        string? PressDialog(string words, out bool pressed);

        /// <summary>Opens, closes or changes the bus activity window.</summary>
        /// <param name="action">What to do.</param>
        /// <param name="value">The bus, the number or the word of the action; empty when it takes none.</param>
        /// <returns>The answer line, or null.</returns>
        string? BusActivity(BusActivityAction action, string value);

        /// <summary>Sets which transfers the page in front of the bus activity window shows, and opens it.</summary>
        /// <param name="filter">The filter.</param>
        /// <param name="find">Words the line must hold; empty for all.</param>
        /// <returns>The answer line, or null.</returns>
        string? ShowBusTransfers(BusTransferFilter filter, string find);

        /// <summary>
        /// Shows the records, or the story, of the page in front of the bus activity window through a filter, and
        /// opens the window.
        /// </summary>
        /// <param name="filter">
        /// The filter: for the records in the filter words of the bus, for the story in the words for transfers;
        /// empty to show everything.
        /// </param>
        /// <param name="story">True to filter the story, false the records.</param>
        /// <returns>The answer line, or null.</returns>
        string? FilterBusLists(string filter, bool story);

        /// <summary>Opens, closes or uses the debugger window.</summary>
        /// <param name="action">What to do.</param>
        /// <param name="value">The panel, the address or the word of the action; empty when it takes none.</param>
        /// <returns>The answer line, or null.</returns>
        string? Debugger(DebuggerWindowAction action, string value);

        /// <summary>Opens, closes or changes the page of the IEC bus in the bus activity window.</summary>
        /// <param name="action">What to do.</param>
        /// <param name="number">The transfer to choose; 0 for the newest and for the other actions.</param>
        /// <returns>The answer line, or null.</returns>
        string? IecBus(IecBusAction action, int number);

        /// <summary>Sets which transfers the page of the IEC bus shows, and opens it.</summary>
        /// <param name="filter">The filter.</param>
        /// <returns>The answer line, or null.</returns>
        string? ShowTransfers(BusTransferFilter filter);

        /// <summary>The window's state, one "name: value" line each.</summary>
        /// <returns>The lines.</returns>
        IReadOnlyList<string> State();

        /// <summary>The starred machine ids.</summary>
        /// <returns>The ids.</returns>
        IReadOnlyList<string> Favourites();

        /// <summary>The machine ids used lately, newest first.</summary>
        /// <returns>The ids.</returns>
        IReadOnlyList<string> Recent();

        /// <summary>The grouping in use.</summary>
        /// <returns>The grouping.</returns>
        MachineListGrouping Grouping();
    }
}
