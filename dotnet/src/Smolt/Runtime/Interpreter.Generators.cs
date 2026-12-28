using System.Runtime.ExceptionServices;
using Smolt.Ast;
using Smolt.Parser;
using Smolt.StandardLibrary;

namespace Smolt.Runtime;

/// <summary>
/// Generators: a function with a yield in its body runs a little at a time. A tree-walking
/// interpreter can't stop in the middle of a statement and come back, so a generator's body is
/// run by C# iterators instead (<see cref="Steps"/>), one per statement that holds a yield
/// (<see cref="Stmt.HasYield"/>), which the compiler turns into objects that can stop at each
/// yield and carry on. Any statement without a yield, and every expression, runs as usual
/// through <see cref="Execute"/> and <see cref="Evaluate(Expr)"/>, so yield is a statement, never part
/// of an expression.
/// </summary>
public sealed partial class Interpreter
{
    /// <summary>How the statement a step ran ended, read by the statement around it once its steps are done.</summary>
    private sealed class Outcome
    {
        public Completion Value;
    }

    /// <summary>The error <see cref="Guarded"/> stopped, if any.</summary>
    private sealed class Caught
    {
        public RuntimeError? Error;
    }

    /// <summary>
    /// What a yield throws when its generator is being closed: it leaves the body as an error
    /// would, so finally blocks run and using disposes, but no catch takes it, the debugger
    /// doesn't pause on it, and <see cref="Close"/> swallows it at the end.
    /// </summary>
    private sealed class ClosingSignal() : RuntimeError("The generator is being closed.");

    /// <summary>The generator whose body is running on this interpreter now, if any.</summary>
    private Generator? currentGenerator;

    /// <summary>
    /// Ends a generator where it stopped: the body runs on from its yield as if that yield
    /// had thrown, so its finally blocks run and using disposes, and nothing else of it does. A
    /// generator that hasn't started, or has finished, just ends. An error from a finally block
    /// goes on to the caller; a yield while closing is an error, as the body can't stop there.
    /// </summary>
    internal void Close(Generator generator)
    {
        if (generator.Finished)
            return;

        if (!generator.Started)
        {
            generator.Finished = true;
            return;
        }

        generator.Closing = true;
        try
        {
            if (Resume(generator, out _))
                throw new RuntimeError(
                    $"The generator {generator.Name} yielded a value while it was being closed; a finally block in a generator can't yield."
                );
        }
        catch (ClosingSignal) { }
        finally
        {
            generator.Closing = false;
            generator.Finished = true;
        }
    }

    /// <summary>
    /// Whether a for loop made the generator it goes through, so nothing else can go on with it
    /// and it should be closed when the loop ends early: the collection isn't a variable, field or
    /// item that could still hold it, or it came from a class's iterate().
    /// </summary>
    private static bool OwnsGenerator(Expr collection, bool fromIterate) =>
        fromIterate || collection is not (VariableExpr or GetExpr or IndexExpr or SuperExpr);

    /// <summary>
    /// Closes a generator a loop made when the loop ends before it does: by break, return or
    /// an error, but not when the script is stopping, since none of its code runs then.
    /// </summary>
    private void CloseAbandoned(Generator generator, bool owned)
    {
        if (owned && !generator.Finished && !generator.Running && !Stopping)
            Close(generator);
    }

    /// <summary>
    /// Makes a generator for a call to a function whose body yields: the arguments are bound,
    /// but none of the body runs until a value is wanted.
    /// </summary>
    internal SmoltObject NewGenerator(
        List<Stmt> body,
        Environment env,
        GlobalBinding? functionGlobals,
        string name,
        int line
    )
    {
        Outcome outcome = new();
        Generator generator = new(
            this,
            BodySteps(body, outcome).GetEnumerator(),
            env,
            functionGlobals ?? binding,
            name,
            line,
            body.FirstOrDefault()?.File
        );
        return Interop.FromClr(generator);
    }

