#!/usr/bin/env node
// moha-core.js -- configure Codex for Refuseless (provider: moha)
// Called by setup.sh / setup.ps1. The key comes only from MOHA_SETUP_KEY and is never printed.
'use strict';
const fs = require('fs');
const path = require('path');
const os = require('os');

const VERSION = '1.0.1';
const BASE_URL = (process.env.MOHA_BASE_URL || 'https://api.refuseless.com/v1').replace(/\/+$/, '');
const PROVIDER_ID = 'moha';
const UA = 'Mozilla/5.0 (' + (process.platform === 'win32' ? 'Windows NT 10.0; Win64; x64' : process.platform === 'darwin' ? 'Macintosh; Intel Mac OS X 10_15_7' : 'X11; Linux x86_64') + ') codex-moha-setup/' + VERSION;
const KNOWN = ['glm-5.3-abliterated', 'glm-5.3-flash-abliterated', 'deepseek-v4.1-flash-abliterated', 'deepseek-v4.1-flash-fast', 'minimax-m3.1-flash'];
const PREFERRED = KNOWN;

const C = process.stdout.isTTY && !process.env.NO_COLOR ? { g: '\x1b[32m', r: '\x1b[31m', y: '\x1b[33m', c: '\x1b[36m', b: '\x1b[1m', x: '\x1b[0m' } : { g: '', r: '', y: '', c: '', b: '', x: '' };
const ok = (m) => console.log(`${C.g}[OK] ${m}${C.x}`);
const warn = (m) => console.log(`${C.y}[!] ${m}${C.x}`);
const err = (m) => console.log(`${C.r}[ERROR] ${m}${C.x}`);
const info = (m) => console.log(`${C.c}* ${m}${C.x}`);

function codexHome() {
  const h = process.env.CODEX_HOME && process.env.CODEX_HOME.trim();
  return path.resolve(h || path.join(os.homedir(), '.codex'));
}

// TOML basic string (escapes \, " and control characters)
function tq(s) {
  return '"' + String(s).replace(/[\\"\u0000-\u001f\u007f]/g, (ch) => {
    const map = { '\\': '\\\\', '"': '\\"', '\n': '\\n', '\r': '\\r', '\t': '\\t' };
    return map[ch] || '\\u' + ch.charCodeAt(0).toString(16).padStart(4, '0');
  }) + '"';
}

