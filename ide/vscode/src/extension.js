'use strict';

// The Arazor extension. It starts the language server that comes with it, keeps the server in step with the
// editor's documents and settings, and shows what the server says: diagnostics, hover, completion, where a name
// is declared, messages, progress. The protocol itself is in lsp-client.js.

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFile } = require('node:child_process');
const { promisify } = require('node:util');

const vscode = require('vscode');
const { LanguageClient } = require('./lsp-client');

const LANGUAGE = 'arazor';
const SETTINGS = 'arazor';
const RESTART = '重启语言服务';
// Run once an attribute is written with its value: the list of what the value can be opens at the cursor, which is
// between the quotes then. The server sends the name with the item (SuggestValueCommand in Session.cs).
const SUGGEST_VALUE = 'arazor.suggestValue';
// The runtime the server is built for: the first digit of its target framework.
const RUNTIME_MAJOR = 10;
// Typed after one of these, the editor asks for completion at once (on top of asking at the start of a word).
// The manifest says the same for the language, and the server says the same to the editor; tests hold the three together.
const TRIGGERS = ['<', '@', '.', '=', '"', "'", ' '];
// What the protocol counts a completion item as, by number from 1; the editor counts the same names from 0.
const LSP_KINDS = [
  'Text', 'Method', 'Function', 'Constructor', 'Field', 'Variable', 'Class', 'Interface', 'Module', 'Property', 'Unit', 'Value',
  'Enum', 'Keyword', 'Snippet', 'Color', 'File', 'Reference', 'Folder', 'EnumMember', 'Constant', 'Struct', 'Event', 'Operator', 'TypeParameter',
];

const run = promisify(execFile);

let extension;
let diagnostics;
let status;
let output;

let client = null; // the server that is running
// Whether the server that is running was told of the documents the editor has open, and when it will have been.
let ready = true;
let whenReady = Promise.resolve();
let generation = 0; // which start is the current one
let startedWith = {}; // the settings the server was started with
let stopping = false;
let stderrTail = ''; // the last of what the server said on its error output, for when it goes
const registrations = new Map(); // id of a registration of file watching → what it asked to watch
const watchers = new Map(); // id of a registration → the file watchers made for it
const told = new Set(); // the documents the server that is running was told of, each once
// An item of the editor → the item of C# the server sent it for, to ask what it is about when the editor shows it.
const described = new WeakMap();
let diskChanges = [];
let diskTimer = null;

function activate(context) {
  extension = context;
  diagnostics = vscode.languages.createDiagnosticCollection(LANGUAGE);
  status = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 50);
  output = vscode.window.createOutputChannel('Arazor');
  context.subscriptions.push(
    diagnostics,
    status,
    output,
    vscode.languages.registerHoverProvider({ language: LANGUAGE }, { provideHover }),
    vscode.languages.registerDefinitionProvider({ language: LANGUAGE }, { provideDefinition }),
    vscode.languages.registerCompletionItemProvider({ language: LANGUAGE }, { provideCompletionItems, resolveCompletionItem }, ...TRIGGERS),
    vscode.workspace.onDidOpenTextDocument(opened),
    vscode.workspace.onDidChangeTextDocument(changed),
    vscode.workspace.onDidCloseTextDocument(closed),
    vscode.workspace.onDidSaveTextDocument(saved),
    vscode.workspace.onDidChangeConfiguration(configurationChanged),
    vscode.workspace.onDidChangeWorkspaceFolders(foldersChanged),
    vscode.commands.registerCommand('arazor.restartLanguageServer', restart),
    vscode.commands.registerCommand(SUGGEST_VALUE, suggestValue),
  );
  return start();
}

async function deactivate() {
  await stop();
}

// --- the server ---

// Starts the server, or starts it again. Nothing is asked of the server until this has been done: until it is, the
// server does not know the documents the editor has open, and answers about none of them. The editor asks as soon
// as the extension is active, which is while the server is still starting — those questions wait here.
async function start() {
  let tell;
  ready = false;
  whenReady = new Promise((done) => (tell = done));
  try {
    return await starting();
  } finally {
    // A server that did not start lets the questions go too: they are answered with nothing, not left waiting.
    ready = true;
    tell();
  }
}

