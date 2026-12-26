//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Commands.Scripting.Interpreter
{
    /// <summary>
    /// Classifies a script line. Non-directive lines are dispatched through
    /// <see cref="RetroCore.Commands.Abstractions.ICommandDispatcher"/> as
    /// command text.
    /// </summary>
    public enum ScriptDirective
    {
        /// <summary>Blank or comment-only line — skipped.</summary>
        None,

        /// <summary>A label definition (suffix colon, e.g. <c>MAIN:</c>).</summary>
        Label,

        /// <summary><c>GOTO label</c>.</summary>
        Goto,

        /// <summary><c>GOSUB label</c>.</summary>
        Gosub,

        /// <summary><c>RETURN</c>.</summary>
        Return,

        /// <summary><c>VAR NAME=value</c>.</summary>
        Var,

        /// <summary><c>UNSET NAME</c>.</summary>
        Unset,

        /// <summary><c>IF a op b THEN …</c>.</summary>
        If,

        /// <summary><c>INCLUDE path</c>.</summary>
        Include,

        /// <summary><c>MENUSTART title;defaultKey;timeoutSec</c>.</summary>
        MenuStart,

        /// <summary><c>MENUCHOICE key;label;description</c>.</summary>
        MenuChoice,

        /// <summary><c>MENUVAR NAME=value</c>.</summary>
        MenuVar,

        /// <summary><c>MENUEND</c>.</summary>
        MenuEnd,

        /// <summary><c>SHOWMENU name</c> or <c>MENU name</c>.</summary>
        ShowMenu,

        /// <summary><c>@text</c> — echo.</summary>
        Echo,

        /// <summary><c>EOF</c> — stop script.</summary>
        Eof,

        /// <summary>A plain command line — dispatch through <c>ICommandDispatcher</c>.</summary>
        Command,
    }
}
