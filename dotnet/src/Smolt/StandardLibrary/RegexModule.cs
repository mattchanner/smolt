using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;
using Smolt.Modules;
using Smolt.Runtime;
using DotNetRegex = System.Text.RegularExpressions.Regex;

namespace Smolt.StandardLibrary;

[SmoltModule("Regex")]
[Doc(
    """
    Regular expressions, written as .NET writes them, in a string: Regex.test("^\\d+$", text).
    Each function takes optional flags last, a string of letters: i (ignore case), m (^ and $ match
    at each line), s (. matches a line break too) and x (spaces and # comments in the pattern are ignored).
    A match taking longer than a second is stopped with an error.
    """
)]
public static class RegexModule
{
    /// <summary>How long one match may take before it is stopped.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    /// <summary>The most patterns kept compiled; past it the cache starts again.</summary>
    private const int CacheSize = 256;

    private static readonly ConcurrentDictionary<
        (string Pattern, RegexOptions Options),
        DotNetRegex
    > Cache = new();

    [Doc(
        "Returns true if the pattern matches anywhere in the text: Regex.test(\"^[a-z]+$\", \"abc\") is true."
    )]
    public static bool Test(string pattern, string text, string? flags = null) =>
        Run(pattern, () => Compile(pattern, flags).IsMatch(text));

    [Doc(
        """
        Returns the first match in the text, or nil if there is none. A match has value (the text
        matched), index (where it starts), groups (the numbered groups' text, from group 1, nil for
        one that took no part) and named (a map of the named groups).
        """
    )]
    public static RegexMatch? Find(string pattern, string text, string? flags = null)
    {
        DotNetRegex regex = Compile(pattern, flags);
        return Run(pattern, () =>
            regex.Match(text) is { Success: true } match ? new RegexMatch(regex, match) : null
        );
    }

    [Doc(
        "Returns every match in the text, in order, as a list; empty if there are none. Each is as Regex.find gives."
    )]
    public static List<RegexMatch> FindAll(
        IScriptContext script,
        string pattern,
        string text,
        string? flags = null
    )
    {
        DotNetRegex regex = Compile(pattern, flags);
        return Run(pattern, () =>
        {
            List<RegexMatch> matches = [];
            for (Match match = regex.Match(text); match.Success; match = match.NextMatch())
            {
                script.Cancellation.ThrowIfCancellationRequested();
                matches.Add(new RegexMatch(regex, match));
            }
            return matches;
        });
    }

    [Doc(
        """
        Returns the text with every match replaced. The replacement is a string, where $1 is group 1,
        $0 the whole match and \${name} a named group (write \$ so Smolt doesn't read ${ as
        interpolation), or a function given each match and returning its replacement.
        """
    )]
    public static string Replace(
        IScriptContext script,
        string pattern,
        string text,
        object replacement,
        string? flags = null
    )
    {
        DotNetRegex regex = Compile(pattern, flags);
        return replacement switch
        {
            string with => Run(pattern, () => regex.Replace(text, with)),
            ScriptValue function => ReplaceEach(script, regex, pattern, text, function),
            _ => throw new ScriptError(
                "Regex.replace expects a string or a function for replacement."
            ),
        };
    }

    /// <summary>
    /// Replaces each match with what the function gives for it. Matches are found one at a time,
    /// so the time the function takes doesn't count towards a match's timeout.
    /// </summary>
    private static string ReplaceEach(
        IScriptContext script,
        DotNetRegex regex,
        string pattern,
        string text,
        ScriptValue function
    )
    {
        StringBuilder result = new();
        int copied = 0;
        for (
            Match match = Run(pattern, () => regex.Match(text));
            match.Success;
            match = Run(pattern, match.NextMatch)
        )
        {
            script.Cancellation.ThrowIfCancellationRequested();
            object? replacement = script.Invoke(function, new RegexMatch(regex, match));
            result
                .Append(text, copied, match.Index - copied)
                .Append(replacement as string ?? Interop.FromClr(replacement).ToString());
            copied = match.Index + match.Length;
        }

        return result.Append(text, copied, text.Length - copied).ToString();
    }