    /// <summary>The generator a value holds, or null.</summary>
    internal static Generator? GeneratorOf(SmoltObject value) =>
        value.AsNative()?.Value as Generator;

    /// <summary>
    /// Runs a generator's body on to its next yield, in the scope and file it had reached, as a
    /// call would run a function's body: it counts towards the call depth, and an error leaving
    /// it goes on with the generator in its stack trace and ends the generator.
    /// </summary>
    internal bool Resume(Generator generator, out SmoltObject value)
    {
        if (generator.Running)
            throw new RuntimeError(
                $"The generator {generator.Name} is running already, so it can't be asked for its next value from inside."
            );
        if (callDepth >= MaxCallDepth)
            throw new RuntimeError("Stack overflow.");

        callDepth++;
        generator.Running = true;
        generator.Started = true;
        Generator? outer = currentGenerator;
        currentGenerator = generator;
        Environment? previous = environment;
        GlobalBinding previousGlobals = Use(generator.Globals);
        SmoltObject returning = returnValue;
        environment = generator.Environment;
        // The host may go on with a generator after the run that made it has returned, on its own
        // thread, so the body computes as this interpreter's scripts do whoever asks.
        bool doublesBefore = SmoltObject.DoublesOnly;
        SmoltObject.DoublesOnly = DoublesOnly;
        bool tracked = Debugger != null;
        if (tracked)
            frames.Add(new Frame(generator.Name, generator.File, generator.Line, environment));

        try
        {
            if (generator.Steps.MoveNext())
            {
                value = generator.Steps.Current;
                return true;
            }

            generator.Finished = true;
            value = default;
            return false;
        }
        catch (RuntimeError error) when (Ended(generator, error))
        {
            throw; // never reached: the filter only marks the generator ended and adds it to the stack trace
        }
        finally
        {
            SmoltObject.DoublesOnly = doublesBefore;
            generator.Environment = environment;
            environment = previous;
            Use(previousGlobals);
            returnValue = returning;
            generator.Running = false;
            currentGenerator = outer;
            callDepth--;
            if (tracked)
                frames.RemoveAt(frames.Count - 1);
        }
    }

    private static bool Ended(Generator generator, RuntimeError error)
    {
        generator.Finished = true;
        return error.LeftFrame(generator.Name);
    }

    /// <summary>A generator's values one at a time, as they are wanted.</summary>
    private static IEnumerable<SmoltObject> Lazily(Generator generator)
    {
        while (generator.TryNext(out SmoltObject value))
            yield return value;
    }

    /// <summary>A function's body: its statements in turn, until one returns.</summary>
    private IEnumerable<SmoltObject> BodySteps(List<Stmt> body, Outcome outcome)
    {
        foreach (Stmt stmt in body)
        {
            foreach (SmoltObject value in Steps(stmt, outcome))
                yield return value;
            if (outcome.Value == Completion.Return)
                yield break;
        }
    }

    /// <summary>
    /// A statement, run so that it can stop at each yield in it: what it yields comes out one
    /// at a time, and how it ended is left in <paramref name="outcome"/>.
    /// </summary>
    private IEnumerable<SmoltObject> Steps(Stmt stmt, Outcome outcome)
    {
        if (!stmt.HasYield)
            return Plain(stmt, outcome);

        Arrive(stmt);
        return stmt switch
        {
            YieldStmt yieldStmt => YieldSteps(yieldStmt, outcome),
            BlockStmt block => BlockSteps(block, outcome),
            IfStmt ifStmt => IfSteps(ifStmt, outcome),
            WhileStmt whileStmt => WhileSteps(whileStmt, outcome),
            ForStatement forStmt => ForSteps(forStmt, outcome),
            ForInStmt forIn => ForInSteps(forIn, outcome),
            TryStmt tryStmt => TrySteps(tryStmt, outcome),
            MatchStmt match => MatchSteps(match, outcome),
            UsingStmt usingStmt => UsingSteps(usingStmt, outcome),
            _ => throw new InvalidOperationException(
                $"A {stmt.GetType().Name} can't hold a yield."
            ),
        };
    }

