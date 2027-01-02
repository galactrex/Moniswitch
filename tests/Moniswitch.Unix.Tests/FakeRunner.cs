// Copyright (c) 2026 Galactrex
// SPDX-License-Identifier: GPL-3.0-only

namespace Moniswitch.Unix.Tests;

/// <summary>Answers commands from a list and writes down what was asked. Starts nothing.</summary>
internal sealed class FakeRunner
{
    private readonly Dictionary<string, CommandResult> _answers = [];

    public List<string> Asked { get; } = [];

    public FakeRunner On(string command, string output, int exitCode = 0)
    {
        _answers[command] = new CommandResult(exitCode, output);
        return this;
    }

    public Task<CommandResult> RunAsync(string program, IReadOnlyList<string> arguments)
    {
        var command = string.Join(' ', arguments);
        lock (Asked)
        {
            Asked.Add(command);
        }

        return Task.FromResult(_answers.GetValueOrDefault(command) ?? new CommandResult(1, ""));
    }
}
