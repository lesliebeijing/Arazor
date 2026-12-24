'use strict';

// The Arazor extension. It starts the language server that comes with it, keeps the server in step with the
// editor's documents and settings, and shows what the server says: diagnostics, hover, completion, the ways of
// calling what the cursor is in the arguments of, the outline of a document, where a name is declared and where
// else it is written, what renaming it comes to, messages, progress. And it gives the
// editor the documents the server says a definition is in when it is in a referenced assembly. The protocol
// itself is in lsp-client.js. And from a command it runs a project with hot reload, under `dotnet watch`.

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { execFile } = require('node:child_process');
const { promisify } = require('node:util');

const vscode = require('vscode');
const { LanguageClient, RequestError } = require('./lsp-client');

const LANGUAGE = 'arazor';
const SETTINGS = 'arazor';
const RESTART = '重启语言服务';
// Run once an attribute is written with its value: the list of what the value can be opens at the cursor, which is
// between the quotes then. The server sends the name with the item (SuggestValueCommand in Session.cs).
const SUGGEST_VALUE = 'arazor.suggestValue';
// The runtime the server is built for: the first digit of its target framework.
const RUNTIME_MAJOR = 10;
// The scheme of the documents the server provides: the decompiled C# of what is declared in a referenced assembly,
// where a definition lands. They are read-only, and in the editor's own language for them (the manifest's), which no
// extension for C# files takes an interest in — a document with no file behind it would only trouble one.
const METADATA = 'arazor-metadata';
// What the protocol counts a document highlight as, by number: text, read, written. The editor counts the same names from 0.
const HIGHLIGHT_KINDS = [undefined, 'Text', 'Read', 'Write'];
// Typed after one of these, the editor asks for completion at once (on top of asking at the start of a word).
// The manifest says the same for the language, and the server says the same to the editor; tests hold the three together.
const TRIGGERS = ['<', '@', '.', '=', '"', "'", ' ', '('];
// Typed after these, the editor asks for the ways of calling what the cursor is in the arguments of. The server
// says the same to the editor; tests hold the two together.
const SIGNATURE_TRIGGERS = ['(', ','];
// What the protocol counts a symbol as, by number from 1; the editor counts the same names from 0.
const SYMBOL_KINDS = [
  'File', 'Module', 'Namespace', 'Package', 'Class', 'Method', 'Property', 'Field', 'Constructor', 'Enum', 'Interface', 'Function', 'Variable',
  'Constant', 'String', 'Number', 'Boolean', 'Array', 'Object', 'Key', 'Null', 'EnumMember', 'Struct', 'Event', 'Operator', 'TypeParameter',
];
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
// What the last renaming of files said to change with them, and what of it had nothing unsaved when said. Kept until
// the editor says the renaming is done.
let withTheRenaming = null;
// An item of the editor → the item of C# the server sent it for, to ask what it is about when the editor shows it.
const described = new WeakMap();
const decompiled = new Map(); // the address of a document the server provides → its text, the last few asked for
let diskChanges = [];
let diskTimer = null;
// The projects `dotnet watch` runs in, each with the terminal it runs in: asked again for one of them, that terminal
// is shown, not a second watch started.
const watching = new Map();
// The project the user chose when there was more than one to run: asked for again, it is not asked again for as
// long as it is still one. Kept until the editor closes.
let chosen = null;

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
    vscode.languages.registerReferenceProvider({ language: LANGUAGE }, { provideReferences }),
    vscode.languages.registerDocumentHighlightProvider({ language: LANGUAGE }, { provideDocumentHighlights }),
    // The editor asks what is to be renamed through `prepareRename`, and what it comes to through
    // `provideRenameEdits`: a method of another name is never asked for, and never says anything.
    vscode.languages.registerRenameProvider({ language: LANGUAGE }, { prepareRename, provideRenameEdits }),
    // What takes a squiggle away (the bulb next to it), and formatting: of the whole document, or of what is selected.
    vscode.languages.registerCodeActionsProvider({ language: LANGUAGE }, { provideCodeActions }, { providedCodeActionKinds: [vscode.CodeActionKind.QuickFix] }),
    vscode.languages.registerDocumentFormattingEditProvider({ language: LANGUAGE }, { provideDocumentFormattingEdits }),
    vscode.languages.registerDocumentRangeFormattingEditProvider({ language: LANGUAGE }, { provideDocumentRangeFormattingEdits }),
    vscode.languages.registerCompletionItemProvider({ language: LANGUAGE }, { provideCompletionItems, resolveCompletionItem }, ...TRIGGERS),
    vscode.languages.registerSignatureHelpProvider({ language: LANGUAGE }, { provideSignatureHelp }, ...SIGNATURE_TRIGGERS),
    vscode.languages.registerDocumentSymbolProvider({ language: LANGUAGE }, { provideDocumentSymbols }),
    vscode.workspace.registerFileSystemProvider(METADATA, decompiledFiles, {
      // Said by the editor where it says a document cannot be edited.
      isReadonly: new vscode.MarkdownString('这是从引用的程序集里**反编译**出来的代码，不是源码，只读。'),
    }),
    vscode.workspace.onDidOpenTextDocument(opened),
    vscode.workspace.onWillRenameFiles(renaming),
    vscode.workspace.onDidRenameFiles(renamedWithTheFiles),
    vscode.workspace.onDidChangeTextDocument(changed),
    vscode.workspace.onDidCloseTextDocument(closed),
    vscode.workspace.onDidSaveTextDocument(saved),
    vscode.workspace.onDidChangeConfiguration(configurationChanged),
    vscode.workspace.onDidChangeWorkspaceFolders(foldersChanged),
    vscode.commands.registerCommand('arazor.restartLanguageServer', restart),
    vscode.commands.registerCommand(SUGGEST_VALUE, suggestValue),
    vscode.commands.registerCommand('arazor.hotReload', hotReload),
    vscode.window.onDidCloseTerminal(closedTerminal),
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
          references: {},
          documentHighlight: {},
          rename: { prepareSupport: true },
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