    private IEnumerable<SmoltObject> Plain(Stmt stmt, Outcome outcome)
    {
        outcome.Value = Execute(stmt);
        yield break;
    }

    /// <summary>What <see cref="Execute"/> does for the debugger before a statement, for one run in steps.</summary>
    private void Arrive(Stmt stmt)
    {
        if (Debugger == null || stmt is BlockStmt || stmt.Line == 0)
            return;

        Frame top = frames[^1];
        top.Line = stmt.Line;
        top.File = stmt.File;
        top.Environment = environment;
        Debugger.Before(this, stmt, null);
    }

    private IEnumerable<SmoltObject> YieldSteps(YieldStmt yieldStmt, Outcome outcome)
    {
        if (yieldStmt.Value == null)
        {
            yield return SmoltObject.Nil;
            LeaveIfClosing();
        }
        else if (!yieldStmt.Spread)
        {
            yield return Evaluate(yieldStmt.Value);
            LeaveIfClosing();
        }
        else
        {
            SmoltObject items = Evaluate(yieldStmt.Value);
            Generator? inner = GeneratorOf(items);
            IEnumerable<SmoltObject> each =
                inner != null
                    ? Lazily(inner)
                    : items.AsList()?.Items.ToList()
                        ?? items.AsSet()?.Items.ToList()
                        ?? throw new RuntimeError(
                            yieldStmt.Keyword,
                            $"Only a list, a set or a generator can be spread by yield, not {items.Described}."
                        );
            foreach (SmoltObject item in each)
            {
                yield return item;
                if (currentGenerator is { Closing: true } && inner != null)
                    Close(inner);
                LeaveIfClosing();
            }
        }

        outcome.Value = Completion.Normal;
    }

    /// <summary>After a yield: when the generator is being closed, leave its body from here.</summary>
    private void LeaveIfClosing()
    {
        if (currentGenerator is { Closing: true })
            throw new ClosingSignal();
    }

    private IEnumerable<SmoltObject> BlockSteps(BlockStmt block, Outcome outcome)
    {
        Environment? previous = environment;
        environment = Environment.Scope(environment, block.SlotCount, block.SlotNames);
        try
        {
            foreach (Stmt stmt in block.Statements)
            {
                foreach (SmoltObject value in Steps(stmt, outcome))
                    yield return value;
                if (outcome.Value != Completion.Normal)
                    yield break;
            }
        }
        finally
        {
            environment = previous;
        }
    }

    private IEnumerable<SmoltObject> IfSteps(IfStmt ifStmt, Outcome outcome)
    {
        Stmt? branch = Evaluate(ifStmt.Condition).IsTruthy()
            ? ifStmt.ThenBranch
            : ifStmt.ElseBranch;
        if (branch == null)
        {
            outcome.Value = Completion.Normal;
            return [];
        }

        return Steps(branch, outcome);
    }

    private IEnumerable<SmoltObject> WhileSteps(WhileStmt whileStmt, Outcome outcome)
    {
        while (true)
        {
            CheckCancelled(whileStmt.Keyword);
            if (!Evaluate(whileStmt.Condition).IsTruthy())
                break;

            foreach (SmoltObject value in Steps(whileStmt.Body, outcome))
                yield return value;
            if (
                outcome.Value != Completion.Normal
                && LoopExit(outcome.Value, whileStmt.Label) is { } exit
            )
            {
                if (exit == Completion.Normal)
                    break;
                outcome.Value = exit;
                yield break;
            }
        }

        outcome.Value = Completion.Normal;
    }

