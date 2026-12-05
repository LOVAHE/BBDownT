using System.CommandLine;

namespace BBDownT.Tests;

internal static class CommandInvocation
{
    internal static Task<int> InvokeAsync(this Command command, string[] args) => command.Parse(args).InvokeAsync();

    internal static Task<int> InvokeAsync(this Command command, string commandLine) => command.Parse(commandLine).InvokeAsync();
}
