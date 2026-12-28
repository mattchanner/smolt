// Builds Smolt's website into site/_site: the home page (home.html, with the examples in
// examples/), the playground (play/, with the .NET runtime published into .playground/ when it
// has been), and every page of docs/ as HTML, with the docs index's sections as the sidebar.
// Links between docs pages become links between the HTML pages; links to anything else in the
// repository go to it on GitHub. `node build.mjs --serve` also serves the result on a local port.

import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import http from "node:http";
import { fileURLToPath } from "node:url";
import MarkdownIt from "markdown-it";
import { createHighlighter } from "shiki";

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, "..");
const docs = path.join(root, "docs");
const out = path.join(here, "_site");
const repo = "https://github.com/mattchanner/smolt";

const version = /<Version>([^<]+)<\/Version>/.exec(fs.readFileSync(path.join(root, "dotnet", "Directory.Build.props"), "utf8"))[1];

// --- Highlighting -------------------------------------------------------------------------

// Code sits on the logo's navy tile, in the mascot's colours.
const theme = {
  name: "smolt-tile",
  type: "dark",
  colors: { "editor.background": "#1A2633", "editor.foreground": "#E3ECF2" },
  tokenColors: [
    { scope: ["comment", "punctuation.definition.comment"], settings: { foreground: "#8FA5B8", fontStyle: "italic" } },
    { scope: ["keyword", "storage", "keyword.operator.word"], settings: { foreground: "#5FC6B4" } },
    { scope: ["keyword.operator", "punctuation.accessor"], settings: { foreground: "#A9CFC7" } },
    { scope: ["string", "punctuation.definition.string"], settings: { foreground: "#FFA58F" } },
    { scope: ["constant.character.escape"], settings: { foreground: "#FFD0C2" } },
    { scope: ["punctuation.section.interpolation", "punctuation.definition.template-expression"], settings: { foreground: "#5FC6B4" } },
    { scope: ["meta.interpolation", "meta.template.expression"], settings: { foreground: "#E3ECF2" } },
    { scope: ["constant.numeric", "constant.language"], settings: { foreground: "#F6C9A0" } },
    { scope: ["entity.name.function", "support.function"], settings: { foreground: "#BDEBE2" } },
    { scope: ["entity.name.type", "entity.other.inherited-class", "support.class", "support.type"], settings: { foreground: "#FFFFFF", fontStyle: "bold" } },
    { scope: ["variable.language"], settings: { foreground: "#F49A84", fontStyle: "italic" } },
    { scope: ["variable.parameter"], settings: { foreground: "#E3ECF2" } },
  ],
};

const smoltGrammar = JSON.parse(fs.readFileSync(path.join(root, "editors", "vscode", "syntaxes", "smolt.tmLanguage.json"), "utf8"));
const highlighter = await createHighlighter({
  themes: [theme],
  langs: [{ ...smoltGrammar, name: "smolt" }, "csharp", "bash", "powershell", "json", "xml"],
});

// The docs mark Smolt code as js, which GitHub can colour; here it gets Smolt's own grammar.
const languages = { js: "smolt", smolt: "smolt", csharp: "csharp", cs: "csharp", bash: "bash", sh: "bash", powershell: "powershell", json: "json", xml: "xml" };

function highlight(code, lang) {
  const language = languages[(lang || "").toLowerCase()];
  if (!language) return `<pre class="code plain"><code>${escapeHtml(code)}</code></pre>`;
  return highlighter.codeToHtml(code.replace(/\n$/, ""), { lang: language, theme: "smolt-tile" })
    .replace(/^<pre class="shiki[^"]*"[^>]*>/, `<pre class="code" data-lang="${language === "smolt" ? "Smolt" : lang}">`);
}

function escapeHtml(text) {
  return text.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
}

// --- Markdown -----------------------------------------------------------------------------

// GitHub's heading anchors, so links such as embedding.md#limits keep working.
function slugger() {
  const seen = new Map();
  return (text) => {
    let slug = text.toLowerCase().trim().replace(/[^\p{L}\p{N}\s_-]/gu, "").replace(/\s/g, "-");
    const count = seen.get(slug) ?? 0;
    seen.set(slug, count + 1);
    return count ? `${slug}-${count}` : slug;
  };
}

