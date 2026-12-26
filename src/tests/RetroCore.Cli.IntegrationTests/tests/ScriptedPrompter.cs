//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Commands.Abstractions;

namespace RetroCore.Cli.IntegrationTests;

/// <summary>Scripted prompter: returns pre-queued answers so menus run headless.</summary>
internal sealed class ScriptedPrompter : ICommandPrompter
{
    public readonly Queue<int?> ChooseQueue = new();
    public readonly Queue<object?> PromptQueue = new();
    public readonly Queue<bool> ConfirmQueue = new();

    public int ChooseCalls;
    public int PromptCalls;
    public int ConfirmCalls;
    public readonly List<IReadOnlyList<string>> ChooseOptions = new();
    public readonly List<string> ChooseTitles = new();

    public object? Prompt(IParameterDescriptor parameter, ICommandContext ctx)
    {
        PromptCalls++;
        return PromptQueue.Count > 0 ? PromptQueue.Dequeue() : parameter.DefaultValue;
    }

    public int? Choose(string title, IReadOnlyList<string> options, int defaultIndex, TimeSpan? timeout)
    {
        ChooseCalls++;
        ChooseTitles.Add(title ?? string.Empty);
        ChooseOptions.Add(options);
        return ChooseQueue.Count > 0 ? ChooseQueue.Dequeue() : defaultIndex;
    }

    public bool Confirm(string question, bool defaultAnswer)
    {
        ConfirmCalls++;
        return ConfirmQueue.Count > 0 ? ConfirmQueue.Dequeue() : defaultAnswer;
    }
}