    private IEnumerable<SmoltObject> ForSteps(ForStatement forStmt, Outcome outcome)
    {
        Environment? previous = environment;
        environment = Environment.Scope(environment, forStmt.SlotCount, forStmt.SlotNames);
        try
        {
            if (forStmt.Initializer != null)
                Execute(forStmt.Initializer);

            while (true)
            {
                CheckCancelled(forStmt.Keyword);
                if (forStmt.Condition != null && !Evaluate(forStmt.Condition).IsTruthy())
                    break;

                foreach (SmoltObject value in Steps(forStmt.Body, outcome))
                    yield return value;
                if (
                    outcome.Value != Completion.Normal
                    && LoopExit(outcome.Value, forStmt.Label) is { } exit
                )
                {
                    if (exit == Completion.Normal)
                        break;
                    outcome.Value = exit;
                    yield break;
                }

                if (forStmt.Increment != null)
                    Execute(forStmt.Increment);
            }

            outcome.Value = Completion.Normal;
        }
        finally
        {
            environment = previous;
        }
    }

    private IEnumerable<SmoltObject> ForInSteps(ForInStmt forIn, Outcome outcome)
    {
        IReadOnlyList<SmoltObject>? range = RangeItems(forIn.Collection);
        SmoltObject start = range == null ? Evaluate(forIn.Collection) : SmoltObject.Nil;
        SmoltObject collection = range == null ? Iterated(start, forIn.Keyword) : start;
        Generator? generator = GeneratorOf(collection);
        bool owned =
            generator != null && OwnsGenerator(forIn.Collection, !collection.IsSameAs(start));
        IEnumerable<SmoltObject> items = range
            ?? (generator != null ? Lazily(generator) : ItemsOf(collection, forIn.Keyword));

        Environment? previous = environment;
        Environment? shared = forIn.HasClosures
            ? null
            : Environment.Scope(previous, forIn.SlotCount, forIn.SlotNames);
        SmoltMap? map = forIn.Position != null ? collection.AsMap() : null;
        int position = 0;
        try
        {
            foreach (SmoltObject item in items)
            {
                CheckCancelled(forIn.Keyword);
                environment = shared
                    ?? Environment.Scope(previous, forIn.SlotCount, forIn.SlotNames);
                UnpackPass(forIn, item, position++, map);

                foreach (SmoltObject value in Steps(forIn.Body, outcome))
                    yield return value;
                if (
                    outcome.Value != Completion.Normal
                    && LoopExit(outcome.Value, forIn.Label) is { } exit
                )
                {
                    if (exit == Completion.Normal)
                        break;
                    outcome.Value = exit;
                    yield break;
                }
            }

            outcome.Value = Completion.Normal;
        }
        finally
        {
            environment = previous;
            if (generator != null)
                CloseAbandoned(generator, owned);
        }
    }

    private IEnumerable<SmoltObject> MatchSteps(MatchStmt match, Outcome outcome)
    {
        SmoltObject subject = Evaluate(match.Subject);
        Environment? previous = environment;
        try
        {
            foreach (MatchArm arm in match.Arms)
            {
                environment = Environment.Scope(previous, arm.SlotCount, arm.SlotNames);
                if (
                    !Matches(arm.Pattern, subject)
                    || (arm.Guard != null && !Evaluate(arm.Guard).IsTruthy())
                )
                    continue;

                foreach (SmoltObject value in Steps(arm.Body!, outcome))
                    yield return value;
                yield break;
            }

            outcome.Value = Completion.Normal;
        }
        finally
        {
            environment = previous;
        }
    }

    /// <summary>
    /// Runs steps, passing on what they yield; a runtime error (not a stop) ends them and is
    /// kept in <paramref name="caught"/> rather than thrown, since C# can't yield inside a try
    /// that has a catch.
    /// </summary>
    /// <param name="counted">Whether the debugger should count the error as caught.</param>
    private IEnumerable<SmoltObject> Guarded(
        IEnumerable<SmoltObject> steps,
        Caught caught,
        bool counted
    )
    {
        IEnumerator<SmoltObject> each = steps.GetEnumerator();
        while (true)
        {
            bool more;
            if (counted)
                catching++;
            try
            {
                more = each.MoveNext();
            }
            catch (RuntimeError error) when (!Stopping)
            {
                caught.Error = error;
                more = false;
            }
            finally
            {
                if (counted)
                    catching--;
            }

            if (!more)
                yield break;
            yield return each.Current;
        }
    }