function markdown(file, linkFor) {
  const md = new MarkdownIt({ html: true, linkify: false, typographer: false, highlight });
  const slug = slugger();
  const headings = [];

  md.core.ruler.push("anchors", (state) => {
    for (let i = 0; i < state.tokens.length; i++) {
      const token = state.tokens[i];
      if (token.type !== "heading_open") continue;
      const text = state.tokens[i + 1].children.filter((t) => t.type === "text" || t.type === "code_inline").map((t) => t.content).join("");
      const id = slug(text);
      token.attrSet("id", id);
      headings.push({ level: Number(token.tag.slice(1)), text, id });
    }
  });

  const defaultLink = md.renderer.rules.link_open ?? ((tokens, i, options, env, self) => self.renderToken(tokens, i, options));
  md.renderer.rules.link_open = (tokens, i, options, env, self) => {
    const href = tokens[i].attrGet("href");
    const target = linkFor(href);
    tokens[i].attrSet("href", target);
    if (/^https?:/.test(target) && !target.startsWith(siteUrl)) tokens[i].attrSet("rel", "noopener");
    return defaultLink(tokens, i, options, env, self);
  };

  // A table scrolls sideways in its own box, so a wide one never widens the page on a phone.
  md.renderer.rules.table_open = (tokens, i, options, env, self) => `<div class="table-scroll">\n${self.renderToken(tokens, i, options)}`;
  md.renderer.rules.table_close = (tokens, i, options, env, self) => `${self.renderToken(tokens, i, options)}</div>\n`;

  const html = md.render(fs.readFileSync(file, "utf8"));
  return { html, headings };
}

const siteUrl = "https://smolt-lang.org/";

// Where a link in a docs page should go, from that page.
function linker(sourceFile) {
  return (href) => {
    if (!href || /^(https?:|mailto:|#)/.test(href)) return href;
    const [target, hash] = href.split("#");
    const resolved = path.resolve(path.dirname(sourceFile), decodeURI(target));
    const inDocs = !path.relative(docs, resolved).startsWith("..");
    const relativeToRoot = path.relative(root, resolved).split(path.sep).join("/");
    const anchor = hash ? `#${hash}` : "";

    if (inDocs && resolved.endsWith(".md") && fs.existsSync(resolved)) {
      const page = pageOf(resolved);
      return relativeUrl(pageOf(sourceFile), page) + anchor;
    }
    const isFolder = fs.existsSync(resolved) && fs.statSync(resolved).isDirectory();
    return `${repo}/${isFolder ? "tree" : "blob"}/main/${relativeToRoot}${anchor}`;
  };
}

// The site path of a docs file: docs/README.md is docs/index.html, docs/tour.md docs/tour.html.
function pageOf(file) {
  const relative = path.relative(docs, file).split(path.sep).join("/");
  return "docs/" + (relative.endsWith("README.md") ? relative.replace(/README\.md$/, "index.html") : relative.replace(/\.md$/, ".html"));
}

// A link from one page to another; a target ending in / is a folder's index.
function relativeUrl(from, to) {
  const fromParts = from.split("/").slice(0, -1);
  const toParts = to.split("/");
  while (fromParts.length && toParts.length > 1 && fromParts[0] === toParts[0]) {
    fromParts.shift();
    toParts.shift();
  }
  return "../".repeat(fromParts.length) + toParts.join("/") || "./";
}

// --- The sidebar, from the docs index -------------------------------------------------------

function sections() {
  const text = fs.readFileSync(path.join(docs, "README.md"), "utf8");
  const result = [];
  let current = null;
  for (const line of text.split(/\r?\n/)) {
    const heading = /^## (.+)/.exec(line);
    if (heading) {
      current = { title: heading[1], pages: [] };
      result.push(current);
      continue;
    }
    const item = /^- \[([^\]]+)\]\(([^)]+\.md)\)/.exec(line);
    if (item && current) current.pages.push({ title: item[1].replace(/\.$/, ""), page: pageOf(path.join(docs, item[2])) });
  }
  return result;
}

// --- Templates ------------------------------------------------------------------------------

