# The desktop app onto the shared EngineHost: what moves, what stays

Analysis 2026-12-11, before any change (plan item "rest of step 1" of the retrocore-cli work).

## Why the two exist

`EngineHost` (`RetroCore.Hosting.Machines/src/Engine/EngineHost.cs`, commit 8e61f264c, 2026-12-09)
was made FROM the desktop app's wiring, so that retrocore-cli could run the machine on the
engine's thread as the desktop app already did. Its own notes say it is "shared by both programs
so they cannot drift apart". The desktop app (`RetroCore.Desktop/Hosting/RetroCoreHost.cs`)
still has its own copy of the same wiring. Nothing is removed by the move: the app's copy is
replaced by the shared class it was the model for.

## Step by step

| Step | RetroCoreHost (desktop app) today | EngineHost | After the move |
|---|---|---|---|
| Make the engine with the shared debug session | `new EmulationEngine(_dapSession)` | takes the engine | the app still makes it, passes it in |
| Text-input mode to the engine | `TextInputModeSource = IsTextInputMode` | from the options | options |
| Saved settings run under the engine lock | `RunOnMachine = Invoke` | sets it when not set | the app's own setting is kept (it is set) |
| Command stack, how to reach the machine thread | `IsOnMachineThread`, `RunOnMachineThread` | the same two lines | shared |
| Services for the commands | run control, DAP session, paste queue, engine, console rule, start settings + the app's own (clipboard, input mode, display selection, MCP control, host control, pads, panel opener, main window, audio inputs, console transports, DAP-CPU coordinator) | run control, engine, paste queue, DAP session, console rule, start settings + `ExtraServices` | the app's own go in `ExtraServices` |
| MCP commands under the engine lock | `CliMcpBridge.Register(... Invoke ...)` | `RegisterMcp` | shared |
| On attach: engine, console rule, fallback screen and console | yes | yes | shared |
| On attach: resume a saved session (battery RAM) | yes, says nothing | yes, says "Resumed ..." / "No saved session" | shared; the app gains the line |
| On attach: open the window's surface, terminal tabs, terminal colours, start sound | app only | `OnMachineAttached` hook | hook |
| On detach: save battery RAM, let printer and controller ports go, under the lock | yes | yes | shared |
| On detach: console rule, fallbacks, input console, detach the engine | yes | yes, and it says how many port transports it closed | shared |
| On detach: close terminal tabs and the surface | app only, BEFORE the engine lets the machine go | `OnMachineDetached` hook, AFTER | hook; see the order point below |
| Speed, game pads, memory guard, logging, MCP start, Demozoo key | app only | not its job | stay in the app |

## Points to check when moving

1. **Order on detach.** The app closes its surface and terminal tabs before `_engine.DetachMachine()`;
   the hook runs after it. After the detach the engine no longer draws the machine, so closing
   later cannot draw into a closed surface. NOT VERIFIED that nothing in the app needs the surface
   closed first: check `AvaloniaDisplaySurface.Close` and the terminal tabs, and run the UI tests.
2. **Order on attach.** The app opens its surface before the console rule runs; in the hook it is
   opened after the engine has the machine. The engine only runs the machine when told to, and a
   new machine starts paused, so a frame before the surface is open is NOT EXPECTED, but NOT VERIFIED.
3. **Script questions in the desktop app.** The app gives the command stack a chooser that never
   asks (`NullPrompter`): a SHOWMENU in a script takes its default without showing the menu. The
   old desktop app showed a menu dialog (`Emulated.UI.Avalon/Views/ScriptMenuDialog.axaml.cs`).
   This is a separate defect, not part of the move.

## Tests that must stay green

`RetroCore.Desktop.Tests` (headless app), `RetroCore.Hosting.Machines/tests`,
`RetroCore.Hosting/tests`.
