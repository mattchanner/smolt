namespace Smolt.Tests;

/// <summary>LineWriter: a script's output and errors a line at a time, for a host's logger.</summary>
public sealed class LineWriterTests
{
    [Fact]
    public void A_script_prints_one_line_per_call()
    {
        List<string> lines = [],
            errors = [];
        SmoltLang smolt = new(new LineWriter(lines.Add), new LineWriter(errors.Add));

        smolt.Run(
            """
            print("one")
            print("two", 2)
            print("")
            """
        );

        Assert.Equal(["one", "two 2", ""], lines);
        Assert.Empty(errors);
    }

    [Fact]
    public void Errors_go_to_the_error_sink_a_line_each()
    {
        List<string> lines = [],
            errors = [];
        SmoltLang smolt = new(new LineWriter(lines.Add), new LineWriter(errors.Add));

        smolt.Run("""print("before"); let x = 1 / nil;""");

        Assert.Equal(["before"], lines);
        // A runtime error is reported on two lines, the message and then where it was.
        Assert.Equal(["[line 1]"], errors.Skip(1));
        Assert.Equal(
            string.Join("\n", smolt.Diagnostics),
            string.Join("\n", errors).ReplaceLineEndings("\n")
        );
    }

    [Fact]
    public void Text_without_a_line_break_waits_for_one_or_a_flush()
    {
        List<string> lines = [];
        LineWriter writer = new(lines.Add);

        writer.Write("par");
        writer.Write("tial");
        Assert.Empty(lines);

        writer.Write(" line\r\nnext");
        Assert.Equal(["partial line"], lines);

        writer.Flush();
        writer.Flush();
        Assert.Equal(["partial line", "next"], lines);
    }

    [Fact]
    public void Line_breaks_of_either_kind_end_a_line_and_a_split_one_counts_once()
    {
        List<string> lines = [];
        LineWriter writer = new(lines.Add);

        writer.Write("a\nb\r\n\nc\r");
        writer.Write('\n');
        writer.WriteLine("d");

        Assert.Equal(["a", "b", "", "c", "d"], lines);
    }

    [Fact]
    public void Disposing_hands_on_the_last_partial_line()
    {
        List<string> lines = [];
        using (LineWriter writer = new(lines.Add))
            writer.Write("last");

        Assert.Equal(["last"], lines);
    }

    [Fact]
    public async Task Lines_written_from_several_threads_go_out_whole()
    {
        List<string> lines = [];
        LineWriter writer = new(line =>
        {
            lock (lines)
                lines.Add(line);
        });

        await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(t =>
                    Task.Run(() =>
                    {
                        for (int i = 0; i < 200; i++)
                            writer.WriteLine($"thread {t} line {i}");
                    })
                )
        );

        Assert.Equal(1600, lines.Count);
        Assert.All(lines, line => Assert.Matches(@"^thread \d line \d+$", line));
    }
}
