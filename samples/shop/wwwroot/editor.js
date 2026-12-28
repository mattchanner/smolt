// The rules editor: CodeMirror 6 from a CDN (see the import map in index.html), with problems,
// completion, hover and signature help from the service's JSON endpoints, which answer from
// Smolt's own tooling set up as the shop's scripts run. The service counts lines and columns from
// 1, in UTF-16 units; CodeMirror counts positions from 0 in the same units.

import { EditorState, StateEffect, StateField } from '@codemirror/state';
import {
  EditorView, keymap, lineNumbers, highlightActiveLine, highlightActiveLineGutter, drawSelection,
  hoverTooltip, showTooltip,
} from '@codemirror/view';
import { defaultKeymap, history, historyKeymap, indentWithTab } from '@codemirror/commands';
import {
  StreamLanguage, HighlightStyle, syntaxHighlighting, bracketMatching, indentUnit, indentOnInput,
} from '@codemirror/language';
import { autocompletion, closeBrackets, closeBracketsKeymap, completionKeymap } from '@codemirror/autocomplete';
import { linter, lintGutter, setDiagnostics } from '@codemirror/lint';
import { tags } from '@lezer/highlight';

// ---- Colouring ----------------------------------------------------------------------------

const keywords = new Set([
  'let', 'const', 'fun', 'static', 'class', 'enum', 'if', 'else', 'for', 'while', 'match', 'break',
  'continue', 'return', 'throw', 'yield', 'try', 'catch', 'finally', 'import', 'as', 'and', 'or', 'in', 'is',
]);