function cleanKey(k) {
  k = String(k || '').replace(/[\r\n\t]/g, '').trim();
  k = k.replace(/^bearer\s+/i, '').replace(/^["']|["']$/g, '').trim();
  return k;
}

async function http(method, url, key, body, timeoutMs = 60000) {
  const headers = { 'User-Agent': UA, Accept: 'application/json' };
  if (key) headers.Authorization = 'Bearer ' + key;
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  try {
    const res = await fetch(url, { method, headers, body: body === undefined ? undefined : JSON.stringify(body), signal: AbortSignal.timeout(timeoutMs) });
    const text = await res.text();
    let json = null;
    try { json = JSON.parse(text); } catch (_) { /* not json */ }
    return { status: res.status, ctype: res.headers.get('content-type') || '', text, json };
  } catch (e) {
    return { status: 0, error: e };
  }
}

function explain(r) {
  if (r.status === 0) {
    const code = (r.error && (r.error.cause && r.error.cause.code || r.error.code || r.error.name)) || '';
    if (/TimeoutError|AbortError|ETIMEDOUT/i.test(code)) return { kind: 'net', msg: 'The server did not respond in time. Check your internet and try again.' };
    if (/ENOTFOUND|EAI_AGAIN/i.test(code)) return { kind: 'net', msg: 'Could not reach api.refuseless.com. Check your internet (or try a VPN).' };
    if (/CERT|SSL|TLS/i.test(code)) return { kind: 'net', msg: 'There is an SSL certificate problem. Security software or a proxy may be intercepting the connection.' };
    return { kind: 'net', msg: 'Could not connect to the server (' + code + '). Check your internet.' };
  }
  const t = (r.text || '').slice(0, 4000);
  const apiMsg = r.json && r.json.error ? (typeof r.json.error === 'string' ? r.json.error : (r.json.error.message || '')) : '';
  const isHtml = /text\/html/i.test(r.ctype) || /^\s*</.test(t);
  if (isHtml && (r.status === 403 || r.status === 503 || /cloudflare|attention required|just a moment/i.test(t))) {
    return { kind: 'cf', msg: 'Cloudflare blocked the connection (this is not a problem with your key). Turn off your VPN or switch networks, then run the tool again.' };
  }
  if (r.status === 401 || /invalid.*(api)?.?key|unauthori[sz]ed|incorrect api key/i.test(apiMsg)) return { kind: 'key', msg: 'The API key is invalid or expired. Copy it again from the Refuseless website.' };
  if (r.status === 402 || /insufficient|balance|credit|quota|payment/i.test(apiMsg)) return { kind: 'balance', msg: 'The key is valid but your balance is empty or too low. Add credit on Refuseless.' + (apiMsg ? ' (' + apiMsg + ')' : '') };
  if (r.status === 403) return { kind: 'key', msg: 'This key does not have permission.' + (apiMsg ? ' (' + apiMsg + ')' : '') };
  if (r.status === 404) return { kind: 'model', msg: 'The model or URL was not found.' + (apiMsg ? ' (' + apiMsg + ')' : '') };
  if (r.status === 429) return { kind: 'rate', msg: 'Too many requests or you hit a limit. Wait a minute and try again.' + (apiMsg ? ' (' + apiMsg + ')' : '') };
  if (r.status >= 500) return { kind: 'server', msg: 'The server has a problem right now (' + r.status + '). Try again in a little while.' };
  return { kind: 'other', msg: 'Unexpected response (' + r.status + ')' + (apiMsg ? ': ' + apiMsg : '') };
}

function modelEntry(slug, priority, ctx) {
  const cw = Number.isFinite(ctx) && ctx > 0 ? Math.floor(ctx) : (KNOWN.includes(slug) ? 1048576 : 131072);
  return {
    slug,
    display_name: slug,
    description: 'Refuseless (moha)',
    priority,
    visibility: 'list',
    context_window: cw,
    max_context_window: cw,
    input_modalities: ['text'],
    default_reasoning_level: 'low',
    supported_reasoning_levels: [
      { effort: 'low', description: 'Light reasoning (faster)' },
      { effort: 'high', description: 'Deeper reasoning' },
      { effort: 'max', description: 'Maximum reasoning' },
    ],
    default_reasoning_summary: 'none',
    base_instructions: '',
    shell_type: 'shell_command',
    apply_patch_tool_type: 'freeform',
    effective_context_window_percent: 95,
    experimental_supported_tools: [],
    support_verbosity: false,
    supported_in_api: true,
    supports_parallel_tool_calls: false,
    supports_reasoning_summaries: true,
    truncation_policy: { limit: 10000, mode: 'bytes' },
  };
}

// Codex profile names: letters, numbers, - and _ only
function profileName(slug) {
  return slug.replace(/[^A-Za-z0-9_-]+/g, '_').replace(/^_+|_+$/g, '') || 'model';
}

function isChatModel(m) {
  const id = String(m.id || '');
  if (!id) return false;
  if (/embed|whisper|tts|moderation|dall-?e|rerank/i.test(id)) return false;
  const type = String(m.type || m.object_type || '').toLowerCase();
  if (type && /embed|image|audio/.test(type)) return false;
  return true;
}

function writeFileSafe(file, content, mode) {
  const tmp = file + '.tmp-' + process.pid;
  fs.writeFileSync(tmp, content, { encoding: 'utf8', mode: mode || 0o644 });
  fs.renameSync(tmp, file);
  if (mode && process.platform !== 'win32') fs.chmodSync(file, mode);
}

async function main() {
  const key = cleanKey(process.env.MOHA_SETUP_KEY);
  delete process.env.MOHA_SETUP_KEY;
  if (!key || key.length < 8 || /\s/.test(key)) { err('The API key is empty or looks invalid.'); process.exit(3); }

  const home = codexHome();
  fs.mkdirSync(home, { recursive: true });

  info('Checking your key and fetching all models from your account...');
  let models = [];
  let ctxBySlug = {};
  const r = await http('GET', BASE_URL + '/models', key, undefined, 45000);
  if (r.status === 200 && r.json && Array.isArray(r.json.data)) {
    for (const m of r.json.data) {
      if (!isChatModel(m)) continue;
      const id = String(m.id).trim();
      if (!id || models.includes(id)) continue;
      models.push(id);
      const ctx = m.context_length || m.context_window || m.max_context_length || (m.top_provider && m.top_provider.context_length);
      if (ctx) ctxBySlug[id] = Number(ctx);
    }
  }
  let fetched = models.length > 0;
  if (fetched) {
    ok('Fetched ' + models.length + ' model(s) from your account.');
  } else {
    const e = r.status === 200 ? { kind: 'other', msg: 'The model list came back empty.' } : explain(r);
    if (e.kind === 'key') { err(e.msg); process.exit(3); }
    warn('Could not fetch the model list (' + e.msg + '). Using the known list instead.');
    models = KNOWN.slice();
  }

  models.sort((a, b) => {
    const ia = PREFERRED.indexOf(a), ib = PREFERRED.indexOf(b);
    if (ia !== -1 || ib !== -1) return (ia === -1 ? 999 : ia) - (ib === -1 ? 999 : ib);
    return a.localeCompare(b);
  });

  info('Running a real test call (Responses API)...');
  let defaultModel = null;
  let lastErr = null;
  const candidates = models.slice(0, Math.min(models.length, 4));
  for (const m of candidates) {
    const t = await http('POST', BASE_URL + '/responses', key, {
      model: m, input: 'Reply with just: OK', reasoning: { effort: 'low' }, stream: false, store: false, max_output_tokens: 512,
    }, 120000);
    if (t.status >= 200 && t.status < 300) { defaultModel = m; break; }
    lastErr = explain(t);
    if (lastErr.kind !== 'model') break;
  }
  if (!defaultModel) {
    if (lastErr && lastErr.kind === 'key') { err(lastErr.msg); process.exit(3); }
  }

  const keyFile = path.join(home, 'moha.key');
  writeFileSafe(keyFile, key, 0o600);

  const catalogFile = path.join(home, 'moha_models.json');
  const catalog = { models: models.map((s, i) => modelEntry(s, i + 1, ctxBySlug[s])) };
  writeFileSafe(catalogFile, JSON.stringify(catalog, null, 2) + '\n');

  const chosen = defaultModel || models[0];
  const isWin = process.platform === 'win32';
  const authCmd = isWin ? (process.env.ComSpec || 'C:\\Windows\\System32\\cmd.exe') : '/bin/cat';
  const authArgs = isWin ? ['/d', '/c', 'type', 'moha.key'] : ['moha.key'];

  const lines = [
    '# Written by codex-refuseless-setup ' + VERSION + ' -- Codex on Refuseless (provider moha)',
    '# The API key is not in this file. It is stored in moha.key and read by the auth command below.',
    '# Switch models:  codex -m <model-name>   or   codex -p <profile>   or   /model inside Codex.',
    '',
    'model_provider = ' + tq(PROVIDER_ID),
    'model = ' + tq(chosen),
    'model_reasoning_effort = "low"',
    'model_catalog_json = ' + tq(catalogFile),
    '',
    '[model_providers.' + PROVIDER_ID + ']',
    'name = "moha"',
    'base_url = ' + tq(BASE_URL),
    'wire_api = "responses"',
    'requires_openai_auth = false',
    '',
    '[model_providers.' + PROVIDER_ID + '.auth]',
    'command = ' + tq(authCmd),
    'args = [' + authArgs.map(tq).join(', ') + ']',
    'cwd = ' + tq(home),
    '',
  ];
  const cfgFile = path.join(home, 'config.toml');
  writeFileSafe(cfgFile, lines.join('\n'));

  for (const f of fs.readdirSync(home)) {
    if (f.endsWith('.config.toml')) {
      try { if (fs.readFileSync(path.join(home, f), 'utf8').startsWith('# moha-profile')) fs.unlinkSync(path.join(home, f)); } catch (_) {}
    }
  }
  const profiles = [];
  for (const s of models) {
    const p = profileName(s);
    if (profiles.find((x) => x.p === p)) continue;
    writeFileSafe(path.join(home, p + '.config.toml'), '# moha-profile (codex-refuseless-setup)\nmodel_provider = "moha"\nmodel = ' + tq(s) + '\nmodel_reasoning_effort = "low"\n');
    profiles.push({ p, s });
  }

  ok('Wrote settings to: ' + cfgFile);
  ok('Saved the API key securely to: ' + keyFile);
  ok('Added ' + models.length + ' model(s) to Codex' + (fetched ? '' : ' (known list)') + '. Default: ' + chosen);
  if (defaultModel) ok('The real test succeeded: Refuseless replied on ' + defaultModel);
  else warn('The test call failed: ' + (lastErr ? lastErr.msg : 'unknown reason') + ' -- settings were saved. Fix the problem and run the tool again.');

  fs.writeFileSync(path.join(home, 'moha-setup-result.json'), JSON.stringify({ version: VERSION, default_model: chosen, tested: !!defaultModel, fetched, models: profiles }, null, 2));
  process.exit(defaultModel ? 0 : 5);
}

main().catch((e) => { err('An unexpected error occurred: ' + (e && e.message ? e.message.replace(/sk-[A-Za-z0-9_-]+/g, '***') : e)); process.exit(1); });
