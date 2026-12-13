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
  class Location {
    constructor(uri, range) {
      Object.assign(this, { uri, range });
    }
  }
  // Counted from 0 under the names the protocol counts from 1.
  const CompletionItemKind = {
    Text: 0, Method: 1, Function: 2, Constructor: 3, Field: 4, Variable: 5, Class: 6, Interface: 7, Module: 8, Property: 9, Unit: 10,
    Value: 11, Enum: 12, Keyword: 13, Snippet: 14, Color: 15, File: 16, Reference: 17, Folder: 18, EnumMember: 19, Constant: 20, Struct: 21,
    Event: 22, Operator: 23, TypeParameter: 24,
  };
  class CompletionItem {
    constructor(label, kind) {
      Object.assign(this, { label, kind, detail: undefined, documentation: undefined, sortText: undefined, range: undefined, insertText: undefined });
    }
  }
  // Text the editor inserts as a snippet: "$1" is where it puts the cursor, "$0" where it goes from there.
  class SnippetString {
    constructor(value) {
      this.value = value;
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
    asked: [], // what the extension asked of the editor itself, in order
    hoverProvider: null,
    definitionProvider: null,
    completionProvider: null, // { selector, provider, triggerCharacters }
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
    Location,
    CompletionItem,
    CompletionItemKind,
    SnippetString,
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
      registerDefinitionProvider: (selector, provider) => {
        state.definitionProvider = { selector, provider };
        return { dispose() {} };
      },
      registerCompletionItemProvider: (selector, provider, ...triggerCharacters) => {
        state.completionProvider = { selector, provider, triggerCharacters };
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
      executeCommand: (name, ...args) => {
        state.asked.push({ name, args });
        return Promise.resolve(undefined);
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
