using System;
using System.Collections.Generic;
using System.CommandLine;
using System.CommandLine.Parsing;
using System.Linq;

namespace BBDownT;

internal static class CommandLineOptionOrder
{
    private static readonly string[] EncodingPriorityAliases = ["--encoding-priority", "-e"];
    private static readonly string[] DfnPriorityAliases = ["--dfn-priority", "-q"];

    internal static IEnumerable<OptionResult> ByAppearance(
        IEnumerable<OptionResult> optionResults,
        IReadOnlyList<string> arguments)
    {
        return optionResults
            .Where(result => !result.Implicit)
            .OrderBy(result => FindFirst(arguments, AllAliases(result.Option)));
    }

    internal static string[] Arguments(OptionResult result)
    {
        var name = result.Option.Name;
        return result.Tokens is [{ Value.Length: > 0 } single]
            ? [$"{name}={single.Value}"]
            : [name, .. result.Tokens.Select(token => token.Value)];
    }

    internal static IEnumerable<string> AllAliases(Option option) => option.Aliases.Prepend(option.Name);

    internal static bool EncodingPrecedesQuality(IEnumerable<string> arguments)
    {
        var argumentArray = arguments.ToArray();
        var encodingIndex = FindFirst(argumentArray, EncodingPriorityAliases);
        var qualityIndex = FindFirst(argumentArray, DfnPriorityAliases);
        return encodingIndex < qualityIndex;
    }

    private static int FindFirst(IReadOnlyList<string> arguments, IEnumerable<string> aliases)
    {
        var aliasArray = aliases.ToArray();
        for (var index = 0; index < arguments.Count; index++)
        {
            if (MatchesAnyAlias(arguments[index], aliasArray))
            {
                return index;
            }
        }
        return int.MaxValue;
    }

    private static bool MatchesAnyAlias(string argument, IReadOnlyList<string> aliases)
    {
        return aliases.Any(alias =>
            string.Equals(argument, alias, StringComparison.Ordinal)
            || argument.StartsWith(alias + "=", StringComparison.Ordinal));
    }
}
