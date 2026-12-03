#!/usr/bin/env bash
# Set up Codex on Refuseless (provider moha) -- macOS and Linux
# You only paste the API key; everything else is automatic.
set -u

HERE="$(cd "$(dirname "$0")" && pwd)"
CORE="$HERE/moha-core.js"
NODE_MIN=18
MARK_BEGIN="# >>> moha-codex (codex-refuseless-setup) >>>"
MARK_END="# <<< moha-codex (codex-refuseless-setup) <<<"
CODEX_DIR="${CODEX_HOME:-$HOME/.codex}"

if [ -t 1 ] && [ -z "${NO_COLOR:-}" ]; then
  G=$'\033[32m'; R=$'\033[31m'; Y=$'\033[33m'; C=$'\033[36m'; B=$'\033[1m'; X=$'\033[0m'
else
  G=""; R=""; Y=""; C=""; B=""; X=""
fi
ok()   { printf '%s[OK] %s%s\n' "$G" "$1" "$X"; }
warn() { printf '%s[!] %s%s\n' "$Y" "$1" "$X"; }
fail() { printf '%s[ERROR] %s%s\n' "$R" "$1" "$X"; }
step() { printf '\n%s%s%s\n' "$B$C" "$1" "$X"; }
finish() {
  echo
  if [ -t 0 ] && [ -z "${MOHA_NO_PAUSE:-}" ]; then read -r -p "Press Enter to close..." _ || true; fi
  exit "${1:-0}"
}

# Add a PATH line to shell profiles once, inside our marked block
add_path_to_profiles() {
  local dir="$1" f
  for f in "$HOME/.zshrc" "$HOME/.bashrc" "$HOME/.bash_profile" "$HOME/.profile"; do
    case "$f" in
      "$HOME/.bash_profile"|"$HOME/.profile") [ -f "$f" ] || continue ;;
    esac
    if [ -f "$f" ] && grep -Fq "export PATH=\"$dir:\$PATH\"" "$f"; then continue; fi
    {
      echo ""
      echo "$MARK_BEGIN"
      echo "export PATH=\"$dir:\$PATH\""
      echo "$MARK_END"
    } >> "$f"
  done
  case ":$PATH:" in *":$dir:"*) ;; *) PATH="$dir:$PATH"; export PATH ;; esac
}

node_major() { node -v 2>/dev/null | sed -E 's/^v([0-9]+).*/\1/'; }

install_node_tarball() {
  local os arch base file tmp dest
  case "$(uname -s)" in Darwin) os=darwin ;; Linux) os=linux ;; *) return 1 ;; esac
  case "$(uname -m)" in x86_64|amd64) arch=x64 ;; arm64|aarch64) arch=arm64 ;; *) return 1 ;; esac
  base="https://nodejs.org/dist/latest-v22.x"
  file="$(curl -fsSL -A "Mozilla/5.0 codex-moha-setup" "$base/SHASUMS256.txt" | awk '{print $2}' | grep -E "^node-v[0-9.]+-$os-$arch\.tar\.gz$" | head -n1)"
  [ -n "$file" ] || return 1
  tmp="$(mktemp -d)"
  curl -fL# -A "Mozilla/5.0 codex-moha-setup" "$base/$file" -o "$tmp/$file" || { rm -rf "$tmp"; return 1; }
  dest="$HOME/.local/moha-node"
  rm -rf "$dest"; mkdir -p "$dest"
  tar -xzf "$tmp/$file" -C "$dest" --strip-components=1 || { rm -rf "$tmp"; return 1; }
  rm -rf "$tmp"
  add_path_to_profiles "$dest/bin"
}