    private IEnumerable<SmoltObject> TrySteps(TryStmt tryStmt, Outcome outcome)
    {
        Caught caught = new();
        foreach (
            SmoltObject value in Guarded(
                Steps(tryStmt.Body, outcome),
                caught,
                tryStmt.Catches.Count > 0
            )
        )
            yield return value;

        Completion completion = outcome.Value;
        RuntimeError? error = caught.Error;
        // Closing the generator runs finally blocks, but no catch takes it.
        if (error is not (null or ClosingSignal) && tryStmt.Catches.Count > 0)
        {
            Environment? previous = environment;
            CatchClause? chosen;
            try
            {
                chosen = ChooseCatch(tryStmt, error, previous);
            }
            catch (RuntimeError guardError) when (!Stopping)
            {
                // A guard that fails: its error goes on in place of the first, after any finally.
                chosen = null;
                error = guardError;
            }

            if (chosen != null)
            {
                Caught inCatch = new();
                foreach (SmoltObject value in Guarded(Steps(chosen.Body, outcome), inCatch, false))
                    yield return value;
                environment = previous;
                completion = outcome.Value;
                error = inCatch.Error;
            }
        }

        if (tryStmt.FinallyBody != null)
        {
            foreach (SmoltObject value in Steps(tryStmt.FinallyBody, outcome))
                yield return value;
            if (outcome.Value != Completion.Normal)
                yield break;
        }

        if (error != null)
            ExceptionDispatchInfo.Throw(error);
        outcome.Value = completion;
    }

    /// <summary>
    /// The first catch whose type and guard fit an error, with the environment set to the
    /// scope holding its name; null, with the environment as it was, when none does.
    /// </summary>
    private CatchClause? ChooseCatch(TryStmt tryStmt, RuntimeError error, Environment? previous)
    {
        SmoltObject value = CaughtValue(error);
        try
        {
            foreach (CatchClause clause in tryStmt.Catches)
            {
                environment = previous;
                if (clause.Type != null && !HintChecks.Takes(this, value, clause.Type, previous))
                    continue;

                if (clause.Name != null)
                {
                    environment = new Environment(previous, 1, [clause.Name.Lexeme]);
                    environment.Values[0] = value;
                }

                if (clause.Guard == null || Evaluate(clause.Guard).IsTruthy())
                    return clause;
            }
        }
        catch
        {
            environment = previous;
            throw;
        }

        environment = previous;
        return null;
    }

    /// <summary>What a catch receives: a thrown value as it was thrown, the interpreter's own errors as an Error.</summary>
    private static SmoltObject CaughtValue(RuntimeError error)
    {
        if (error is not ThrownError thrown)
            return Interop.FromClr(new ErrorValue(error));

        // An error a script made gets its stack from the first catch it reaches.
        if (thrown.Value.AsNative()?.Value is ErrorValue made)
            made.Caught(error);
        else if (thrown.Value.AsSmoltInstance() is { } instance && ErrorClass.IsError(instance))
            ErrorClass.Caught(instance, error);
        return thrown.Value;
    }

    private IEnumerable<SmoltObject> UsingSteps(UsingStmt usingStmt, Outcome outcome)
    {
        SmoltObject resource = environment!.Values[usingStmt.Variable.Slot];
        CheckDisposable(resource, usingStmt.Keyword);

        Caught caught = new();
        foreach (SmoltObject value in Guarded(Steps(usingStmt.Body, outcome), caught, false))
            yield return value;

        Completion completion = outcome.Value;
        Dispose(resource, usingStmt.Keyword);
        if (caught.Error != null)
            ExceptionDispatchInfo.Throw(caught.Error);
        outcome.Value = completion;
    }

    /// <summary>A yield outside a generator's steps: the resolver makes the function a generator, so this never runs.</summary>
    public Completion VisitYield(YieldStmt yieldStmt) =>
        throw new RuntimeError(yieldStmt.Keyword, "Can't yield here.");
}