const fonts = `<link rel="preconnect" href="https://fonts.googleapis.com">
  <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
  <link href="https://fonts.googleapis.com/css2?family=Atkinson+Hyperlegible+Next:ital,wght@0,400;0,600;0,700;1,400&family=Bricolage+Grotesque:opsz,wght@12..96,600;12..96,800&family=JetBrains+Mono:wght@400;700&display=swap" rel="stylesheet">`;

function header(page, current) {
  const to = (target) => relativeUrl(page, target);
  const link = (target, text, key) => `<a href="${to(target)}"${current === key ? ' aria-current="page"' : ""}>${text}</a>`;
  return `<header class="bar">
  <div class="bar-inner">
    <a class="brand" href="${to("index.html")}"><img src="${to("assets/smolt-mark.svg")}" alt="" width="36" height="36"><span>smolt</span></a>
    <nav aria-label="Site">
      ${link("play/", "Try", "try")}
      ${link("docs/installation.html", "Install", "install")}
      ${link("docs/getting-started.html", "Learn", "learn")}
      ${link("docs/index.html", "Docs", "docs")}
      <a href="${repo}">GitHub</a>
    </nav>
  </div>
</header>`;
}

function footer(page) {
  const to = (target) => relativeUrl(page, target);
  return `<footer class="foot">
  <div class="foot-inner">
    <img src="${to("assets/smolt-mark.svg")}" alt="" width="28" height="28">
    <p>Smolt ${version}. A smolt is a young salmon, just old enough for the sea.</p>
    <nav aria-label="Project">
      <a href="${repo}/blob/main/CHANGELOG.md">Changelog</a>
      <a href="https://www.nuget.org/packages/Smolt.Cli">NuGet</a>
      <a href="https://marketplace.visualstudio.com/items?itemName=smolt.smolt">VS Code Marketplace</a>
      <a href="${repo}/blob/main/LICENSE">Licence</a>
    </nav>
  </div>
</footer>`;
}

function document({ page, title, description, body, current, bodyClass, head = "" }) {
  const to = (target) => relativeUrl(page, target);
  return `<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>${escapeHtml(title)}</title>
  <meta name="description" content="${escapeHtml(description)}">
  <link rel="icon" href="${to("assets/smolt-mark.svg")}" type="image/svg+xml">
  ${fonts}
  <link rel="stylesheet" href="${to("assets/site.css")}">${head ? `\n  ${head.trim()}` : ""}
</head>
<body class="${bodyClass}">
<a class="skip" href="#content">Skip to the content</a>
${header(page, current)}
${body}
${footer(page)}
<script src="${to("assets/site.js")}" defer></script>
</body>
</html>
`;
}

// --- Docs pages -----------------------------------------------------------------------------

function docsPages() {
  const files = [];
  const walk = (folder) => {
    for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
      const full = path.join(folder, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.name.endsWith(".md")) files.push(full);
    }
  };
  walk(docs);
  return files;
}

