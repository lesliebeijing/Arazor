#!/usr/bin/env node

// Checks the grammar with the tokenizer the editor uses (vscode-textmate and vscode-oniguruma, which is how
// VS Code's own is published), on every .arazor file of the demo and on the samples in samples/ next to this
// script, which have in them what the demo has not.
//
//   node ide/vscode/scripts/check-grammar.mjs                      check
//   node ide/vscode/scripts/check-grammar.mjs <file.arazor> ...     check these files instead
//   node ide/vscode/scripts/check-grammar.mjs --tokens <text> ...   and say what each piece of the lines
//                                                                holding <text> is called
//
// A file fails when:
//   - it ends still inside a rule: something began and never ended, and from there on all is colored wrong;
//   - the C# grammar calls a piece of it invalid;
//   - its @code block does not hold to its end: a } of the C# was taken for the one that closes the block.
//
// The C# in a .arazor file is colored by the C# grammar that comes with the editor. It is looked for where
// the editor is installed; --csharp <csharp.tmLanguage.json> says where else. The two packages are installed
// into .textmate/ next to the extension the first time, from the npm registry; nothing of it is kept.

import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const extension = path.resolve(here, '..');
const root = path.resolve(extension, '../..');
const grammarPath = path.join(extension, 'syntaxes', 'arazor.tmLanguage.json');
const packages = ['vscode-textmate@9.4.1', 'vscode-oniguruma@2.0.1'];
const SHOWN = 15; // problems listed per file: one that begins wrong ends wrong all the way

const args = process.argv.slice(2);
const option = (name) => {
  const at = args.indexOf(name);
  if (at < 0) return undefined;
  const value = args[at + 1];
  args.splice(at, 2);
  return value;
};
const csharpPath = findCsharp(option('--csharp'));
const tokensOf = option('--tokens');
const files = args.length > 0 ? args : [...arazorFiles(path.join(root, 'demo')), ...arazorFiles(path.join(here, 'samples'))];

if (files.length === 0) {
  console.error('No .arazor file to check.');
  process.exit(2);
}

// --- the tokenizer ---

const modules = path.join(extension, '.textmate');
if (!fs.existsSync(path.join(modules, 'node_modules', 'vscode-textmate'))) {
  console.log(`Installing ${packages.join(' and ')} into ${path.relative(root, modules)} …`);
  execFileSync(process.platform === 'win32' ? 'npm.cmd' : 'npm', ['install', '--prefix', modules, '--no-audit', '--no-fund', '--no-package-lock', '--loglevel=error', ...packages], { stdio: 'inherit', shell: process.platform === 'win32' });
}
const require = createRequire(path.join(modules, 'package.json'));
const vscodeTextMate = require('vscode-textmate');
const oniguruma = require('vscode-oniguruma');
await oniguruma.loadWASM(fs.readFileSync(path.join(modules, 'node_modules', 'vscode-oniguruma', 'release', 'onig.wasm')));

const registry = new vscodeTextMate.Registry({
  onigLib: Promise.resolve({
    createOnigScanner: (patterns) => new oniguruma.OnigScanner(patterns),
    createOnigString: (text) => new oniguruma.OnigString(text),
  }),
  loadGrammar: async (scopeName) => {
    const file = scopeName === 'source.arazor' ? grammarPath : scopeName === 'source.cs' ? csharpPath : undefined;
    return file ? vscodeTextMate.parseRawGrammar(fs.readFileSync(file, 'utf8'), file) : null;
  },
});
const grammar = await registry.loadGrammar('source.arazor');
const missing = includesOf(grammarPath, 'source.cs#').filter((rule) => !Object.hasOwn(JSON.parse(fs.readFileSync(csharpPath, 'utf8')).repository, rule));
if (missing.length > 0) {
  // Not a word is said by the tokenizer about an include of a rule that is not there: that part is just never colored.
  console.error(`Rules of the C# grammar that are included and not in ${csharpPath}: ${missing.join(', ')}`);
  process.exit(1);
}

// The names a grammar includes from another, without the scope: "source.cs#expression" is "expression".
function includesOf(file, prefix) {
  const names = new Set();
  const walk = (node) => {
    if (typeof node !== 'object' || node === null) return;
    if (typeof node.include === 'string' && node.include.startsWith(prefix)) names.add(node.include.slice(prefix.length));
    for (const child of Object.values(node)) if (typeof child === 'object') walk(child);
  };
  walk(JSON.parse(fs.readFileSync(file, 'utf8')));
  return [...names];
}

// --- a file ---