// A small tokenizer, enough to colour a rules file: comments, strings with ${...} inside them,
// numbers, keywords, names of functions and types. The stack holds 'string' for each string being
// read and a count of open braces for each ${ being read; depth counts the brackets open, for
// indenting a new line.
const smolt = StreamLanguage.define({
  name: 'smolt',
  startState: () => ({ stack: [], declaring: false, depth: 0, comment: false }),
  copyState: state => ({
    stack: state.stack.map(s => (typeof s === 'object' ? { ...s } : s)),
    declaring: state.declaring,
    depth: state.depth,
    comment: state.comment,
  }),
  token(stream, state) {
    // Inside a /* ... */ comment, which may run over several lines.
    if (state.comment) {
      if (stream.skipTo('*/')) {
        stream.match('*/');
        state.comment = false;
      } else stream.skipToEnd();
      return 'comment';
    }
    const top = state.stack[state.stack.length - 1];
    if (top === 'string') {
      if (stream.match('${')) {
        state.stack.push({ braces: 0 });
        return 'interpolation';
      }
      if (stream.match('"')) {
        state.stack.pop();
        return 'string';
      }
      if (stream.match(/^\\(u[0-9a-fA-F]{4}|u\{[0-9a-fA-F]+\}|.)/)) return 'escape';
      if (!stream.match(/^(?:[^"\\$]|\$(?!\{))+/)) stream.next();
      return 'string';
    }

    if (stream.eatSpace()) return null;
    if (stream.match('//')) {
      stream.skipToEnd();
      return 'comment';
    }
    if (stream.match('/*')) {
      state.comment = true;
      return 'comment';
    }
    // r"...": no escapes and no interpolation.
    if (stream.match(/^r"[^"]*"?/)) return 'string';
    if (stream.match('"')) {
      state.stack.push('string');
      return 'string';
    }
    if (typeof top === 'object') {
      if (stream.eat('{')) {
        top.braces++;
        return 'punctuation';
      }
      if (stream.peek() === '}') {
        stream.next();
        if (top.braces-- === 0) {
          state.stack.pop();
          return 'interpolation';
        }
        return 'punctuation';
      }
    }
    if (stream.match(/^(0[xX][0-9a-fA-F]+(_[0-9a-fA-F]+)*|0[bB][01]+(_[01]+)*|\d+(_\d+)*(\.\d+(_\d+)*)?([eE][+-]?\d+(_\d+)*)?)/)) return 'number';

    const word = stream.match(/^[A-Za-z_][A-Za-z0-9_]*/);
    if (word) {
      const name = word[0];
      const declaring = state.declaring;
      state.declaring = name === 'fun' || name === 'class' || name === 'enum' ||
        (name === 'trait' && stream.match(/^\s+[A-Za-z_]\w*\s*\{/, false));
      if (keywords.has(name)) return 'keyword';
      // 'using' is a keyword only starting a using statement: using (let name = value).
      if (name === 'using' && stream.match(/^\s*\(\s*(let|const)\b/, false)) return 'keyword';
      // 'data' is a keyword only before 'class': data class Line(product, qty).
      if (name === 'data' && stream.match(/^\s+class\b/, false)) return 'keyword';
      // 'trait' is a keyword only before a name and '{': trait Comparable { ... }.
      if (name === 'trait' && state.declaring) return 'keyword';
      // 'with' is a keyword only before the traits a class takes: class Money with Comparable.
      if (name === 'with' && stream.match(/^\s+[A-Za-z_]/, false)) return 'keyword';
      if (name === 'true' || name === 'false' || name === 'nil') return 'atom';
      if (name === 'self' || name === 'base') return 'self';
      if (declaring) return 'definition';
      if (/^[A-Z]/.test(name)) return 'type';
      if (stream.match(/^\s*\(/, false)) return 'call';
      return 'name';
    }

    if (stream.match(/^(\|>|=>|\?\.|\?\?=|\?\?|\.\.\.|<<=|>>=|<<|>>|==|!=|<=|>=|\+\+|--|[-+*/%&|]=|[-+*/%!?:<>=&|~])/)) return 'operator';
    const bracket = stream.next();
    if ('([{'.includes(bracket)) state.depth++;
    else if (')]}'.includes(bracket)) state.depth = Math.max(0, state.depth - 1);
    return 'punctuation';
  },
  indent(state, textAfter, context) {
    return Math.max(0, state.depth - (/^[\])}]/.test(textAfter) ? 1 : 0)) * context.unit;
  },
  languageData: {
    commentTokens: { line: '//', block: { open: '/*', close: '*/' } },
    closeBrackets: { brackets: ['(', '[', '{', '"'] },
    indentOnInput: /^\s*[\])}]$/,
  },
  tokenTable: {
    comment: tags.lineComment,
    string: tags.string,
    escape: tags.escape,
    interpolation: tags.special(tags.brace),
    number: tags.number,
    keyword: tags.keyword,
    atom: tags.atom,
    self: tags.self,
    definition: tags.function(tags.definition(tags.variableName)),
    type: tags.typeName,
    call: tags.function(tags.variableName),
    name: tags.variableName,
    operator: tags.operator,
    punctuation: tags.punctuation,
  },
});

// The website's code colours: the mascot's navy tile, teal keywords, coral strings.
const colours = HighlightStyle.define([
  { tag: tags.lineComment, color: '#8FA5B8', fontStyle: 'italic' },
  { tag: tags.keyword, color: '#5FC6B4' },
  { tag: tags.operator, color: '#A9CFC7' },
  { tag: tags.string, color: '#FFA58F' },
  { tag: tags.escape, color: '#FFD0C2' },
  { tag: tags.special(tags.brace), color: '#5FC6B4' },
  { tag: [tags.number, tags.atom], color: '#F6C9A0' },
  { tag: [tags.function(tags.variableName), tags.function(tags.definition(tags.variableName))], color: '#BDEBE2' },
  { tag: tags.typeName, color: '#FFFFFF', fontWeight: 'bold' },
  { tag: tags.self, color: '#F49A84', fontStyle: 'italic' },
  { tag: [tags.variableName, tags.punctuation], color: '#E3ECF2' },
]);

const theme = EditorView.theme({
  '&': { backgroundColor: '#1A2633', color: '#E3ECF2', fontSize: '0.9rem', height: '100%' },
  '.cm-scroller': { fontFamily: '"JetBrains Mono", "Cascadia Mono", Consolas, monospace', lineHeight: '1.55' },
  '.cm-content': { caretColor: '#F47A60' },
  '.cm-cursor': { borderLeftColor: '#F47A60', borderLeftWidth: '2px' },
  '.cm-gutters': { backgroundColor: '#1A2633', color: '#5E7488', border: 'none' },
  '.cm-activeLine': { backgroundColor: '#24364A80' },
  '.cm-activeLineGutter': { backgroundColor: '#24364A', color: '#BDEBE2' },
  '&.cm-focused .cm-selectionBackground, .cm-selectionBackground, ::selection': { backgroundColor: '#1B6B62 !important' },
  '.cm-matchingBracket': { backgroundColor: '#1B6B62', color: '#FFFFFF' },
  '.cm-tooltip': { backgroundColor: '#24364A', color: '#E3ECF2', border: '1px solid #36506A', borderRadius: '6px' },
  '.cm-tooltip-autocomplete > ul > li[aria-selected]': { backgroundColor: '#1B6B62', color: '#FFFFFF' },
  '.cm-completionDetail': { color: '#8FA5B8', fontStyle: 'normal', marginLeft: '1em' },
  '.cm-tooltip.cm-completionInfo': { maxWidth: '28rem' },
  '.cm-diagnostic-error': { borderLeftColor: '#F47A60' },
  '.cm-diagnostic-warning': { borderLeftColor: '#F6C9A0' },
  '.cm-lintRange-error': { backgroundImage: 'none', textDecoration: 'underline wavy #F47A60', textUnderlineOffset: '3px' },
  '.cm-lintRange-warning': { backgroundImage: 'none', textDecoration: 'underline wavy #F6C9A0', textUnderlineOffset: '3px' },
  '.help-title': { fontFamily: '"JetBrains Mono", Consolas, monospace', color: '#BDEBE2' },
  '.help-doc': { marginTop: '0.25rem', color: '#C9D6E0', maxWidth: '32rem' },
  '.help-active': { color: '#F47A60', fontWeight: 'bold' },
}, { dark: true });

// ---- Talking to the service ---------------------------------------------------------------

/** Makes an editor for one shop's rules. `onChecked` hears each check's result, `onChanged` each edit. */
export function createEditor(parent, { onChecked, onChanged }) {
  let shop = null;
  let file = null;

  // An answer from the service, or null if there is none (or the service can't be reached).
  async function post(what, body) {
    try {
      const response = await fetch(`/shops/${shop}/rules/${what}`, {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ file, ...body }),
      });
      return response.ok ? await response.json() : null;
    } catch {
      return null;
    }
  }

  function where(state, pos) {
    const line = state.doc.lineAt(pos);
    return { line: line.number, column: pos - line.from + 1 };
  }

  function offset(state, line, column) {
    if (line < 1 || line > state.doc.lines) return 0;
    const text = state.doc.line(line);
    return Math.min(text.from + Math.max(column, 1) - 1, text.to);
  }

  /** A problem from the service as CodeMirror marks it: its range, at least one character. */
  function diagnostic(state, problem) {
    const from = problem.line > 0 ? offset(state, problem.line, problem.column) : 0;
    const end = state.doc.lineAt(from).to;
    const to = Math.min(from + Math.max(problem.length, 1), Math.max(end, from + 1), state.doc.length);
    return { from, to: Math.max(to, from), severity: problem.severity, message: problem.message, source: problem.file };
  }

  function mine(problem) {
    return problem.file === file;
  }

  // Problems as you type: the check endpoint, a moment after the typing stops. It runs the file's
  // tests too, so a test that breaks shows where it failed.
  const checks = linter(async view => {
    const source = view.state.doc.toString();
    const result = await post('check', { source });
    if (!result || view.state.doc.toString() !== source) return [];
    onChecked?.(result, false);
    return result.problems.filter(mine).map(p => diagnostic(view.state, p));
  }, { delay: 700 });

  const kinds = {
    Keyword: 'keyword', Variable: 'variable', Parameter: 'variable', Function: 'function', Class: 'class',
    Method: 'method', Field: 'property', Constant: 'constant', Builtin: 'function',
  };

  async function complete(context) {
    const word = context.matchBefore(/[A-Za-z0-9_]*/);
    const afterDot = context.state.sliceDoc(word.from - 1, word.from) === '.';
    if (!context.explicit && !afterDot && word.from === word.to) return null;

    const { line, column } = where(context.state, context.pos);
    const result = await post('complete', { source: context.state.doc.toString(), line, column });
    if (!result || result.items.length === 0) return null;
    return {
      from: offset(context.state, line, result.from),
      options: result.items.map(item => ({
        label: item.label,
        type: kinds[item.kind] ?? 'variable',
        detail: item.detail && item.detail !== item.label ? item.detail : undefined,
        info: item.documentation || undefined,
      })),
      validFor: /^[A-Za-z0-9_]*$/,
    };
  }

  const hover = hoverTooltip(async (view, pos) => {
    const { line, column } = where(view.state, pos);
    const info = await post('hover', { source: view.state.doc.toString(), line, column });
    if (!info) return null;
    return {
      pos,
      above: true,
      create: () => ({ dom: helpBox(info.title, info.documentation) }),
    };
  }, { hoverTime: 350 });

  // Signature help: a tooltip above the caret while it is in a call's arguments, with the
  // argument being typed picked out. Asked for again as the caret moves or the text changes.
  const showSignature = StateEffect.define();
  const signature = StateField.define({
    create: () => null,
    update(tooltip, transaction) {
      for (const effect of transaction.effects) if (effect.is(showSignature)) return effect.value;
      return tooltip && transaction.docChanged ? { ...tooltip, pos: transaction.changes.mapPos(tooltip.pos) } : tooltip;
    },
    provide: field => showTooltip.from(field),
  });

  let signatureTimer = null;
  let signatureAsked = 0;
  const signatureWatch = EditorView.updateListener.of(update => {
    if (!update.docChanged && !update.selectionSet) return;
    clearTimeout(signatureTimer);
    signatureTimer = setTimeout(async () => {
      const view = update.view;
      const asked = ++signatureAsked;
      const pos = view.state.selection.main.head;
      const { line, column } = where(view.state, pos);
      const help = await post('signature', { source: view.state.doc.toString(), line, column });
      if (asked !== signatureAsked) return;
      const value = help && help.signatures.length
        ? { pos, above: true, create: () => ({ dom: signatureBox(help) }) }
        : null;
      view.dispatch({ effects: showSignature.of(value) });
    }, 150);
  });

  const view = new EditorView({
    parent,
    state: EditorState.create({
      doc: '',
      extensions: [
        lineNumbers(),
        highlightActiveLineGutter(),
        highlightActiveLine(),
        drawSelection(),
        history(),
        bracketMatching(),
        closeBrackets(),
        indentUnit.of('    '),
        indentOnInput(),
        smolt,
        syntaxHighlighting(colours),
        theme,
        lintGutter(),
        checks,
        autocompletion({ override: [complete], activateOnTyping: true }),
        hover,
        signature,
        signatureWatch,
        keymap.of([...closeBracketsKeymap, ...completionKeymap, ...defaultKeymap, ...historyKeymap, indentWithTab]),
        EditorView.updateListener.of(update => {
          if (update.docChanged) onChanged?.();
        }),
      ],
    }),
  });

  return {
    view,

    /** Shows a rules file, replacing whatever was being edited. */
    open(shopId, fileName, source) {
      shop = shopId;
      file = fileName;
      view.dispatch({
        changes: { from: 0, to: view.state.doc.length, insert: source },
        effects: showSignature.of(null),
      });
    },

    get text() {
      return view.state.doc.toString();
    },

    /** Saves the file: the service checks it and makes it live only if it passes. */
    async save() {
      const response = await fetch(`/shops/${shop}/rules/${file}`, {
        method: 'PUT',
        headers: { 'content-type': 'text/plain; charset=utf-8' },
        body: view.state.doc.toString(),
      });
      const result = response.status === 200 || response.status === 422 ? await response.json() : null;
      if (result) {
        view.dispatch(setDiagnostics(view.state, result.problems.filter(mine).map(p => diagnostic(view.state, p))));
        onChecked?.(result, true);
      }
      return { status: response.status, result };
    },
  };
}

function helpBox(title, documentation) {
  const box = document.createElement('div');
  box.className = 'cm-help';
  const heading = document.createElement('div');
  heading.className = 'help-title';
  heading.textContent = title;
  box.append(heading);
  if (documentation) {
    const doc = document.createElement('div');
    doc.className = 'help-doc';
    doc.textContent = documentation;
    box.append(doc);
  }
  return box;
}

/** The active signature, with the parameter being typed in bold. */
function signatureBox(help) {
  const signature = help.signatures[help.activeSignature] ?? help.signatures[0];
  const box = helpBox('', signature.documentation);
  const title = box.firstChild;
  const parameter = signature.parameters[help.activeParameter];
  const open = signature.label.indexOf('(');
  const at = parameter ? signature.label.indexOf(parameter, open) : -1;
  if (at < 0) {
    title.textContent = signature.label;
  } else {
    const active = document.createElement('span');
    active.className = 'help-active';
    active.textContent = parameter;
    title.append(signature.label.slice(0, at), active, signature.label.slice(at + parameter.length));
  }
  if (help.signatures.length > 1) title.append(`  (${help.activeSignature + 1} of ${help.signatures.length})`);
  return box;
}
