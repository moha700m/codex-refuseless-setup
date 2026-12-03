#!/usr/bin/env bash
set -u
T=/tmp/fhp; rm -rf "$T"; mkdir -p "$T"
export HOME="$T" NPM_CONFIG_PREFIX="$T/.npm-global" npm_config_prefix="$T/.npm-global" npm_config_cache="$T/.npm" MOHA_NO_PAUSE=1 MOHA_TEST_KEY_STDIN=1
unset CODEX_HOME
export PATH="$T/.npm-global/bin:/usr/local/bin:/usr/bin:/bin"
PS=/home/box/.local/pwsh/pwsh; PKG=/workspace/codex-refuseless-setup/files
mkdir -p "$HOME/.codex/sessions"; echo junk > "$HOME/.codex/config.toml"; echo '{}' > "$HOME/.codex/auth.json"
export MOHA_API_KEY=zzz OPENAI_BASE_URL=https://api.refuseless.com/v1 OPENAI_API_KEY=zzz
npm i -g @openai/codex --no-fund --no-audit --loglevel=error >/dev/null 2>&1
echo "== cleanup n"; echo n | $PS -NoLogo -NoProfile -File $PKG/cleanup.ps1 2>&1 | tail -1; test -d $HOME/.codex && echo "PASS kept on n"
echo "== cleanup y"; echo y | $PS -NoLogo -NoProfile -File $PKG/cleanup.ps1 2>&1 | sed -n '/١)/,$p'
hash -r; test -d $HOME/.codex && echo FAIL-dir || echo "PASS dir removed"; command -v codex >/dev/null && echo FAIL-codex || echo "PASS codex removed"
unset MOHA_API_KEY OPENAI_BASE_URL OPENAI_API_KEY
echo "== setup (bad key then good)"; : > /tmp/mock_requests.log
printf 'bad-key-xxxx\nsk-test-123\n' | MOHA_BASE_URL=http://127.0.0.1:18080/v1 $PS -NoLogo -NoProfile -File $PKG/setup.ps1 > /tmp/ps_out.txt 2>&1; echo "setup exit=$?"
grep -v '^npm' /tmp/ps_out.txt | sed -n '/١)/,$p'
echo "key leaks: $(grep -c sk-test-123 /tmp/ps_out.txt)"
python3 -c "
import json,tomllib
for l in open('/tmp/mock_requests.log'): d=json.loads(l); print(d['m'],d['p'],d['auth_ok'],(d['ua'] or '')[:40],d.get('summary'))
print('TOML', tomllib.load(open('$HOME/.codex/config.toml','rb'))['model'])"