    [Doc(
        "Splits the text at each match and returns the pieces as a list. Groups in the pattern are kept in the list too: Regex.split(\"\\\\s*,\\\\s*\", \"a , b,c\") is [\"a\", \"b\", \"c\"]."
    )]
    public static string[] Split(string pattern, string text, string? flags = null) =>
        Run(pattern, () => Compile(pattern, flags).Split(text));

    [Doc(
        "Returns the text with every character that means something in a pattern escaped, so it matches only itself: Regex.escape(\"1+1\") is 1\\+1."
    )]
    public static string Escape(string text) => DotNetRegex.Escape(text);

    /// <summary>The pattern compiled with these flags, from the cache when it was used before.</summary>
    internal static DotNetRegex Compile(string pattern, string? flags)
    {
        RegexOptions options = Options(flags);
        if (Cache.TryGetValue((pattern, options), out DotNetRegex? cached))
            return cached;

        DotNetRegex regex;
        try
        {
            regex = new DotNetRegex(pattern, options, Timeout);
        }
        catch (RegexParseException e)
        {
            throw new ScriptError(
                $"The pattern \"{pattern}\" isn't a valid regular expression: {Reason(e)}",
                e
            );
        }

        if (Cache.Count >= CacheSize)
            Cache.Clear();
        return Cache.GetOrAdd((pattern, options), regex);
    }

    private static RegexOptions Options(string? flags)
    {
        RegexOptions options = RegexOptions.CultureInvariant;
        foreach (char flag in flags ?? "")
        {
            options |= flag switch
            {
                'i' => RegexOptions.IgnoreCase,
                'm' => RegexOptions.Multiline,
                's' => RegexOptions.Singleline,
                'x' => RegexOptions.IgnorePatternWhitespace,
                _ => throw new ScriptError(
                    $"'{flag}' isn't a regular expression flag. The flags are i, m, s and x."
                ),
            };
        }
        return options;
    }

    /// <summary>Runs a match, turning a timeout into an error the script can read.</summary>
    internal static T Run<T>(string pattern, Func<T> match)
    {
        try
        {
            return match();
        }
        catch (RegexMatchTimeoutException e)
        {
            throw new ScriptError(
                $"The pattern \"{pattern}\" took longer than {Timeout.TotalSeconds:0} second to match, so it was stopped.",
                e
            );
        }
    }

    /// <summary>The parser's reason without the pattern it repeats, "Not enough )'s", and where.</summary>
    private static string Reason(RegexParseException e)
    {
        string message = e.Message;
        string marker = $" at offset {e.Offset}. ";
        int reason = message.IndexOf(marker, StringComparison.Ordinal);
        string text = reason >= 0 ? message[(reason + marker.Length)..] : message;
        return $"{text.TrimEnd('.')} (at position {e.Offset}).";
    }
}

/// <summary>One match of a regular expression, as Regex.find and Regex.findAll give it.</summary>
public sealed class RegexMatch
{
    internal RegexMatch(DotNetRegex regex, Match match)
    {
        Value = match.Value;
        Index = match.Index;
        Groups = match
            .Groups.Cast<Group>()
            .Skip(1)
            .Select(g => g.Success ? g.Value : null)
            .ToList();
        Named = regex
            .GetGroupNames()
            .Where(name => !int.TryParse(name, out _))
            .ToDictionary(
                name => name,
                name => match.Groups[name] is { Success: true } g ? (object?)g.Value : null
            );
    }

    [Doc("The text matched.")]
    public string Value { get; }

    [Doc("Where the match starts in the text, counting from 0.")]
    public int Index { get; }

    [Doc(
        "The text of each numbered group, from group 1 (groups[0] is $1), and nil for a group that took no part. Named groups are numbered after the others."
    )]
    public List<string?> Groups { get; }

    [Doc("The named groups, (?<name>...), by name: nil for one that took no part.")]
    public Dictionary<string, object?> Named { get; }

    public override string ToString() => $"<Match {new SmoltObject(Value).Repr()} at {Index}>";
}