async function starting() {
  const mine = ++generation;
  stopping = false;
  const settings = vscode.workspace.getConfiguration(SETTINGS);
  startedWith = { dotnetPath: settings.get('dotnetPath') || '', log: settings.get('log') };

  const dotnet = await findDotnet(startedWith.dotnetPath);
  if (mine !== generation) return;
  const server = path.join(extension.extensionPath, 'server', 'Arazor.LanguageServer.dll');
  if (!fs.existsSync(server)) {
    await vscode.window.showErrorMessage(
      'Arazor：扩展目录里没有语言服务（server/Arazor.LanguageServer.dll）。在仓库里运行 sh ide/vscode/scripts/build.sh 重新打包，或者重新安装扩展。');
    return;
  }
  const args = [server, '--stdio', '--dotnet', dotnet];
  if (startedWith.log) {
    const folder = extension.globalStorageUri.fsPath;
    try {
      fs.mkdirSync(folder, { recursive: true });
      args.push('--log', path.join(folder, 'arazor-language-server.log'));
    } catch (error) {
      // A log is for when something does not work; it is no reason for the rest not to.
      output.appendLine(`The log cannot be kept in ${folder}: ${error.message}`);
    }
  }

  const current = new LanguageClient({ command: dotnet, args, log: (line) => output.appendLine(`[${new Date().toLocaleTimeString()}] ${line}`) });
  told.clear();
  client = current;
  stderrTail = '';
  current.onNotification('textDocument/publishDiagnostics', publish);
  current.onNotification('window/showMessage', ({ type, message }) => show(type, message));
  current.onRequest('window/showMessageRequest', ({ type, message, actions }) =>
    show(type, message, (actions ?? []).map((action) => action.title)).then((chosen) => (actions ?? []).find((action) => action.title === chosen) ?? null));
  current.onRequest('workspace/configuration', ({ items }) => items.map(() => ({ diagnostics: diagnosticsWanted() })));
  current.onRequest('window/workDoneProgress/create', () => null);
  current.onRequest('client/registerCapability', register);
  current.onRequest('client/unregisterCapability', unregister);
  current.onNotification('$/progress', progress);
  current.on('stderr', (text) => {
    output.append(text);
    stderrTail = (stderrTail + text).slice(-4000);
  });
  current.on('exit', (how) => gone(mine, how));

  try {
    await current.start({
      processId: process.pid,
      // The server works out the project of a file from where the file is; it makes nothing of the folders.
      rootUri: null,
      capabilities: {
        workspace: {
          configuration: true,
          didChangeConfiguration: { dynamicRegistration: false },
          didChangeWatchedFiles: { dynamicRegistration: true },
        },
        textDocument: {
          synchronization: { didSave: true },
          publishDiagnostics: { versionSupport: true },
          hover: { contentFormat: ['markdown', 'plaintext'] },
          completion: {
            completionItem: { documentationFormat: ['markdown', 'plaintext'] },
          },
        },
        window: { workDoneProgress: true },
      },
      initializationOptions: { arazor: { diagnostics: diagnosticsWanted() } },
      workspaceFolders: (vscode.workspace.workspaceFolders ?? []).map((folder) => ({ uri: folder.uri.toString(), name: folder.name })),
    });
  } catch (error) {
    // Said by `gone`, which runs for a server that does not start too.
    output.appendLine(`The language server did not start: ${error.message}`);
    return;
  }
  if (mine !== generation) {
    await current.stop();
    return;
  }
  // A document that was open before the server was started, or that was opened while it was starting, is told of
  // here unless the event did: a document is opened for the server once.
  for (const document of vscode.workspace.textDocuments) {
    if (!told.has(uriOf(document))) opened(document);
  }
}

async function restart() {
  await stop();
  await start();
}

// Stops the server that is running, to have another or none. What it said stays until the next one says.
async function stop() {
  const current = client;
  client = null;
  stopping = true;
  generation++;
  forgetWatchers();
  hideProgress();
  if (current) await current.stop();
}

function gone(mine, how) {
  if (mine !== generation) return; // a server that was replaced or stopped on purpose
  client = null;
  forgetWatchers();
  hideProgress();
  diagnostics.clear();
  if (stopping) return;
  const why = how.error
    ? `没有启动：${how.error.message}`
    : how.signal
      ? `被信号 ${how.signal} 结束了`
      : `退出了（代码 ${how.code}）`;
  const detail = lastWords(stderrTail);
  output.appendLine(`The language server ${why}.${detail ? `${detail}\n` : ''}`);
  vscode.window.showErrorMessage(`Arazor：语言服务${why}，在它重启之前 .arazor 文件只有语法着色。${detail}`, RESTART).then((chosen) => {
    if (chosen === RESTART) restart();
  });
}