// --- hot reload ---

// Project files of the folders that are open, and nowhere what a build or a package manager makes (many a project
// has a copy of itself in bin/, and some have one of their neighbours).
const PROJECT_FILES = '**/*.csproj';
const MARKUP_FILES = '**/*.arazor';
const NOWHERE_MADE = '**/{node_modules,bin,obj,.git}/**';

// Runs a project under `dotnet watch`, in a terminal: a .arazor file saved, the change is in the window at once,
// and when the app has to start again the question is asked right there. What is kept is the runtime's (the README
// of the repository says), and what can be applied without starting again is .NET's.
async function hotReload() {
  const candidates = await projectsToRun();
  // The one the user is in, then the one chosen before, then the only one there is; else the user is asked.
  const active = vscode.window.activeTextEditor?.document.uri.fsPath;
  let project = candidates.find((one) => active !== undefined && inside(active, one.folder))?.path;
  if (project === undefined) project = candidates.find((one) => one.path === chosen)?.path;
  if (project === undefined && candidates.length === 1) project = candidates[0].path;
  if (project === undefined) {
    if (candidates.length === 0) {
      await vscode.window.showWarningMessage('Arazor：打开的文件夹里没有找到 .csproj，没有可以运行的工程。');
      return;
    }
    const picked = await vscode.window.showQuickPick(candidates.map(asPicked), { title: 'Arazor：热重载运行哪个工程？', placeHolder: '选一个工程，dotnet watch 会在终端里运行它' });
    if (picked === undefined) return;
    project = chosen = picked.path;
  }
  const running = watching.get(project);
  if (running) {
    running.show();
    return;
  }
  const dotnet = await findDotnet(vscode.workspace.getConfiguration(SETTINGS).get('dotnetPath') || '');
  // dotnet itself is what the terminal runs: the path to the project goes as an argument, as it is, to any shell.
  const terminal = vscode.window.createTerminal({
    name: `Arazor 热重载 (${path.basename(path.dirname(project))})`,
    shellPath: dotnet,
    shellArgs: ['watch', 'run', '--project', project],
  });
  watching.set(project, terminal);
  terminal.show();
}

function closedTerminal(terminal) {
  for (const [project, open] of watching) {
    if (open === terminal) watching.delete(project);
  }
}

