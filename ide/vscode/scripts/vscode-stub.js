'use strict';

// A stand-in for the editor's API: the `vscode` module an extension gets, as much of it as the Arazor
// extension uses. It records what the extension does and lets a check act as the editor would. For checking
// the extension outside the editor (scripts/check-extension.mjs); nothing of it goes into the extension.

function createEditor() {
  const listeners = new Map();
  const on = (name) => (handler) => {
    if (!listeners.has(name)) listeners.set(name, []);
    listeners.get(name).push(handler);
    return { dispose() {} };
  };
  const fire = (name, ...args) => {
    for (const handler of listeners.get(name) ?? []) handler(...args);
  };

  // As the editor hands them out, to JSON included: a Position becomes an object, a Range becomes four numbers.
  // That is what bit once: a Range put into a message as it was reached the server as an array, where the
  // protocol wants an object, and the server dropped the message without a word.
  class Position {
    constructor(line, character) {
      this.line = line;
      this.character = character;
    }
    toJSON() {
      return { line: this.line, character: this.character };
    }
  }
  class Range {
    constructor(startLine, startCharacter, endLine, endCharacter) {
      this.start = new Position(startLine, startCharacter);
      this.end = new Position(endLine, endCharacter);
    }
    toJSON() {
      return [this.start.line, this.start.character, this.end.line, this.end.character];
    }
  }
  class Diagnostic {
    constructor(range, message, severity) {
      Object.assign(this, { range, message, severity, source: undefined, code: undefined });
    }
  }
  const DiagnosticSeverity = { Error: 0, Warning: 1, Information: 2, Hint: 3 };
  class Hover {
    constructor(contents, range) {
      Object.assign(this, { contents, range });
    }
  }
  class MarkdownString {
    constructor(value) {
      this.value = value;
    }
  }
  class RelativePattern {
    constructor(base, pattern) {
      Object.assign(this, { base, pattern });
    }
  }
  // A file's URI as the editor has it: the same string whether it was made from the path or parsed back
  // from what the server sent, because what is shown for a document is kept under that string.
  const uriOf = (path) => ({ scheme: 'file', fsPath: path, toString: () => `file://${encodeURI(path)}` });
  const uriFrom = (value) => ({ scheme: 'file', fsPath: decodeURIComponent(value.replace(/^file:\/\/[^/]*/, '')), toString: () => value });

  const state = {
    configuration: { 'arazor.diagnostics': true, 'arazor.dotnetPath': '', 'arazor.log': false },
    documents: [],
    folders: [{ uri: uriOf('/workspace'), name: 'workspace' }],
    diagnostics: new Map(), // uri → what was last published for it
    shown: [], // messages shown, oldest first
    output: '', // the output channel
    watchers: [], // file watchers made, in order
    commands: new Map(),
    hoverProvider: null,
    status: { text: '', shown: false },
  };
  // A message with buttons is a question: it is answered by `choose` on what was shown.
  const message = (type) => (text, ...buttons) => {
    let answer = () => {};
    const shown = { type, text, buttons, choose: (button) => answer(buttons.includes(button) ? button : undefined) };
    state.shown.push(shown);
    return buttons.length > 0 ? new Promise((resolve) => (answer = resolve)) : Promise.resolve(undefined);
  };

  const api = {
    Range,
    Position,
    Diagnostic,
    DiagnosticSeverity,
    Hover,
    MarkdownString,
    RelativePattern,
    Uri: { file: uriOf, parse: uriFrom },
    StatusBarAlignment: { Left: 1, Right: 2 },
    languages: {
      createDiagnosticCollection: () => ({
        set: (uri, diagnostics) => state.diagnostics.set(uri.toString(), diagnostics),
        delete: (uri) => state.diagnostics.delete(uri.toString()),
        clear: () => state.diagnostics.clear(),
        dispose() {},
      }),
      registerHoverProvider: (selector, provider) => {
        state.hoverProvider = { selector, provider };
        return { dispose() {} };
      },
    },
    window: {
      createStatusBarItem: () => ({
        get text() {
          return state.status.text;
        },
        set text(value) {
          state.status.text = value;
        },
        show() {
          state.status.shown = true;
        },
        hide() {
          state.status.shown = false;
        },
        dispose() {},
      }),
      createOutputChannel: () => ({
        append: (text) => (state.output += text),
        appendLine: (line) => (state.output += `${line}\n`),
        show() {},
        clear: () => (state.output = ''),
        dispose() {},
      }),
      showErrorMessage: message('error'),
      showWarningMessage: message('warning'),
      showInformationMessage: message('info'),
    },
    workspace: {
      textDocuments: state.documents,
      workspaceFolders: state.folders,
      getConfiguration: (section) => ({ get: (name) => state.configuration[`${section}.${name}`] }),
      onDidOpenTextDocument: on('open'),
      onDidChangeTextDocument: on('change'),
      onDidCloseTextDocument: on('close'),
      onDidSaveTextDocument: on('save'),
      onDidChangeConfiguration: on('configuration'),
      onDidChangeWorkspaceFolders: on('folders'),
      createFileSystemWatcher: (pattern) => {
        const watcher = { pattern, disposed: false, created: null, changed: null, deleted: null };
        watcher.onDidCreate = (handler) => (watcher.created = handler);
        watcher.onDidChange = (handler) => (watcher.changed = handler);
        watcher.onDidDelete = (handler) => (watcher.deleted = handler);
        watcher.dispose = () => (watcher.disposed = true);
        state.watchers.push(watcher);
        return watcher;
      },
    },
    commands: {
      registerCommand: (name, handler) => {
        state.commands.set(name, handler);
        return { dispose() {} };
      },
    },
  };
  return { api, state, fire };
}

// A document as the editor hands them to an extension.
function document(path, text, languageId = 'arazor', version = 1) {
  return {
    uri: { scheme: 'file', fsPath: path, toString: () => `file://${encodeURI(path)}` },
    languageId,
    version,
    getText: () => text,
    validateRange: (range) => range,
  };
}

module.exports = { createEditor, document };