// What the server said last, in a line: a crash says what ails it in the first line of the last thing it
// printed, the lines after being how it got there.
function lastWords(stderr) {
  const last = stderr.trim().split(/\r?\n\s*\r?\n/).at(-1).trim();
  return last ? ` ${last.split(/\r?\n/)[0].trim()}` : '';
}

// The dotnet to run the server with, and for it to ask about projects: the one that is set, else the first
// found that has the runtime the server is built for. The one on the PATH is tried first, then the places
// dotnet is installed by default (the editor may be started without the PATH a shell has).
async function findDotnet(configured) {
  if (configured) return configured;
  const usual = process.platform === 'win32'
    ? [
        path.join(process.env['ProgramFiles'] || 'C:\\Program Files', 'dotnet', 'dotnet.exe'),
        path.join(process.env['LOCALAPPDATA'] || '', 'Microsoft', 'dotnet', 'dotnet.exe'),
      ].filter((candidate) => path.isAbsolute(candidate))
    : ['/usr/local/share/dotnet/dotnet', '/usr/share/dotnet/dotnet', '/usr/lib/dotnet/dotnet', path.join(os.homedir(), '.dotnet', 'dotnet')];
  for (const candidate of ['dotnet', ...usual]) {
    if (candidate !== 'dotnet' && !fs.existsSync(candidate)) continue;
    if (await hasRuntime(candidate)) return candidate;
  }
  // None found with the runtime: the one on the PATH then, and the server says what is missing.
  return 'dotnet';
}

async function hasRuntime(dotnet) {
  try {
    const { stdout } = await run(dotnet, ['--list-runtimes'], { timeout: 10000, windowsHide: true });
    return stdout.split(/\r?\n/).some((line) => {
      const version = /^Microsoft\.NETCore\.App (\d+)\./.exec(line);
      return version !== null && Number(version[1]) >= RUNTIME_MAJOR;
    });
  } catch {
    return false;
  }
}

function diagnosticsWanted() {
  return vscode.workspace.getConfiguration(SETTINGS).get('diagnostics') !== false;
}

function configurationChanged(event) {
  if (!event.affectsConfiguration(SETTINGS)) return;
  const settings = vscode.workspace.getConfiguration(SETTINGS);
  if (startedWith.dotnetPath !== (settings.get('dotnetPath') || '') || startedWith.log !== settings.get('log')) {
    // The server is started with these: one that is running is started again, and one that is not is started.
    // (Fixing the dotnet after the server could not start is done here, not with the command.)
    if (client) restart();
    else start();
    return;
  }
  // What the editor has is pushed; the server takes it from the notification.
  if (client) client.notify('workspace/didChangeConfiguration', { settings: { arazor: { diagnostics: diagnosticsWanted() } } });
}

// --- documents ---

function isArazor(document) {
  return document.languageId === LANGUAGE && document.uri.scheme === 'file';
}

function uriOf(document) {
  return document.uri.toString();
}

function opened(document) {
  if (client && isArazor(document)) {
    told.add(uriOf(document));
    client.notify('textDocument/didOpen', { textDocument: { uri: uriOf(document), languageId: document.languageId, version: document.version, text: document.getText() } });
  }
}

function changed(event) {
  if (!client || !isArazor(event.document)) return;
  // In the order they are to be applied, which is the order the editor gives them in: from the end of the
  // document, each where it was before the edit. A change without a range is the whole text.
  client.notify('textDocument/didChange', {
    textDocument: { uri: uriOf(event.document), version: event.document.version },
    contentChanges: event.contentChanges.map((change) => ({ range: where(change.range), text: change.text })),
  });
}

function closed(document) {
  if (!isArazor(document)) return;
  told.delete(uriOf(document));
  diagnostics.delete(document.uri);
  if (client) client.notify('textDocument/didClose', { textDocument: { uri: uriOf(document) } });
}

function saved(document) {
  // Saving puts on disk what the server reads once the document is closed. It needs no text with it.
  if (client && isArazor(document)) client.notify('textDocument/didSave', { textDocument: { uri: uriOf(document) } });
}