function check(file) {
  const lines = fs.readFileSync(file, 'utf8').split(/\r?\n/);
  const problems = [];
  let stack = vscodeTextMate.INITIAL;
  // The @code block: from the line that opens it to the last line that is a } alone.
  const codeFrom = lines.findIndex((line) => /^\s*@code\s*\{/.test(line));
  const codeTo = codeFrom < 0 ? -1 : lines.findLastIndex((line) => /^\s*}\s*$/.test(line));
  lines.forEach((line, index) => {
    const result = grammar.tokenizeLine(line, stack);
    stack = result.ruleStack;
    if (result.stoppedEarly) problems.push(`${index + 1}: longer than the tokenizer looks`);
    for (const token of result.tokens) {
      const text = line.slice(token.startIndex, token.endIndex);
      const where = `${index + 1}: ${JSON.stringify(text)}`;
      const invalid = token.scopes.filter((scope) => scope.startsWith('invalid'));
      if (invalid.length > 0) problems.push(`${where} is ${invalid.join(', ')}`);
      const cSharp = token.scopes.includes('source.cs');
      if (text.trim() !== '' && index > codeFrom && index < codeTo && !cSharp) problems.push(`${where} is outside the @code block, which is not over: ${token.scopes.slice(1).join(' ') || 'nothing'}`);
      if (index === codeTo && cSharp) problems.push(`${where} is still C#: the @code block did not end`);
    }
    if (tokensOf !== undefined && line.includes(tokensOf)) {
      console.log(`${String(index + 1).padStart(4)}  ${line}`);
      for (const token of result.tokens) {
        const text = line.slice(token.startIndex, token.endIndex);
        if (text.trim() === '' && token.scopes.length <= 1) continue;
        console.log(`       ${JSON.stringify(text).padEnd(36)} ${token.scopes.slice(1).join(' ')}`);
      }
    }
  });
  if (!stack.equals(vscodeTextMate.INITIAL) && stack.depth !== 1) {
    const inside = (stack.contentNameScopesList?.scopes ?? stack.nameScopesList?.scopes ?? []).slice(1).join(' ') || 'an unnamed rule';
    problems.push(`${lines.length}: the file ends inside ${inside}`);
  }
  return problems;
}

function* arazorFiles(directory) {
  if (!fs.existsSync(directory)) return;
  for (const entry of fs.readdirSync(directory, { withFileTypes: true })) {
    if (entry.name === 'bin' || entry.name === 'obj' || entry.name === 'node_modules' || entry.name === '.textmate') continue;
    const full = path.join(directory, entry.name);
    if (entry.isDirectory()) yield* arazorFiles(full);
    else if (entry.name.endsWith('.arazor')) yield full;
  }
}

function findCsharp(explicit) {
  if (explicit) return explicit;
  const inside = path.join('resources', 'app', 'extensions', 'csharp', 'syntaxes', 'csharp.tmLanguage.json');
  const candidates = [
    process.env.VSCODE_CSHARP,
    '/Applications/Visual Studio Code.app/Contents/' + inside,
    '/Applications/Visual Studio Code - Insiders.app/Contents/' + inside,
    '/usr/share/code/' + inside,
    '/snap/code/current/usr/share/code/' + inside,
    '/opt/VSCode/' + inside,
    '/opt/vscode/' + inside,
    process.env.LOCALAPPDATA && path.join(process.env.LOCALAPPDATA, 'Programs', 'Microsoft VS Code', inside),
    path.join(process.env.ProgramFiles || 'C:\\Program Files', 'Microsoft VS Code', inside),
  ];
  const found = candidates.find((candidate) => candidate && fs.existsSync(candidate));
  if (!found) {
    console.error('The C# grammar of the editor was not found. Say where it is: --csharp <csharp.tmLanguage.json>');
    process.exit(2);
  }
  return found;
}

// --- all of them ---

let failed = 0;
let problemsFound = 0;
for (const file of files) {
  const problems = check(file);
  problemsFound += problems.length;
  const relative = path.relative(root, file);
  const name = relative.startsWith('..') ? file : relative;
  if (problems.length === 0) {
    console.log(`ok    ${name}`);
  } else {
    failed++;
    console.log(`FAIL  ${name}`);
    for (const problem of problems.slice(0, SHOWN)) console.log(`      ${problem}`);
    if (problems.length > SHOWN) console.log(`      … and ${problems.length - SHOWN} more`);
  }
}
if (failed > 0) {
  console.log(`\n${failed} of ${files.length} files with ${problemsFound} problem(s).`);
  process.exit(1);
}
console.log(`\n${files.length} files, no problem.`);
