// The playground's Smolt: .NET's WebAssembly runtime running Smolt.Playground, in a worker so a
// script that never ends blocks only this thread and the page can end it. The page starts it with
// new Worker("worker.js", { type: "module" }) and talks to it in messages:
//
//   worker -> page, once: { type: "ready" }, or { type: "failed", message } if .NET didn't start
//   page -> worker: { id, op, source, line, column }, op one of check, complete, hover,
//     signature, format, run (line and column count from 1, in UTF-16 units)
//   worker -> page: { type: "reply", id, result }, and while a run goes on,
//     { type: "output", id, text, error } for each line it prints
//
// The answers are Smolt.Playground's PlaygroundService's JSON, parsed.

import { dotnet } from './_framework/dotnet.js';

// Requests that come while .NET starts wait here, and are answered once it has.
const waiting = [];
let exports = null;
let running = null;

self.onmessage = event => {
  if (exports) answer(event.data);
  else waiting.push(event.data);
};

function answer({ id, op, source, line, column }) {
  let result;
  try {
    result = JSON.parse(call(id, op, source ?? '', line ?? 1, column ?? 1));
  } catch (error) {
    // .NET itself failed: a run says why, and the editor's help has nothing to show.
    result = op === 'run'
      ? { ok: false, problems: [problem(error)], stackTrace: [] }
      : null;
  } finally {
    running = null;
  }
  self.postMessage({ type: 'reply', id, result });
}

function call(id, op, source, line, column) {
  switch (op) {
    case 'check': return exports.Check(source);
    case 'complete': return exports.Complete(source, line, column);
    case 'hover': return exports.Hover(source, line, column);
    case 'signature': return exports.Signature(source, line, column);
    case 'format': return exports.Format(source);
    case 'run':
      running = id;
      return exports.Run(source);
    default: throw new Error(`There's no operation '${op}'.`);
  }
}

function problem(error) {
  const message = error?.message ?? String(error);
  return { line: 0, column: 0, length: 0, message: `The playground failed: ${message}`, severity: 'error' };
}

try {
  const { setModuleImports, getAssemblyExports, getConfig } = await dotnet.create();
  // What Smolt.Playground's Exports.Output calls for each line a run prints.
  setModuleImports('playground', {
    output: (text, error) => self.postMessage({ type: 'output', id: running, text, error }),
  });
  const assembly = await getAssemblyExports(getConfig().mainAssemblyName);
  exports = assembly.Smolt.Playground.Exports;
  self.postMessage({ type: 'ready' });
  for (const request of waiting.splice(0)) answer(request);
} catch (error) {
  self.postMessage({ type: 'failed', message: error?.message ?? String(error) });
}
