const fs = require('node:fs');
const path = require('node:path');
const net = require('node:net');
const home = require('node:os').homedir();
const folder = path.join(process.env.LOCALAPPDATA, 'Island');
const agent = process.argv[2];

function install() {
  fs.mkdirSync(folder, { recursive: true });
  const script = path.join(folder, 'island-permission.cjs');
  fs.copyFileSync(__filename, script);
  for (const [name, file] of [
    ['Codex', path.join(process.env.CODEX_HOME || path.join(home, '.codex'), 'hooks.json')],
    ['Claude Code', path.join(home, '.claude', 'settings.json')]
  ]) {
    const config = fs.existsSync(file) ? JSON.parse(fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '')) : {};
    config.hooks ??= {};
    const groups = config.hooks.PermissionRequest ??= [];
    if (groups.some(group => group.hooks.some(h => h.command?.includes('island-permission.cjs')))) continue;
    if (groups.length) {
      console.log('Existing permission hooks, skipped ' + name);
      continue;
    }
    const command = 'node "' + script.replaceAll('\\', '/') + '" "' + name + '"';
    groups.push({ hooks: [{ type: 'command', command, timeout: 45 }] });
    fs.mkdirSync(path.dirname(file), { recursive: true });
    const temp = file + '.island-' + process.pid;
    fs.writeFileSync(temp, JSON.stringify(config, null, 2) + '\n', { flag: 'wx' });
    fs.renameSync(temp, file);
    console.log('Enabled ' + name);
  }
}

async function request() {
  const pipe = fs.readFileSync(path.join(folder, 'permission.pipe'), 'utf8');
  if (!/^Island\.[0-9a-f]{32}$/.test(pipe)) return;
  let raw = '';
  for await (const chunk of process.stdin.setEncoding('utf8')) raw += chunk;
  const event = JSON.parse(raw);
  if (event.hook_event_name !== 'PermissionRequest' || !event.tool_name || !event.tool_input) return;
  const detail = { cwd: event.cwd, tool: event.tool_name, input: event.tool_input };
  const line = JSON.stringify({ agent, tool: event.tool_name, detail });
  if (line.length > 65536) return;
  const socket = net.createConnection('\\\\.\\pipe\\' + pipe);
  socket.setTimeout(37000, () => socket.destroy());
  socket.on('error', () => {});
  socket.on('connect', () => socket.write(line + '\n'));
  let behavior = '';
  socket.on('data', data => behavior += data);
  socket.on('end', () => {
    if (behavior === 'allow' || behavior === 'deny')
      console.log(JSON.stringify({ hookSpecificOutput: { hookEventName: 'PermissionRequest', decision: { behavior } } }));
  });
}

if (agent === 'install') install();
else if (['Codex', 'Claude Code'].includes(agent)) request().catch(() => {});
