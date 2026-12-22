'use strict';

// A stand-in for the editor's API: the `vscode` module an extension gets, as much of it as the Arazor
// extension uses. It records what the extension does and lets a check act as the editor would. For checking
// the extension outside the editor (scripts/check-extension.mjs); nothing of it goes into the extension.

const fs = require('node:fs');
const path = require('node:path');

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
  // An event the editor waits on: what the handlers hand in with `waitUntil` is waited for by `settled`. The token that
  // comes with such an event is one the editor gives up on when the user does; nothing here does.
  let waiting = [];
  const neverGivenUp = { isCancellationRequested: false, onCancellationRequested: () => ({ dispose() {} }) };
  const fireWaiting = (name, arg) => {
    waiting = [];
    for (const handler of listeners.get(name) ?? []) handler({ ...arg, waitUntil: (thenable) => waiting.push(thenable), token: neverGivenUp });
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
  class DocumentHighlight {
    constructor(range, kind) {
      Object.assign(this, { range, kind });
    }
  }
  // Counted from 0: text, read, written.
  const DocumentHighlightKind = { Text: 0, Read: 1, Write: 2 };
  class TextEdit {
    constructor(range, newText) {
      Object.assign(this, { range, newText });
    }
    // The editor's own ways of making one.
    static replace(range, newText) {
      return new TextEdit(range, newText);
    }
    static insert(position, newText) {
      return new TextEdit(new Range(position.line, position.character, position.line, position.character), newText);
    }
    static delete(range) {
      return new TextEdit(range, '');
    }
  }
  // What a code action is for, by its name: a quick fix is one the editor shows under the diagnostic it takes
  // away. Made from a name, as a server says it, or taken from the editor's.
  class CodeActionKind {
    constructor(value) {
      this.value = value;
    }
    static QuickFix = new CodeActionKind('quickfix');
    static Refactor = new CodeActionKind('refactor.refactor');
    static RefactorExtract = new CodeActionKind('refactor.extract');
    static RefactorInline = new CodeActionKind('refactor.inline');
    static RefactorRewrite = new CodeActionKind('refactor.rewrite');
    static Source = new CodeActionKind('source');
    static SourceOrganizeImports = new CodeActionKind('source.organizeImports');
    static SourceFixAll = new CodeActionKind('source.fixAll');
  }
  // What a provider offers in the bulb: what it is called, what it is for, the diagnostics it takes away, and
  // what choosing it changes. What is left undefined is not used.
  class CodeAction {
    constructor(title, kind) {
      Object.assign(this, { title, kind, diagnostics: undefined, edit: undefined, command: undefined, isPreferred: undefined, disabled: undefined });
    }
  }
  // Whether what is given is an address and not a document: the editor's edit takes the address of a document, and a
  // document given in its place is kept under no address at all — nothing of the edit comes to any file, and nothing
  // is said.
  const isAddress = (given) => typeof given?.scheme === 'string' && typeof given?.path === 'string' && typeof given?.fsPath === 'string' && typeof given?.toString === 'function' && typeof given?.getText !== 'function';
  // What an extension would have the editor change: the text edits of documents, and files renamed. It is not made
  // here — the files on disk are the user's — only kept, for a check to look at.
  class WorkspaceEdit {
    constructor() {
      this.kept = []; // [address, edits] for a document, { rename: [from, to] } for a file
    }
    set(address, edits) {
      if (!isAddress(address)) throw new TypeError(`WorkspaceEdit.set takes the address of a document (a Uri), not ${address === null ? 'null' : typeof address?.getText === 'function' ? 'a document' : typeof address}`);
      if (!Array.isArray(edits) || edits.some((edit) => !(edit instanceof TextEdit))) throw new TypeError('WorkspaceEdit.set takes text edits of the editor\'s (TextEdit)');
      this.kept.push([address, edits]);
    }
    renameFile(from, to) {
      if (!isAddress(from) || !isAddress(to)) throw new TypeError('WorkspaceEdit.renameFile takes addresses (Uri)');
      this.kept.push({ rename: [from, to] });
    }
    // The documents it edits, with their edits. The files it renames the editor's edit tells of nowhere: they are
    // kept apart in `renames` for a check to look at.
    entries() {
      return this.kept.filter((one) => Array.isArray(one));
    }
    get renames() {
      return this.kept.filter((one) => !Array.isArray(one)).map((one) => one.rename);
    }
    get size() {
      return this.kept.length;
    }
  }
  const FileType = { Unknown: 0, File: 1, Directory: 2, SymbolicLink: 64 };
  // An error of the file system's with its code: an extension refuses by one, the editor shows one.
  class FileSystemError extends Error {
    constructor(message, code) {
      super(message);
      this.name = 'FileSystemError';
      this.code = code;
    }
    static NoPermissions(message) {
      return new FileSystemError(message ?? 'No permissions', 'NoPermissions');
    }
  }
  class Disposable {
    constructor(call) {
      this.call = call;
    }
    dispose() {
      this.call?.();
    }
  }
  class EventEmitter {
    constructor() {
      this.listeners = new Set();
      this.event = (listener) => (this.listeners.add(listener), new Disposable(() => this.listeners.delete(listener)));
    }
    fire(argument) {
      for (const listener of this.listeners) listener(argument);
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
      Object.assign(this, { label, kind, detail: undefined, documentation: undefined, sortText: undefined, range: undefined, insertText: undefined, additionalTextEdits: undefined });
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
  // What the editor shows under the line while the cursor is in the arguments of a call: the ways of calling it,
  // and which parameter the cursor is in.
  class ParameterInformation {
    constructor(label, documentation) {
      Object.assign(this, { label, documentation });
    }
  }
  class SignatureInformation {
    constructor(label, documentation) {
      Object.assign(this, { label, documentation, parameters: [] });
    }
  }
  class SignatureHelp {
    constructor() {
      Object.assign(this, { signatures: [], activeSignature: 0, activeParameter: 0 });
    }
  }
  // One thing in the outline of a document: where it is, where its name is, and what is in it.
  class DocumentSymbol {
    constructor(name, detail, kind, range, selectionRange) {
      Object.assign(this, { name, detail, kind, range, selectionRange, children: [] });
    }
  }
  // What a symbol is, counted from 0 as the editor counts them (the protocol counts the same names from 1).
  const SymbolKind = {
    File: 0, Module: 1, Namespace: 2, Package: 3, Class: 4, Method: 5, Property: 6, Field: 7, Constructor: 8, Enum: 9, Interface: 10, Function: 11,
    Variable: 12, Constant: 13, String: 14, Number: 15, Boolean: 16, Array: 17, Object: 18, Key: 19, Null: 20, EnumMember: 21, Struct: 22, Event: 23,
    Operator: 24, TypeParameter: 25,
  };
  // A terminal the extension made. What it would run is what it was made with; nothing is run here. The editor
  // closes it: `closeTerminal` says so, as the editor does when the user does or when what runs in it ends.
  class Terminal {
    constructor(options) {
      Object.assign(this, { name: options.name, shellPath: options.shellPath, shellArgs: options.shellArgs, sent: [], shown: 0, disposed: false });
    }
    sendText(text) {
      this.sent.push(text);
    }
    show() {
      this.shown++;
    }
    hide() {}
    dispose() {
      this.disposed = true;
    }
  }
  // Whether a path in a folder that is open is what a pattern asks for and not what one leaves out. In a pattern
  // "**/" is any folders or none, "*" anything but a slash, "?" one character, "{a,b}" a or b; the rest is itself.
  const pattern = (glob) => {
    let expression = '^';
    for (const token of glob.match(/\*\*\/|\*\*|\*|\?|\{[^}]*\}|[^*?{]+/g) ?? []) {
      if (token === '**/') expression += '(?:.*/)?';
      else if (token === '**') expression += '.*';
      else if (token === '*') expression += '[^/]*';
      else if (token === '?') expression += '[^/]';
      else if (token.startsWith('{')) expression += `(?:${token.slice(1, -1).split(',').map((one) => one.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('|')})`;
      else expression += token.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    }
    return new RegExp(`${expression}$`);
  };
  // The files under a folder, as the editor looks for them: every one, by its path.
  const filesUnder = (folder) => {
    let found = [];
    try {
      for (const entry of fs.readdirSync(folder, { withFileTypes: true })) {
        if (entry.isSymbolicLink()) continue;
        const at = path.join(folder, entry.name);
        if (entry.isDirectory()) found = found.concat(filesUnder(at));
        else if (entry.isFile()) found.push(at);
      }
    } catch {
      // Not there, or not to be looked in: nothing is found in it.
    }
    return found;
  };
  // A file's URI as the editor has it: the same string whether it was made from the path or parsed back
  // from what the server sent, because what is shown for a document is kept under that string. A URI of another
  // scheme — a document the extension provides — keeps its scheme, and says where it is as a path too.
  const uriOf = (path) => ({ scheme: 'file', path, fsPath: path, toString: () => `file://${encodeURI(path)}` });
  const uriFrom = (value) => {
    const parts = /^([a-z][a-z0-9+.-]*):(?:\/\/[^/?#]*)?([^?#]*)(\?[^#]*)?(?:#.*)?$/i.exec(value) ?? [];
    const path = decodeURIComponent(parts[2] ?? '');
    return { scheme: parts[1] ?? 'file', path, fsPath: path.replace(/^\/([a-z]:)/i, '$1'), toString: () => value };
  };

  // As the editor does: a provider is asked through the names the editor has for what its kind gives, the first of
  // them always. A method of another name ("provideRenameRange" for a rename) is never asked for, and never says
  // anything: that is refused here, where it is seen.
  const ASKED = {
    hover: ['provideHover'],
    definition: ['provideDefinition'],
    reference: ['provideReferences'],
    'document highlight': ['provideDocumentHighlights'],
    rename: ['provideRenameEdits', 'prepareRename'],
    'code action': ['provideCodeActions'],
    'document formatting': ['provideDocumentFormattingEdits'],
    'document range formatting': ['provideDocumentRangeFormattingEdits'],
    completion: ['provideCompletionItems', 'resolveCompletionItem'],
    'signature help': ['provideSignatureHelp'],
    'document symbol': ['provideDocumentSymbols'],
  };
  function taken(kind, selector, provider) {
    const names = ASKED[kind];
    if (typeof provider?.[names[0]] !== 'function') throw new TypeError(`A ${kind} provider gives ${names[0]}.`);
    const neverAsked = Object.keys(provider).filter((name) => /^(provide|resolve|prepare)/.test(name) && typeof provider[name] === 'function' && !names.includes(name));
    if (neverAsked.length > 0) throw new TypeError(`The editor asks a ${kind} provider through ${names.join(', ')}, and never through ${neverAsked.join(', ')}: what those would say is never said.`);
    return { selector, provider };
  }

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
    referenceProvider: null,
    highlightProvider: null,
    renameProvider: null,
    codeActionProvider: null, // { selector, provider, metadata }
    formattingProvider: null,
    rangeFormattingProvider: null,
    completionProvider: null, // { selector, provider, triggerCharacters }
    signatureHelpProvider: null, // { selector, provider, triggerCharacters }
    symbolProvider: null,
    fileSystemProviders: new Map(), // scheme → { provider, options }
    languagesSet: [], // the documents whose language the extension set, as { document, languageId }
    saved: [], // the addresses of the documents saved, in order
    status: { text: '', shown: false },
    terminals: [], // the terminals the extension made, in order
    picks: [], // the lists the extension offered, in order; each is answered by `choose` on what was offered
    activeEditor: undefined, // { document }, the editor that has the focus, if one does
  };
  // What saving a document comes to, in the editor made: it belongs to that editor's documents, and is told of there.
  saving = async (document) => {
    document.isDirty = false;
    state.saved.push(document.uri.toString());
    fire('save', document);
    return true;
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
    DocumentHighlight,
    DocumentHighlightKind,
    TextEdit,
    CodeActionKind,
    CodeAction,
    WorkspaceEdit,
    FileType,
    FileSystemError,
    Disposable,
    EventEmitter,
    CompletionItem,
    CompletionItemKind,
    SnippetString,
    MarkdownString,
    RelativePattern,
    ParameterInformation,
    SignatureInformation,
    SignatureHelp,
    DocumentSymbol,
    SymbolKind,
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
        state.hoverProvider = taken('hover', selector, provider);
        return { dispose() {} };
      },
      registerDefinitionProvider: (selector, provider) => {
        state.definitionProvider = taken('definition', selector, provider);
        return { dispose() {} };
      },
      registerCompletionItemProvider: (selector, provider, ...triggerCharacters) => {
        state.completionProvider = { ...taken('completion', selector, provider), triggerCharacters };
        return { dispose() {} };
      },
      registerReferenceProvider: (selector, provider) => {
        state.referenceProvider = taken('reference', selector, provider);
        return { dispose() {} };
      },
      registerDocumentHighlightProvider: (selector, provider) => {
        state.highlightProvider = taken('document highlight', selector, provider);
        return { dispose() {} };
      },
      registerRenameProvider: (selector, provider) => {
        const taken_ = taken('rename', selector, provider);
        // Whether the editor asks the provider what is to be renamed: it does through "prepareRename", and without
        // that its box holds the word under the cursor instead, whatever the file says of the name.
        state.renameProvider = { ...taken_, supportsResolving: typeof provider.prepareRename === 'function' };
        return { dispose() {} };
      },
      // As the editor asks: for the range the cursor or the selection is in, with the diagnostics shown in it.
      registerCodeActionsProvider: (selector, provider, metadata) => {
        state.codeActionProvider = { ...taken('code action', selector, provider), metadata };
        return { dispose() {} };
      },
      registerDocumentFormattingEditProvider: (selector, provider) => {
        state.formattingProvider = taken('document formatting', selector, provider);
        return { dispose() {} };
      },
      registerDocumentRangeFormattingEditProvider: (selector, provider) => {
        state.rangeFormattingProvider = taken('document range formatting', selector, provider);
        return { dispose() {} };
      },
      registerSignatureHelpProvider: (selector, provider, ...triggerCharacters) => {
        state.signatureHelpProvider = { ...taken('signature help', selector, provider), triggerCharacters };
        return { dispose() {} };
      },
      registerDocumentSymbolProvider: (selector, provider) => {
        state.symbolProvider = taken('document symbol', selector, provider);
        return { dispose() {} };
      },
      setTextDocumentLanguage: async (document, languageId) => {
        state.languagesSet.push({ document, languageId });
        document.languageId = languageId;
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
      // A list offered is a question too: answered by `choose` on what was offered, with nothing when it is dismissed.
      showQuickPick: (items, options) => {
        let answer = () => {};
        const offered = [...items];
        const pick = { items: offered, options, choose: (item) => answer(offered.includes(item) ? item : undefined) };
        state.picks.push(pick);
        return new Promise((resolve) => (answer = resolve));
      },
      get activeTextEditor() {
        return state.activeEditor;
      },
      get terminals() {
        return state.terminals.filter((one) => !one.disposed);
      },
      createTerminal: (options) => {
        const terminal = new Terminal(typeof options === 'string' ? { name: options } : options);
        state.terminals.push(terminal);
        return terminal;
      },
      onDidCloseTerminal: on('closeTerminal'),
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
      onWillRenameFiles: on('willRename'),
      onDidRenameFiles: on('didRename'),
      // Looked for on disk, in the folders that are open, by patterns as the editor takes them (a RelativePattern is
      // not made here: none is handed in).
      findFiles: async (include, exclude, maxResults) => {
        const wanted = [include].flat().map(pattern);
        const leftOut = (typeof exclude === 'string' ? [exclude] : Object.keys(exclude ?? {}).filter((one) => exclude[one])).map(pattern);
        const found = [];
        for (const folder of state.folders) {
          for (const file of filesUnder(folder.uri.fsPath)) {
            const relative = path.relative(folder.uri.fsPath, file).split(path.sep).join('/');
            if (!wanted.some((one) => one.test(relative)) || leftOut.some((one) => one.test(relative))) continue;
            found.push(uriOf(file));
            if (maxResults !== undefined && found.length >= maxResults) return found;
          }
        }
        return found;
      },
      registerFileSystemProvider: (scheme, provider, options = {}) => {
        // As the editor does, before the provider is taken: it asks for each of these, read-only or not, and an
        // extension that lacks one is not activated at all. What a provider says changed is listened to from then on.
        if (!provider) throw new Error('MISSING provider');
        for (const name of ['watch', 'stat', 'readDirectory', 'createDirectory', 'readFile', 'writeFile', 'delete', 'rename']) {
          if (typeof provider[name] !== 'function') throw new Error(`Provider does NOT implement ${name}`);
        }
        if (state.fileSystemProviders.has(scheme)) throw new Error(`a provider for the scheme '${scheme}' is already registered`);
        const listening = provider.onDidChangeFile(() => {});
        state.fileSystemProviders.set(scheme, { provider, options });
        return new Disposable(() => (listening.dispose(), state.fileSystemProviders.delete(scheme)));
      },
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
  return { api, state, fire, fireWaiting, settled: () => Promise.all(waiting), closeTerminal: (terminal) => fire('closeTerminal', terminal) };
}

// A document as the editor hands them to an extension. One of another scheme than a file's — a document an
// extension provides — comes by `address`. Whether anything unsaved is in it is `isDirty`, as the editor says; a
// check sets it as the editor does when it makes an edit.
let saving = async () => false;

function document(path, text, languageId = 'arazor', version = 1, address = undefined) {
  return {
    uri: address === undefined ? { scheme: 'file', path, fsPath: path, toString: () => `file://${encodeURI(path)}` } : {
      scheme: address.slice(0, address.indexOf(':')),
      path: decodeURIComponent(/^([a-z][a-z0-9+.-]*):(?:\/\/[^/?#]*)?([^?#]*)(\?[^#]*)?$/i.exec(address)?.[2] ?? ''),
      fsPath: path,
      toString: () => address,
    },
    languageId,
    version,
    getText: () => text,
    validateRange: (range) => range,
    isDirty: false,
    // As the editor does: what is unsaved is written and the extension is told of it; of a document with nothing
    // unsaved nothing is written, and nothing is said.
    save() {
      return this.isDirty ? saving(this) : Promise.resolve(false);
    },
  };
}

module.exports = { createEditor, document };
