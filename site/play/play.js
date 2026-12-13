// The playground: the editor, the toolbar, output and problems. Smolt runs in a worker
// (worker.js) on .NET's WebAssembly runtime, so a script that never ends blocks only the worker:
// Stop, or the time limit, ends the worker and starts another.
//
// The worker says { type: "ready" } (or "failed", with a message) once .NET has started, then
// answers each { id, op, ... } with { type: "reply", id, result }; a run also sends
// { type: "output", id, text, error } for each line printed before its reply.

import { createEditor } from './editor.js';

const TIME_LIMIT_SECONDS = 10;

const $ = (id) => document.getElementById(id);
const runButton = $('run');
const stopButton = $('stop');
const formatButton = $('format');
const shareButton = $('share');
const exampleMenu = $('example');
const output = $('output');
const problemList = $('problems');
const problemCount = $('problem-count');

const examples = JSON.parse($('examples').textContent);

// ---- The worker ----------------------------------------------------------------------------

let worker = null;
let ready = false;
let running = false;
let runCount = 0;
let timer = null;
let failed = null;
let nextId = 1;
const pending = new Map();
let waiting = [];

// What the output says until the first run: how starting is going.
let greeting = null;

function greet(text) {
  if (runCount || (!greeting && output.childNodes.length)) return;
  output.replaceChildren();
  greeting = document.createElement('span');
  greeting.className = 'note';
  greeting.textContent = text;
  output.append(greeting);
}

function startWorker() {
  ready = false;
  setStatus('loading', 'Starting Smolt...');
  greet("Starting Smolt. The first time, this downloads .NET's WebAssembly runtime (a few megabytes); after that it comes from your browser's cache.");
  try {
    worker = new Worker('worker.js', { type: 'module' });
  } catch (error) {
    fail(`The playground couldn't start its worker (${error.message}).`);
    return;
  }
  worker.addEventListener('message', ({ data }) => {
    if (data.type === 'ready') {
      ready = true;
      for (const message of waiting) worker.postMessage(message);
      waiting = [];
      setStatus('ready', 'Ready');
      greet('Ready. Run the script with the Run button or Ctrl+Enter.');
      updateButtons();
      editor.check();
    } else if (data.type === 'failed') {
      fail(`Smolt couldn't start: ${data.message}`);
    } else if (data.type === 'output') {
      pending.get(data.id)?.onOutput?.(data.text, data.error);
    } else if (data.type === 'reply') {
      const request = pending.get(data.id);
      pending.delete(data.id);
      request?.resolve(data.result ?? null);
    }
  });
  worker.addEventListener('error', (event) => {
    event.preventDefault();
    if (!ready) {
      fail(event.message ? `Smolt couldn't start: ${event.message}` : "Smolt couldn't start: its worker didn't load.");
    } else {
      // Something the worker didn't catch: start again, and say so if a script was running.
      if (running) {
        finishRun();
        writeLine('Smolt stopped unexpectedly. It has been started again.', 'error');
      }
      restartWorker();
    }
  });
}

/** Ends the worker, whatever it is doing, and starts a fresh one. Unanswered requests get null. */
function restartWorker() {
  worker?.terminate();
  for (const request of pending.values()) request.resolve(null);
  pending.clear();
  waiting = [];
  startWorker();
  updateButtons();
}

function fail(message) {
  failed = message;
  ready = false;
  worker?.terminate();
  for (const request of pending.values()) request.resolve(null);
  pending.clear();
  waiting = [];
  setStatus('failed', "Smolt couldn't start");
  output.replaceChildren();
  writeLine(message, 'error');
  writeLine('Reloading the page usually fixes this. You can still read and edit the examples, and install Smolt to run them.', 'note');
  updateButtons();
}

/** Asks the worker; resolves to the result, or null when there is none or the worker is gone. */
function ask(op, request, onOutput) {
  return new Promise((resolve) => {
    if (failed) {
      resolve(null);
      return;
    }
    const id = nextId++;
    pending.set(id, { resolve, onOutput });
    const message = { id, op, ...request };
    if (ready) worker.postMessage(message);
    else waiting.push(message);
  });
}

// ---- The editor ----------------------------------------------------------------------------

const editor = createEditor($('editor'), {
  ask: (op, request) => ask(op, request),
  onChecked: showProblems,
  onRun: () => run(),
});

// ---- Running -------------------------------------------------------------------------------


