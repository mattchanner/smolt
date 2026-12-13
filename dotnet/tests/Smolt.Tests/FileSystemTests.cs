namespace Smolt.Tests;

/// <summary>File's copying and moving, Dir and Path. Relative paths start from the script's folder.</summary>
public sealed class FileSystemTests : IDisposable
{
    private readonly string folder = Path.Combine(
        AppContext.BaseDirectory,
        "file-system-tests",
        Guid.NewGuid().ToString("N")
    );

    public FileSystemTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private string At(params string[] parts) => Path.Combine([folder, .. parts]);

    private RunResult Run(string source)
    {
        SmoltRunner runner = new();
        runner.Smolt.BaseDirectory = folder;
        return runner.Run(source);
    }

    private string[] Output(string source)
    {
        RunResult result = Run(source);
        Assert.False(result.HasError || result.HasRuntimeError, result.Errors);
        return result.Output;
    }

    [Fact]
    public void Files_are_copied_moved_and_deleted()
    {
        Assert.Equal(
            ["true", "true", "false", "true", "false"],
            Output(
                """
                File.write("a.txt", "hello");
                File.copy("a.txt", "b.txt");
                print(File.exists("b.txt"));
                File.move("b.txt", "c.txt");
                print(File.exists("c.txt"));
                print(File.exists("b.txt"));
                File.delete("a.txt");
                File.delete("a.txt");
                print(File.exists("c.txt"));
                print(File.exists("a.txt"));
                """
            )
        );
    }

    [Fact]
    public void Copying_over_a_file_needs_overwrite()
    {
        File.WriteAllText(At("a.txt"), "new");
        File.WriteAllText(At("b.txt"), "old");

        Assert.Contains("Can't copy 'a.txt'", Run("""File.copy("a.txt", "b.txt");""").Errors);
        Assert.Equal(
            ["new"],
            Output("""File.copy("a.txt", "b.txt", true); print(File.read("b.txt"));""")
        );
    }

    [Fact]
    public void Size_and_modified_describe_a_file()
    {
        File.WriteAllText(At("a.txt"), "hello");
        File.SetLastWriteTimeUtc(At("a.txt"), new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc));

        Assert.Equal(
            ["5", "1767323045"],
            Output("""print(File.size("a.txt")); print(File.modified("a.txt"));""")
        );
        Assert.Contains(
            "Can't read 'none.txt': The file doesn't exist.",
            Run("""File.size("none.txt");""").Errors
        );
    }

    [Fact]
    public void Folders_are_made_listed_and_deleted()
    {
        Assert.Equal(
            ["true", "[\"b.txt\", \"inner\"]", "false", "true"],
            Output(
                """
                Dir.create("top/inner");
                File.write("top/b.txt", "");
                print(Dir.exists("top/inner"));
                print(Dir.list("top"));
                Dir.delete("top", true);
                print(Dir.exists("top"));
                Dir.delete("top");
                print(Dir.exists("."));
                """
            )
        );
    }

    [Fact]
    public void Deleting_a_folder_with_things_in_it_needs_recursive()
    {
        Directory.CreateDirectory(At("full"));
        File.WriteAllText(At("full", "x.txt"), "");

        Assert.Contains("Can't delete 'full'", Run("""Dir.delete("full");""").Errors);
    }

    [Fact]
    public void Files_lists_full_paths_matching_a_pattern()
    {
        Directory.CreateDirectory(At("data", "old"));
        File.WriteAllText(At("data", "b.json"), "");
        File.WriteAllText(At("data", "a.json"), "");
        File.WriteAllText(At("data", "notes.txt"), "");
        File.WriteAllText(At("data", "old", "c.json"), "");

        Assert.Equal(
            [3.ToString(), At("data", "a.json"), At("data", "b.json"), "3"],
            Output(
                """
                print(Dir.files("data").count());
                let json = Dir.files("data", "*.json");
                print(json[0]);
                print(json[1]);
                print(Dir.files("data", "*.json", true).count());
                """
            )
        );
    }

    [Fact]
    public void Listing_a_missing_folder_is_an_error()
    {
        Assert.Contains("Can't list 'nowhere'", Run("""Dir.list("nowhere");""").Errors);
    }

    [Fact]
    public void Paths_are_taken_apart_and_joined()
    {
        string sep = Path.DirectorySeparatorChar.ToString();
        Assert.Equal(
            [
                $"data{sep}in.csv",
                $"a{sep}b{sep}c{sep}d",
                "in.csv",
                ".csv",
                "true",
                "data",
                "nil",
                At("data", "in.csv"),
            ],
            Output(
                """
                print(Path.join("data", "in.csv"));
                print(Path.join("a", "b", "c", "d"));
                print(Path.name("data/in.csv"));
                print(Path.extension("data/in.csv"));
                print(Path.extension("README") == "");
                print(Path.folder("data/in.csv"));
                print(Path.folder("in.csv"));
                print(Path.full("data/in.csv"));
                """
            )
        );
    }
}