ensure_node() {
  local m
  m="$(node_major)"
  if [ -n "$m" ] && [ "$m" -ge "$NODE_MIN" ] 2>/dev/null; then ok "Node.js is already installed ($(node -v))"; return 0; fi
  if [ -n "$m" ]; then warn "Node.js is too old ($(node -v)). Installing a newer version..."; else warn "Node.js is not installed. Installing it now..."; fi
  if command -v brew >/dev/null 2>&1; then
    brew install node || brew upgrade node || true
    hash -r
  fi
  m="$(node_major)"
  if [ -z "$m" ] || [ "$m" -lt "$NODE_MIN" ] 2>/dev/null; then
    install_node_tarball || true
    hash -r
  fi
  m="$(node_major)"
  if [ -n "$m" ] && [ "$m" -ge "$NODE_MIN" ] 2>/dev/null; then ok "Installed Node.js ($(node -v))"; return 0; fi
  fail "Could not install Node.js. Install the LTS version from https://nodejs.org and run this tool again."
  return 1
}


# Run a command with a timeout (macOS has no timeout command). 124 = timed out.
run_with_timeout() {
  local secs="$1"; shift
  "$@" & local pid=$!
  ( sleep "$secs"; kill "$pid" 2>/dev/null && kill -9 "$pid" 2>/dev/null; ) & local w=$!
  wait "$pid"; local rc=$?
  kill "$w" 2>/dev/null; wait "$w" 2>/dev/null
  # 143/137 = killed by timeout
  if [ "$rc" -eq 143 ] || [ "$rc" -eq 137 ] || [ "$rc" -eq 15 ]; then return 124; fi
  return $rc
}

# Run npm with visible progress, stdin from /dev/null (no hidden prompts), and a 6-minute timeout.
npm_install_codex() {
  local prefix="${1:-}" extra=()
  if [ -n "$prefix" ]; then extra=(--prefix "$prefix"); fi
  echo "This can take 1-3 minutes, please wait..."
  CI=1 npm_config_yes=true npm_config_fund=false npm_config_audit=false \
    npm_config_update_notifier=false npm_config_progress=true \
    run_with_timeout 360 npm "${extra[@]}" install -g @openai/codex@latest \
      --no-fund --no-audit --prefer-online --foreground-scripts --loglevel http </dev/null
}

npm_prefix_writable() {
  local p
  p="$(npm prefix -g 2>/dev/null || true)"
  [ -n "$p" ] || return 1
  mkdir -p "$p" 2>/dev/null || return 1
  touch "$p/.moha-write-test" 2>/dev/null || return 1
  rm -f "$p/.moha-write-test"
  return 0
}

npm_global_install() {
  local userpfx="$HOME/.npm-global" rc=1 try
  export CI=1
  if npm_prefix_writable; then
    for try in 1 2; do
      [ "$try" -eq 2 ] && warn "The install took too long or failed. Retrying..."
      npm_install_codex
      rc=$?
      if [ "$rc" -eq 0 ]; then return 0; fi
      if [ "$rc" -eq 124 ]; then fail "npm install timed out after 6 minutes (no response)."; fi
    done
  else
    warn "The default npm folder is not writable. Installing into your user folder without sudo..."
  fi
  mkdir -p "$userpfx"
  npm config set prefix "$userpfx"
  add_path_to_profiles "$userpfx/bin"
  for try in 1 2; do
    [ "$try" -eq 2 ] && warn "The install took too long or failed. Retrying..."
    npm_install_codex "$userpfx"
    rc=$?
    if [ "$rc" -eq 0 ]; then return 0; fi
    if [ "$rc" -eq 124 ]; then fail "npm install timed out after 6 minutes (no response)."; fi
  done
  return 1
}