async function provideHover(document, position) {
  if (!client || !isArazor(document)) return null;
  // Asked in the same turn once the server is ready, so that a token given up on right away is seen to be.
  if (!ready) await whenReady;
  let result;
  try {
    result = await client.request('textDocument/hover', { textDocument: { uri: uriOf(document) }, position: at(position) });
  } catch {
    return null; // No answer is no hover; why is in the output of the extension.
  }
  if (!result || !result.contents) return null;
  const contents = [result.contents].flat();
  const markdown = contents.map((content) => (typeof content === 'string' ? content : content.value)).join('\n\n');
  const range = result.range ? document.validateRange(editorRange(result.range)) : undefined;
  return new vscode.Hover(new vscode.MarkdownString(markdown), range);
}

// What can be written where the cursor is. The token of the request goes along: typing on makes the editor give
// up waiting for the answer, and the server is told to give up computing it.
async function provideCompletionItems(document, position, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  let result;
  try {
    result = await client.request('textDocument/completion', { textDocument: { uri: uriOf(document) }, position: at(position) }, token);
  } catch {
    return null; // No answer is no list; why is in the output of the extension.
  }
  // Nothing offered is said with null, as a provider that has nothing says it: the editor then shows no empty list.
  const offered = Array.isArray(result) ? result : result?.items;
  if (!offered || offered.length === 0) return null;
  return offered.map((from) => {
    const item = new vscode.CompletionItem(from.label, vscode.CompletionItemKind[LSP_KINDS[from.kind - 1]] ?? vscode.CompletionItemKind.Text);
    if (from.detail) item.detail = from.detail;
    if (typeof from.documentation?.value === 'string') item.documentation = new vscode.MarkdownString(from.documentation.value);
    if (from.sortText) item.sortText = from.sortText;
    // The place the text goes is said by the server, so that the editor replaces what was typed of the name
    // (and filters by it) and nothing else: a "$1" in the text is where the editor puts the cursor next.
    const range = from.textEdit?.range;
    if (range) item.range = editorRange(range);
    const text = from.textEdit?.newText ?? from.insertText ?? from.label;
    item.insertText = from.insertTextFormat === 2 ? new vscode.SnippetString(text) : text;
    // The server says with the item that what comes next is a choice: an attribute, whose value can be picked.
    if (from.command?.command === SUGGEST_VALUE) item.command = { title: '', command: SUGGEST_VALUE };
    // An item of the C# comes without what it is about, as the list is long: it says what to ask by (resolveCompletionItem).
    if (Number.isInteger(from.data?.document) && Number.isInteger(from.data?.number)) described.set(item, from);
    return item;
  });
}

// What an item of C# is about, for the details the editor shows next to its list. The list does not carry it — a
// thousand items with their documentation — so it is asked for the one item the editor shows, by what the server
// sent with it. An item of the markup's came whole, and is given back as it is.
async function resolveCompletionItem(item, token) {
  const from = described.get(item);
  if (!client || !from) return item;
  if (!ready) await whenReady;
  try {
    const told = await client.request('completionItem/resolve', from, token);
    if (typeof told?.documentation?.value === 'string') item.documentation = new vscode.MarkdownString(told.documentation.value);
  } catch {
    // The item as it came; why is in the output of the extension.
  }
  return item;
}

// Where what is at a position is declared, for F12 and Ctrl+click. The server says one place as a location and
// several as a list of them, as the protocol allows both; the editor takes either from a provider.
async function provideDefinition(document, position) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  let result;
  try {
    result = await client.request('textDocument/definition', { textDocument: { uri: uriOf(document) }, position: at(position) });
  } catch {
    return null; // Nowhere to go is nowhere to go; why is in the output of the extension.
  }
  const places = (Array.isArray(result) ? result : [result]).filter((from) => from?.uri && from.range);
  if (places.length === 0) return null; // As a provider that has nothing says it: the editor then says so itself.
  return places.map((from) => new vscode.Location(vscode.Uri.parse(from.uri), editorRange(from.range)));
}

// Asks the editor for its list where the cursor is. A moment later: by then the item is in, and the cursor is where
// the item puts it.
function suggestValue() {
  setTimeout(() => vscode.commands.executeCommand('editor.action.triggerSuggest'), 0);
}

// What goes to the server is plain JSON, made here: the editor's own Position and Range turn into something
// else to JSON (a Position into an object, a Range into an array of four numbers), and the protocol wants an
// object with a line and a character, and one with a start and an end.

function at(position) {
  return { line: position.line, character: position.character };
}

