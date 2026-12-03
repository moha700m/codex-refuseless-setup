#!/usr/bin/env bash
# Full Codex cleanup before setup -- macOS and Linux
# Removes Codex CLI, all of its settings and files, and the saved key. Node.js is left installed.
set -u

if [ -t 1 ] && [ -z "${NO_COLOR:-}" ]; then
  G=$'\033[32m'; Y=$'\033[33m'; C=$'\033[36m'; B=$'\033[1m'; X=$'\033[0m'
else
  G=""; Y=""; C=""; B=""; X=""
fi
ok()   { printf '%s[OK] %s%s\n' "$G" "$1" "$X"; }
warn() { printf '%s[!] %s%s\n' "$Y" "$1" "$X"; }
step() { printf '\n%s%s%s\n' "$B$C" "$1" "$X"; }
finish() {
  echo
  if [ -t 0 ] && [ -z "${MOHA_NO_PAUSE:-}" ]; then read -r -p "Press Enter to close..." _ || true; fi
  exit "${1:-0}"
}
REMOVED=()
removed() { REMOVED+=("$1"); ok "$1"; }

DIRS=("$HOME/.codex")
if [ -n "${CODEX_HOME:-}" ] && [ "${CODEX_HOME%/}" != "$HOME/.codex" ] && [ "${CODEX_HOME%/}" != "$HOME" ] && [ "${CODEX_HOME%/}" != "/" ]; then
  DIRS+=("${CODEX_HOME%/}")
fi
PROFILES=("$HOME/.zshrc" "$HOME/.zprofile" "$HOME/.zshenv" "$HOME/.bashrc" "$HOME/.bash_profile" "$HOME/.profile" "$HOME/.config/fish/config.fish")

clear 2>/dev/null || true
printf '%s' "$B"
echo "=============================================="
echo "      Full Codex cleanup (before setup)"
echo "=============================================="
printf '%s' "$X"
echo "This will remove:"
echo "  - Codex CLI (npm / Homebrew)"
for d in "${DIRS[@]}"; do echo "  - folder $d (settings, auth.json, chats, logs, cache)"; done
echo "  - npm cache"
echo "  - MOHA_API_KEY, and OPENAI_API_KEY / OPENAI_BASE_URL if they point to refuseless"
echo "  - any running Codex process"
echo "Node.js will be left installed."
echo
printf '%s' "${Y}Are you sure you want to delete all of this? There is no backup. (y/n): ${X}"
ANS=""
IFS= read -r ANS || true
case "$ANS" in
  y|Y|yes|YES|Yes) ;;
  *) warn "Cancelled. Nothing was deleted."; finish 0 ;;
esac

step "1) Closing Codex if it is running..."
killed=0
for name in codex Codex codex-cli; do
  if pkill -x "$name" 2>/dev/null; then killed=1; fi
done
if pkill -f "@openai/codex" 2>/dev/null; then killed=1; fi
if [ "$killed" -eq 1 ]; then sleep 1; removed "Stopped running Codex processes"; else ok "Codex is not running"; fi

step "2) Uninstalling Codex CLI..."
found=0
if command -v npm >/dev/null 2>&1; then
  if npm ls -g --depth=0 @openai/codex >/dev/null 2>&1; then
    npm uninstall -g @openai/codex --loglevel=error >/dev/null 2>&1 && { removed "Removed Codex from npm"; found=1; }
  fi
  for pfx in "$HOME/.npm-global" "/usr/local" "/opt/homebrew"; do
    if [ -d "$pfx/lib/node_modules/@openai/codex" ]; then
      npm uninstall -g --prefix "$pfx" @openai/codex --loglevel=error >/dev/null 2>&1 && { removed "Removed Codex from $pfx"; found=1; }
    fi
  done
fi
if command -v brew >/dev/null 2>&1; then
  if brew list --formula codex >/dev/null 2>&1; then brew uninstall --formula codex >/dev/null 2>&1 && { removed "Removed Codex from Homebrew"; found=1; }; fi
  if brew list --cask codex >/dev/null 2>&1; then brew uninstall --cask codex >/dev/null 2>&1 && { removed "Removed Codex (cask) from Homebrew"; found=1; }; fi
fi
# Standalone copies (official install script)
for f in "$HOME/.local/bin/codex" "$HOME/bin/codex"; do
  if [ -e "$f" ] && "$f" --version 2>/dev/null | grep -qi "codex"; then rm -f "$f" && { removed "Removed $f"; found=1; }; fi
done
hash -r
[ "$found" -eq 1 ] || ok "Codex CLI was not installed"

step "3) Deleting settings and files..."
for d in "${DIRS[@]}"; do
  if [ -e "$d" ]; then rm -rf "$d" && removed "Deleted $d"; else ok "$d does not exist"; fi
done

step "4) Cleaning the npm cache..."
if command -v npm >/dev/null 2>&1; then
  npm cache clean --force >/dev/null 2>&1 && removed "Cleaned the npm cache"
  rm -rf "$HOME/.npm/_npx" 2>/dev/null || true
else
  ok "npm is not installed"
fi

step "5) Removing keys from environment variables..."
for f in "${PROFILES[@]}"; do
  [ -f "$f" ] || continue
  tmp="$(mktemp)"
  # Always remove MOHA_API_KEY. Remove OPENAI_* if they mention refuseless.
  # If OPENAI_BASE_URL in the same file points to refuseless, also remove OPENAI_API_KEY.
  if grep -Eiq '^[[:space:]]*(export[[:space:]]+|set[[:space:]]+-gx[[:space:]]+)?OPENAI_BASE_URL[=[:space:]].*refuseless' "$f"; then rmok=1; else rmok=0; fi
  awk -v rmok="$rmok" '
    BEGIN{IGNORECASE=1}
    {
      line=$0; low=tolower(line)
      if (line ~ /^[ \t]*(export[ \t]+|set[ \t]+-gx[ \t]+)?MOHA_API_KEY[= \t]/) next
      if (line ~ /^[ \t]*(export[ \t]+|set[ \t]+-gx[ \t]+)?OPENAI_(BASE_URL|API_BASE|API_KEY)[= \t]/ && (index(low,"refuseless")>0 || (rmok==1 && line ~ /OPENAI_API_KEY/))) next
      print
    }' "$f" > "$tmp"
  if ! cmp -s "$f" "$tmp"; then cat "$tmp" > "$f" && removed "Removed keys from $f"; fi
  rm -f "$tmp"
done
if [ "$(uname -s)" = "Darwin" ] && command -v launchctl >/dev/null 2>&1; then
  launchctl unsetenv MOHA_API_KEY 2>/dev/null || true
  case "$(launchctl getenv OPENAI_BASE_URL 2>/dev/null)" in *refuseless*) launchctl unsetenv OPENAI_BASE_URL; launchctl unsetenv OPENAI_API_KEY; removed "Removed OPENAI_* from launchctl" ;; esac
fi
ok "Finished environment variables (open a new terminal for this to take effect)"

step "Cleanup finished"
if [ "${#REMOVED[@]}" -eq 0 ]; then
  echo "There was nothing to remove. This machine is already clean."
else
  echo "Removed:"
  for r in "${REMOVED[@]}"; do echo "  - $r"; done
fi
echo
echo "Node.js is still installed. Now run the setup tool (2-Setup)."
finish 0