async function run() {
  if (!ready || running) return;
  const mine = ++runCount;
  running = true;
  updateButtons();
  output.replaceChildren();
  selectTab('output');
  setStatus('running', 'Running...');
  const started = performance.now();
  timer = setTimeout(() => stop(`Stopped after ${TIME_LIMIT_SECONDS} seconds. A script here can run for ${TIME_LIMIT_SECONDS} seconds at most.`), TIME_LIMIT_SECONDS * 1000);

  const source = editor.text;
  // The error writer's lines repeat the problems the reply brings, which are shown below as
  // links to their lines, so only what the script prints is written as it comes.
  const result = await ask('run', { source }, (text, error) => {
    if (!error) writeLine(text, null);
  });
  if (mine !== runCount || !running) return;
  finishRun();
  flush();
  if (!result) return;

  const seconds = ((performance.now() - started) / 1000).toFixed(2);
  if (result.ok) {
    writeLine(output.childNodes.length ? `Finished in ${seconds} s.` : `Finished in ${seconds} s, with no output.`, 'note');
    return;
  }
  for (const problem of result.problems) writeProblem(problem);
  writeStackTrace(result.stackTrace ?? []);
  editor.mark(result.problems.filter((p) => p.line > 0), source);
  // .NET itself failed: the worker can't be used again, so start another, as after Stop.
  if (result.problems.some((p) => p.message.startsWith('The playground failed:'))) restartWorker();
}

function finishRun() {
  running = false;
  clearTimeout(timer);
  setStatus(ready ? 'ready' : 'loading', ready ? 'Ready' : 'Starting Smolt...');
  updateButtons();
}

function stop(message = 'Stopped.') {
  if (!running) return;
  runCount++;
  finishRun();
  flush();
  writeLine(message, 'error');
  restartWorker();
}

// ---- Output --------------------------------------------------------------------------------

// Lines are gathered and added once a frame, so a script printing fast doesn't stall the page.
let queued = [];
let frame = 0;

function writeLine(text, kind) {
  queued.push({ text, kind });
  frame ||= requestAnimationFrame(flush);
}

function flush() {
  cancelAnimationFrame(frame);
  frame = 0;
  if (!queued.length) return;
  const atBottom = output.scrollHeight - output.scrollTop - output.clientHeight < 40;
  const fragment = document.createDocumentFragment();
  let span = null;
  let kind;
  for (const line of queued) {
    if (!span || line.kind !== kind) {
      kind = line.kind;
      span = document.createElement('span');
      if (kind) span.className = kind;
      fragment.append(span);
    }
    span.append(line.text + '\n');
  }
  queued = [];
  output.append(fragment);
  if (atBottom) output.scrollTop = output.scrollHeight;
}

/** A link in the output that puts the caret at a place in the script. */
function placeLink(text, line, column) {
  const link = document.createElement('button');
  link.type = 'button';
  link.className = 'place';
  link.textContent = text;
  link.addEventListener('click', () => editor.goTo(line, column));
  return link;
}

function writeProblem(problem) {
  flush();
  const span = document.createElement('span');
  span.className = problem.severity === 'warning' ? 'warning' : 'error';
  if (problem.line > 0) span.append(placeLink(`Line ${problem.line}`, problem.line, problem.column), ': ');
  span.append(problem.message + '\n');
  output.append(span);
}

// As the command line prints it: a frame a line, a run of equal frames once, nothing for one.
function writeStackTrace(frames) {
  if (frames.length < 2) return;
  flush();
  const span = document.createElement('span');
  span.className = 'trace';
  for (let i = 0; i < frames.length; i++) {
    const frame = frames[i];
    let same = 0;
    while (i + 1 < frames.length && frames[i + 1].function === frame.function && frames[i + 1].line === frame.line) {
      i++;
      same++;
    }
    span.append('  in ', placeLink(`${frame.function} (line ${frame.line})`, frame.line, frame.column), '\n');
    if (same) span.append(`  ... ${same} more ${same === 1 ? 'time' : 'times'}\n`);
  }
  output.append(span);
}

// ---- Problems ------------------------------------------------------------------------------

function showProblems(problems) {
  problemList.replaceChildren(...problems.map((problem) => {
    const item = document.createElement('li');
    item.className = problem.severity === 'warning' ? 'warning' : 'error';
    const where = problem.line > 0 ? `Line ${problem.line}` : 'Script';
    const button = document.createElement('button');
    button.type = 'button';
    button.innerHTML = `<span class="mark" aria-hidden="true"></span><span class="where"></span><span class="message"></span>`;
    button.querySelector('.where').textContent = where;
    button.querySelector('.message').textContent = problem.message;
    button.setAttribute('aria-label', `${problem.severity === 'warning' ? 'Warning' : 'Error'}, ${where}: ${problem.message}`);
    if (problem.line > 0) button.addEventListener('click', () => editor.goTo(problem.line, problem.column));
    else button.disabled = true;
    item.append(button);
    return item;
  }));
  if (!problems.length) {
    const item = document.createElement('li');
    item.className = 'none';
    item.textContent = 'No problems.';
    problemList.append(item);
  }
  problemCount.hidden = problems.length === 0;
  problemCount.textContent = problems.length;
  problemCount.classList.toggle('only-warnings', problems.length > 0 && problems.every((p) => p.severity === 'warning'));
}

