'use strict';

// A client of the Language Server Protocol over the server's stdin and stdout, for the one server of this
// extension. It carries messages; what is done with what the server says is the extension's business
// (extension.js). No package is needed for it: the protocol is headers and JSON.
//
// Positions and lengths are in UTF-16 code units on both sides, which is what the editor and JavaScript
// strings count, so nothing is converted on the way.

const { spawn } = require('node:child_process');
const { EventEmitter } = require('node:events');

const HEADER_END = Buffer.from('\r\n\r\n');
const SHUTDOWN_TIMEOUT = 5000;

class RequestError extends Error {
  constructor(method, code, message, data) {
    super(`${method} failed: ${message}`);
    this.name = 'RequestError';
    this.code = code;
    this.reason = message; // what the server said, without the name of the request
    this.data = data;
  }
}

class LanguageClient extends EventEmitter {
  // `command` and `args` start the server. `log` gets a line for what goes on, for troubleshooting.
  constructor({ command, args, log = () => {} }) {
    super();
    this._log = log;
    this._command = command;
    this._args = args;
    this._process = null;
    this._buffer = Buffer.alloc(0);
    this._nextId = 1;
    this._pending = new Map();
    this._handlers = new Map();
    this._exited = false;
    this._exit = new Promise((resolve) => (this._resolveExit = resolve));
    // Resolved once the server was told the editor is ready, or once there is no server to tell; nothing is asked
    // of it, and nothing is told to it, before that.
    this._ready = new Promise((resolve) => (this._resolveReady = resolve));
    this._isReady = false;
  }

  // Starts the server and initializes it. Resolves with what the server said it can do.
  async start(initialize) {
    this._process = spawn(this._command, this._args, { stdio: ['pipe', 'pipe', 'pipe'] });
    this._process.stdout.on('data', (chunk) => this._received(chunk));
    this._process.stderr.on('data', (chunk) => this.emit('stderr', chunk.toString()));
    // A stdout nobody reads any more is not an error worth having: the server is gone.
    this._process.stdin.on('error', () => {});
    this._process.on('error', (error) => this._gone({ error }));
    this._process.on('exit', (code, signal) => this._gone({ code, signal }));

    const capabilities = await this._sendRequest('initialize', initialize);
    // Said right here: what was told while the server was starting waits for the editor to be said ready, and goes
    // after this.
    this._send({ jsonrpc: '2.0', method: 'initialized', params: {} });
    this._isReady = true;
    this._resolveReady();
    return capabilities;
  }

  // Asks the server something. Rejects when the server answers with an error, when it is gone, or when the
  // request is cancelled (the server is told so).
  //
  // Nothing is asked before the server was told the editor is ready: asked before that, the server answers that
  // it was not asked in the right order. The editor does ask as soon as the extension is active, which is before
  // the server is up: the question waits here instead.
  request(method, params, token) {
    if (this._exited) return Promise.reject(new Error(`The language server is not running (${method}).`));
    // Once the server is ready the question goes out in the same turn, so that the token is listened to from then on.
    return this._isReady ? this._sendRequest(method, params, token) : this._ready.then(() => this._sendRequest(method, params, token));
  }

  _sendRequest(method, params, token) {
    if (this._exited) return Promise.reject(new Error(`The language server is not running (${method}).`));
    return new Promise((resolve, reject) => {
      const id = this._nextId++;
      const cancel = () => {
        if (!this._pending.delete(id)) return;
        this.notify('$/cancelRequest', { id });
        reject(new Error(`${method} was cancelled.`));
      };
      if (token) {
        // Given up on before it was even asked: nothing is sent, and it is not waited for either.
        if (token.isCancellationRequested) return reject(new Error(`${method} was cancelled.`));
        token.onCancellationRequested(cancel);
      }
      this._pending.set(id, { method, resolve, reject });
      this._send({ jsonrpc: '2.0', id, method, params });
    });
  }

  // Tells the server something. Nothing comes back.
  //
  // Nothing is told before the server was told the editor is ready either: told before that, the server drops it
  // and says nothing — a document opened while the server is starting would not be open, and nothing of what is
  // asked about it comes back. What is told early waits here, first in, first out.
  notify(method, params) {
    if (this._exited) return;
    const send = () => {
      if (!this._exited) this._send({ jsonrpc: '2.0', method, params });
    };
    if (this._isReady) send();
    else this._ready.then(send);
  }