function buildDocs() {
  const nav = sections();
  const order = nav.flatMap((s) => s.pages);

  for (const file of docsPages()) {
    const page = pageOf(file);
    let { html, headings } = markdown(file, linker(file));
    // The sidebar does the work of each page's "Documentation > section" line, and of empty table headers.
    html = html.replace(/<p><a href="[^"]*index\.html">Documentation<\/a>[^<]*<\/p>\n?/, "")
      .replace(/<thead>\s*<tr>(\s*<th><\/th>)+\s*<\/tr>\s*<\/thead>/g, "");
    const title = headings.find((h) => h.level === 1)?.text ?? "Smolt";
    const firstParagraph = /<p>([\s\S]*?)<\/p>/.exec(html)?.[1].replace(/<[^>]+>/g, "").replace(/\s+/g, " ").trim() ?? "";
    const to = (target) => relativeUrl(page, target);

    const sidebar = nav.map((section) => `<section>
        <h2>${section.title}</h2>
        <ul>${section.pages.map((p) => `<li><a href="${to(p.page)}"${p.page === page ? ' aria-current="page"' : ""}>${p.title}</a></li>`).join("")}</ul>
      </section>`).join("\n      ");

    const contents = headings.filter((h) => h.level === 2);
    const toc = contents.length > 2
      ? `<nav class="toc" aria-label="On this page"><h2>On this page</h2><ul>${contents.map((h) => `<li><a href="#${h.id}">${escapeHtml(h.text)}</a></li>`).join("")}</ul></nav>`
      : "";

    const index = order.findIndex((p) => p.page === page);
    const previous = index > 0 ? order[index - 1] : null;
    const next = index >= 0 && index < order.length - 1 ? order[index + 1] : null;
    const steps = index < 0 ? "" : `<nav class="steps" aria-label="Previous and next">
        ${previous ? `<a class="previous" href="${to(previous.page)}"><small>Previous</small>${previous.title}</a>` : "<span></span>"}
        ${next ? `<a class="next" href="${to(next.page)}"><small>Next</small>${next.title}</a>` : "<span></span>"}
      </nav>`;

    const source = path.relative(root, file).split(path.sep).join("/");
    const current = page === "docs/installation.html" ? "install" : page === "docs/getting-started.html" ? "learn" : "docs";
    const body = `<div class="docs">
  <button class="menu" type="button" aria-expanded="false" aria-controls="sidebar">Contents</button>
  <nav class="sidebar" id="sidebar" aria-label="Documentation">
      ${sidebar}
  </nav>
  <main id="content" class="page">
    <article class="prose">
${html}
    </article>
    ${steps}
    <p class="edit"><a href="${repo}/edit/main/${source}">Edit this page on GitHub</a></p>
  </main>
  ${toc}
</div>`;

    const markdownCopy = `<link rel="alternate" type="text/markdown" href="${path.posix.basename(markdownOf(page))}">`;
    write(page, document({ page, title: title === "Smolt documentation" ? title : `${title} · Smolt`, description: firstParagraph, body, current, bodyClass: "docs-page", head: markdownCopy }));
  }
}

// --- Markdown for tools and language models --------------------------------------------------
// Each docs page is also served as Markdown beside its HTML (docs/tour.md beside docs/tour.html,
// docs/index.md for the index), with links to other pages pointing at their Markdown and links to
// the rest of the repository at GitHub. llms.txt (https://llmstxt.org) lists them from the docs
// index, cheat sheet first, and llms-full.txt holds them all in the index's order. Plans aren't
// documentation, so they are left out of both.

function markdownOf(page) {
  return page.replace(/\.html$/, ".md");
}

