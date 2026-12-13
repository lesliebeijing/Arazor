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

if (!fs.existsSync(server)) {
  console.error(`There is no language server in ${extensionRoot}: run sh ide/vscode/scripts/build.sh first.`);
  process.exit(1);
}
// What the extension is made of, as the editor goes by the manifest to find it. Not all of it is run below
// (the grammar and the language configuration are the editor's own), so it is looked for here.
const manifest = JSON.parse(fs.readFileSync(path.join(extensionRoot, 'package.json'), 'utf8'));
const parts = [manifest.main, manifest.contributes.languages[0].configuration, manifest.contributes.grammars[0].path];
const missing = parts.filter((part) => !fs.existsSync(path.join(extensionRoot, part.replace(/^\.\//, ''))));
if (missing.length > 0) {
  console.error(`The manifest of ${extensionRoot} points at what is not there: ${missing.join(', ')}`);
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
  // The project behind them, loaded for real, then the whole of it looked at.
  await until('the project to be in the log', () => /Loaded Arazor\.Demo\.csproj in \d+ ms: \d+ C# files, \d+ \.arazor files, \d+ references/.test(fs.readFileSync(path.join(storage, 'arazor-language-server.log'), 'utf8')));
  await until('what the whole project says of both', () => publishes().length >= 2 && publishes(uriOfOther).length >= 2);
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
  // What is declared in a referenced assembly is nowhere to go to: said with null, as a provider with nothing says it.
  check((await provider.provideDefinition(document, place(at('<ListBox') + 3))) === null, 'nothing for what is declared in a referenced assembly');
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

// --- completion ---

// What the editor is asked after typing `next`: the document becomes it, the cursor is at its end (or at `cursor`),
// and what the extension offers there comes back. The document stays as typed for the next ask.
const theDocument = () => state.documents.find((one) => one.uri.toString() === uri);
const spot = (source, offset) => {
  const before = source.slice(0, offset);
  return { line: before.split('\n').length - 1, character: offset - (before.lastIndexOf('\n') + 1) };
};
const over = (source, from, to) => ({ start: spot(source, from), end: spot(source, to) });
// A token as the editor hands one to a provider, with the way of the editor's to say the answer is not waited for.
const asking = () => {
  const listeners = [];
  return {
    token: { isCancellationRequested: false, onCancellationRequested: (listener) => (listeners.push(listener), { dispose() {} }) },
    giveUp: () => listeners.forEach((listener) => listener()),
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

step('completion: nothing is offered where nothing is written, and giving up is told to the server', async () => {
  check((await typed('<StackPanel>\n    剩余 ')) === null, 'not in text');
  check((await typed('<StackPanel>\n</StackPanel>', 13)) === null, 'not in a closing tag');

  // Typing on: the editor gives up waiting for the answer, and the server is told to give up computing it.
  const source = '<StackPanel>\n    <Lis';
  change(source, theDocument().version + 1, [{ text: source }]);
  const ask = asking();
  const at = spot(source, source.length);
  const answer = state.completionProvider.provider.provideCompletionItems(theDocument(), new editor.api.Position(at.line, at.character), ask.token);
  ask.giveUp();
  check((await answer) === null, 'a request given up on comes back as nothing');
  await until('the server to be told to give up', () => sent('$/cancelRequest').length === 1);

  // The document is left as the checks after this one have it.
  change(text, theDocument().version + 1, [{ text }]);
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

step('a document that is closed is forgotten', async () => {
  const document = state.documents.find((one) => one.uri.toString() === uri);
  state.documents.splice(state.documents.indexOf(document), 1);
  editor.fire('close', document);
  check(!state.diagnostics.has(uri), 'its diagnostics are taken away');
  check(sent('textDocument/didClose').length === 1 && sent('textDocument/didClose')[0].params.textDocument.uri === uri, 'and the server is told, once');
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
}

if (failed) {
  console.log(report());
  console.log(`\n${checks - 1} checks passed before "${failed.message}".`);
  process.exit(1);
}
console.log(`\n${checks} checks passed in ${((Date.now() - started) / 1000).toFixed(1)} s.`);
