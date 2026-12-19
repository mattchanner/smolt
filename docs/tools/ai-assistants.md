# AI assistants

[Documentation](../README.md) > Tools > AI assistants

Smolt is new, so language models have seen little of it, and they guess from JavaScript and C#.
Three things help an assistant write Smolt that works.

## The docs as Markdown

Every page of these docs is served as Markdown beside its HTML: add `.md` in place of `.html`,
as in https://smolt-lang.org/docs/embedding.md. https://smolt-lang.org/llms.txt lists every page
with a line about it ([llms.txt](https://llmstxt.org) is the convention for this), and
https://smolt-lang.org/llms-full.txt is all of them in one file. Point an assistant at
`llms.txt`, or paste the [cheat sheet](../cheatsheet.md), the whole language and the hosting
API on one page, into its instructions.

## Skills

The repository has two skills, folders with a `SKILL.md` that Claude Code and other agents load
when a task calls for them, in `agents/smolt/skills/`:

- **writing-smolt**, for writing, fixing and testing scripts: the mistakes models make most
  (`this`, `function`, `print x`, `^`), and checking work with `smolt`, `smolt test` and
  `smolt fmt`.
- **embedding-smolt**, for hosting Smolt in a .NET application: the shape of a host, what to
  lock down, what to give scripts, pooling, and editor help for the host's API.

In Claude Code, add the repository as a plugin marketplace and install the plugin:

```bash
/plugin marketplace add mattchanner/smolt
/plugin install smolt@smolt
```

Other assistants that read skills take the two folders as they are; each `SKILL.md` is plain
Markdown with a name and description at the top, so it can also go into an assistant's own
instructions file.

## Checking as it writes

An assistant that can run commands should run what it writes: `smolt script.smolt`,
`smolt test script.smolt` and `smolt fmt --check` give it the same errors you would see. In an
editor with the [VS Code extension](vscode.md) or another [language server
client](other-editors.md), assistants that read the editor's problems see Smolt's checks too.