// A docs page's Markdown with its links made to work where it is served.
function servedMarkdown(file) {
  const link = linker(file);
  const page = pageOf(file);
  let inFence = false;
  return fs.readFileSync(file, "utf8").split(/\r?\n/).map((line) => {
    if (/^\s*```/.test(line)) inFence = !inFence;
    if (inFence) return line;
    return line.replace(/\]\(([^)\s]+)\)/g, (whole, href) => {
      const target = link(href);
      if (target === href) return whole;
      // A link to another docs page: its Markdown, not its HTML.
      const [address, hash] = target.split("#");
      const local = !/^https?:/.test(address) && address.endsWith(".html");
      return `](${local ? markdownOf(address) + (hash ? `#${hash}` : "") : target})`;
    });
  }).join("\n");
}

function buildMarkdown() {
  const isPlan = (file) => path.relative(docs, file).split(path.sep)[0] === "plans";
  const files = docsPages().filter((file) => !isPlan(file));
  for (const file of files) write(markdownOf(pageOf(file)), servedMarkdown(file));

  // The index's own words for each page: "- [Title](file.md): what it covers", over one or more lines.
  const index = fs.readFileSync(path.join(docs, "README.md"), "utf8");
  const intro = /^# .+\r?\n\r?\n([\s\S]+?)\r?\n\r?\n/.exec(index)[1].replace(/\s*\r?\n\s*/g, " ")
    .replace(/\s*To try it first[\s\S]*$/, "");
  const entries = [];
  let section = null;
  const lines = index.split(/\r?\n/);
  for (let i = 0; i < lines.length; i++) {
    const heading = /^## (.+)/.exec(lines[i]);
    if (heading) {
      section = { title: heading[1], items: [] };
      entries.push(section);
      continue;
    }
    const item = /^- \[([^\]]+)\]\(([^)]+\.md)\)(?::\s*(.*))?/.exec(lines[i]);
    if (!item || !section) continue;
    let about = item[3] ?? "";
    while (/^\s{2,}\S/.test(lines[i + 1] ?? "")) about += " " + lines[++i].trim();
    const file = path.join(docs, item[2]);
    section.items.push({ title: item[1].replace(/\.$/, ""), file, about: about.replace(/\[([^\]]+)\]\([^)]+\)/g, "$1").trim() });
  }

  const url = (file) => siteUrl + markdownOf(pageOf(file));
  const cheatsheet = path.join(docs, "cheatsheet.md");
  const listed = [
    `# Smolt`,
    ``,
    `> ${intro}`,
    ``,
    `Every page below is Markdown. Start with the cheat sheet: the whole language and the hosting API`,
    `on one page. Try code at ${siteUrl}play/ and see the source at ${repo}.`,
    ``,
    ...entries.flatMap((s) => [
      `## ${s.title}`,
      ``,
      ...s.items.map((item) => `- [${item.title}](${url(item.file)})${item.about ? `: ${item.about}` : ""}`),
      ``,
    ]),
  ].join("\n");
  fs.writeFileSync(path.join(out, "llms.txt"), listed);

  const ordered = [cheatsheet, ...entries.flatMap((s) => s.items.map((item) => item.file))]
    .filter((file, i, all) => fs.existsSync(file) && all.indexOf(file) === i);
  const full = ordered.map((file) => `<!-- ${url(file)} -->\n\n${servedMarkdown(file).trim()}\n`).join("\n---\n\n");
  fs.writeFileSync(path.join(out, "llms-full.txt"), `# Smolt\n\n> ${intro}\n\n---\n\n${full}`);
}

// --- Home page ------------------------------------------------------------------------------

// The examples that run in the playground (no .NET namespaces, files or web) are also steps of
// its tour, below.
const examples = [
  { file: "1-data-classes.smolt", title: "Data classes and traits", caption: "A data class is a value: its init, ==, hashing, printing and with() come free. compare() makes anything sort and work with < and >, and a trait lends methods to any class that takes it." },
  { file: "2-matching.smolt", title: "Pattern matching", caption: "Take values apart by class, fields and shape, with a guard where one pattern isn't enough, match every member of an enum, or compare and list alternatives." },
  { file: "3-generators.smolt", title: "Generators", caption: "A function with yield in it hands out values one at a time, as they're wanted, so it can go on for ever and chain with others." },
  { file: "4-dotnet.smolt", title: ".NET libraries, one import away", caption: "Import any .NET namespace for what the standard library leaves out, such as cultures and time zones, with completion in the editor." },
  { file: "5-numbers.smolt", title: "Numbers that add up", caption: "Decimals are exact and whole numbers have no limit, so money and big counts come out right without a special type." },
  { file: "6-errors.smolt", title: "Errors, caught by type", caption: "Throw any value, or an Error of your own, then catch by class, trait or kind, with several catches to a try, and the errors Smolt raises itself arrive as an Error." },
  { file: "7-maps.smolt", title: "Maps and destructuring", caption: "Map literals whose keys read and write with a dot, destructuring that takes what you need and keeps the rest, and spread to copy with changes." },
  { file: "8-pipelines.smolt", title: "Pipelines and lambdas", caption: "Arrow functions are values: store them, return them from functions, hand them to list methods, and pass the result on with |>." },
  { file: "9-tests.smolt", title: "Tests", caption: "Every fun test...() is a test: smolt test runs them, a failed assert shows both values, and VS Code lists them in its Test Explorer." },
];

const chevron = (d) => `<svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true"><path d="${d}" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
let pagers = 0;

// A set of slides with a title and caption above a window of code: pager buttons beside the
// title, a dot for each slide in the window's bar. Examples turn by themselves (site.js);
// steps wait for the reader. Every slide sits in the same grid cell, so nothing moves.
function pager({ label, slides, turn }) {
  const id = `pager-${++pagers}`;
  const heads = slides.map((s, i) => `<div class="slide-head"${i ? " hidden" : ""}>
          <h3>${escapeHtml(s.title)}</h3>
          <p>${escapeHtml(s.caption)}</p>
        </div>`).join("\n        ");
  const dots = slides.map((s, i) => `<button type="button" role="tab" id="${id}-tab-${i}" aria-controls="${id}-${i}" aria-selected="${i === 0}" aria-label="${i + 1} of ${slides.length}: ${escapeHtml(s.title)}"${i ? ' tabindex="-1"' : ""}></button>`).join("");
  const panels = slides.map((s, i) => `<div class="slide" role="tabpanel" id="${id}-${i}" aria-labelledby="${id}-tab-${i}"${i ? " hidden" : ""}>
          ${s.body.trim()}
        </div>`).join("\n        ");
  return `<div class="pager" data-carousel${turn ? " data-turn" : ""} role="region" aria-label="${escapeHtml(label)}">
      <div class="pager-head">
        <div class="slide-heads" aria-live="polite">
        ${heads}
        </div>
        <div class="pager-buttons">
          <button type="button" class="prev" aria-label="Previous">${chevron("M15 6l-6 6 6 6")}</button>
          <button type="button" class="next" aria-label="Next">${chevron("M9 6l6 6-6 6")}</button>
        </div>
      </div>
      <div class="window">
        <div class="window-bar" role="tablist" aria-label="${escapeHtml(label)}">${dots}</div>
        <div class="slides">
        ${panels}
        </div>
      </div>
    </div>`;
}

function exampleSlides() {
  return examples.map((e) => ({
    title: e.title,
    caption: e.caption,
    body: highlight(fs.readFileSync(path.join(here, "examples", e.file), "utf8"), "smolt"),
  }));
}

// <div data-pager="label"> holding <div data-slide="title" data-caption="..."> becomes a pager.
function pagersIn(html) {
  return html.replace(/<div data-pager="([^"]*)"( data-steps)?>\n([\s\S]*?)\n {6}<\/div>\n/g, (_, label, steps, inner) => {
    const slides = [...inner.matchAll(/<div data-slide="([^"]*)" data-caption="([^"]*)">\n([\s\S]*?)<\/div>/g)]
      .map(([, title, caption, body]) => ({ title: unescapeAttribute(title), caption: unescapeAttribute(caption), body }));
    return `      ${pager({ label, slides, turn: !steps })}\n`;
  });
}

function unescapeAttribute(text) {
  return text.replaceAll("&quot;", '"').replaceAll("&#39;", "'").replaceAll("&amp;", "&");
}

function buildHome() {
  let html = fs.readFileSync(path.join(here, "home.html"), "utf8");
  // Code in the home page is written between <!--code:lang--> and <!--/code-->.
  html = html.replace(/<!--code:(\w+)-->\n?([\s\S]*?)<!--\/code-->/g, (_, lang, code) => highlight(code, lang));
  html = pagersIn(html);
  html = html.replace("{{examples}}", pager({ label: "Examples", slides: exampleSlides(), turn: true }));
  html = html.replaceAll("{{version}}", version).replaceAll("{{repo}}", repo);
  write("index.html", document({
    page: "index.html",
    title: "Smolt: the scripting language for your .NET application",
    description: "Smolt is the scripting language for your .NET application: scripts work with your own objects and run inside limits you set, with checks, completion and a debugger in VS Code.",
    body: html,
    current: "home",
    bodyClass: "home",
  }));
}

// --- The playground -------------------------------------------------------------------------

// The page's body is play/index.html; everything else in play/ (the scripts, the worker) is
// copied beside it, but play/examples/, which is embedded with the home page's examples. The
// .NET runtime and Smolt, published into .playground/ (npm run playground), go in _framework/.
const play = path.join(here, "play");
// The examples menu is a tour of the language, each step building on the ones before. A step is
// a file in play/examples/, or one of the home page's examples (home:).
const tour = [
  { file: "hello.smolt", title: "Hello and variables" },
  { file: "numbers.smolt", title: "Numbers and operators" },
  { file: "strings.smolt", title: "Strings" },
  { file: "conditions.smolt", title: "Conditions and logic" },
  { file: "loops.smolt", title: "Loops" },
  { file: "lists.smolt", title: "Lists and sets" },
  { home: "7-maps.smolt", title: "Maps and destructuring" },
  { file: "building.smolt", title: "Building lists and maps with for" },
  { file: "functions.smolt", title: "Functions" },
  { home: "8-pipelines.smolt", title: "Lambdas and pipelines" },
  { file: "generators.smolt", title: "Generators" },
  { file: "classes.smolt", title: "Classes" },
  { file: "data-classes.smolt", title: "Data classes" },
  { file: "traits.smolt", title: "Traits and ordering" },
  { home: "2-matching.smolt", title: "Pattern matching" },
  { file: "enums.smolt", title: "Enums" },
  { file: "errors.smolt", title: "Errors" },
  { file: "help.smolt", title: "Help and documentation" },
];

function buildPlay() {
  const scripts = [
    ...tour.map((e, i) => ({
      title: `${i + 1}. ${e.title}`,
      source: fs.readFileSync(e.home ? path.join(here, "examples", e.home) : path.join(play, "examples", e.file), "utf8"),
    })),
  ];
  // Inside a script element only "</" could end it early.
  const json = JSON.stringify(scripts).replaceAll("</", "<\\/");
  const body = fs.readFileSync(path.join(play, "index.html"), "utf8")
    .replace("{{examples}}", `<script type="application/json" id="examples">${json}</script>`);
  write("play/index.html", document({
    page: "play/index.html",
    title: "Try Smolt",
    description: "Write Smolt and run it in your browser, with the checks, completion and help the editors have, and nothing to install.",
    body,
    current: "try",
    bodyClass: "play-page",
    head: importMap,
  }));

  for (const entry of fs.readdirSync(play, { withFileTypes: true })) {
    if (entry.name === "index.html" || entry.name === "examples") continue;
    fs.cpSync(path.join(play, entry.name), path.join(out, "play", entry.name), { recursive: true });
  }
  const framework = path.join(here, ".playground", "wwwroot", "_framework");
  if (fs.existsSync(framework)) fs.cpSync(framework, path.join(out, "play", "_framework"), { recursive: true });
  else console.log("No playground in site/.playground: the page is built without Smolt (npm run playground).");
  versionPlayScripts();
}

// The runtime's other files have a fingerprint in their names, but dotnet.js and the page's own
// scripts don't, so a copy a browser (or the CDN) still holds from an earlier deploy could start
// the wrong or a broken runtime. Each is loaded with ?v= and a hash of what it will load.
function versionPlayScripts() {
  const dir = path.join(out, "play");
  const hash = (file) => fs.existsSync(file) ? crypto.createHash("sha256").update(fs.readFileSync(file)).digest("hex").slice(0, 10) : "none";
  const rewrite = (name, from, to) => {
    const file = path.join(dir, name);
    const text = fs.readFileSync(file, "utf8");
    if (!text.includes(from)) throw new Error(`play/${name} no longer has ${from}`);
    fs.writeFileSync(file, text.replace(from, to));
  };
  rewrite("worker.js", "'./_framework/dotnet.js'", `'./_framework/dotnet.js?v=${hash(path.join(dir, "_framework", "dotnet.js"))}'`);
  rewrite("play.js", "'worker.js'", `'worker.js?v=${hash(path.join(dir, "worker.js"))}'`);
  rewrite("play.js", "'./editor.js'", `'./editor.js?v=${hash(path.join(dir, "editor.js"))}'`);
  rewrite("index.html", 'src="play.js"', `src="play.js?v=${hash(path.join(dir, "play.js"))}"`);
}

// CodeMirror 6 as ES modules from esm.sh, as samples/shop's page has it. The '*' leaves each
// package's own imports bare, for this map to resolve, so there is one copy of each package
// (two copies of @codemirror/state break CodeMirror).
const importMap = `<script type="importmap">
  {
    "imports": {
      "@codemirror/state": "https://esm.sh/*@codemirror/state@6.7.6",
      "@codemirror/view": "https://esm.sh/*@codemirror/view@6.44.3",
      "@codemirror/language": "https://esm.sh/*@codemirror/language@6.13.1",
      "@codemirror/commands": "https://esm.sh/*@codemirror/commands@6.11.2",
      "@codemirror/autocomplete": "https://esm.sh/*@codemirror/autocomplete@6.20.4",
      "@codemirror/lint": "https://esm.sh/*@codemirror/lint@6.9.8",
      "@codemirror/streamparser": "https://esm.sh/*@codemirror/streamparser@6.0.0",
      "@lezer/common": "https://esm.sh/*@lezer/common@1.5.7",
      "@lezer/highlight": "https://esm.sh/*@lezer/highlight@1.2.5",
      "@marijn/find-cluster-break": "https://esm.sh/@marijn/find-cluster-break@1.0.4",
      "style-mod": "https://esm.sh/style-mod@4.1.5",
      "w3c-keyname": "https://esm.sh/w3c-keyname@2.2.8",
      "crelt": "https://esm.sh/crelt@1.0.7"
    }
  }
  </script>`;

// --- Output ---------------------------------------------------------------------------------

function write(page, html) {
  const file = path.join(out, page);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, html);
}

function copyAssets() {
  fs.mkdirSync(path.join(out, "assets"), { recursive: true });
  for (const name of fs.readdirSync(path.join(here, "assets"))) fs.copyFileSync(path.join(here, "assets", name), path.join(out, "assets", name));
  for (const name of ["smolt-mark.svg", "smolt-mascot-no-tile.svg"]) fs.copyFileSync(path.join(root, "logo", name), path.join(out, "assets", name));
  // Pictures the docs show (docs/images), at the same place beside the pages, so a page's
  // relative src works on the site as it does on GitHub.
  const images = path.join(docs, "images");
  if (fs.existsSync(images)) fs.cpSync(images, path.join(out, "docs", "images"), { recursive: true });
  fs.writeFileSync(path.join(out, ".nojekyll"), "");
}

// GitHub Pages serves this for any address it doesn't have, at that address, so its links are
// from the root of the site.
function build404() {
  const body = `<main id="content" class="missing">
  <img src="assets/smolt-mascot-no-tile.svg" alt="" width="200" height="200">
  <h1>Nothing swims here</h1>
  <p>There's no page at this address. It may have moved when the documentation changed.</p>
  <p class="actions"><a class="button primary" href="docs/index.html">Browse the documentation</a> <a class="button" href="index.html">Go to the home page</a></p>
</main>`;
  write("404.html", document({ page: "404.html", title: "Page not found · Smolt", description: "There's no page at this address.", body, current: "", bodyClass: "missing-page" })
    .replace("<head>", '<head>\n  <base href="/">'));
}

fs.rmSync(out, { recursive: true, force: true });
copyAssets();
buildHome();
buildPlay();
buildDocs();
buildMarkdown();
build404();
console.log(`Built the site into ${path.relative(process.cwd(), out) || "."}`);

if (process.argv.includes("--serve")) {
  const types = {
    ".html": "text/html", ".css": "text/css", ".js": "text/javascript", ".mjs": "text/javascript", ".svg": "image/svg+xml",
    ".png": "image/png", ".json": "application/json", ".wasm": "application/wasm",
    ".md": "text/markdown; charset=utf-8", ".txt": "text/plain; charset=utf-8",
  };
  const port = 8321;
  http.createServer((request, response) => {
    const address = new URL(request.url, "http://x").pathname;
    let file = path.join(out, decodeURIComponent(address));
    if (fs.existsSync(file) && fs.statSync(file).isDirectory()) {
      // As GitHub Pages does, so the page's relative links work.
      if (!address.endsWith("/")) {
        response.writeHead(301, { Location: address + "/" }).end();
        return;
      }
      file = path.join(file, "index.html");
    }
    if (!file.startsWith(out) || !fs.existsSync(file)) {
      response.writeHead(404).end("Not found");
      return;
    }
    response.writeHead(200, { "Content-Type": types[path.extname(file)] ?? "application/octet-stream" }).end(fs.readFileSync(file));
  }).listen(port, "127.0.0.1", () => console.log(`Serving on http://127.0.0.1:${port}/`));
}