  // For a request of the server's: `handler(params)` answers it (a value, or a promise of one).
  onRequest(method, handler) {
    this._handlers.set(`request:${method}`, handler);
  }

  // For a notification the server sends.
  onNotification(method, handler) {
    this._handlers.set(`notification:${method}`, handler);
  }

  // Resolves once the process is gone, with how it went.
  get exited() {
    return this._exit;
  }

  // Shuts the server down the way the protocol says, and waits for it to leave.
  async stop() {
    if (this._exited) return this._exit;
    const timeout = new Promise((resolve) => setTimeout(resolve, SHUTDOWN_TIMEOUT));
    await Promise.race([this.request('shutdown', null).catch(() => {}), timeout]);
    this.notify('exit', null);
    await Promise.race([this._exit, timeout]);
    if (!this._exited) this._process.kill();
    return this._exit;
  }

  _send(message) {
    const body = Buffer.from(JSON.stringify(message), 'utf8');
    this._process.stdin.write(`Content-Length: ${body.length}\r\n\r\n`);
    this._process.stdin.write(body);
  }

  _received(chunk) {
    this._buffer = this._buffer.length === 0 ? chunk : Buffer.concat([this._buffer, chunk]);
    while (true) {
      const headerEnd = this._buffer.indexOf(HEADER_END);
      if (headerEnd < 0) return;
      const length = /^Content-Length:\s*(\d+)/im.exec(this._buffer.latin1Slice(0, headerEnd));
      if (!length) {
        // Nothing can be made of what came after this: it is dropped, and said so.
        this._log(`the language server sent a message without a length: ${this._buffer.latin1Slice(0, headerEnd)}`);
        this._buffer = this._buffer.subarray(headerEnd + HEADER_END.length);
        return;
      }
      const end = headerEnd + HEADER_END.length + Number(length[1]);
      if (this._buffer.length < end) return;
      let message;
      try {
        message = JSON.parse(this._buffer.toString('utf8', headerEnd + HEADER_END.length, end));
      } catch (error) {
        this._log(`a message of the language server is not JSON: ${error.message}`);
        this._buffer = this._buffer.subarray(end);
        continue;
      }
      this._buffer = this._buffer.subarray(end);
      this._dispatch(message);
    }
  }

  _dispatch(message) {
    if (message.method === undefined) {
      const pending = this._pending.get(message.id);
      if (!pending) return;
      this._pending.delete(message.id);
      if (message.error) pending.reject(new RequestError(pending.method, message.error.code, message.error.message, message.error.data));
      else pending.resolve(message.result);
      return;
    }
    const handler = this._handlers.get(`${message.id === undefined ? 'notification' : 'request'}:${message.method}`);
    if (message.id === undefined) {
      this.emit('notification', message.method, message.params);
      if (handler) run(handler, message.params);
      return;
    }
    if (!handler) {
      this._send({ jsonrpc: '2.0', id: message.id, error: { code: -32601, message: `The extension does not answer ${message.method}.` } });
      return;
    }
    // Answered when the handler is done, in a turn of its own: a handler may itself talk to the server.
    run(handler, message.params).then(
      (result) => this._send({ jsonrpc: '2.0', id: message.id, result: result ?? null }),
      (error) => this._send({ jsonrpc: '2.0', id: message.id, error: { code: -32603, message: String(error?.message ?? error) } }),
    );
  }

  _gone(how) {
    if (this._exited) return;
    this._exited = true;
    const why = how.error
      ? `The language server could not be started: ${how.error.message}`
      : `The language server stopped before it answered`;
    for (const pending of this._pending.values()) pending.reject(new Error(`${why} ${pending.method}.`));
    this._pending.clear();
    // What was waiting to be asked is answered by `_sendRequest` now: there is nothing to ask.
    this._isReady = true;
    this._resolveReady();
    this._resolveExit(how);
    this.emit('exit', how);
  }
}

function run(handler, params) {
  try {
    return Promise.resolve(handler(params));
  } catch (error) {
    return Promise.reject(error);
  }
}

module.exports = { LanguageClient, RequestError };
