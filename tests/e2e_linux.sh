#!/usr/bin/env bash
# E2E: cleanup + setup in an isolated fake HOME against the mock server
set -u
T=/tmp/fh; rm -rf "$T"; mkdir -p "$T"
export HOME="$T" NPM_CONFIG_PREFIX="$T/.npm-global" npm_config_prefix="$T/.npm-global" npm_config_cache="$T/.npm" MOHA_NO_PAUSE=1 NO_COLOR=1
unset CODEX_HOME
export PATH="$T/.npm-global/bin:/usr/local/bin:/usr/bin:/bin"
PKG=/workspace/codex-refuseless-setup/files
# --- pre-existing junk ---
mkdir -p "$HOME/.codex/sessions/2026" "$HOME/.codex/log"
echo 'model = "gpt-5"' > "$HOME/.codex/config.toml"; echo '{"x":1}' > "$HOME/.codex/auth.json"; echo s > "$HOME/.codex/sessions/2026/a.jsonl"
printf 'export OTHER=1\nexport MOHA_API_KEY=abc123\nexport OPENAI_BASE_URL=https://api.refuseless.com/v1\nexport OPENAI_API_KEY=xyz\n' > "$HOME/.bashrc"
printf 'export OPENAI_API_KEY=sk-openai-real\nalias ll=ls\n' > "$HOME/.zshrc"
npm i -g @openai/codex --no-fund --no-audit --loglevel=error >/dev/null 2>&1; echo "pre: codex=$(command -v codex)"
echo "===== CLEANUP (answer n) ====="; echo n | bash "$PKG/../1-Cleanup-Linux.sh" | tail -2; [ -d "$HOME/.codex" ] && echo "PASS: n kept files"
echo "===== CLEANUP (answer y) ====="; echo y | bash "$PKG/../1-Cleanup-Linux.sh"; echo "cleanup exit=$?"
hash -r
[ -d "$HOME/.codex" ] && echo "FAIL: .codex exists" || echo "PASS: .codex removed"
command -v codex >/dev/null && echo "FAIL: codex still installed" || echo "PASS: codex uninstalled"
echo "--- .bashrc after:"; cat "$HOME/.bashrc"; echo "--- .zshrc after:"; cat "$HOME/.zshrc"
node -v >/dev/null && echo "PASS: node kept"
echo "===== SETUP (wrong key, then right key) ====="
: > /tmp/mock_requests.log
printf 'wrong-key-0000\nsk-test-123\n' | MOHA_BASE_URL=http://127.0.0.1:18080/v1 bash "$PKG/../2-Setup-Linux.sh" > /tmp/setup_out.txt 2>&1; echo "setup exit=$?"
cat /tmp/setup_out.txt | grep -v "^npm" 
grep -c "sk-test-123" /tmp/setup_out.txt | sed 's/^/key occurrences in output (must be 0): /'
hash -r; command -v codex && codex --version
ls -la "$HOME/.codex"; stat -c '%a %n' "$HOME/.codex/moha.key"
echo "--- mock requests:"; python3 -c "
import json
for l in open('/tmp/mock_requests.log'): d=json.loads(l); print(d['m'],d['p'],'auth_ok=',d['auth_ok'],(d['ua'] or '')[:45],d.get('summary'))"
python3 -c "import tomllib;print('TOML OK', tomllib.load(open('$HOME/.codex/config.toml','rb'))['model_providers'])"