// The projects worth running: those that can be (an executable, as their project file says) and have markup, over
// those of which there is only one of the two. .NET itself is not asked: a project file is enough to read.
async function projectsToRun() {
  const found = (await vscode.workspace.findFiles(PROJECT_FILES, NOWHERE_MADE)).map((uri) => uri.fsPath).sort();
  const markup = (await vscode.workspace.findFiles(MARKUP_FILES, NOWHERE_MADE)).map((uri) => uri.fsPath);
  const ranked = found.map((file) => {
    const folder = path.dirname(file);
    let text = '';
    try {
      text = fs.readFileSync(file, 'utf8');
    } catch {
      // Not readable: it counts as what its name alone says.
    }
    const rank = (/<OutputType>\s*(Exe|WinExe)\s*<\/OutputType>/i.test(text) ? 2 : 0) + (markup.some((one) => inside(one, folder)) ? 1 : 0);
    return { path: file, folder, rank };
  });
  const best = ranked.reduce((most, one) => Math.max(most, one.rank), -1);
  return ranked.filter((one) => one.rank === best);
}

const inside = (file, folder) => file.startsWith(folder + path.sep);

// A project as it is offered: where it is from the folder that is open, and the folder itself.
function asPicked(one) {
  const folder = (vscode.workspace.workspaceFolders ?? []).map((open) => open.uri.fsPath).find((open) => inside(one.path, open));
  return { label: folder === undefined ? one.path : path.relative(folder, one.path), description: one.folder, path: one.path };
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
  // A document the server provides (decompiled C#) is left to the editor: it says what language a document is in by
  // the last of its name, and the manifest asks for this extension's language wherever a name is "… [something].cs" —
  // the shape the server gives them all. Never changed from here: what an extension changes, the editor changes back
  // from the name as soon as it makes the document anew, and the two going back and forth has the C# extension take
  // each new one, again and again.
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

// Asks the server something, with the token of the question: given up on by the editor — the cursor moved on from
// a hover, Escape in the renaming — the server is told to give up on it too. What the server refuses is thrown as
// the error it sent, for who asked to give the editor the reason of. Everything else that goes wrong is null: no
// answer is nothing to show, beyond what the editor says itself when there is no server. What went wrong, refusals
// too, is a line in the output of the extension; a question given up on is not, nothing having gone wrong.
async function ask(method, params, token) {
  try {
    return await client.request(method, params, token);
  } catch (error) {
    if (!token?.isCancellationRequested) output.appendLine(`[${new Date().toLocaleTimeString()}] ${error.message}`);
    if (error instanceof RequestError) throw error;
    return null;
  }
}

async function provideHover(document, position, token) {
  if (!client || !isArazor(document)) return null;
  // Asked in the same turn once the server is ready, so that a token given up on right away is seen to be.
  if (!ready) await whenReady;
  const result = await ask('textDocument/hover', { textDocument: { uri: uriOf(document) }, position: at(position) }, token);
  if (!result || !result.contents) return null;
  const contents = [result.contents].flat();
  const markdown = contents.map((content) => (typeof content === 'string' ? content : content.value)).join('\n\n');
  const range = result.range ? document.validateRange(editorRange(result.range)) : undefined;
  return new vscode.Hover(new vscode.MarkdownString(markdown), range);
}

// The ways of calling what the cursor is in the arguments of, for the editor to show under the line, with the
// parameter the cursor is in. Asked for when "(" or "," is typed.
async function provideSignatureHelp(document, position, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  const result = await ask('textDocument/signatureHelp', { textDocument: { uri: uriOf(document) }, position: at(position) }, token);
  if (!result || !Array.isArray(result.signatures) || result.signatures.length === 0) return null;
  const said = (from) => (typeof from === 'string' ? new vscode.MarkdownString(from) : from ? new vscode.MarkdownString(from.value) : undefined);
  const help = new vscode.SignatureHelp();
  help.signatures = result.signatures.map((from) => {
    const signature = new vscode.SignatureInformation(from.label, said(from.documentation));
    signature.parameters = (from.parameters ?? []).map((parameter) => new vscode.ParameterInformation(parameter.label, said(parameter.documentation)));
    return signature;
  });
  help.activeSignature = result.activeSignature ?? 0;
  help.activeParameter = result.activeParameter ?? 0;
  return help;
}

// What the document holds — the blocks of the markup, the rules, the members of the code — for the editor's
// outline and breadcrumbs, in a tree as the server gives it.
async function provideDocumentSymbols(document, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  const result = await ask('textDocument/documentSymbol', { textDocument: { uri: uriOf(document) } }, token);
  if (!Array.isArray(result) || result.length === 0) return null;
  const symbol = (from) => {
    const item = new vscode.DocumentSymbol(from.name, from.detail ?? '', vscode.SymbolKind[SYMBOL_KINDS[from.kind - 1]] ?? vscode.SymbolKind.Class,
      document.validateRange(editorRange(from.range)), document.validateRange(editorRange(from.selectionRange)));
    item.children = (from.children ?? []).map(symbol);
    return item;
  };
  return result.map(symbol);
}

// What can be written where the cursor is. The token of the request goes along: typing on makes the editor give
// up waiting for the answer, and the server is told to give up computing it.
async function provideCompletionItems(document, position, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  const result = await ask('textDocument/completion', { textDocument: { uri: uriOf(document) }, position: at(position) }, token);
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
    // What else choosing the item writes, elsewhere in the document: the @using line a type not in scope comes with.
    if (Array.isArray(from.additionalTextEdits) && from.additionalTextEdits.length > 0) {
      item.additionalTextEdits = from.additionalTextEdits.filter((edit) => edit?.range).map((edit) => new vscode.TextEdit(editorRange(edit.range), edit.newText ?? ''));
    }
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
  const told = await ask('completionItem/resolve', from, token);
  if (typeof told?.documentation?.value === 'string') item.documentation = new vscode.MarkdownString(told.documentation.value);
  return item;
}

// Where what is at a position is declared, for F12 and Ctrl+click. The server says one place as a location and
// several as a list of them, as the protocol allows both; the editor takes either from a provider.
async function provideDefinition(document, position, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  // Worth waiting for, where the project is still being loaded: the server waits longer for this than for a hover.
  const result = await ask('textDocument/definition', { textDocument: { uri: uriOf(document) }, position: at(position) }, token);
  const places = (Array.isArray(result) ? result : [result]).filter((from) => from?.uri && from.range);
  if (places.length === 0) return null; // As a provider that has nothing says it: the editor then says so itself.
  return places.map((from) => new vscode.Location(vscode.Uri.parse(from.uri), editorRange(from.range)));
}

// Where else what is at a position is written, for Shift+F12 and for peeking at the references. Whether the
// declaration is among them is the editor's to ask, by what the user set in the references view.
async function provideReferences(document, position, context, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  const result = await ask('textDocument/references', {
    textDocument: { uri: uriOf(document) }, position: at(position), context: { includeDeclaration: context.includeDeclaration === true },
  }, token);
  const places = (Array.isArray(result) ? result : [result]).filter((from) => from?.uri && from.range);
  return places.length === 0 ? null : places.map((from) => new vscode.Location(vscode.Uri.parse(from.uri), editorRange(from.range)));
}

// The places of a name in its own file, marked while the cursor is on it.
async function provideDocumentHighlights(document, position, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  const result = await ask('textDocument/documentHighlight', { textDocument: { uri: uriOf(document) }, position: at(position) }, token);
  const marks = (Array.isArray(result) ? result : [result]).filter((from) => from?.range);
  return marks.length === 0 ? null : marks.map((from) => new vscode.DocumentHighlight(editorRange(from.range), vscode.DocumentHighlightKind[HIGHLIGHT_KINDS[from.kind] ?? 'Text']));
}

// --- what takes a squiggle away, and formatting ---

// The fixes of what is underlined in a range (the bulb next to it): each with the diagnostic it takes away, so that
// the editor shows it under that one, and with what choosing it changes in this document.
async function provideCodeActions(document, range, context, token) {
  if (!client || !isArazor(document)) return undefined;
  if (!ready) await whenReady;
  const result = await ask('textDocument/codeAction', {
    textDocument: { uri: uriOf(document) }, range: { start: at(range.start), end: at(range.end) }, context: { diagnostics: [] },
  }, token);
  const offered = (Array.isArray(result) ? result : []).filter((from) => from?.title && from.edit);
  if (offered.length === 0) return undefined;
  const mine = uriOf(document);
  const actions = offered.map((from) => {
    const action = new vscode.CodeAction(from.title, from.kind ? new vscode.CodeActionKind(from.kind) : vscode.CodeActionKind.QuickFix);
    action.edit = workspaceEdit(from.edit, (uri) => uri !== mine);
    // The diagnostic it takes away as the editor shows that one — where, how bad, who says it, its code — so that the
    // editor knows the two are the same.
    action.diagnostics = (from.diagnostics ?? []).map(asDiagnostic);
    return action;
  });
  return actions.filter((action) => action.edit);
}

// "Format Document" and "Format Selection": each line that is not as it should be, with what it should be. The
// editor's own settings — spaces or tabs, how wide — are what the server indents by.
async function provideDocumentFormattingEdits(document, options, token) {
  return formattingEdits(document, null, options, token);
}

async function provideDocumentRangeFormattingEdits(document, range, options, token) {
  return formattingEdits(document, range, options, token);
}

async function formattingEdits(document, range, options, token) {
  if (!client || !isArazor(document)) return undefined;
  if (!ready) await whenReady;
  const params = { textDocument: { uri: uriOf(document) }, options: { tabSize: options.tabSize, insertSpaces: options.insertSpaces } };
  if (range) params.range = { start: at(range.start), end: at(range.end) };
  const result = await ask(range ? 'textDocument/rangeFormatting' : 'textDocument/formatting', params, token);
  const edits = (Array.isArray(result) ? result : []).filter((from) => from?.range);
  return edits.length === 0 ? undefined : edits.map((from) => vscode.TextEdit.replace(editorRange(from.range), from.newText ?? ''));
}

// --- renaming ---

// What would be renamed when the user asks to rename at a position: the range the name is written in, and the name
// to edit in the editor's box. Null where nothing is named there. That a name may not be renamed the server says
// with an error that says why, which goes to the editor as it is: the editor shows it where the cursor is.
async function prepareRename(document, position, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  let spot;
  try {
    // Worth waiting for, where the project is still being loaded: the server waits longer for this than for a hover.
    spot = await ask('textDocument/prepareRename', { textDocument: { uri: uriOf(document) }, position: at(position) }, token);
  } catch (error) {
    throw new Error(error.reason);
  }
  if (!spot?.range) return null;
  return { range: editorRange(spot.range), placeholder: spot.placeholder };
}

// What renaming comes to: the edits in every file that writes the name, and the files renamed with it — a
// component is named as its file is. A name that may not take the new one is refused the same way as above: the
// editor shows why and renames nothing.
async function provideRenameEdits(document, position, newName, token) {
  if (!client || !isArazor(document)) return null;
  if (!ready) await whenReady;
  let result;
  try {
    result = await ask('textDocument/rename', { textDocument: { uri: uriOf(document) }, position: at(position), newName }, token);
  } catch (error) {
    throw new Error(error.reason);
  }
  const edit = workspaceEdit(result);
  return edit === null ? null : edit;
}

// A file renamed in the editor's explorer: the tags of the component it is, and what the C# makes of it, are
// renamed with it. The edits are handed to the editor, which makes them before it renames the file; the file itself
// is the editor's to rename, so nothing is said of it here.
function renaming(event) {
  const files = event.files.filter((file) => file.oldUri.scheme === 'file' && file.oldUri.path.toLowerCase().endsWith('.arazor'));
  if (files.length === 0 || !client) return;
  const old = new Set(files.map((file) => file.oldUri.toString()));
  event.waitUntil((async () => {
    if (!ready) await whenReady;
    // Renamed without its tags where this comes to nothing: why is in the output of the extension.
    const result = await ask('workspace/willRenameFiles', { files: files.map((file) => ({ oldUri: file.oldUri.toString(), newUri: file.newUri.toString() })) }, event.token).catch(() => null);
    const edit = workspaceEdit(result, (uri) => old.has(uri));
    if (edit === null) return undefined;
    // What comes with it is said here for when the editor has renamed: see `renamedWithTheFiles`.
    withTheRenaming = {
      renamed: files.map((file) => file.newUri.toString()),
      changed: edit.entries().map(([uri]) => ({ uri, unsaved: documentAt(uri)?.isDirty === true })),
    };
    return edit;
  })());
}

// The editor has renamed the files, and made the edits said to come with them first — without saving them: what it
// saves is a renaming made from an editor. What had nothing unsaved in it is saved here, as that is; what had
// something unsaved in it is left to the user, with the renaming in it.
function renamedWithTheFiles(event) {
  const said = withTheRenaming;
  withTheRenaming = null;
  if (said === null || !event.files.some((file) => said.renamed.includes(file.newUri.toString()))) return;
  // Unless the user has said that nothing is to be saved for a renaming.
  if (vscode.workspace.getConfiguration('files').get('refactoring.autoSave') === false) return;
  for (const { uri, unsaved } of said.changed) if (!unsaved) saveChanged(uri);
}

// Saves what the editor made in a document. It is unsaved by now unless it was saved since — by the user, or by the
// editor for one who has it save by itself — in which case nothing is done; nor is a document loaded for it, as the
// editor loads any it makes an edit in.
async function saveChanged(uri) {
  const document = documentAt(uri);
  if (document?.isDirty) await document.save().catch(() => {});
}

// The document the editor has loaded under an address; undefined where it has none.
function documentAt(uri) {
  return vscode.workspace.textDocuments.find((one) => one.uri.toString() === uri.toString());
}

// What the server says an edit of the workspace is — { documentChanges: [...] } — as an edit of the editor's. Each
// change is the text edits of one document, or a file to rename; the files `leave` says are left out.
function workspaceEdit(from, leave = () => false) {
  const edit = new vscode.WorkspaceEdit();
  let any = false;
  for (const change of from?.documentChanges ?? []) {
    if (change.kind === 'rename' && change.oldUri && change.newUri) {
      edit.renameFile(vscode.Uri.parse(change.oldUri), vscode.Uri.parse(change.newUri));
      any = true;
    } else if (change.kind === undefined && change.textDocument?.uri && !leave(change.textDocument.uri)) {
      // By its address, and by nothing else: the editor makes the edit in the text of the document it has open under
      // that address, whatever the server was told of it, and in the file on disk of one it has not.
      const target = vscode.Uri.parse(change.textDocument.uri);
      edit.set(target, (change.edits ?? []).filter((from) => from?.range).map((from) => new vscode.TextEdit(editorRange(from.range), from.newText ?? '')));
      any = true;
    }
  }
  return any ? edit : null;
}

// --- the documents the server provides ---

// The editor opens one by its address, as a file of the server's scheme, and asks what is in it here. Read-only:
// the editor refuses an edit in it itself. The text is asked of the server, and kept for the last few documents —
// the editor asks for the same one more than once (what it is, then what is in it).
//
// The editor takes a provider only whole: every one of these is asked for when it is registered, read-only or not, and
// the event too. Nothing changes under the editor, so it is never raised and nothing is watched; what would change
// something is refused, with the error the editor has for that.
const refuses = (what) => async () => {
  throw vscode.FileSystemError.NoPermissions(`这是反编译出来的只读文档，不能${what}。`);
};
const nothingChanged = new vscode.EventEmitter();
const decompiledFiles = {
  onDidChangeFile: nothingChanged.event,
  watch: () => new vscode.Disposable(() => {}),
  async stat(uri) {
    return { type: vscode.FileType.File, ctime: 0, mtime: 0, size: Buffer.byteLength(await decompiledText(uri), 'utf8') };
  },
  async readFile(uri) {
    return Buffer.from(await decompiledText(uri), 'utf8');
  },
  async readDirectory() {
    return [];
  },
  createDirectory: refuses('新建文件夹'),
  writeFile: refuses('写入'),
  delete: refuses('删除'),
  rename: refuses('重命名'),
};

async function decompiledText(uri) {
  const address = uri.toString();
  if (!decompiled.has(address)) {
    let text = '';
    // An empty document where nothing was answered; why is in the output of the extension.
    if (client) {
      const answer = await ask('arazor/metadata', { uri: address }).catch(() => null);
      text = typeof answer?.text === 'string' ? answer.text : '';
    }
    while (decompiled.size >= 16) decompiled.delete(decompiled.keys().next().value);
    decompiled.set(address, text);
  }
  return decompiled.get(address);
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
  diagnostics.set(vscode.Uri.parse(params.uri), (params.diagnostics ?? []).map(asDiagnostic));
}

// What the server says of what is wrong, as a diagnostic of the editor's: where, how bad, who says it, and its code.
function asDiagnostic(from) {
  const diagnostic = new vscode.Diagnostic(
    editorRange(from.range) ?? new vscode.Range(0, 0, 0, 0),
    from.message,
    from.severity === 2 ? vscode.DiagnosticSeverity.Warning : from.severity === 3 ? vscode.DiagnosticSeverity.Information : vscode.DiagnosticSeverity.Error,
  );
  diagnostic.source = from.source;
  diagnostic.code = from.code && typeof from.code === 'object' ? from.code.value : from.code;
  return diagnostic;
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
