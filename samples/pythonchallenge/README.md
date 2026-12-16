# The Python Challenge, in Smolt

> [!CAUTION]
> # ⚠️ SPOILERS ⚠️
>
> **Everything in this folder solves the [Python Challenge](https://www.pythonchallenge.com/):
> all 34 levels, from the warm-up to the end.** Each script prints the answer that opens the
> next level, and the comment at its top explains the trick.
>
> **Even the folder names give answers away.** Each folder is named after a level's page,
> which is the answer to the level before it, so reading the list of folders tells you the
> answer to almost every level.
>
> If you want to solve the puzzles yourself, stop here and come back once you have.

The Python Challenge is a puzzle site meant to be solved by writing small Python programs. These
scripts solve it in Smolt instead, as a test of how far the language goes on problems it wasn't
written for: decoding images and sounds, unpacking archives, reading binary formats, and a fair
amount of number work.

## Running a level

Each level has a folder with a `solve.smolt` in it. From the repository root:

```bash
dotnet run --project dotnet/src/Smolt.Cli -- samples/pythonchallenge/00-warming-up/solve.smolt
```

The scripts need an internet connection, as they fetch each level's pages and files from the
site, using the user names and passwords the levels give out along the way. Some write what they
find (pictures, sounds, archives) beside themselves; open those to see the answer. Only the
scripts are kept in the repository: the `.gitignore` here leaves everything else where it is
made.

Most levels finish in a few seconds. A few take longer: level 4 follows a chain of hundreds of
pages one at a time, level 21 decompresses a file thousands of times over, and level 26 tries
every one-byte change to a zip file until its checksum matches.

A couple of answers can't be worked out by a script: level 31 is a photograph of a place you
have to recognise, and level 26 expects you to send an email, whose reply's checksum the script
has written in.

## Shared code

`lib/` holds what more than one level needs, all written in Smolt:

| File | What it does |
|---|---|
| `web.smolt` | Fetches a level's pages and files, with the login when one is needed. |
| `png.smolt` | Reads PNG images: chunks, zlib and the scanline filters. |
| `gif.smolt` | Reads GIF images and animations: colour tables, LZW and interlacing. |
| `jpeg.smolt` | Reads baseline JPEG images: Huffman decoding, the inverse DCT and colour. |
| `bmp.smolt` | Writes BMP pictures, the easiest format to write, to look at what a level hides. |
| `zip.smolt` | Reads zip files, including ones encrypted the old PKWARE way. |
| `bzip2.smolt` | Decompresses bzip2, which .NET doesn't have. |
| `diff.smolt` | Myers' diff, for comparing two lists. |
| `xmlrpc.smolt` | Calls an XML-RPC service. |