ensure_codex() {
  local p
  p="$(command -v codex 2>/dev/null || true)"
  if [ -n "$p" ] && command -v brew >/dev/null 2>&1 && case "$p" in "$(brew --prefix 2>/dev/null)"/*) true ;; *) false ;; esac; then
    step "Updating Codex (Homebrew)..."
    brew upgrade codex >/dev/null 2>&1 || brew upgrade --cask codex >/dev/null 2>&1 || true
  else
    if [ -n "$p" ]; then step "Updating Codex to the latest version..."; else step "Installing Codex CLI..."; fi
    npm_global_install || { fail "Could not install Codex with npm. Check your internet and try again."; return 1; }
  fi
  hash -r
  if ! command -v codex >/dev/null 2>&1; then
    local np; np="$(npm prefix -g 2>/dev/null)/bin"
    [ -x "$np/codex" ] && add_path_to_profiles "$np"
  fi
  hash -r
  if command -v codex >/dev/null 2>&1 && codex --version >/dev/null 2>&1; then ok "Codex is ready ($(codex --version 2>/dev/null | head -n1))"; return 0; fi
  fail "Could not install Codex, or codex --version failed. Close this terminal, open a new one, and run the tool again."
  return 1
}

clear 2>/dev/null || true
printf '%s' "$B"
echo "=============================================="
echo "   Codex + Refuseless setup  (provider moha)"
echo "=============================================="
printf '%s' "$X"
echo "Paste your API key. I will do the rest."

if [ ! -f "$CORE" ]; then fail "moha-core.js is missing. Extract the full ZIP and run again."; finish 1; fi

if [ -z "${MOHA_SKIP_PREREQS:-}" ]; then
  step "1) Checking required programs..."
  ensure_node || finish 1
  ensure_codex || finish 1
else
  warn "(test mode: skipped installing programs)"
fi

step "2) Enter your Refuseless API key"
echo "Paste the key and press Enter (it will not be shown as you type, that is normal):"
tries=0
while :; do
  tries=$((tries + 1))
  KEY=""
  IFS= read -r -s KEY || true
  echo
  KEY="$(printf '%s' "$KEY" | tr -d '\r\n\t ')"
  if [ -z "$KEY" ]; then
    if [ "$tries" -ge 3 ]; then fail "No API key was entered."; finish 1; fi
    warn "Nothing was received. Paste the key again:"; continue
  fi
  step "3) Configuring Codex, fetching models, and testing the connection..."
  MOHA_SETUP_KEY="$KEY" node "$CORE"
  rc=$?
  KEY=""
  if [ "$rc" -eq 3 ] && [ "$tries" -lt 3 ]; then
    warn "Paste the correct key again:"; continue
  fi
  break
done
unset KEY
if [ "$rc" -ne 0 ] && [ "$rc" -ne 5 ]; then finish 1; fi

step "4) Testing Codex itself on your model..."
TESTDIR="$(mktemp -d)"
OUT="$TESTDIR/out.txt"
( cd "$TESTDIR" && run_with_timeout 150 codex exec --skip-git-repo-check --ephemeral -s read-only "Reply with exactly: OK" </dev/null >"$OUT" 2>&1 )
crc=$?
if [ "$crc" -eq 0 ]; then
  ok "Codex is working on Refuseless."
else
  fail "Codex could not reply. Last error lines:"
  tail -n 8 "$OUT" | sed -E 's/(sk|rl|key)[-_][A-Za-z0-9_-]{8,}/***/g'
  [ "$rc" -eq 5 ] || warn "Settings were saved. If this is a network or balance issue, fix it and run the tool again."
fi
rm -rf "$TESTDIR"

step "Done. How to use it:"
echo "- Open a new terminal and type:  codex"
echo "- A specific model:              codex -m model-name"
echo "- Or by profile:                 codex -p profile-name"
echo "- Inside Codex, switch models with  /model"
echo "- The Codex desktop app reads the same settings. Close it and open it again."
echo
echo "Models added (model -> profile):"
node -e '
const r=require(process.argv[1]);
for (const m of r.models) console.log("  " + (m.s===r.default_model?"* ":"  ") + m.s + "   ->   codex -p " + m.p);
' "$CODEX_DIR/moha-setup-result.json" 2>/dev/null || true
echo
echo "To remove everything: run the cleanup tool (1-Cleanup)."
if [ "$crc" -eq 0 ]; then finish 0; else finish 2; fi