function where(range) {
  return range ? { start: at(range.start), end: at(range.end) } : undefined;
}

// And what comes from the server is made into what the editor shows.
function editorRange(from) {
  return from ? new vscode.Range(from.start.line, from.start.character, from.end.line, from.end.character) : undefined;
}

function publish(params) {
  const open = vscode.workspace.textDocuments.find((document) => uriOf(document) === params.uri);
  // Diagnostics of a version that is not in the editor any more are not shown: the next ones are on their way.
  if (open && typeof params.version === 'number' && open.version !== params.version) return;
  diagnostics.set(
    vscode.Uri.parse(params.uri),
    (params.diagnostics ?? []).map((from) => {
      const diagnostic = new vscode.Diagnostic(
        editorRange(from.range) ?? new vscode.Range(0, 0, 0, 0),
        from.message,
        from.severity === 2 ? vscode.DiagnosticSeverity.Warning : from.severity === 3 ? vscode.DiagnosticSeverity.Information : vscode.DiagnosticSeverity.Error,
      );
      diagnostic.source = from.source;
      diagnostic.code = from.code && typeof from.code === 'object' ? from.code.value : from.code;
      return diagnostic;
    }),
  );
}

// --- files on disk ---

// The server does not watch files: it asks the editor to watch what matters to it. The editor knows what to
// watch (and what the user told it to leave out).
function register(params) {
  for (const registration of params.registrations ?? []) {
    if (registration.method !== 'workspace/didChangeWatchedFiles') continue;
    const options = registration.registerOptions.watchers ?? [];
    registrations.set(registration.id, options);
    watchers.set(registration.id, watch(options));
  }
  return null;
}

function unregister(params) {
  for (const registration of params.unregisterations ?? []) {
    for (const watcher of watchers.get(registration.id) ?? []) watcher.dispose();
    watchers.delete(registration.id);
    registrations.delete(registration.id);
  }
  return null;
}

function foldersChanged() {
  // A watcher is of one folder: folders that came are watched by watching everything again.
  for (const list of watchers.values()) for (const watcher of list) watcher.dispose();
  watchers.clear();
  for (const [id, options] of registrations) watchers.set(id, watch(options));
}

function watch(options) {
  const created = [];
  // With no folder open, the pattern is taken as it is.
  const folders = vscode.workspace.workspaceFolders?.map((folder) => folder.uri) ?? [undefined];
  for (const option of options) {
    const pattern = typeof option.globPattern === 'string' ? option.globPattern : option.globPattern?.pattern;
    if (!pattern) continue;
    const kind = option.kind ?? 7; // created, changed and deleted
    for (const folder of folders) {
      const watcher = folder
        ? vscode.workspace.createFileSystemWatcher(new vscode.RelativePattern(folder, pattern))
        : vscode.workspace.createFileSystemWatcher(pattern);
      if (kind & 1) watcher.onDidCreate((uri) => changedOnDisk(uri, 1));
      if (kind & 2) watcher.onDidChange((uri) => changedOnDisk(uri, 2));
      if (kind & 4) watcher.onDidDelete((uri) => changedOnDisk(uri, 3));
      created.push(watcher);
    }
  }
  return created;
}

function forgetWatchers() {
  for (const list of watchers.values()) for (const watcher of list) watcher.dispose();
  watchers.clear();
  registrations.clear();
}

// What changed on disk is told in one piece: a build touches many files at once.
function changedOnDisk(uri, type) {
  diskChanges.push({ uri: uri.toString(), type });
  if (diskTimer !== null) return;
  diskTimer = setTimeout(() => {
    diskTimer = null;
    const changes = diskChanges;
    diskChanges = [];
    if (client) client.notify('workspace/didChangeWatchedFiles', { changes });
  }, 100);
}

// --- what the server shows in the window ---

function show(type, message, buttons) {
  const showIt = type === 1 ? vscode.window.showErrorMessage : type === 2 ? vscode.window.showWarningMessage : vscode.window.showInformationMessage;
  return showIt(message, ...(buttons ?? []));
}

function progress(params) {
  if (params.token !== 'arazor-progress') return;
  if (params.value?.kind === 'begin' && params.value.title) {
    status.text = `$(sync~spin) ${params.value.title}`;
    status.show();
  } else if (params.value?.kind === 'end') {
    hideProgress();
  }
}

function hideProgress() {
  status.hide();
  status.text = '';
}

module.exports = { activate, deactivate };
