#!/usr/bin/env node

// Checks the extension with the real language server, outside the editor.
//
// The extension is loaded the way the editor loads it, with a stand-in for the editor's API
// (vscode-stub.js). The server it starts is the one build.sh put in server/, and the document it is given is
// a real one from the demo project, so the server really asks dotnet about that project. What goes between the
// two is looked at as well: that what the server sent is what the editor would have been shown, and not only
// what was kept of it.
//
//   node ide/vscode/scripts/check-extension.mjs                       the extension in this repository
//   node ide/vscode/scripts/check-extension.mjs --extension <folder>  the extension in another folder: the
//                                                                 extension/ of an unpacked .vsix
//
// Leaves with 1 when a check fails, saying what was sent, received and shown up to then. Nothing is installed.

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '../../..'); // the repository, whatever extension is checked
const args = process.argv.slice(2);
const option = (name) => {
  const at = args.indexOf(name);
  if (at < 0) return undefined;
  const value = args[at + 1];
  args.splice(at, 2);
  return value;
};
const extensionRoot = option('--extension') ?? path.resolve(here, '..');
const server = path.join(extensionRoot, 'server', 'Arazor.LanguageServer.dll');
// Where the documents are: in a project of the demo, so that the server finds that project and what it refers to.
const where = path.join(root, 'demo', 'Arazor.Demo', 'Components');
const sample = path.join(where, 'VirtualList.arazor');
const other = path.join(where, 'Counter.arazor');
const RESTART = '重启语言服务';
// The scheme of the documents the server provides (extension.js says the same), and the language the extension gives them.
const METADATA = 'arazor-metadata';
const METADATA_LANGUAGE = 'arazor-csharp';

