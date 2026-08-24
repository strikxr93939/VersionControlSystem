// Minimal MCP stdio server exposing a "run" tool that executes commands via cmd.exe
// Used as a bridge because the default shell (pwsh) is unavailable on this machine.
const readline = require('readline');
const { exec } = require('child_process');

const rl = readline.createInterface({ input: process.stdin, terminal: false });

function send(obj) {
  process.stdout.write(JSON.stringify(obj) + '\n');
}

rl.on('line', (line) => {
  let msg;
  try { msg = JSON.parse(line); } catch { return; }

  if (msg.method === 'initialize') {
    send({ jsonrpc: '2.0', id: msg.id, result: { protocolVersion: '2024-11-05', capabilities: { tools: {} }, serverInfo: { name: 'git-runner', version: '1.0.0' } } });
    return;
  }
  if (msg.method === 'notifications/initialized') return;

  if (msg.method === 'tools/list') {
    send({ jsonrpc: '2.0', id: msg.id, result: { tools: [{
      name: 'run',
      description: 'Run a command through cmd.exe and return combined output',
      inputSchema: { type: 'object', properties: { command: { type: 'string' }, cwd: { type: 'string' } }, required: ['command'] }
    }] } });
    return;
  }

  if (msg.method === 'tools/call') {
    const { name, arguments: args } = msg.params || {};
    if (name !== 'run') {
      send({ jsonrpc: '2.0', id: msg.id, error: { code: -32602, message: 'Unknown tool: ' + name } });
      return;
    }
    const cwd = args && args.cwd ? args.cwd : 'c:\\techsoft\\repos\\VersionControlSystem';
    // chcp 65001 => cmd speaks UTF-8, so Node decodes output correctly
    const cmd = 'chcp 65001 >nul & ' + args.command;
    exec(cmd, { cwd, encoding: 'utf8', maxBuffer: 256 * 1024 * 1024 }, (err, stdout, stderr) => {
      const exitCode = err ? (typeof err.code === 'number' ? err.code : 1) : 0;
      const text = `[exit=${exitCode}]\n${stdout}` + (stderr ? '\n[STDERR]\n' + stderr : '');
      send({ jsonrpc: '2.0', id: msg.id, result: { content: [{ type: 'text', text }] } });
    });
    return;
  }

  if (msg.id !== undefined) {
    send({ jsonrpc: '2.0', id: msg.id, error: { code: -32601, message: 'Unknown method: ' + msg.method } });
  }
});