// ---- Tabs ----------------------------------------------------------------------------------

const tabs = [$('tab-output'), $('tab-problems')];

function selectTab(name) {
  for (const tab of tabs) {
    const selected = tab.id === `tab-${name}`;
    tab.setAttribute('aria-selected', String(selected));
    tab.tabIndex = selected ? 0 : -1;
    $(tab.getAttribute('aria-controls')).hidden = !selected;
  }
}

tabs.forEach((tab, i) => {
  tab.addEventListener('click', () => selectTab(tab.id.slice(4)));
  tab.addEventListener('keydown', (event) => {
    if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
    event.preventDefault();
    const next = tabs[(i + 1) % tabs.length];
    selectTab(next.id.slice(4));
    next.focus();
  });
});

// ---- The toolbar ---------------------------------------------------------------------------

function setStatus(state, text) {
  $('status').dataset.state = state;
  $('status-text').textContent = text;
}

function updateButtons() {
  runButton.disabled = !ready || running;
  stopButton.disabled = !running;
  formatButton.disabled = !ready || running;
}

runButton.addEventListener('click', () => run());
stopButton.addEventListener('click', () => stop());

formatButton.addEventListener('click', async () => {
  const source = editor.text;
  const result = await ask('format', { source });
  if (result && result.source !== source && editor.text === source) editor.setText(result.source);
});

// Ctrl+Enter runs from anywhere on the page; the editor handles it itself when it has focus.
addEventListener('keydown', (event) => {
  if (event.key === 'Enter' && (event.ctrlKey || event.metaKey) && !event.defaultPrevented) {
    event.preventDefault();
    run();
  }
});

// ---- Examples and sharing ------------------------------------------------------------------

const shared = document.createElement('option');
shared.textContent = 'Shared script';
shared.value = '';
shared.hidden = true;
exampleMenu.append(shared, ...examples.map((example, i) => new Option(example.title, String(i))));

exampleMenu.addEventListener('change', () => {
  const example = examples[Number(exampleMenu.value)];
  if (!example) return;
  editor.setText(example.source);
  output.replaceChildren();
  // A link to the page now opens the examples, not the script that was shared.
  if (location.hash) history.replaceState(null, '', location.pathname + location.search);
});

// The script travels in the address's fragment, deflated and in base64url, so no server keeps it.
async function encode(text) {
  const stream = new Blob([text]).stream().pipeThrough(new CompressionStream('deflate'));
  const bytes = new Uint8Array(await new Response(stream).arrayBuffer());
  let binary = '';
  for (const byte of bytes) binary += String.fromCharCode(byte);
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

async function decode(code) {
  const binary = atob(code.replace(/-/g, '+').replace(/_/g, '/'));
  const bytes = Uint8Array.from(binary, (c) => c.charCodeAt(0));
  const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream('deflate'));
  return await new Response(stream).text();
}

let statusTimer = null;
function flash(text) {
  const before = { state: $('status').dataset.state, text: $('status-text').textContent };
  clearTimeout(statusTimer);
  setStatus('note', text);
  statusTimer = setTimeout(() => {
    if ($('status').dataset.state === 'note') setStatus(before.state, before.text);
  }, 2500);
}

shareButton.addEventListener('click', async () => {
  const url = `${location.origin}${location.pathname}#code=${await encode(editor.text)}`;
  history.replaceState(null, '', url);
  try {
    await navigator.clipboard.writeText(url);
    flash('Link copied');
  } catch {
    flash('Link in the address bar');
  }
});

async function scriptFromAddress() {
  const code = /^#code=([A-Za-z0-9_-]+)/.exec(location.hash)?.[1];
  if (!code) return null;
  try {
    return await decode(code);
  } catch {
    return null;
  }
}

async function load() {
  const script = await scriptFromAddress();
  if (script !== null) {
    editor.setText(script);
    exampleMenu.value = '';
  } else {
    editor.setText(examples[0]?.source ?? '');
    exampleMenu.value = '0';
  }
}

addEventListener('hashchange', async () => {
  const script = await scriptFromAddress();
  if (script !== null && script !== editor.text) {
    editor.setText(script);
    exampleMenu.value = '';
  }
});

// ---- Starting ------------------------------------------------------------------------------

await load();
if (typeof WebAssembly !== 'object' || typeof WebAssembly.instantiate !== 'function') {
  fail("This browser can't run WebAssembly, which the playground needs to run Smolt. A current Edge, Chrome, Firefox or Safari can.");
} else {
  startWorker();
}
