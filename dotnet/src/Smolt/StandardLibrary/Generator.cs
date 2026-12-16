using Smolt.Modules;
using Smolt.Runtime;

namespace Smolt.StandardLibrary;

/// <summary>
/// What calling a function with yield in it gives: its body, run a little at a time. Each value
/// wanted runs the body on to its next yield (<see cref="Interpreter.Resume"/>), so a generator
/// can go on for ever and only what is used is worked out.
/// </summary>
[Doc(
    "A generator: what calling a function with yield in it gives. Its body runs a little at a time, up to each yield, as values are wanted: by a for loop, next(), take(n) or toList()."
)]
public sealed class Generator
{
    private readonly Interpreter interpreter;

    // A value done read ahead for, handed out by the next next().
    private SmoltObject ahead;
    private bool hasAhead;

    internal Generator(
        Interpreter interpreter,
        IEnumerator<SmoltObject> steps,
        Runtime.Environment environment,
        GlobalBinding globals,
        string name,
        int line,
        string? file
    )
    {
        this.interpreter = interpreter;
        Steps = steps;
        Environment = environment;
        Globals = globals;
        Name = name;
        Line = line;
        File = file;
    }

    /// <summary>The body, as it runs: each MoveNext runs it to its next yield.</summary>
    internal IEnumerator<SmoltObject> Steps { get; }

    /// <summary>The scope the body had reached at its last yield.</summary>
    internal Runtime.Environment? Environment { get; set; }

    /// <summary>The globals of the file the function came from.</summary>
    internal GlobalBinding Globals { get; }

    /// <summary>The function's name, for stack traces and the debugger.</summary>
    internal string Name { get; }

    internal int Line { get; }
    internal string? File { get; }

    /// <summary>Whether the body is running now, so it can't be asked for a value of its own.</summary>
    internal bool Running { get; set; }

    /// <summary>Whether the body has ended, by running out, a return, an error or being closed.</summary>
    internal bool Finished { get; set; }

    /// <summary>Whether the body has started, so closing it has a yield to leave from.</summary>
    internal bool Started { get; set; }

    /// <summary>Set while <see cref="Interpreter.Close"/> runs the body on from its yield to its end.</summary>
    internal bool Closing { get; set; }

    /// <summary>The next value, running the body on to its next yield; false when it has ended.</summary>
    internal bool TryNext(out SmoltObject value)
    {
        if (hasAhead)
        {
            value = ahead;
            ahead = default;
            hasAhead = false;
            return true;
        }

        if (Finished)
        {
            value = default;
            return false;
        }

        return interpreter.Resume(this, out value);
    }

    /// <summary>Every value left, in order.</summary>
    internal IEnumerable<SmoltObject> Rest()
    {
        while (TryNext(out SmoltObject value))
            yield return value;
    }

    [Doc(
        "The next value, or nil when there are no more (check done to tell that from a yielded nil). A for loop is usually simpler."
    )]
    public object Next() => TryNext(out SmoltObject value) ? value : SmoltObject.Nil;

    [Doc(
        "Whether there are no more values. To tell, it runs the body on to its next yield, if next() hasn't yet, and keeps that value for next()."
    )]
    public bool Done
    {
        get
        {
            if (hasAhead || Finished)
                return !hasAhead;

            hasAhead = interpreter.Resume(this, out ahead);
            return !hasAhead;
        }
    }

    [Doc("Up to count more values, as a list: fewer when the generator ends first.")]
    public object Take(int count)
    {
        if (count < 0)
            throw new ScriptError($"take needs a count from 0 up, not {count}.");

        List<SmoltObject> items = [];
        while (items.Count < count && TryNext(out SmoltObject value))
            items.Add(value);
        return new SmoltObject(new SmoltList(items));
    }

    [Doc("Every value left, as a list. It never finishes for a generator that never ends.")]
    public object ToList() => new SmoltObject(new SmoltList(Rest().ToList()));

    [Doc(
        "Ends the generator where it stopped: its finally blocks run and what it opened with using is disposed, but nothing more of it. A for loop over a generator it made itself does this when it ends early."
    )]
    public void Close()
    {
        hasAhead = false;
        ahead = default;
        interpreter.Close(this);
    }

    public override string ToString() => $"<generator {Name}>";
}