if (!fs.existsSync(server)) {
  console.error(`There is no language server in ${extensionRoot}: run sh ide/vscode/scripts/build.sh first.`);
  process.exit(1);
}
// What the extension is made of, as the editor goes by the manifest to find it. Not all of it is run below
// (the grammar and the language configuration are the editor's own), so it is looked for here.
const manifest = JSON.parse(fs.readFileSync(path.join(extensionRoot, 'package.json'), 'utf8'));
const languages = manifest.contributes.languages;
const grammars = manifest.contributes.grammars;
const parts = [manifest.main, ...languages.map((language) => language.configuration), ...grammars.map((grammar) => grammar.path), 'licenses/ICSharpCode.Decompiler.txt'];
const missing = parts.filter((part) => !fs.existsSync(path.join(extensionRoot, part.replace(/^\.\//, ''))));
if (missing.length > 0) {
  console.error(`The manifest of ${extensionRoot} points at what is not there: ${missing.join(', ')}`);
  process.exit(1);
}
// The language the extension gives the documents the server provides is its own, colored with the C# the editor has:
// not the C# files' language itself, which an extension for C# files would take an interest in a document with no
// file behind it. The editor gives it by the name — wherever a name is "… [something].cs", and no file is named so by
// the extension — so that it is never changed from the extension: what is changed there, the editor changes back from
// the name as soon as it makes the document anew, and the two going back and forth has the C# extension take each anew.
// The editor's pattern for the names the server gives these. In it "*" is anything but a slash, "[…]" a class of
// characters; in a class "[[]" and "[]]" are a bracket, a bracket on its own opening or closing it — and one closed with
// nothing in it, as a "]" outside a class makes, leaves the pattern matching nothing, with nothing said.
const own = languages.find((language) => language.id === METADATA_LANGUAGE);
const provided = grammars.find((grammar) => grammar.language === METADATA_LANGUAGE);
const NAMED = '*[[]*[]].cs';
if (!provided || own?.extensions !== undefined || JSON.stringify(own?.filenamePatterns) !== JSON.stringify([NAMED])) {
  console.error(`The manifest of ${extensionRoot} does not say of the language ${METADATA_LANGUAGE} what it is for: its own, for documents named "… [something].cs", and for no file.`);
  process.exit(1);
}
// What the editor's pattern comes to for a name, as far as this pattern goes; the editor's own reading of it is seen
// when the extension is tried in the editor.
function asNamed(pattern) {
  let expression = '^';
  let opened = -1;
  for (const letter of pattern) {
    if (letter === '*' && opened < 0) expression += '[^/]*';
    else if (opened < 0 && letter === '[') {
      opened = expression.length;
      expression += '[';
    } else if (opened >= 0 && letter === ']' && expression.length > opened + 1) {
      opened = -1;
      expression += ']';
    } else {
      if (letter === ']' && opened < 0) throw new Error(`"${pattern}": a bracket on its own, which is an empty class`);
      expression += letter.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
    }
  }
  if (opened >= 0) throw new Error(`"${pattern}": a class left open`);
  return new RegExp(`${expression}$`);
}
const providedGrammar = JSON.parse(fs.readFileSync(path.join(extensionRoot, provided.path), 'utf8'));
if (!providedGrammar.patterns?.some((pattern) => pattern.include === 'source.cs')) {
  console.error(`The grammar of ${METADATA_LANGUAGE} in ${extensionRoot} does not color C#.`);
  process.exit(1);
}

// The extension asks for the editor's API by name: it is given the stand-in.
const stub = require('./vscode-stub.js');
const editor = stub.createEditor();
Object.assign(stub, editor.api); // What `require('vscode')` hands out is this same object.
const Module = require('node:module');
const resolveFile = Module._resolveFilename;
Module._resolveFilename = function (request, ...rest) {
  return request === 'vscode' ? require.resolve('./vscode-stub.js') : resolveFile.call(this, request, ...rest);
};

// What goes over the wire, both ways. Looked at from where the client hands a message over and takes one: the
// client of the extension being checked.
const { LanguageClient } = require(path.join(extensionRoot, 'src', 'lsp-client.js'));
const wire = { sent: [], received: [], clients: [], offences: [] };
const tap = (name, after) => {
  const original = LanguageClient.prototype[name];
  LanguageClient.prototype[name] = function (...args) {
    const result = original.apply(this, args);
    after.call(this, args);
    return result;
  };
};
tap('_send', ([message]) => {
  wire.sent.push(message);
  wire.offences.push(...offences(message));
});
tap('_dispatch', ([message]) => wire.received.push(message));
tap('start', function () {
  if (!wire.clients.includes(this)) wire.clients.push(this);
});

// What the protocol asks of what is sent: a position is an object with a line and a character, a range one with
// a start and an end. An editor's own Range is four numbers to JSON, and a server that gets four numbers where
// it asked for a range drops the message, and says nothing to anyone.
function offences(message) {
  const found = [];
  const place = (value) => typeof value?.line === 'number' && typeof value?.character === 'number';
  const named = ['position', 'start', 'end', 'range'];
  const look = (value, key, where) => {
    if (Array.isArray(value)) {
      if (named.includes(key)) found.push(`${where}: its ${key} is ${JSON.stringify(value)}`);
      else value.forEach((item, index) => look(item, key, `${where}[${index}]`));
      return;
    }
    if (value === null || typeof value !== 'object') return;
    if ((key === 'position' || key === 'start' || key === 'end') && !place(value)) found.push(`${where}: its ${key} is ${JSON.stringify(value)}`);
    if (key === 'range' && !(place(value.start) && place(value.end))) found.push(`${where}: its ${key} is ${JSON.stringify(value)}`);
    for (const [name, child] of Object.entries(value)) look(child, name, where);
  };
  // As it goes over the wire, which is what the server sees: an object's toJSON is what it makes of it.
  look(JSON.parse(JSON.stringify(message.params ?? null)), '', message.method ?? `the answer to ${message.id}`);
  return found;
}

const extension = require(path.join(extensionRoot, 'src', 'extension.js'));
const state = editor.state;
const storage = fs.mkdtempSync(path.join(os.tmpdir(), 'arazor-check-'));
const context = { extensionPath: extensionRoot, globalStorageUri: { fsPath: storage }, subscriptions: [] };
// A folder as the editor has one open for the command that runs an app with hot reload: the projects on disk are
// made here, as projects are (scripts/vscode-stub.js finds files the way the editor does).
const opened = fs.mkdtempSync(path.join(os.tmpdir(), 'arazor-check-opened-'));
const write = (relative, text) => {
  const file = path.join(opened, relative);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, text);
};
// A project file as most are: what it says of itself is whether it can be run.
const projectFile = (output) => `<Project Sdk="Microsoft.NET.Sdk">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n${output}  </PropertyGroup>\n</Project>\n`;
const EXE = '    <OutputType>WinExe</OutputType>\n';

// What is in the documents is the check's own: the files on disk are the user's to change.
const text = `@using Arazor.Demo.Models

<StackPanel Spacing="6">
    <TextBlock Text="十万行，只有看得见的几行有控件。" />
    <ListBox @ref="List" ItemsSource="@Rows" @template="row" Height="300">
        <CheckBox IsChecked="@row.Done" Content="@row.Title" />
    </ListBox>
</StackPanel>

@code {
    public ListBox? List { get; set; }

    public ReactiveList<TodoItem> Rows { get; } = new();
}
`;
const uri = editor.api.Uri.file(sample).toString();
const uriOfOther = editor.api.Uri.file(other).toString();
const position = (offset) => {
  const before = text.slice(0, offset);
  return { line: before.split('\n').length - 1, character: offset - (before.lastIndexOf('\n') + 1) };
};
const at = (needle) => {
  const offset = needle.startsWith('<') ? text.indexOf(needle, text.indexOf('<StackPanel')) : text.indexOf(needle);
  if (offset < 0) throw new Error(`${needle} is not in the text of the check`);
  return offset;
};
const range = (from, to) => ({ start: position(from), end: position(to) });
// The same as the editor hands them out: a Position and a Range of its own.
const place = (offset) => new editor.api.Position(position(offset).line, position(offset).character);
const span = (from, to) => new editor.api.Range(position(from).line, position(from).character, position(to).line, position(to).character);
// Two ranges are the same whether told as the editor tells them (four numbers) or as the protocol does.
const flat = (value) => (Array.isArray(value) ? value : [value.start.line, value.start.character, value.end.line, value.end.character]);
const same = (a, b) => JSON.stringify(flat(a)) === JSON.stringify(flat(b));
// The text edits an edit of the editor's has for a document, by its address as the editor writes it: null for none.
const editsFor = (edit, address) => edit.entries().find(([where]) => where.toString() === address)?.[1] ?? null;
// Where an offset of some other text than the document's is, as a position.
const positionIn = (source, offset) => {
  const before = source.slice(0, offset);
  return { line: before.split('\n').length - 1, character: offset - (before.lastIndexOf('\n') + 1) };
};
// Where a position of some text is, as an offset in it.
const offsetIn = (source, spot) => {
  const starts = [0];
  for (let at = 0; at < source.length; at++) if (source[at] === '\n') starts.push(at + 1);
  return starts[spot.line] + spot.character;
};
// A whole line of some text, as a range is told: from its start to its end.
const wholeLine = (source, number) => ({ start: { line: number, character: 0 }, end: { line: number, character: source.split('\n')[number].length } });
// What the editor makes of a document with text edits: each where it was before the edit, so from the end.
const withEdits = (source, edits) => {
  let made = source;
  for (const edit of [...edits].sort((one, other) => offsetIn(source, other.range.start) - offsetIn(source, one.range.start))) {
    const from = offsetIn(source, edit.range.start);
    made = made.slice(0, from) + edit.newText + made.slice(offsetIn(source, edit.range.end));
  }
  return made;
};
const alive = (pid) => {
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
};

let checks = 0;
function check(condition, what) {
  checks++;
  if (!condition) throw new Error(what);
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const sent = (method) => wire.sent.filter((message) => message.method === method);
const received = (method) => wire.received.filter((message) => message.method === method);
const publishes = (of = uri) => received('textDocument/publishDiagnostics').map((message) => message.params).filter((params) => params.uri === of);
const shown = () => state.diagnostics.get(uri) ?? [];
const current = () => wire.clients.at(-1);
const live = () => state.watchers.filter((watcher) => !watcher.disposed);
const patterns = () => received('client/registerCapability').at(-1).params.registrations[0].registerOptions.watchers.length;

async function until(what, found, timeout = 120_000) {
  const deadline = Date.now() + timeout;
  do {
    // Nothing will come of a message the server could not read: say that, not that nothing came.
    if (wire.offences.length > 0) throw new Error(`sent what the protocol does not take: ${wire.offences[0]}`);
    const hit = found();
    if (hit) return hit;
    await sleep(20);
  } while (Date.now() < deadline);
  throw new Error(`Waited ${timeout / 1000} s for ${what}.`);
}

// A document as the editor hands them over: opened, changed, closed. The changes of a change are the editor's
// own Ranges, as an edit hands them out.
function open(document) {
  state.documents.push(document);
  editor.fire('open', document);
}
function change(next, version, contentChanges) {
  const document = stub.document(sample, next, 'arazor', version);
  state.documents[state.documents.findIndex((one) => one.uri.toString() === uri)] = document;
  editor.fire('change', { document, contentChanges });
}
function configure(setting, value) {
  state.configuration[setting] = value;
  editor.fire('configuration', { affectsConfiguration: (section) => section === 'arazor' || section.startsWith('arazor.') });
}

const steps = [];
const step = (name, run) => steps.push({ name, run });

// A server of the check's own, slow to say what it can do (as one is that asks dotnet about a project): it takes
// what it is told and says what came, in the order it came. The server of the extension takes no notice of anything
// told to it before it answered what it can do — drops it, without a word — which is why the order matters.
const SLOW_SERVER = `
let buffer = Buffer.alloc(0);
const seen = [];
process.stdin.on('data', (chunk) => {
  buffer = Buffer.concat([buffer, chunk]);
  while (true) {
    const at = buffer.indexOf('\\r\\n\\r\\n');
    if (at < 0) return;
    const length = Number(/Content-Length:\\s*(\\d+)/i.exec(buffer.latin1Slice(0, at))[1]);
    if (buffer.length < at + 4 + length) return;
    const message = JSON.parse(buffer.toString('utf8', at + 4, at + 4 + length));
    buffer = buffer.subarray(at + 4 + length);
    take(message);
  }
});
const answer = (message) => {
  const body = Buffer.from(JSON.stringify(message));
  process.stdout.write('Content-Length: ' + body.length + '\\r\\n\\r\\n');
  process.stdout.write(body);
};
function take(message) {
  seen.push(message.method ?? 'the answer to ' + message.id);
  if (message.method === 'initialize') setTimeout(() => answer({ jsonrpc: '2.0', id: message.id, result: { capabilities: {} } }), 400);
  else if (message.method === 'shutdown') answer({ jsonrpc: '2.0', id: message.id, result: null });
  else if (message.method === 'exit') {
    process.stderr.write('seen ' + JSON.stringify(seen) + '\\n');
    process.exit(0);
  }
}
`;

step('what is told to the server while it is starting waits for it to be ready, first told first sent', async () => {
  // The client as the extension has it, in a copy of its own: what goes over the wire of the extension's server is
  // looked at elsewhere, and this is not that.
  const file = require.resolve(path.join(extensionRoot, 'src', 'lsp-client.js'));
  const held = require.cache[file];
  delete require.cache[file];
  const { LanguageClient: Fresh } = require(file);
  require.cache[file] = held;
  const told = [];
  const slow = new Fresh({ command: process.execPath, args: ['-e', SLOW_SERVER] });
  slow.on('stderr', (text) => {
    for (const found of text.toString().matchAll(/seen (.*)\n/g)) told.push(...JSON.parse(found[1]));
  });
  const starting = slow.start({ processId: process.pid, rootUri: null, capabilities: {} });
  // Told at once, the server still saying what it can do: a document opened while the extension is starting — the
  // editor brings back what was open when its window was reloaded — and a change made in it right after.
  slow.notify('textDocument/didOpen', { textDocument: { uri: 'file:///opened-while-starting.arazor', languageId: 'arazor', version: 1, text: '<StackPanel />' } });
  slow.notify('textDocument/didChange', { textDocument: { uri: 'file:///opened-while-starting.arazor', version: 2 }, contentChanges: [{ text: '<Border />' }] });
  await starting;
  await slow.stop();
  check(JSON.stringify(told) === JSON.stringify(['initialize', 'initialized', 'textDocument/didOpen', 'textDocument/didChange', 'shutdown', 'exit']),
    'asked what it can do, told the editor is ready, then what was told while it was saying, in that order', JSON.stringify(told));
});

step('the server is started, and told what the editor can do', async () => {
  state.configuration['arazor.log'] = true;
  // The editor asks as soon as the extension is active, which is while the server is still starting. Nothing is
  // asked of the server before it was told the editor is ready: asked before that, it puts the question off and
  // never answers it. "initialized" is held back here until the question is asked, so that it certainly is asked
  // before the server is ready; then it is answered once the server is — waited for with a limit, so that a
  // question that is never answered is said, not sat out.
  let tell;
  const told = new Promise((done) => (tell = done));
  const notify = LanguageClient.prototype.notify;
  LanguageClient.prototype.notify = function (method, params) {
    return method === 'initialized' ? told.then(() => notify.call(this, method, params)) : notify.call(this, method, params);
  };
  // The document is opened while the server is still starting, the way the editor brings back what was open
  // when its window was reloaded: it is told of once, by the event or once the server is there.
  const starting = extension.activate(context);
  open(stub.document(sample, text, 'arazor', 1));
  await until('the server to be asked to start', () => sent('initialize')[0]);
  const early = Promise.race([
    state.completionProvider.provider.provideCompletionItems(theDocument(), new editor.api.Position(2, 8), asking().token),
    sleep(60_000).then(() => {
      throw new Error('The question asked while the server was starting was never answered.');
    }),
  ]);
  await sleep(50);
  check(sent('textDocument/completion').length === 0, 'nothing is asked while the server is not told yet that the editor is ready');
  LanguageClient.prototype.notify = notify;
  tell();
  await starting;
  const order = wire.sent.map((message) => message.method);
  check(order.indexOf('initialized') < order.indexOf('textDocument/completion'), 'the question goes to the server once it was told the editor is ready');
  check(order.indexOf('textDocument/didOpen') < order.indexOf('textDocument/completion'), 'and once it was told of the document the question is about');
  const firstList = await early;
  // A tag's name is found through the project's types, which the server is still loading: the answer is "nothing"
  // — an answer, which is what matters here, and what the rest of the checks ask once the project is loaded.
  check(firstList === null || Array.isArray(firstList), 'the question asked while the server was starting was answered once it was up');
  const [initialize] = sent('initialize');
  check(initialize !== undefined, 'the server was asked to start');
  const params = initialize.params;
  check(params.rootUri === null, 'the server works out the project of a file from where the file is');
  check(params.initializationOptions?.arazor?.diagnostics === true, 'the settings were carried at start');
  check(params.capabilities?.textDocument?.publishDiagnostics?.versionSupport === true, 'diagnostics come with the version of the document');
  check(params.capabilities?.textDocument?.synchronization?.didSave === true, 'the editor tells of a save');
  check(params.capabilities?.workspace?.didChangeWatchedFiles?.dynamicRegistration === true, 'the editor watches what the server asks for');
  const answer = wire.received.find((message) => message.id === initialize.id);
  check(answer && !answer.error && answer.result?.capabilities, 'the server answered');
  check(sent('initialized').length === 1, 'the server was told that the editor is ready');
  check(sent('textDocument/didOpen').length === 1, 'the document opened while the server was starting is told of once');
  check(alive(current()._process.pid), 'the server is a process that is running');
  check(fs.existsSync(path.join(storage, 'arazor-language-server.log')), 'the log is kept where the setting says');
  check(fs.readFileSync(path.join(storage, 'arazor-language-server.log'), 'utf8').includes('Arazor language server '), 'and says what was started');
});

step('the server has the editor watch the files it cares about', async () => {
  const asking = await until('the server to ask for file watchers', () => received('client/registerCapability')[0]);
  const registrations = asking.params.registrations.filter((registration) => registration.method === 'workspace/didChangeWatchedFiles');
  check(registrations.length === 1, 'one registration for watching files');
  const watchers = registrations[0].registerOptions.watchers;
  const glob = (watcher) => (typeof watcher.globPattern === 'string' ? watcher.globPattern : watcher.globPattern?.pattern);
  check(['**/*.cs', '**/*.arazor', '**/*.csproj'].every((pattern) => watchers.some((watcher) => glob(watcher) === pattern)), 'sources, components and project files are watched');
  check(watchers.every((watcher) => watcher.kind === 7), 'for being made, changed and deleted');
  await until('the watchers to be made', () => state.watchers.length >= watchers.length);
  check(state.watchers.length === watchers.length, 'a watcher for each pattern');
  check(state.watchers.every((watcher) => watcher.pattern instanceof editor.api.RelativePattern && watcher.pattern.base === state.folders[0].uri), 'each in the folder that is open');
  check(state.watchers.every((watcher) => watcher.created && watcher.changed && watcher.deleted), 'each listening for all three');
  check(wire.sent.some((message) => message.id === asking.id && message.result === null), 'the request was answered');
});

step('a document that is opened reaches the server, and what is wrong with it comes back', async () => {
  const before = publishes(uriOfOther).length;
  open(stub.document(other, text, 'arazor', 1));
  await until('diagnostics for it', () => publishes(uriOfOther).length > before);
  const opened = sent('textDocument/didOpen').find((message) => message.params.textDocument.uri === uriOfOther).params.textDocument;
  check(opened.languageId === 'arazor', 'told of as an Arazor document at where it is');
  check(opened.version === 1 && opened.text === text, 'with its version and all of its text');
  check(sent('textDocument/didOpen').length === 2, 'and each document once');
  // The project behind them, loaded for real, then the whole of it looked at. That is asked for without depending on
  // how far the loading got by the time the document was opened — while it was going on, the document gets the parse
  // and then the whole; once it is done, the whole only: the document is changed (to what it already says), which
  // has the project looked at again with both documents in it, once it is loaded.
  await until('the project to be in the log', () => /Loaded Arazor\.Demo\.csproj in \d+ ms: \d+ C# files, \d+ \.arazor files, \d+ references/.test(fs.readFileSync(path.join(storage, 'arazor-language-server.log'), 'utf8')));
  const beforeAgain = publishes().length;
  state.documents[state.documents.findIndex((one) => one.uri.toString() === uriOfOther)] = stub.document(other, text, 'arazor', 2);
  editor.fire('change', { document: state.documents.find((one) => one.uri.toString() === uriOfOther), contentChanges: [{ text }] });
  await until('what the whole project says of both', () => publishes().length > beforeAgain && publishes(uriOfOther).some((params) => params.version === 2));
  await until('the loading to be over', () => !state.status.shown);
  check(shown().length === 0 && (state.diagnostics.get(uriOfOther) ?? []).length === 0, 'nothing is wrong with the documents as they are');
});

const attribute = at('ItemsSource=');
step('a change that breaks an attribute shows as ARZ0006, over the attribute', async () => {
  change(text.slice(0, attribute + 11) + '1' + text.slice(attribute + 11), 2, [{ range: span(attribute + 11, attribute + 11), rangeLength: 0, text: '1' }]);
  const arrived = await until('ARZ0006 for version 2', () => publishes().find((params) => params.version === 2 && params.diagnostics.some((diagnostic) => diagnostic.code === 'ARZ0006')));
  const change_ = sent('textDocument/didChange').at(-1).params;
  check(change_.textDocument.version === 2 && change_.contentChanges.length === 1, 'the change was sent, with the new version');
  check(same(change_.contentChanges[0].range, range(attribute + 11, attribute + 11)) && change_.contentChanges[0].text === '1', 'as it was made, its range where the protocol wants it');
  const diagnostic = arrived.diagnostics.find((diagnostic) => diagnostic.code === 'ARZ0006');
  check(same(diagnostic.range, range(attribute, attribute + 12)) && diagnostic.severity === 1, 'where the attribute is, as an error');
  const inEditor = shown().find((diagnostic) => diagnostic.code === 'ARZ0006');
  check(inEditor !== undefined && inEditor.severity === editor.api.DiagnosticSeverity.Error, 'shown in the editor as an error');
  check(same(inEditor.range, range(attribute, attribute + 12)), 'over the attribute in the editor');
  check(typeof inEditor.source === 'string' && inEditor.source !== '' && inEditor.code === 'ARZ0006', 'saying who reports it, and its code');
});

step('a setting that changed is followed', async () => {
  const before = publishes().length;
  configure('arazor.diagnostics', false);
  await until('the server to be told', () => sent('workspace/didChangeConfiguration').some((message) => message.params.settings.arazor.diagnostics === false));
  await until('what was shown to go away', () => shown().length === 0 && publishes().slice(before).some((params) => params.diagnostics.length === 0));
  check(publishes().at(-1).version === 2, 'taken back for the version that is open');
  configure('arazor.diagnostics', true);
  await until('ARZ0006 to come back', () => shown().some((diagnostic) => diagnostic.code === 'ARZ0006'));
});

step('a change that fixes it takes the diagnostic away', async () => {
  change(text, 3, [{ range: span(attribute + 11, attribute + 12), rangeLength: 1, text: '' }]);
  await until('the diagnostics of version 3', () => shown().length === 0 && publishes().at(-1)?.version === 3 && publishes().at(-1).diagnostics.length === 0);
  check(sent('textDocument/didChange').at(-1).params.contentChanges[0].text === '', 'the change was sent as it was made');
});

const height = at('Height=');
step('an edit of several changes reaches the server as the editor gives it', async () => {
  // The editor gives the changes of one edit from the end of the document, each where it was before the edit.
  // Taken in another order, the second one would land a character off.
  const broken = text.slice(0, attribute + 11) + '1' + text.slice(attribute + 11, height + 6) + 'X' + text.slice(height + 6);
  change(broken, 4, [
    { range: span(height + 6, height + 6), rangeLength: 0, text: 'X' },
    { range: span(attribute + 11, attribute + 11), rangeLength: 0, text: '1' },
  ]);
  const arrived = await until('both attributes found wrong in version 4', () => publishes().find((params) => params.version === 4 && params.diagnostics.filter((diagnostic) => diagnostic.code === 'ARZ0006').length >= 2));
  const codeOver = (from, to) => arrived.diagnostics.find((diagnostic) => same(diagnostic.range, range(from, to)))?.code;
  check(codeOver(attribute, attribute + 12) === 'ARZ0006', 'ItemsSource1: the first change, where it was made');
  // After it, on the same line, the second one is a character further than it was.
  check(codeOver(height + 1, height + 8) === 'ARZ0006', 'HeightX: the second one too, not a character off');
  // Undone the same way: where the two are now.
  change(text, 5, [
    { range: span(height + 7, height + 8), rangeLength: 1, text: '' },
    { range: span(attribute + 11, attribute + 12), rangeLength: 1, text: '' },
  ]);
  await until('the diagnostics of version 5', () => shown().length === 0 && publishes().at(-1)?.version === 5 && publishes().at(-1).diagnostics.length === 0);
});

// --- what the C# compiler says of the C# written in the file ---

const offsetOf = (source, piece) => {
  const offset = source.indexOf(piece);
  if (offset < 0) throw new Error(`${piece} is not in the text of the check`);
  return offset;
};
// The first publication of a version that says something of the C# compiler: its code starts with "CS".
const compilersWord = (version) => publishes().find((params) => params.version === version && params.diagnostics.some((diagnostic) => diagnostic.code.startsWith('CS')));

step('a name that is not there in @code shows as CS0103, over the name and nothing else', async () => {
  const next = text.replace('public ListBox? List { get; set; }', 'public ListBox? List { get; set; } = Nowhere;');
  change(next, 6, [{ text: next }]);
  const arrived = await until('CS0103 for version 6', () => publishes().find((params) => params.version === 6 && params.diagnostics.some((diagnostic) => diagnostic.code === 'CS0103')));
  const diagnostic = arrived.diagnostics.find((diagnostic) => diagnostic.code === 'CS0103');
  const name = offsetOf(next, 'Nowhere');
  check(diagnostic.severity === 1 && diagnostic.source === 'Arazor', "an error, and the server's: the compiler's word is passed on under its name");
  check(same(diagnostic.range, over(next, name, name + 'Nowhere'.length)), 'over the name, and nothing else');
  const inEditor = shown().find((diagnostic) => diagnostic.code === 'CS0103');
  check(inEditor?.severity === editor.api.DiagnosticSeverity.Error && same(inEditor.range, over(next, name, name + 'Nowhere'.length)), 'shown in the editor as an error, over the name');
  check(arrived.diagnostics.length === 1, 'and nothing else is said of it');
});

step('an expression of the wrong type shows as an error over the expression', async () => {
  const next = text.replace('IsChecked="@row.Done"', 'IsChecked="@row.Title"');
  change(next, 7, [{ text: next }]);
  const arrived = await until("the compiler's word for version 7", () => compilersWord(7));
  const diagnostic = arrived.diagnostics.find((diagnostic) => diagnostic.code.startsWith('CS'));
  const expression = offsetOf(next, '@row.Title') + 1;
  check(diagnostic.severity === 1, 'an error');
  check(same(diagnostic.range, over(next, expression, expression + 'row.Title'.length)), 'over the expression, from its first character: not the "@", not the quotes');
});

step('a warning of the compiler comes as a warning', async () => {
  const next = text.replace('@code {\n', '@code {\n    [System.Obsolete] public void Old() { }\n    public void Call() { Old(); }\n');
  change(next, 8, [{ text: next }]);
  const arrived = await until('CS0612 for version 8', () => compilersWord(8));
  const call = offsetOf(next, 'Old();');
  const diagnostic = arrived.diagnostics.find((diagnostic) => diagnostic.code === 'CS0612');
  check(diagnostic.severity === 2 && same(diagnostic.range, over(next, call, call + 'Old()'.length)), 'a warning, over the call');
  check(shown().find((shown) => shown.code === 'CS0612')?.severity === editor.api.DiagnosticSeverity.Warning, 'shown in the editor as a warning, not as an error');
  check(arrived.diagnostics.length === 1, 'and nothing else is said of it');
});

step('and it is all taken away when the C# is as it was', async () => {
  change(text, 9, [{ text }]);
  await until('the diagnostics of version 9', () => shown().length === 0 && publishes().at(-1)?.version === 9 && publishes().at(-1).diagnostics.length === 0);
});

step('diagnostics of a version that is not open any more are not shown', async () => {
  const version = state.documents.find((document) => document.uri.toString() === uri).version;
  // Said straight to what the client does with a notification of the server, as if it had been on its way
  // from the server while the last character was typed.
  const stale = publishes().find((params) => params.diagnostics.length > 0);
  current()._handlers.get('notification:textDocument/publishDiagnostics')({ ...stale, version: version - 1 });
  await sleep(50);
  check(shown().length === 0, 'kept from the editor: the next ones are on their way');
  current()._handlers.get('notification:textDocument/publishDiagnostics')({ ...stale, version });
  check(shown().length === stale.diagnostics.length, 'those of the version that is open are shown');
  current()._handlers.get('notification:textDocument/publishDiagnostics')({ uri, version, diagnostics: [] });
  check(shown().length === 0, 'and an empty list takes them away');
});

step('hover is asked of the server, and shown as it answered', async () => {
  const provider = state.hoverProvider.provider;
  const document = state.documents.find((one) => one.uri.toString() === uri);
  const tag = await provider.provideHover(document, place(at('<ListBox') + 3));
  check(tag !== null && tag.contents.value.includes('class Avalonia.Controls.ListBox'), 'the tag: the type it is');
  check(same(tag.range, range(at('<ListBox') + 1, at('<ListBox') + 8)), 'over the name of the tag');
  const property = await provider.provideHover(document, place(at('ItemsSource=')));
  check(property !== null && property.contents.value.includes('ItemsSource { get; set; }'), 'the attribute: the property behind it');
  check(same(property.range, range(attribute, attribute + 11)), 'over the attribute');
  const directive = await provider.provideHover(document, place(at('@template') + 1));
  check(directive !== null && directive.contents.value.includes('行模板'), 'the directive: what it does');
  check(same(directive.range, range(at('@template'), at('@template') + 9)), 'over the directive');
  check((await provider.provideHover(document, place(at('十万行')))) === null, 'nothing on text');
  check(sent('textDocument/hover').length === 4, 'each asked of the server');
  check(state.hoverProvider.selector.language === 'arazor', 'for Arazor documents');

  // A name in a @using line of the file: which namespace it is and where it is from, over the name.
  const importedAt = offsetOf(text, '@using Arazor.Demo.Models') + '@using '.length;
  const imported = await provider.provideHover(document, place(importedAt + 'Arazor.D'.length));
  check(imported instanceof editor.api.Hover && /\*\*namespace\*\* `Arazor\.Demo`/.test(imported.contents.value) && same(imported.range, range(importedAt, importedAt + 'Arazor.Demo'.length)), 'a name in a @using line: the namespace it is, over the name', imported?.contents?.value);
});

step('where a name is declared is asked of the server, and given to the editor as it answered', async () => {
  const provider = state.definitionProvider.provider;
  const document = state.documents.find((one) => one.uri.toString() === uri);
  // The last time a name is in a piece of text ("List" in "ListBox? List" is the second time).
  const named = (source, piece, name) => offsetOf(source, piece) + piece.lastIndexOf(name);
  // A name of the file's own C#: where the file declares it.
  const own = await provider.provideDefinition(document, place(named(text, '@ref="List"', 'List')));
  check(own?.length === 1 && own[0] instanceof editor.api.Location, "the field that @ref names: one place, a Location of the editor's");
  check(own[0].uri.toString() === uri && same(own[0].range, range(named(text, 'ListBox? List', 'List'), named(text, 'ListBox? List', 'List') + 4)),
    'in this document, over where it is declared');
  // The row of a @template: where the directive names it.
  const row = await provider.provideDefinition(document, place(named(text, '@row.Title', 'row')));
  check(row?.length === 1 && same(row[0].range, range(named(text, '@template="row"', 'row'), named(text, '@template="row"', 'row') + 3)),
    'the row of a @template: where the directive names it');
  // Nothing on text: said with null, as a provider with nothing says it.
  check((await provider.provideDefinition(document, place(at('十万行')))) === null, 'nothing for text');
  check(sent('textDocument/definition').length === 3, 'each asked of the server');
  check(state.definitionProvider.selector.language === 'arazor', 'for Arazor documents');

  // The tag of a component: its file, from its first line.
  const next = text.replace('    <TextBlock Text="十万行', '    <Counter />\n    <TextBlock Text="十万行');
  const looked = (version) => shown().length === 0 && publishes().at(-1)?.version === version && publishes().at(-1).diagnostics.length === 0;
  change(next, document.version + 1, [{ text: next }]);
  await until('the document with the component in it to be looked at', () => looked(document.version + 1));
  const component = await provider.provideDefinition(theDocument(), place(offsetOf(next, '<Counter') + 1));
  check(component?.length === 1 && component[0].uri.toString() === uriOfOther, 'the tag of a component: its file');
  check(same(component[0].range, range(0, 0)), 'from its first line');
  check(sent('textDocument/definition').length === 4, 'asked of the server too');
  // Back to what the steps after are written against.
  change(text, document.version + 2, [{ text }]);
  await until('the document as it was to be looked at', () => looked(document.version + 2));
});

step('a definition in a referenced assembly lands in a document the server provides, read-only and colored as C#', async () => {
  const provider = state.definitionProvider.provider;
  const document = state.documents.find((one) => one.uri.toString() === uri);
  // The place is said by its address: a file of the server's own scheme, which the extension answers for.
  const places = await provider.provideDefinition(document, place(at('<ListBox') + 3));
  check(places?.length === 1 && places[0] instanceof editor.api.Location, "a control of Avalonia's: one place, a Location of the editor's");
  const { uri: address, range: there } = places[0];
  check(address.scheme === METADATA && decodeURIComponent(address.path) === '/ListBox [Avalonia.Controls].cs', `in a document of the server's, named for what is in it (${address.toString()})`);
  check(there.start.line > 0 && there.start.line === there.end.line && there.end.character > there.start.character, 'where its name is in it, on one line');

  // The editor asks for such a document as for a file: what it is, then what is in it.
  const files = state.fileSystemProviders.get(METADATA);
  check(files !== undefined && files.options.isReadonly instanceof editor.api.MarkdownString && files.options.isReadonly.value.includes('反编译'), 'the extension gives the documents of that scheme, read-only, saying why');
  const asked = sent('arazor/metadata').length;
  const what = await files.provider.stat(address);
  const source = (await files.provider.readFile(address)).toString('utf8');
  check(what.type === editor.api.FileType.File && what.size === Buffer.byteLength(source, 'utf8'), 'a file, of the length of what is in it');
  const lines = source.split('\n');
  check(lines[there.start.line].trimStart().startsWith('public class ListBox'), 'with the C# it was decompiled to, the name on the line the place is on');
  check(lines[there.start.line].slice(there.start.character, there.end.character) === 'ListBox', 'and at the characters the place is at');
  check(sent('arazor/metadata').length === asked + 1 && sent('arazor/metadata').at(-1).params.uri === address.toString(), 'asked of the server once, by the address the server gave');
  check((await files.provider.readFile(address)).toString('utf8') === source && sent('arazor/metadata').length === asked + 1, 'and kept: asked again by the editor, the server is not asked again');

  // What would change one is refused, each way the editor could ask: the editor does not let it come to that, and
  // it is said here that it would not go if it did. (The editor takes a provider only whole: the stand-in asks for
  // each of them when it is registered, as the editor does.)
  for (const [name, argument] of [['createDirectory', [address]], ['writeFile', [address, Buffer.from('x')]], ['delete', [address]], ['rename', [address, editor.api.Uri.parse(address + '.other')]]]) {
    const error = await files.provider[name](...argument).then(() => null, (caught) => caught);
    check(error instanceof editor.api.FileSystemError && error.code === 'NoPermissions', `${name} is refused, with the error the editor has for that`);
  }
  check(files.provider.watch(address, { recursive: false, excludes: [] }) instanceof editor.api.Disposable, 'nothing is watched, and watching is answered');
  let changed = 0;
  files.provider.onDidChangeFile(() => changed++);
  check(changed === 0, 'nothing of what the server provides is said to change');

  // The editor puts such a document in the extension's language by its name: the manifest asks for its own wherever a
  // name is "… [something].cs", the shape this has. The extension changes the language of nothing — of such a document
  // opened as anything else too, which a setting of the editor's could bring: changed, the editor would change it back
  // from the name as soon as it made the document anew, and the C# extension would take each new one.
  check(asNamed(NAMED).test(decodeURIComponent(address.path).slice(1)), `named as the manifest asks for the language (${decodeURIComponent(address.path)})`);
  const set = state.languagesSet.length;
  for (const languageId of [METADATA_LANGUAGE, 'csharp']) {
    const opened = stub.document('ListBox [Avalonia.Controls].cs', source, languageId, 1, address.toString());
    editor.fire('open', opened);
    check(opened.languageId === languageId && state.languagesSet.length === set, `opened as ${languageId}, left as it is`);
  }
});

step('a question the server cannot answer is nothing to show and a line in the output; one given up on is told to the server', async () => {
  // A question that goes wrong other than by the server refusing it — made to happen where the client hands the
  // question over, as it does when the server goes while a question is in flight.
  const document = theDocument();
  const method = 'textDocument/hover';
  const request = LanguageClient.prototype.request;
  LanguageClient.prototype.request = function (name, params, token) {
    return name === method ? Promise.reject(new Error(`The language server is not running (${name}).`)) : request.call(this, name, params, token);
  };
  try {
    check((await state.hoverProvider.provider.provideHover(document, place(at('<ListBox') + 3))) === null, 'a hover that cannot be answered is no hover');
  } finally {
    LanguageClient.prototype.request = request;
  }
  check(state.output.includes(`The language server is not running (${method}).`), 'and why is a line in the output of the extension');

  // Given up on by the editor: the server is told so for each kind of question, and nothing is said of it here —
  // nothing went wrong.
  const onTheList = place(at('<ListBox') + 3);
  const onList = place(offsetOf(text, '@ref="List"') + '@ref="List"'.lastIndexOf('List')); // the [State] List, where it is written
  const questions = [
    ['hover', (token) => state.hoverProvider.provider.provideHover(document, onTheList, token)],
    ['definition', (token) => state.definitionProvider.provider.provideDefinition(document, onTheList, token)],
    ['references', (token) => state.referenceProvider.provider.provideReferences(document, onTheList, { includeDeclaration: true }, token)],
    ['document highlight', (token) => state.highlightProvider.provider.provideDocumentHighlights(document, onTheList, token)],
    ['signature help', (token) => state.signatureHelpProvider.provider.provideSignatureHelp(document, onTheList, token)],
    ['the outline', (token) => state.symbolProvider.provider.provideDocumentSymbols(document, token)],
    ['rename', (token) => state.renameProvider.provider.prepareRename(document, onList, token)],
    ['what a renaming comes to', (token) => state.renameProvider.provider.provideRenameEdits(document, onList, 'Names', token)],
  ];
  for (const [kind, question] of questions) {
    const lines = state.output.split('\n').length;
    const cancellations = sent('$/cancelRequest').length;
    const ask = asking();
    const answer = question(ask.token);
    ask.giveUp();
    check((await answer) === null, `${kind}: a question given up on comes back as nothing`);
    await until(`the server to be told to give up on ${kind}`, () => sent('$/cancelRequest').length === cancellations + 1);
    check(state.output.split('\n').length === lines, `${kind}: and nothing is said of it in the output`);
  }
});

step('where else a name is written is asked of the server, and given to the editor as it answered', async () => {
  const provider = state.referenceProvider.provider;
  const document = state.documents.find((one) => one.uri.toString() === uri);
  // The last time a name is in a piece of text.
  const named = (source, piece, name) => offsetOf(source, piece) + piece.lastIndexOf(name);
  const atList = named(text, '@ref="List"', 'List');

  // With the declaration, as the editor asks with the view's setting: where the file declares it, and where it writes it.
  // The rest of the project may write it too, in C#: those files are the demo's own, so only the places of this
  // file are told apart from the others.
  const both = await provider.provideReferences(document, place(atList), { includeDeclaration: true });
  const declared = named(text, 'ListBox? List', 'List');
  const here = (places) => places.filter((place) => place.uri.toString() === uri);
  check(both?.length >= 2 && both.every((place) => place instanceof editor.api.Location), "places, each a Location of the editor's");
  // In the order of the file: where it writes it, in the markup, then where it declares it, in @code.
  check(here(both).length === 2 && same(here(both)[0].range, range(atList, atList + 4)), 'where the file writes it');
  check(same(here(both)[1].range, range(declared, declared + 4)), 'and where it declares it');
  check(both.every((place) => place.uri.scheme === 'file'), 'all of them in files');
  check(sent('textDocument/references').at(-1).params.context.includeDeclaration === true, 'asked of the server with that setting');

  // Without it: the places it is written only.
  const written = await provider.provideReferences(document, place(atList), { includeDeclaration: false });
  check(written?.length === both.length - 1 && here(written).length === 1 && same(here(written)[0].range, range(atList, atList + 4)), 'without the declaration, when the editor asks without it');
  check(sent('textDocument/references').at(-1).params.context.includeDeclaration === false, 'asked of the server as the editor asks');

  // A member of a type the project declares in C#: its declaration in the .cs file is among the places, as a file on disk.
  const title = await provider.provideReferences(document, place(named(text, '@row.Title', 'Title')), { includeDeclaration: true });
  const todo = path.join(root, 'demo', 'Arazor.Demo', 'Models', 'TodoItem.cs');
  const declaration = fs.readFileSync(todo, 'utf8');
  const atDeclaration = declaration.indexOf('public string Title') + 'public string '.length;
  const there = positionIn(declaration, atDeclaration);
  check(title.some((place) => place.uri.fsPath === todo && same(place.range, { start: there, end: positionIn(declaration, atDeclaration + 5) })), 'a member of a type of the project: where the .cs file declares it is among the places');
  check(title.every((place) => place.uri.scheme === 'file'), 'all of them in files');

  // Nothing where nothing is named: said with null, as a provider that has nothing says it.
  check((await provider.provideReferences(document, place(at('十万行')), { includeDeclaration: true })) === null, 'nothing for text');
  check(state.referenceProvider.selector.language === 'arazor', 'for Arazor documents');
});

step('the places of a name in its own file are marked while the cursor is on it', async () => {
  const provider = state.highlightProvider.provider;
  const document = state.documents.find((one) => one.uri.toString() === uri);
  const named = (source, piece, name) => offsetOf(source, piece) + piece.lastIndexOf(name);
  const atList = named(text, '@ref="List"', 'List');
  const declared = named(text, 'ListBox? List', 'List');

  const marks = await provider.provideDocumentHighlights(document, place(atList));
  const read = editor.api.DocumentHighlightKind.Read;
  check(marks?.length === 2 && marks.every((mark) => mark instanceof editor.api.DocumentHighlight && mark.kind === read), 'where the file declares it and where it writes it, as marks that read the name');
  check(same(marks[0].range, range(atList, atList + 4)) && same(marks[1].range, range(declared, declared + 4)), 'in the order of the file');
  check(sent('textDocument/documentHighlight').at(-1).params.textDocument.uri === uri, 'asked of the server for the document');

  // The row of a @template: where the directive names it, and each place the file uses it.
  const row = await provider.provideDocumentHighlights(document, place(named(text, '@row.Title', 'row')));
  const used = ['@template="row"', '@row.Done', '@row.Title'].map((piece) => range(named(text, piece, 'row'), named(text, piece, 'row') + 3));
  check(row?.length === 3 && row.every((mark) => mark.kind === read), 'the row of a @template: three places, each a mark that reads the name');
  check(row.every((mark, index) => same(mark.range, used[index])), 'where the directive names it, and where it is used, in the order of the file');
  check((await provider.provideDocumentHighlights(document, place(at('十万行')))) === null, 'nothing for text');
  check(state.highlightProvider.selector.language === 'arazor', 'for Arazor documents');
});

// --- completion ---

// What the editor is asked after typing `next`: the document becomes it, the cursor is at its end (or at `cursor`),
// and what the extension offers there comes back. The document stays as typed for the next ask.
const theDocument = () => state.documents.find((one) => one.uri.toString() === uri);
const spot = (source, offset) => {
  const before = source.slice(0, offset);
  return { line: before.split('\n').length - 1, character: offset - (before.lastIndexOf('\n') + 1) };
};
const over = (source, from, to) => ({ start: spot(source, from), end: spot(source, to) });
// A token as the editor hands one to a provider, with the way of the editor's to say the answer is not waited for:
// said first, then whoever listens is told.
const asking = () => {
  const listeners = [];
  const token = { isCancellationRequested: false, onCancellationRequested: (listener) => (listeners.push(listener), { dispose() {} }) };
  return {
    token,
    giveUp: () => (token.isCancellationRequested = true, listeners.forEach((listener) => listener())),
  };
};
async function typed(next, cursor = next.length) {
  change(next, theDocument().version + 1, [{ text: next }]);
  const at = spot(next, cursor);
  const offered = await state.completionProvider.provider.provideCompletionItems(theDocument(), new editor.api.Position(at.line, at.character), asking().token);
  return offered;
}

step('completion: a tag begun is offered the tags of the project and of Avalonia', async () => {
  const source = '<StackPanel>\n    <Lis';
  const offered = await typed(source);
  check(state.completionProvider.selector.language === 'arazor', 'for Arazor documents');
  check(JSON.stringify(state.completionProvider.triggerCharacters) === JSON.stringify(manifest.contributes.languages[0].completionProvider.triggerCharacters), 'asking at once after the characters the manifest names');
  check(manifest.contributes.configurationDefaults === undefined, "without changing the editor's own settings for the language");
  const listBox = offered.find((item) => item.label === 'ListBox');
  check(listBox !== undefined && listBox.kind === editor.api.CompletionItemKind.Class, 'ListBox, as a class');
  check(listBox.insertText instanceof editor.api.SnippetString && listBox.insertText.value === 'ListBox>$0</ListBox>', 'it comes as a pair, the cursor to go between the two');
  check(listBox.command === undefined, 'and nothing is asked for after it');
  check(same(listBox.range, over(source, source.indexOf('Lis'), source.length)), 'in place of what is typed of the name');
  check(listBox.documentation instanceof editor.api.MarkdownString && listBox.documentation.value.includes('class Avalonia.Controls.ListBox'), 'with what it is');
  const asked = sent('textDocument/completion').at(-1).params;
  check(asked.textDocument.uri === uri && asked.position.line === 1 && asked.position.character === 8, 'asked of the server for the document, where the cursor is');

  // A "<" and nothing of a name yet: everything there is.
  const all = await typed('<StackPanel>\n    <ListBox />\n    <');
  const counter = all.find((item) => item.label === 'Counter');
  check(counter !== undefined && counter.detail === 'Counter.arazor', "the project's own component is offered too, with the file it comes from");
  const control = all.find((item) => item.label === 'ListBox');
  check(all.indexOf(counter) < all.indexOf(control) && counter.sortText < control.sortText, "the project's components before Avalonia's controls");
  check(all.every((item) => item.label !== 'TopLevel' && item.label !== 'AdornerLayer' && item.label !== 'ArazorHost'), 'not what cannot be a tag');
});

step('completion: in a tag come the attributes, and the directives where the build takes them', async () => {
  let source = '<StackPanel>\n    <ListBox Height="10" ';
  let offered = await typed(source);
  check(offered.find((item) => item.label === 'Height') === undefined, 'what is written already is not offered again');
  check(offered.some((item) => item.label === 'Width'), 'another property is');
  check(offered.every((item) => item.label !== 'Bounds' && item.label !== 'Parent'), 'not what has no setter to assign');

  source = '<StackPanel>\n    <ListBox Height="10" W';
  offered = await typed(source);
  const width = offered.find((item) => item.label === 'Width');
  check(width !== undefined && width.kind === editor.api.CompletionItemKind.Property, 'Width, as a property');
  check(width.insertText instanceof editor.api.SnippetString && width.insertText.value === 'Width="$1"$0', 'an attribute comes with its value, the cursor to go inside it');
  check(width.command === undefined, 'a size is typed into it: nothing is asked for after it');
  check(same(width.range, over(source, source.indexOf(' W') + 1, source.length)), 'in place of what is typed of the name');
  check(width.documentation instanceof editor.api.MarkdownString && width.documentation.value.includes('double Width { get; set; }'), 'with the property behind it');
  check(offered.every((item) => item.label !== 'Bounds' && item.label !== 'Parent'), 'not what has no setter to assign');

  // What asks for a list: the command the editor runs once the item is in, which asks the editor for its list where the cursor is.
  source = '<StackPanel>\n    <ListBox Height="10" HorizontalAlig';
  offered = await typed(source);
  const alignment = offered.find((item) => item.label === 'HorizontalAlignment');
  check(alignment?.command?.command === 'arazor.suggestValue', "an attribute whose value is picked from a list asks for the list once it's in");
  const suggest = state.commands.get('arazor.suggestValue');
  check(typeof suggest === 'function', 'the command is one the extension answers');
  const askedBefore = state.asked.length;
  suggest();
  await new Promise((done) => setTimeout(done, 20));
  check(state.asked.length === askedBefore + 1 && state.asked.at(-1).name === 'editor.action.triggerSuggest', "it asks the editor for its list, a moment after the item is in");
  // Asked with nothing of Arazor's to show, the editor shows words of the document instead: so it is asked only where there is a list.
  check((await typed('<StackPanel>\n    <ListBox Height="10" Name')).find((item) => item.label === 'Name')?.command === undefined, 'not for an attribute whose value is written, not picked');

  source = '<StackPanel>\n    <ListBox @';
  offered = await typed(source);
  const labels = offered.map((item) => item.label);
  check(['@ref', '@template', '@onDoubleTapped', '@bind'].every((label) => labels.includes(label)), 'the directives, the events, and the binding of the control');
  check(!labels.includes('@key') && !labels.includes('@slot'), 'not where the build does not take them');
  check(offered.find((item) => item.label === '@autofocus').insertText === '@autofocus', 'a flag without a value');
  check(offered.find((item) => item.label === '@autofocus').command === undefined, 'and so nothing asked for after it');
  check(offered.find((item) => item.label === '@content')?.command?.command === 'arazor.suggestValue', 'a directive whose value is one of a list asks for the list too');
  check(offered.find((item) => item.label === '@onDoubleTapped')?.command === undefined, 'not one whose value is a handler, written');
  check(offered.find((item) => item.label === '@onDoubleTapped').kind === editor.api.CompletionItemKind.Event, 'an event, as an event');

  source = '<StackPanel>\n    <ListBox Grid.';
  offered = await typed(source);
  check(offered.some((item) => item.label === 'Grid.Row') && offered.every((item) => item.label.startsWith('Grid.')), 'after "Grid." the attached properties of Grid, written with it');
});

step('completion: in the value of an attribute comes what a literal of its type can be', async () => {
  let source = '<StackPanel>\n    <ListBox HorizontalAlignment="C';
  let offered = await typed(source);
  const center = offered.find((item) => item.label === 'Center');
  check(center !== undefined && center.kind === editor.api.CompletionItemKind.EnumMember, 'Center, as a member of the enum');
  check(center.insertText === 'Center', 'the value alone, between quotes that are typed already');
  check(same(center.range, over(source, source.indexOf('"C') + 1, source.length)), 'in place of what is typed of the value');

  source = '<StackPanel>\n    <ListBox HorizontalAlignment=';
  offered = await typed(source);
  check(offered.find((item) => item.label === 'Center')?.insertText === '"Center"', 'the quotes come with it when they are not typed yet');
});

step('completion: the C# written in a value is offered what means something there', async () => {
  // The document as an editor has it while a value is being written: the markup, then the file's @code block, and
  // the cursor in the markup, before it.
  const head = '@using Arazor.Demo.Models\n\n';
  const page = (markup) => head + markup + '\n\n@code {\n    public ListBox? List { get; set; }\n\n    public ReactiveList<TodoItem> Rows { get; } = new();\n}\n';
  const writing = (markup) => typed(page(markup), (head + markup).length);
  const cursor = (markup) => (head + markup).length;

  // After an "@" in the value of an attribute: the members of the component, as the C# compiler made them of what
  // the file says; the types in scope; the words of the language.
  const markup = "<StackPanel>\n    <TextBlock Text=\"@";
  let offered = await writing(markup);
  const rows = offered.find((item) => item.label === 'Rows');
  check(rows !== undefined && rows.kind === editor.api.CompletionItemKind.Property, 'a member of the component, as a property');
  check(rows.detail === 'ReactiveList<TodoItem>', 'with what it holds, as the compiler says of it');
  check(same(rows.range, over(page(markup), cursor(markup), cursor(markup))), 'in place of nothing, where the cursor is');
  check(rows.insertText === 'Rows' && rows.command === undefined, 'the name alone, and nothing asked for after it');
  check(offered.find((item) => item.label === 'List')?.kind === editor.api.CompletionItemKind.Property, 'another member');
  check(offered.find((item) => item.label === 'TodoItem')?.detail === 'Arazor.Demo.Models.TodoItem', 'a type of the project, with where it comes from');
  check(offered.find((item) => item.label === 'int')?.kind === editor.api.CompletionItemKind.Struct, 'a type of the language, by the word it is written with');
  check(offered.find((item) => item.label === 'Int32') === undefined, 'and not by the name the runtime gives it');
  check(offered.find((item) => item.label === 'new')?.kind === editor.api.CompletionItemKind.Keyword, 'a word of the language');
  check(offered.every((item) => !item.label.startsWith('__')), "and nothing of what Arazor made up for the component's class");
  const asked = sent('textDocument/completion').at(-1).params;
  check(asked.textDocument.uri === uri && asked.position.line === 3 && asked.position.character === 22, 'asked of the server for the document, where the cursor is');

  // The list does not say what each item is about: what a thousand of them with their documentation would cost.
  // It is asked for the one the editor shows.
  check(rows.documentation === undefined, 'the list comes without it');
  const shown = await state.completionProvider.provider.resolveCompletionItem(rows, asking().token);
  check(shown === rows, 'the item the editor has, told more');
  const resolve = sent('completionItem/resolve').at(-1).params;
  check(resolve.label === 'Rows' && Number.isInteger(resolve.data?.document) && Number.isInteger(resolve.data?.number), 'asked of the server about it, by what the server sent with it');
  check(shown.documentation instanceof editor.api.MarkdownString && /ReactiveList<Arazor.Demo.Models.TodoItem> [\w.]*Rows \{ get; \}/.test(shown.documentation.value), 'with how it is declared, as it is in the project');

  // A name typed: only what it is the beginning of, and the whole word is what the item goes in place of.
  const begun = '<StackPanel>\n    <TextBlock Text="@Ro';
  offered = await writing(begun);
  // Only what it is the beginning of, whatever the case it was typed in; the whole word is what the item goes in place of.
  check(offered.length > 0 && offered.every((item) => item.label.toLowerCase().startsWith('ro')), 'only what is the beginning of a name typed');
  check(offered[0].label === 'Rows' && same(offered[0].range, over(page(begun), cursor(begun) - 2, cursor(begun))), 'a member of the component before the types, in place of the whole word');

  // After a dot: what stands before it has.
  offered = await writing('<StackPanel Spacing="6">\n    <TextBlock Text="@Rows.');
  check(['Count', 'Add', 'Version'].every((label) => offered.some((item) => item.label === label)), 'after a dot, the members of what stands before it');
  check(offered.find((item) => item.label === 'Count')?.detail === 'int', 'a property, with what it holds');
  check(offered.find((item) => item.label === 'Add')?.detail === 'void Add(TodoItem item)', 'a method, as it is called, with the type it is made with');
  check(offered.every((item) => !item.label.startsWith('__')), 'not what Arazor made up for it');

  // In text after an "@", the same names, and a block of Arazor begins too.
  check((await writing('<StackPanel Spacing="6">\n    @Ro')).some((item) => item.label === 'Rows'), 'a member of the component in text too');
  offered = await writing('<StackPanel Spacing="6">\n    @');
  const block = offered.find((item) => item.label === 'foreach');
  check(block?.kind === editor.api.CompletionItemKind.Keyword && block.insertText instanceof editor.api.SnippetString && block.insertText.value === 'foreach (var $1 in $2) {$0}',
    'right after an "@" in text, a block begins, with the cursor where the first thing to write is');

  // An item of the markup's came whole with what it is: the server is not asked about it.
  const before = sent('completionItem/resolve').length;
  const listBox = (await typed('<StackPanel>\n    <Lis')).find((item) => item.label === 'ListBox');
  check((await state.completionProvider.provider.resolveCompletionItem(listBox, asking().token)) === listBox && sent('completionItem/resolve').length === before,
    "an item of the markup's is not asked about: it came with what it is");
});

step('completion: the C# written in @code is offered what means there, and nothing where a name is declared', async () => {
  // A file whose markup is done, with what is being written in its @code after its members.
  const file = (written) => '@using Arazor.Demo.Models\n\n<StackPanel />\n\n@code {\n    public ListBox? List { get; set; }\n\n    public ReactiveList<TodoItem> Rows { get; } = new();\n\n' + written;

  let offered = await typed(file('private int Presses() { return '));
  check(['Rows', 'List', 'new', 'int', 'Math'].every((label) => offered.some((item) => item.label === label)), 'in a statement: the members of the component, the words, the types');
  check(['if', 'foreach', 'return', 'var'].every((label) => offered.some((item) => item.label === label && item.kind === editor.api.CompletionItemKind.Keyword)), 'and the words that begin a statement, where statements are written');

  // After a dot in the C#: in place of nothing, behind the dot.
  const dotted = file('private int Presses() { return Rows.');
  offered = await typed(dotted);
  check(['Count', 'Add', 'Version'].every((label) => offered.some((item) => item.label === label)), 'after a dot, the members of what stands before it');
  check(same(offered.find((item) => item.label === 'Count').range, over(dotted, dotted.length, dotted.length)), 'in place of nothing, behind the dot');

  // Where a type is written: the types, not the members, nor the words that begin a statement.
  offered = await typed(file('private '));
  check(['int', 'ListBox', 'TodoItem', 'static', 'void'].every((label) => offered.some((item) => item.label === label)), 'after the modifiers of a member: a type, or another modifier');
  check(offered.every((item) => item.label !== 'Rows'), 'and not a member of the component');
  check(['if', 'return'].every((label) => !offered.some((item) => item.label === label)), 'nor a word that begins a statement');

  // Where a name is being declared nothing is offered for it, nor in a comment, nor in a string.
  check((await typed(file('private int ste'))) === null, 'not for a name being declared');
  check((await typed(file('    // '))) === null, 'not in a comment');
  check((await typed(file('private int Presses() {\n        var s = "a'))) === null, 'not in a string');

  // The document is left as the checks after this one have it.
  change(text, theDocument().version + 1, [{ text }]);
});

step('completion: what needs a @using line to mean anything comes with it', async () => {
  // A control whose namespace no file sees: offered as a tag once three letters are typed, behind the tags in scope,
  // with the line that brings it in scope at the top of the file, which has none.
  const tag = '<StackPanel>\n    <Ell';
  let offered = await typed(tag);
  const ellipse = offered.find((item) => item.label === 'Ellipse');
  check(ellipse !== undefined && ellipse.detail === 'Avalonia.Controls.Shapes' && ellipse.kind === editor.api.CompletionItemKind.Class, 'a control of a namespace no file sees, told by where it is');
  check(ellipse.insertText.value === 'Ellipse>$0</Ellipse>' && same(ellipse.range, over(tag, tag.length - 3, tag.length)), 'as a tag begun is: a pair, in place of the letters typed');
  const line = ellipse.additionalTextEdits;
  check(Array.isArray(line) && line.length === 1 && line[0] instanceof editor.api.TextEdit && line[0].newText === '@using Avalonia.Controls.Shapes\n' && same(line[0].range, range(0, 0)),
    'with the @using line, at the top of the file');
  // Behind the tags in scope: among what the same letters begin, one that is in scope comes first, and needs nothing.
  const both = await typed('<StackPanel>\n    <Con');
  const inside = both.find((item) => item.label === 'ContentControl');
  const outside = both.find((item) => item.label === 'ContentPresenter');
  check(inside !== undefined && outside?.detail === 'Avalonia.Controls.Presenters', 'the same letters begin a tag in scope and one outside');
  check(both.indexOf(outside) > both.indexOf(inside) && outside.additionalTextEdits?.length === 1, 'the one from outside comes behind');
  check(inside.additionalTextEdits === undefined, 'the one in scope needs nothing');

  // Less than three letters: nothing from outside, the list being long.
  const few = await typed('<StackPanel>\n    <Li');
  check(few?.some((item) => item.label === 'ListBox') && few.every((item) => item.label !== 'Line' && item.additionalTextEdits === undefined), 'not until three letters are typed');

  // A type that is not in scope, where the C# is written.
  const expression = '<StackPanel>\n    <TextBlock Text="@Stri';
  offered = await typed(expression);
  const builder = offered.find((item) => item.label === 'StringBuilder');
  check(builder !== undefined && builder.detail === 'System.Text.StringBuilder' && builder.insertText === 'StringBuilder', 'a type that is not in scope, told by where it is');
  check(builder.additionalTextEdits?.length === 1 && builder.additionalTextEdits[0].newText === '@using System.Text\n' && same(builder.additionalTextEdits[0].range, range(0, 0)), 'with the @using line');
  check(offered.indexOf(builder) > offered.findLastIndex((item) => !item.additionalTextEdits), 'behind everything that is in scope');
  check(offered.find((item) => item.label === 'string')?.additionalTextEdits === undefined, 'and nothing of the kind with what is in scope');

  // Behind the last @using of a file that has them, ended as its lines are.
  const usings = '@using Arazor.Demo.Models\n@using System.Linq\n\n<StackPanel>\n    <TextBlock Text="@Stri';
  offered = await typed(usings);
  const second = offered.find((item) => item.label === 'StringBuilder');
  const behind = offsetOf(usings, '@using System.Linq') + '@using System.Linq'.length + 1;
  check(second.additionalTextEdits?.length === 1 && second.additionalTextEdits[0].newText === '@using System.Text\n' && same(second.additionalTextEdits[0].range, over(usings, behind, behind)), 'behind the last @using of the file, on its own line');
  // And once the namespace is in scope, it is offered as any type in scope is, with nothing else.
  offered = await typed('@using System.Text\n\n<StackPanel>\n    <TextBlock Text="@Stri');
  check(offered.find((item) => item.label === 'StringBuilder')?.additionalTextEdits === undefined, 'nothing of the kind once the namespace is in scope');

  // On a @using line itself: the namespaces, behind the keyword, and one part of the name at a time.
  offered = await typed('@using ');
  check(offered.find((item) => item.label === 'System')?.insertText === 'System' && offered.some((item) => item.label === 'Arazor'), 'the namespaces, behind the keyword');
  offered = await typed('@using Sys');
  check(offered?.length === 1 && offered[0].label === 'System', 'what the letters typed begin, and nothing else');
  // The part being written is what an item goes in place of, whole.
  let source = '@using System.Te';
  offered = await typed(source);
  const typed_ = offsetOf(source, 'System.Te') + 'System.'.length;
  check(offered?.length === 1 && offered[0].label === 'Text' && offered[0].insertText === 'Text' && same(offered[0].range, over(source, typed_, typed_ + 2)), 'the next part of the name, in place of what is typed of it');
  // A line is ended with a ";" where the file's lines are: written with the part when the name ends with it, and put
  // behind the name otherwise.
  source = '@using System.Te;\n';
  const closed = await typed(source, source.length - 2);
  check(closed?.length === 1 && closed[0].label === 'Text' && closed[0].insertText === 'Text' && closed[0].additionalTextEdits === undefined, 'and is left as it is where the line has its ";" already');
  source = '@using System;\n@using System.Te';
  offered = await typed(source);
  const part = offered.find((item) => item.label === 'Text');
  check(part?.insertText === 'Text;' && same(part.range, over(source, offsetOf(source, 'System.Te') + 'System.'.length, source.length)) && part.additionalTextEdits === undefined,
    'a ";" is written with the name where the file\'s lines end with one');
  source = '@using System;\n@using System.Text';
  const whole = offsetOf(source, 'System.Text');
  offered = await typed(source, whole + 3);
  const system = offered.find((item) => item.label === 'System');
  check(system?.insertText === 'System' && same(system.range, over(source, whole, whole + 'System'.length)), 'a part in the middle of the name, in place of the whole part, of which some is typed');
  check(system?.additionalTextEdits?.length === 1 && same(system.additionalTextEdits[0].range, over(source, source.length, source.length)) && system.additionalTextEdits[0].newText === ';',
    'with the ";" behind the name, where the line has none');

  // The document is left as the checks after this one have it.
  change(text, theDocument().version + 1, [{ text }]);
});

step('renaming: what is to be renamed is asked first, and what it comes to is given to the editor as an edit', async () => {
  const provider = state.renameProvider.provider;
  const document = theDocument();
  // The last time a name is in a piece of text.
  const named = (source, piece, name) => offsetOf(source, piece) + piece.lastIndexOf(name);
  const atList = named(text, '@ref="List"', 'List');
  const declared = named(text, 'ListBox? List', 'List');
  // What a provider says by throwing, as the editor shows it.
  const failure = (promise) => promise.then(() => null, (error) => error);

  // A name of the file's own C#: the range the editor puts its box around, and the name to edit.
  // By the name the editor asks it by when F2 is pressed (not the word under the cursor): said by the stand-in to be asked at all.
  check(state.renameProvider.supportsResolving === true, 'asked by the editor what is to be renamed, as a provider that can say is');
  const spot = await provider.prepareRename(document, place(atList), asking().token);
  check(spot !== null && same(spot.range, range(atList, atList + 4)) && spot.placeholder === 'List', 'the range of the name, and the name');
  const asked = sent('textDocument/prepareRename').at(-1).params;
  check(asked.textDocument.uri === uri && asked.position.line === position(atList).line && asked.position.character === position(atList).character, 'asked of the server, for the document and where the cursor is');
  // Nothing where nothing is named.
  check((await provider.prepareRename(document, place(at('十万行')), asking().token)) === null, 'nothing to rename on text');

  // A name an assembly declares is not to be renamed: said by an error that says why, which the editor shows where
  // the cursor is.
  const refused = await failure(provider.prepareRename(document, place(at('<ListBox') + 3), asking().token));
  check(refused instanceof Error && refused.message.startsWith('“ListBox” 是引用的程序集里的名字'), `refused with why, as the server said it (${refused?.message})`);
  check(refused.message === wire.received.filter((message) => message.error && message.method === undefined).at(-1).error.message, 'the reason alone, without the name of the request');

  // What renaming it comes to: the edits in the document the editor has, as the editor's own text edits.
  const edit = await provider.provideRenameEdits(document, place(atList), 'Names');
  // The rest of the project may write it too, in C#: those files are the demo's own, so the places of this file are
  // told apart from the others, which come by where they are on disk.
  // By its address: what the editor has open under that address is edited, and nothing is told of it by the document itself.
  check(edit instanceof editor.api.WorkspaceEdit && editsFor(edit, uri) !== null && edit.entries().every(([where]) => where.scheme === 'file'), "an edit of the editor's, with the document the editor has open among its entries, by its address");
  const edits = editsFor(edit, uri);
  check(edits.length === 2 && edits.every((one) => one instanceof editor.api.TextEdit && one.newText === 'Names'), 'the declaration and the use');
  check(same(edits[0].range, range(atList, atList + 4)) && same(edits[1].range, range(declared, declared + 4)), 'in the order of the file');
  check(sent('textDocument/rename').at(-1).params.newName === 'Names', 'asked of the server with the new name');

  // A name that may not take the new one: refused before anything is changed, with why.
  for (const [name, why] of [['Rows', '已经有一个叫 Rows 的成员'], ['1x', '不是合法的 C# 名字'], ['class', '是 C# 的关键字']]) {
    const error = await failure(provider.provideRenameEdits(document, place(atList), name));
    check(error instanceof Error && error.message.includes(why), `"${name}" is refused, saying why (${error?.message})`);
  }
  check(state.output.includes('已经有一个叫 Rows 的成员') && state.output.includes('是 C# 的关键字'), 'and each is a line in the output of the extension');

  // A component is named as its file is: its tags everywhere, and its file with them.
  const next = text.replace('    <TextBlock Text="十万行', '    <Counter />\n    <TextBlock Text="十万行');
  const looked = (version) => shown().length === 0 && publishes().at(-1)?.version === version && publishes().at(-1).diagnostics.length === 0;
  change(next, document.version + 1, [{ text: next }]);
  await until('the document with the component in it to be looked at', () => looked(document.version + 1));
  const component = await provider.provideRenameEdits(theDocument(), place(offsetOf(next, '<Counter') + 1), 'Tally');
  const here = component ? editsFor(component, uri) : null;
  check(here?.length === 1 && here[0].newText === 'Tally' && same(here[0].range, over(next, offsetOf(next, '<Counter') + 1, offsetOf(next, '<Counter') + 8)), 'the tag in the document the editor has');
  const main = component ? editsFor(component, editor.api.Uri.file(path.join(where, 'MainView.arazor')).toString()) : null;
  check(main !== null && main.length >= 1 && main.every((one) => one.newText === 'Tally'), 'the tag in a file that is not open, by where it is on disk');
  const renamed = component.renames;
  check(renamed.length === 1 && renamed[0][0].toString() === uriOfOther && renamed[0][1].fsPath === path.join(where, 'Tally.arazor'), 'and its file, named as its tags are');
  check(state.renameProvider.selector.language === 'arazor', 'for Arazor documents');

  // Back to what the steps after are written against.
  change(text, theDocument().version + 1, [{ text }]);
  await until('the document as it was to be looked at', () => looked(theDocument().version));
});

step('code actions: what takes a squiggle away is asked of the server, and given to the editor as actions under their diagnostics', async () => {
  const { selector, metadata, provider } = state.codeActionProvider;
  check(selector.language === 'arazor' && metadata?.providedCodeActionKinds?.length === 1 && metadata.providedCodeActionKinds[0] === editor.api.CodeActionKind.QuickFix, 'for Arazor documents, offering quick fixes');
  // A property the type does not have — the nearest one is offered — and an attribute written twice — taking the second away is.
  const next = text.replace('    <TextBlock Text="十万行', '    <TextBlock Foregroud="Red" Text="十万行').replace(' Height="300"', ' Height="300" Width="1" Width="2"');
  const version = theDocument().version + 1;
  change(next, version, [{ text: next }]);
  await until('ARZ0006 and ARZ0002 to be shown for the document', () => publishes().at(-1)?.version === version && shown().some((diagnostic) => diagnostic.code === 'ARZ0006') && shown().some((diagnostic) => diagnostic.code === 'ARZ0002'));
  const document = theDocument();
  // The editor asks for the line the cursor is on, with what it shows there.
  const lineOf = (source, piece) => positionIn(source, source.indexOf(piece)).line;
  const line = (source, number) => new editor.api.Range(number, 0, number, source.split('\n')[number].length);
  const over = (source, piece) => ({ start: positionIn(source, source.indexOf(piece)), end: positionIn(source, source.indexOf(piece) + piece.length) });
  const asked = () => sent('textDocument/codeAction').at(-1).params;

  const actions = await provider.provideCodeActions(document, line(next, lineOf(next, 'Foregroud')), { diagnostics: shown() }, asking().token);
  check(Array.isArray(actions) && actions.length === 1 && actions[0] instanceof editor.api.CodeAction, "the server's fixes as actions of the editor's");
  const [action] = actions ?? [];
  check(action?.title === '改成 Foreground' && action.kind?.value === 'quickfix', `called as the server called it, a quick fix (${action?.title})`);
  check(asked().textDocument.uri === uri && same(asked().range, wholeLine(next, lineOf(next, 'Foregroud'))), 'asked of the server for the document and the range the editor asked for');
  check(Array.isArray(asked().context?.diagnostics), 'as the protocol has it asked');
  // The diagnostic the action takes away: the one the editor shows, in every part the editor tells one by.
  const said = shown().find((diagnostic) => diagnostic.code === 'ARZ0006');
  const [carried] = action.diagnostics ?? [];
  check(action.diagnostics?.length === 1 && carried instanceof editor.api.Diagnostic, 'one diagnostic, of the editor\'s own');
  check(carried !== undefined && same(carried.range, said.range) && carried.message === said.message && carried.severity === editor.api.DiagnosticSeverity.Error && carried.source === said.source && carried.code === said.code, 'the one shown in the editor: where, what, how bad, who says it, its code');
  // What choosing it comes to: the name in this document, and nothing else.
  const edits = action.edit instanceof editor.api.WorkspaceEdit ? action.edit.entries() : [];
  check(edits.length === 1 && edits[0][0].toString() === uri && edits[0][1].length === 1 && edits[0][1][0] instanceof editor.api.TextEdit && edits[0][1][0].newText === 'Foreground' && same(edits[0][1][0].range, over(next, 'Foregroud')), 'an edit of the editor\'s for this document: the nearest name over the misspelt one');
  check(withEdits(next, edits[0]?.[1] ?? []) === next.replace('Foregroud', 'Foreground'), 'and nothing else changed');

  // The attribute written twice: the second gone, with the blank before it.
  const again = await provider.provideCodeActions(document, line(next, lineOf(next, 'Width="2"')), { diagnostics: shown() }, asking().token);
  const [second] = again ?? [];
  const gone = second?.edit instanceof editor.api.WorkspaceEdit ? second.edit.entries() : [];
  check(again?.length === 1 && second.title === '删掉第二次写的 Width' && second.diagnostics?.length === 1 && second.diagnostics[0].code === 'ARZ0002', 'under the diagnostic of the attribute, as the server named it');
  check(gone.length === 1 && gone[0][1].length === 1 && gone[0][1][0].newText === '' && withEdits(next, gone[0]?.[1] ?? []) === next.replace(' Width="2"', ''), 'taking the second away, and the blank before it');

  // Where nothing is underlined, nothing is offered; nor for a document that is not Arazor's.
  check((await provider.provideCodeActions(document, line(next, 1), { diagnostics: [] }, asking().token)) === undefined, 'nothing offered where nothing is wrong');
  check((await provider.provideCodeActions(stub.document(sample, next, 'plaintext', version), line(next, lineOf(next, 'Foregroud')), { diagnostics: [] }, asking().token)) === undefined, 'nothing for a document of another language');

  // Back to what the steps after are written against.
  const back = version + 1;
  change(text, back, [{ text }]);
  await until('the document as it was to be looked at', () => shown().length === 0 && publishes().at(-1)?.version === back);
});

step('formatting: how the document should be laid out is asked of the server, and given to the editor as text edits, by the editor\'s settings', async () => {
  check(state.formattingProvider?.selector.language === 'arazor' && state.rangeFormattingProvider?.selector.language === 'arazor', 'for Arazor documents');
  // Two lines not at the depth they lie at; the rest as it should be.
  const next = text.replace('    <TextBlock Text="十万行', '  <TextBlock Text="十万行').replace('        <CheckBox', '    <CheckBox');
  const version = theDocument().version + 1;
  change(next, version, [{ text: next }]);
  await until('the document to be looked at', () => publishes().at(-1)?.version === version && shown().length === 0);
  const document = theDocument();
  const options = { tabSize: 4, insertSpaces: true };
  const asked = (method) => sent(method).at(-1).params;

  const edits = await state.formattingProvider.provider.provideDocumentFormattingEdits(document, options, asking().token);
  const from = (edit) => offsetIn(next, edit.range.start);
  check(Array.isArray(edits) && edits.length === 2 && edits.every((edit) => edit instanceof editor.api.TextEdit && edit.range instanceof editor.api.Range), 'a text edit for each line that is not as it should be, of the editor\'s own');
  check([...edits].sort((one, other) => from(one) - from(other)).every((edit) => positionIn(next, from(edit)).character === 0), 'each from the start of its line');
  check(withEdits(next, edits) === text, 'which lay the document out as it is written in the check');
  check(asked('textDocument/formatting').textDocument.uri === uri && asked('textDocument/formatting').options.tabSize === 4 && asked('textDocument/formatting').options.insertSpaces === true && asked('textDocument/formatting').range === undefined, 'asked of the server with the settings of the editor, for the whole document');

  // The editor's settings are what the server indents by.
  const narrow = await state.formattingProvider.provider.provideDocumentFormattingEdits(document, { tabSize: 2, insertSpaces: true }, asking().token);
  check(withEdits(next, narrow) === text.split('\n').map((line) => line.replace(/^ +/, (spaces) => ' '.repeat(spaces.length / 2))).join('\n'), 'indented by two where the editor says two');
  check(asked('textDocument/formatting').options.tabSize === 2, 'asked with two');

  // A selection: the lines it touches, each as it would be in the whole; the rest is not touched.
  const of = (piece) => positionIn(next, next.indexOf(piece)).line;
  const selection = new editor.api.Range(of('<CheckBox'), 0, of('<CheckBox'), next.split('\n')[of('<CheckBox')].length);
  const part = await state.rangeFormattingProvider.provider.provideDocumentRangeFormattingEdits(document, selection, options, asking().token);
  check(Array.isArray(part) && part.length === 1 && same(part[0].range, wholeLine(next, of('<CheckBox'))) && withEdits(next, part) === next.replace('    <CheckBox', '        <CheckBox'), 'only the line of the selection, as the whole would have it');
  const askedOfRange = asked('textDocument/rangeFormatting');
  check(askedOfRange.textDocument.uri === uri && askedOfRange.options.tabSize === 4 && same(askedOfRange.range, { start: selection.start, end: selection.end }), 'asked of the server for the document, the selection and the settings');
  const whole = await state.rangeFormattingProvider.provider.provideDocumentRangeFormattingEdits(document, new editor.api.Range(0, 0, next.split('\n').length - 1, 0), options, asking().token);
  check(withEdits(next, whole) === text, 'a selection over all of it comes to what formatting the document does');

  // A document of another language is not touched, whatever its selection.
  check((await state.formattingProvider.provider.provideDocumentFormattingEdits(stub.document(sample, next, 'plaintext', version), options, asking().token)) === undefined, 'nothing for a document of another language');
  check((await state.rangeFormattingProvider.provider.provideDocumentRangeFormattingEdits(stub.document(sample, next, 'plaintext', version), selection, options, asking().token)) === undefined, 'the same of a selection');

  // Back to what the steps after are written against; which is as it should be, and so has nothing to change.
  const back = version + 1;
  change(text, back, [{ text }]);
  await until('the document as it was to be looked at', () => shown().length === 0 && publishes().at(-1)?.version === back);
  check((await state.formattingProvider.provider.provideDocumentFormattingEdits(theDocument(), options, asking().token)) === undefined, 'what is as it should be is left alone: nothing to do');
  check((await state.rangeFormattingProvider.provider.provideDocumentRangeFormattingEdits(theDocument(), new editor.api.Range(0, 0, text.split('\n').length - 1, 0), options, asking().token)) === undefined, 'the same of a selection');
});

step('completion: nothing is offered where nothing is written, and giving up is told to the server', async () => {
  check((await typed('<StackPanel>\n    剩余 ')) === null, 'not in text');
  check((await typed('<StackPanel>\n</StackPanel>', 13)) === null, 'not in a closing tag');

  // Typing on: the editor gives up waiting for the answer, and the server is told to give up computing it.
  const source = '<StackPanel>\n    <Lis';
  change(source, theDocument().version + 1, [{ text: source }]);
  const cancellations = sent('$/cancelRequest').length;
  const ask = asking();
  const at = spot(source, source.length);
  const answer = state.completionProvider.provider.provideCompletionItems(theDocument(), new editor.api.Position(at.line, at.character), ask.token);
  ask.giveUp();
  check((await answer) === null, 'a request given up on comes back as nothing');
  await until('the server to be told to give up', () => sent('$/cancelRequest').length === cancellations + 1);

  // The document is left as the checks after this one have it.
  change(text, theDocument().version + 1, [{ text }]);
});

// --- signature help and the outline ---

// What the editor asks once `next` is typed, with the cursor where "|" stands in it: the document becomes it, and
// where the cursor is comes back. The document stays as typed for the next ask.
async function typedWithCursor(next) {
  const cursor = next.indexOf('|');
  const source = next.replace('|', '');
  change(source, theDocument().version + 1, [{ text: source }]);
  return spot(source, cursor);
}

step('signature help: the ways of calling what the cursor is in the arguments of are asked of the server, and given to the editor as it answered', async () => {
  const provider = state.signatureHelpProvider.provider;
  const askAt = async (source) => {
    const at = await typedWithCursor(source);
    return provider.provideSignatureHelp(theDocument(), new editor.api.Position(at.line, at.character), asking().token);
  };
  const help = await askAt('<StackPanel>\n    <TextBlock Text="@Math.Max(1,|2)" />\n</StackPanel>\n');
  check(help instanceof editor.api.SignatureHelp && help.signatures.length === 1 && help.signatures[0] instanceof editor.api.SignatureInformation, 'the way of calling it, once');
  check(help?.signatures?.[0]?.label === 'int Math.Max(int val1, int val2)', 'as the server says it', help?.signatures?.[0]?.label);
  check(help.activeSignature === 0 && help.activeParameter === 1, 'in its second parameter, where the cursor is');
  check(help.signatures[0].parameters.every((parameter) => parameter instanceof editor.api.ParameterInformation) && help.signatures[0].parameters.map((parameter) => parameter.label).join('|') === 'int val1|int val2', 'each parameter, named as in the signature');
  const asked = sent('textDocument/signatureHelp').at(-1).params;
  check(asked.textDocument.uri === uri && asked.position.line === 1 && asked.position.character === '    <TextBlock Text="@Math.Max(1,'.length, 'asked of the server for the document, where the cursor is');
  // In the code block as in an expression; nothing where the cursor is in no arguments.
  const inCode = await askAt('<StackPanel />\n\n@code {\n    private int Scale(int by) => Math.Max(by,|1);\n}\n');
  check(inCode?.signatures?.[0]?.label === 'int Math.Max(int val1, int val2)' && inCode.activeParameter === 1, 'in the code block as in an expression');
  check((await askAt('<StackPanel />\n\n@code {\n    private int Scale(|int by) => 1;\n}\n')) === null, 'nothing where the cursor is in no arguments');
  check(state.signatureHelpProvider.selector.language === 'arazor', 'for Arazor documents');
  check(JSON.stringify(state.signatureHelpProvider.triggerCharacters) === JSON.stringify(['(', ',']), 'asking at once after "(" and ","');
  check(state.signatureHelpProvider.triggerCharacters.every((character) => manifest.contributes.languages[0].signatureHelpProvider.triggerCharacters.includes(character)), 'the characters the manifest names');
});

step('the outline of a document is asked of the server, and given to the editor as a tree as it answered', async () => {
  const provider = state.symbolProvider.provider;
  const source = '<StackPanel>\n    @if (Ok) {\n        <TextBlock Text="@Title" />\n    }\n</StackPanel>\n\n@code {\n    [State] private int count = 0;\n    [Param] public string Title { get; set; } = "";\n    private bool Ok() => count > 0;\n}\n';
  change(source, theDocument().version + 1, [{ text: source }]);
  const outline = await provider.provideDocumentSymbols(theDocument(), asking().token);
  const page = outline?.[0];
  check(page instanceof editor.api.DocumentSymbol && page.name === path.basename(sample, '.arazor') && page.kind === editor.api.SymbolKind.Class, 'the document is a class, named as its file', page?.name);
  check(same(page.range, over(source, 0, source.length)) && same(page.selectionRange, over(source, source.indexOf('StackPanel'), source.indexOf('StackPanel') + 10)), 'over the whole file, its name selected where the root element is');
  check(outline.length === 1 && page.children.map((child) => child.name).join('|') === '@if (Ok)|count|Title|Ok', 'its blocks in the markup, then the members of its code, in the order of the file', page?.children?.map((child) => child.name).join('|'));
  const block = page.children[0];
  check(block.kind === editor.api.SymbolKind.Object && block.children.length === 1 && block.children[0].name === '@if (Ok)', 'a block, with its branches in it');
  check(same(block.range, over(source, source.indexOf('@if'), source.indexOf('    }\n</StackPanel>') + 5)), 'from its "@" to the "}" of its last branch');
  const count = page.children[1];
  check(count.kind === editor.api.SymbolKind.Field && count.detail === '[State] int' && same(count.selectionRange, over(source, source.indexOf('int count') + 4, source.indexOf('int count') + 9)), 'a member: what it is, said by its attributes and its type, its name selected');
  check(page.children[2].kind === editor.api.SymbolKind.Property && page.children[3].kind === editor.api.SymbolKind.Method, 'a property and a method');
  check(sent('textDocument/documentSymbol').at(-1).params.textDocument.uri === uri, 'asked of the server for the document');
  check(state.symbolProvider.selector.language === 'arazor', 'for Arazor documents');
});

step('a file that changed on disk is told to the server in one piece', async () => {
  const program = path.join(root, 'demo', 'Arazor.Demo', 'Program.cs');
  const file = editor.api.Uri.file(program);
  const fileUri = file.toString();
  const before = sent('workspace/didChangeWatchedFiles').length;
  for (const watcher of live()) watcher.changed(file);
  const told = await until('the server to be told', () => sent('workspace/didChangeWatchedFiles')[before]);
  check(told.params.changes.length === live().length && told.params.changes.every((change) => change.uri === fileUri && change.type === 2), 'once for each watcher, as a change');
});

step('a setting the server is started with makes it start again', async () => {
  const first = current();
  const firstPid = first._process.pid;
  const toldBefore = publishes().length;
  configure('arazor.dotnetPath', first._args[3]);
  await until('the server to be started again', () => wire.clients.length === 2 && publishes().length > toldBefore);
  check(!alive(firstPid), 'the one before is gone');
  check(sent('shutdown').length === 1 && sent('exit').length === 1, 'shut down the way the protocol says');
  check(sent('textDocument/didOpen').filter((message) => message.params.textDocument.uri === uri).length === 2, 'the document that is open was opened again');
  check(sent('initialize').at(-1).params.initializationOptions.arazor.diagnostics === true, 'with the settings as they are now');
  await until('the files to be watched again', () => received('client/registerCapability').length === 2 && live().length >= patterns());
  check(live().length === patterns(), 'by new watchers: the old ones were let go');
});

step('a server that dies is said, and can be started again from the message', async () => {
  const dead = current();
  const pid = dead._process.pid;
  process.kill(pid, 'SIGKILL');
  const message = await until('the editor to be told', () => state.shown.find((shown) => shown.buttons.includes(RESTART)));
  check(message.type === 'error' && message.text.includes('SIGKILL'), 'an error, saying how it ended');
  check(state.diagnostics.size === 0, 'what it had said is taken back');
  check(live().length === 0, 'the watchers are let go');
  const toldBefore = publishes().length;
  message.choose(RESTART);
  await until('the server to be started again', () => wire.clients.length === 3 && publishes().length > toldBefore);
  check(state.diagnostics.has(uri) && shown().length === 0, 'the documents are looked at again');
  await until('the files to be watched again', () => received('client/registerCapability').length === 3 && live().length === patterns());
  check(state.status.shown === false, 'and nothing is left spinning in the status bar');
});

step('a server that cannot start says why, in a line', async () => {
  const clientsBefore = wire.clients.length;
  const toldBefore = publishes().length;
  // The log the server is asked to keep cannot be: in its place is a folder.
  const log = path.join(storage, 'arazor-language-server.log');
  fs.rmSync(log, { force: true });
  fs.mkdirSync(log);
  await state.commands.get('arazor.restartLanguageServer')();
  const message = await until('the editor to be told', () => state.shown.find((shown) => shown.text.includes('退出了（代码 2）')));
  check(message.type === 'error' && message.buttons.includes(RESTART), 'an error, with the way to start it again');
  check(/ [A-Za-z.]*Exception: /.test(message.text), 'with what ails the server, in a line');
  check(!message.text.includes('\n') && !message.text.includes('   at '), 'and not how it got there');
  fs.rmdirSync(log);
  message.choose(RESTART);
  await until('the server to be started again', () => wire.clients.length === clientsBefore + 2 && publishes().length > toldBefore);
  check(fs.statSync(log).isFile() && fs.statSync(log).size > 3, 'the log is kept again');
});

step('a setting the server is started with starts a server that is not running', async () => {
  process.kill(current()._process.pid, 'SIGKILL');
  await until('the editor to be told', () => state.shown.filter((shown) => shown.text.includes('SIGKILL')).length === 2);
  // The message is left alone: the log turned off is what starts the server again, without it.
  const clientsBefore = wire.clients.length;
  configure('arazor.log', false);
  await until('the server to be started', () => wire.clients.length === clientsBefore + 1 && live().length === patterns());
  check(!current()._args.includes('--log'), 'started as the settings say now');
  configure('arazor.log', true);
  await until('the server to be started with a log again', () => wire.clients.length === clientsBefore + 2 && live().length === patterns());
  check(current()._args.includes('--log'), 'and again as the settings say after that');
});

step('a .arazor file renamed in the editor renames the tags of its component with it', async () => {
  // The file is the editor's to rename: the extension asks what the server says it comes to, and hands the edits back
  // to the editor to make around the renaming. Nothing is renamed in fact here — the files are the user's — so the
  // server is told of the file under its old name again after.
  const before = sent('workspace/willRenameFiles').length;
  const from = editor.api.Uri.file(other);
  const to = editor.api.Uri.file(path.join(where, 'Tally.arazor'));
  editor.fireWaiting('willRename', { files: [{ oldUri: from, newUri: to }] });
  const [edit] = await editor.settled();
  check(sent('workspace/willRenameFiles').length === before + 1 && sent('workspace/willRenameFiles').at(-1).params.files[0].oldUri === uriOfOther && sent('workspace/willRenameFiles').at(-1).params.files[0].newUri === from.toString().replace('Counter.arazor', 'Tally.arazor'),
    'asked of the server, for the file and its new name');
  check(edit instanceof editor.api.WorkspaceEdit && edit.entries().length >= 1, 'what it comes to is handed to the editor as an edit');
  const main = editsFor(edit, editor.api.Uri.file(path.join(where, 'MainView.arazor')).toString());
  check(main !== null && main.length === 1 && main[0].newText === 'Tally', 'the tag of the component in the file that writes it');
  check(edit.renames.length === 0, 'the file itself is not said to be renamed: the editor is renaming it');

  // A file that is not a .arazor one is not asked about.
  const program = editor.api.Uri.file(path.join(root, 'demo', 'Arazor.Demo', 'Program.cs'));
  editor.fireWaiting('willRename', { files: [{ oldUri: program, newUri: editor.api.Uri.file(path.join(root, 'demo', 'Arazor.Demo', 'Program2.cs')) }] });
  await editor.settled();
  check(sent('workspace/willRenameFiles').length === before + 1, 'a file of another kind is not asked about');

  // As the file is still where it was, the server is told it was renamed back.
  editor.fireWaiting('willRename', { files: [{ oldUri: to, newUri: from }] });
  await editor.settled();
  check(sent('workspace/willRenameFiles').at(-1).params.files[0].newUri === uriOfOther, 'and back');
});

step('a file renamed in the editor saves what it changed with it, where nothing was unsaved', async () => {
  // The editor makes the edits said to come with a renaming without saving them, and says the files renamed when it
  // has. What had nothing unsaved in it is saved by the extension then — as the editor saves what its renaming from
  // an editor changes — and what had something unsaved in it is left, with the renaming in it.
  const from = editor.api.Uri.file(other);
  const to = editor.api.Uri.file(path.join(where, 'Tally.arazor'));
  const program = editor.api.Uri.file(path.join(root, 'demo', 'Arazor.Demo', 'Program.cs'));
  const files = { main: path.join(where, 'MainView.arazor'), check: path.join(root, 'demo', 'Arazor.Demo', 'WindowCheck.cs') };
  const addressOf = (file) => editor.api.Uri.file(file).toString();
  const saved = (file) => state.saved.filter((one) => one === addressOf(file)).length;
  // The editor's making of what was said: a document it is in that was not loaded is loaded for it, and each is
  // unsaved after.
  const made = (edit) => {
    for (const [target] of edit.entries()) {
      const there = state.documents.find((one) => one.uri.toString() === target.toString());
      const document = there ?? stub.document(target.fsPath, fs.readFileSync(target.fsPath, 'utf8'), target.path.endsWith('.cs') ? 'csharp' : 'arazor');
      if (there === undefined) open(document);
      document.isDirty = true;
    }
  };
  // Asked of the extension what the renaming comes to, as the editor asks; the editor's making of it is left
  // unsaved, as the editor leaves it.
  const asked = async (oldUri, newUri) => {
    editor.fireWaiting('willRename', { files: [{ oldUri, newUri }] });
    const [edit] = await editor.settled();
    made(edit);
  };
  const renamed = (filesRenamed) => editor.fire('didRename', { files: filesRenamed });
  const mainDocument = stub.document(files.main, fs.readFileSync(files.main, 'utf8'), 'arazor', 5);
  open(mainDocument);

  // Nothing unsaved anywhere: the file that was open, and the one loaded for the edit, are both saved.
  await asked(from, to);
  const checkDocument = state.documents.find((one) => one.uri.fsPath === files.check);
  renamed([{ oldUri: from, newUri: to }]);
  await until('what was clean to be saved', () => saved(files.main) === 1 && saved(files.check) === 1, 5_000);
  check(checkDocument !== undefined && !checkDocument.isDirty && !mainDocument.isDirty, 'what had nothing unsaved in it is saved: the file that was open, and the one loaded for the edit');
  check(sent('textDocument/didSave').at(-1)?.params.textDocument.uri === addressOf(files.main), 'and the server is told of the saving, as of any');

  // Something unsaved already in the file that was open: that one is left as it is, with the renaming in it.
  mainDocument.isDirty = true;
  // (Asked the same way again: nothing is renamed in fact, so the file is where it was for the server too.)
  await asked(from, to);
  renamed([{ oldUri: from, newUri: to }]);
  await until('the one with nothing unsaved to be saved', () => saved(files.check) === 2, 5_000);
  await sleep(50);
  check(mainDocument.isDirty && !checkDocument.isDirty && saved(files.main) === 1, 'and what had something unsaved in it is left, with the renaming in it');

  // Unless the user has said that nothing is to be saved with a renaming.
  state.configuration['files.refactoring.autoSave'] = false;
  mainDocument.isDirty = false;
  await asked(from, to);
  renamed([{ oldUri: from, newUri: to }]);
  await sleep(50);
  check(mainDocument.isDirty && checkDocument.isDirty && saved(files.main) === 1 && saved(files.check) === 2, 'nothing is saved when the settings say so');
  delete state.configuration['files.refactoring.autoSave'];

  // The renaming of other files is not taken for the one said: only what the editor renames as was asked.
  mainDocument.isDirty = false;
  checkDocument.isDirty = false;
  await asked(from, to);
  renamed([{ oldUri: program, newUri: editor.api.Uri.file(path.join(root, 'demo', 'Arazor.Demo', 'Program2.cs')) }]);
  await sleep(50);
  check(mainDocument.isDirty && checkDocument.isDirty && saved(files.main) === 1 && saved(files.check) === 2, 'a renaming of other files saves nothing');

  // What was opened for this is closed; the file is still where it was, so the server is asked of it as it was.
  mainDocument.isDirty = false;
  checkDocument.isDirty = false;
  for (const document of [mainDocument, checkDocument]) {
    state.documents.splice(state.documents.indexOf(document), 1);
    editor.fire('close', document);
  }
});

step('a document that is closed is forgotten', async () => {
  const document = state.documents.find((one) => one.uri.toString() === uri);
  state.documents.splice(state.documents.indexOf(document), 1);
  const closes = sent('textDocument/didClose').length;
  editor.fire('close', document);
  check(!state.diagnostics.has(uri), 'its diagnostics are taken away');
  check(sent('textDocument/didClose').length === closes + 1 && sent('textDocument/didClose').at(-1).params.textDocument.uri === uri, 'and the server is told, once');
});

// The command that runs an app with hot reload. Nothing is run in the check: the terminal is the stand-in's, and what
// it was made to run is what is looked at. The folder that is open is one of the check's own for these steps.
const hotReload = () => state.commands.get('arazor.hotReload')();
const openFolder = (folder) => state.folders.splice(0, state.folders.length, { uri: editor.api.Uri.file(folder), name: path.basename(folder) });
const runs = (terminal) => terminal.shellArgs.at(-1);
const DOTNET = '/opt/dotnet/dotnet'; // set, so that nothing is looked for
const THE_CHOICE = 'Arazor：热重载运行哪个工程？';

step('hot reload runs the one project there is to run under dotnet watch, in a terminal of the editor\'s', async () => {
  const command = manifest.contributes.commands.find((one) => one.command === 'arazor.hotReload');
  check(command?.title === 'Run with Hot Reload' && command.category === 'Arazor', 'the command is in the manifest, as the palette shows it');

  // An application and a library of components, and what a build leaves behind: a copy of the project in bin/, and
  // files named after it in obj/.
  write('App/App.csproj', projectFile(EXE));
  write('App/MainView.arazor', '<TextBlock Text="hi" />\n');
  write('App/bin/Release/net10.0/App.csproj', projectFile(''));
  write('App/obj/App.csproj.nuget.dgspec.json', '{}\n');
  write('Lib/Lib.csproj', projectFile(''));
  write('Lib/Widget.arazor', '<Border />\n');
  state.configuration['arazor.dotnetPath'] = DOTNET;
  openFolder(opened);
  const made = state.terminals.length;
  const said = state.shown.length;
  await hotReload();

  const terminal = state.terminals[made];
  check(state.terminals.length === made + 1, 'one terminal');
  check(terminal.name === 'Arazor 热重载 (App)', 'named for what it does and for the project', terminal.name);
  check(terminal.shellPath === DOTNET, 'it is dotnet that the terminal runs — the one from the setting, as for the language server — and not a shell given a line that would have to be quoted');
  check(JSON.stringify(terminal.shellArgs) === JSON.stringify(['watch', 'run', '--project', path.join(opened, 'App', 'App.csproj')]), 'with dotnet watch on the project that can be run, its path as it is', JSON.stringify(terminal.shellArgs));
  check(terminal.shown === 1, 'and the terminal is shown');
  check(state.picks.length === 0 && state.shown.length === said, 'nothing is asked and nothing is said: there is one project to run');

  // Asked for again while it runs: that terminal is shown, and no second watch is started on the project.
  await hotReload();
  check(state.terminals.length === made + 1 && terminal.shown === 2, 'asked for again while it runs, the terminal is shown and nothing is started twice');

  // The terminal is gone (the user closed it, or dotnet watch ended): asked for again, it is started again.
  editor.closeTerminal(terminal);
  await hotReload();
  check(state.terminals.length === made + 2 && runs(state.terminals[made + 1]) === runs(terminal) && state.picks.length === 0, 'and once the terminal is gone, the project is run again in a new one');
  editor.closeTerminal(state.terminals[made + 1]);
});

step('hot reload: of several projects to run, the one of the document that has the focus, else what the user chooses, asked once', async () => {
  // Two more that can be run: one with markup, one without. The one without is not offered: it is not what an
  // Arazor app is started for. What the step before left on disk is still there.
  write('Other/Other.csproj', projectFile('    <OutputType>Exe</OutputType>\n'));
  write('Other/Views/Home.arazor', '<Border />\n');
  write('Tool/Tool.csproj', projectFile('    <OutputType>Exe</OutputType>\n'));
  const app = path.join(opened, 'App', 'App.csproj');
  const other = path.join(opened, 'Other', 'Other.csproj');
  const tool = path.join(opened, 'Tool', 'Tool.csproj');
  const made = state.terminals.length;
  const picks = state.picks.length;
  const offered = () => state.picks[state.picks.length - 1];

  // Nothing has the focus, and nothing was chosen before: asked. Both are offered, in the order of their paths, by
  // where they are from the folder that is open, with the folder itself said.
  state.activeEditor = undefined;
  let asking = hotReload();
  await until('the projects to be offered', () => state.picks.length === picks + 1, 5_000);
  check(offered().items.map((one) => one.label).join(' ') === 'App/App.csproj Other/Other.csproj', 'the projects that can be run and have markup, in the order of their paths', offered().items.map((one) => one.label).join(' '));
  check(offered().items.every((one) => one.description === path.dirname(one.path) && one.path === path.join(opened, one.label)), 'each by its path from the folder that is open, and with its folder');
  check(offered().options?.title === THE_CHOICE && typeof offered().options.placeHolder === 'string', 'asked in so many words', offered().options?.title);
  // Dismissed: nothing is run.
  offered().choose(undefined);
  await asking;
  check(state.terminals.length === made && state.picks.length === picks + 1, 'dismissed: nothing is run');

  // Asked for again: asked again, as nothing was chosen. Chosen: run.
  asking = hotReload();
  await until('the projects to be offered again', () => state.picks.length === picks + 2, 5_000);
  offered().choose(offered().items.find((one) => one.label === 'App/App.csproj'));
  await asking;
  const inApp = state.terminals[made];
  check(state.terminals.length === made + 1 && runs(inApp) === app, 'what was chosen is run');
  // And asked for again: not asked, the choice is kept for as long as the editor is open. The terminal is shown.
  await hotReload();
  check(state.picks.length === picks + 2 && inApp.shown === 2, 'asked for again, what was chosen is run without asking again');
  editor.closeTerminal(inApp);
  await hotReload();
  check(state.picks.length === picks + 2 && state.terminals.length === made + 2 && runs(state.terminals[made + 1]) === app, 'in a new terminal when the one before is gone');
  editor.closeTerminal(state.terminals[made + 1]);

  // A document of another one of them has the focus: that one, over what was chosen.
  const home = path.join(opened, 'Other', 'Views', 'Home.arazor');
  state.activeEditor = { document: stub.document(home, fs.readFileSync(home, 'utf8')) };
  await hotReload();
  const inOther = state.terminals[made + 2];
  check(state.terminals.length === made + 3 && runs(inOther) === other && state.picks.length === picks + 2, 'the project of the document that has the focus is run, without asking');
  editor.closeTerminal(inOther);

  // What was chosen is gone, and there are two others: asked again. (The tool has markup now.)
  fs.rmSync(path.join(opened, 'App'), { recursive: true, force: true });
  write('Tool/Tool.arazor', '<Border />\n');
  state.activeEditor = undefined;
  asking = hotReload();
  await until('the projects to be offered once the one chosen is gone', () => state.picks.length === picks + 3, 5_000);
  check(offered().items.map((one) => one.label).join(' ') === 'Other/Other.csproj Tool/Tool.csproj', 'asked again, for what there is now', offered().items.map((one) => one.label).join(' '));
  offered().choose(offered().items.find((one) => one.label === 'Tool/Tool.csproj'));
  await asking;
  check(state.terminals.length === made + 4 && runs(state.terminals[made + 3]) === tool, 'and what was chosen is run');
});

step('hot reload: a folder of components alone has its library to run; a folder with no project says so', async () => {
  // A folder opened on the library alone: no OutputType says it can be run, and it is all there is with markup.
  const picks = state.picks.length;
  const made = state.terminals.length;
  openFolder(path.join(opened, 'Lib'));
  await hotReload();
  check(state.terminals.length === made + 1 && runs(state.terminals[made]) === path.join(opened, 'Lib', 'Lib.csproj') && state.picks.length === picks, 'the library is what is run, without asking');

  // A folder with no project in it: said, and nothing is started.
  const empty = fs.mkdtempSync(path.join(os.tmpdir(), 'arazor-check-nothing-'));
  openFolder(empty);
  fs.rmSync(empty, { recursive: true, force: true });
  const said = state.shown.length;
  await hotReload();
  check(state.terminals.length === made + 1 && state.shown.length === said + 1, 'nothing is started, and something is said');
  const warning = state.shown[said];
  check(warning.type === 'warning' && warning.text.includes('.csproj') && warning.text.startsWith('Arazor：'), 'a warning, saying what was not found', warning.text);

  // What was open before, and the dotnet that was looked for.
  openFolder('/workspace');
  delete state.configuration['arazor.dotnetPath'];
});

step('stopping the extension stops the server', async () => {
  const pid = current()._process.pid;
  const shutdowns = sent('shutdown').length;
  await extension.deactivate();
  check(sent('shutdown').length === shutdowns + 1 && sent('exit').at(-1) !== undefined, 'shut down the way the protocol says');
  check(!alive(pid), 'and the process is gone');
  check(live().length === 0, 'the watchers are let go');
  // Twice killed, once kept from starting: no other error was shown.
  const errors = state.shown.filter((shown) => shown.type === 'error');
  check(errors.length === 3 && errors.filter((error) => error.text.includes('SIGKILL')).length === 2 && errors.filter((error) => error.text.includes('代码 2')).length === 1, 'nothing went wrong that was not made to');
});

function report() {
  const count = (messages) => {
    const counts = new Map();
    for (const message of messages) {
      const key = message.method ?? (message.error ? `error ${message.error.code}: ${message.error.message}` : `answer ${message.id}`);
      counts.set(key, (counts.get(key) ?? 0) + 1);
    }
    return [...counts].map(([key, times]) => (times > 1 ? `${key} ×${times}` : key)).join(', ');
  };
  const last = publishes().at(-1);
  const publications = publishes().map((params) => `  version ${params.version}: ${params.diagnostics.length} diagnostics`).join('\n');
  const said = (last?.diagnostics ?? []).map((diagnostic) => `  ${diagnostic.code} ${diagnostic.range.start.line}:${diagnostic.range.start.character}-${diagnostic.range.end.line}:${diagnostic.range.end.character} ${diagnostic.message}`);
  return [
    '',
    `Sent to the server: ${count(wire.sent)}`,
    `Received from the server: ${count(wire.received)}`,
    `Published for the document:`,
    publications,
    ...[...received('textDocument/publishDiagnostics').filter((message) => message.params.uri !== uri)].map((message) => `  for ${message.params.uri}: version ${message.params.version}: ${message.params.diagnostics.length} diagnostics`),
    `The last of them, in full:`,
    ...said,
    'Shown in the window:',
    ...state.shown.map((shown) => `  ${shown.type}: ${shown.text}`),
    'The output of the extension:',
    state.output.trim(),
    '',
  ].join('\n');
}

const started = Date.now();
let failed;
try {
  for (const { name, run } of steps) {
    const begin = Date.now();
    try {
      await run();
      // Whatever else went well, nothing was sent in a shape the protocol does not take.
      check(wire.offences.length === 0, `sent as the protocol asks: ${wire.offences[0]}`);
      console.log(`ok    ${name} (${Date.now() - begin} ms)`);
    } catch (error) {
      console.log(`FAILED ${name}: ${error.message}`);
      throw error;
    }
  }
} catch (error) {
  failed = error;
} finally {
  await extension.deactivate().catch(() => {});
  for (const client of wire.clients) if (alive(client._process.pid)) client._process.kill('SIGKILL');
  fs.rmSync(storage, { recursive: true, force: true });
  fs.rmSync(opened, { recursive: true, force: true });
}

if (failed) {
  console.log(report());
  console.log(`\n${checks - 1} checks passed before "${failed.message}".`);
  process.exit(1);
}
console.log(`\n${checks} checks passed in ${((Date.now() - started) / 1000).toFixed(1)} s.`);
