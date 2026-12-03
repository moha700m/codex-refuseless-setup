#!/usr/bin/env bash
# أداة تركيب Codex على Refuseless (مزوّد moha) — ماك ولينكس
# تحط المفتاح بس، والباقي كله تلقائي.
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
ok()   { printf '%s✅ %s%s\n' "$G" "$1" "$X"; }
warn() { printf '%s⚠️  %s%s\n' "$Y" "$1" "$X"; }
fail() { printf '%s❌ %s%s\n' "$R" "$1" "$X"; }
step() { printf '\n%s%s%s\n' "$B$C" "$1" "$X"; }
finish() {
  echo
  if [ -t 0 ] && [ -z "${MOHA_NO_PAUSE:-}" ]; then read -r -p "اضغط Enter عشان تقفل..." _ || true; fi
  exit "${1:-0}"
}

# يضيف سطر PATH لملفات الشل (مرة وحدة، داخل بلوك خاص فينا)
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
  if [ -n "$m" ] && [ "$m" -ge "$NODE_MIN" ] 2>/dev/null; then ok "Node.js موجود ($(node -v))"; return 0; fi
  if [ -n "$m" ]; then warn "Node.js قديم ($(node -v))، بركّب نسخة أحدث..."; else warn "Node.js مو موجود، بركّبه الحين..."; fi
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
  if [ -n "$m" ] && [ "$m" -ge "$NODE_MIN" ] 2>/dev/null; then ok "تركّب Node.js ($(node -v))"; return 0; fi
  fail "ما قدرت أركّب Node.js. ركّبه يدوي من https://nodejs.org (نسخة LTS) وشغّل الأداة مرة ثانية."
  return 1
}

npm_global_install() {
  # يحاول عادي، ولو ما عنده صلاحية يحوّل مجلد npm لمجلد المستخدم (بدون sudo)
  if npm install -g @openai/codex@latest --no-fund --no-audit --loglevel=error; then return 0; fi
  warn "ما فيه صلاحية للمجلد العام، بركّبه داخل مجلدك بدون sudo..."
  mkdir -p "$HOME/.npm-global"
  npm config set prefix "$HOME/.npm-global"
  add_path_to_profiles "$HOME/.npm-global/bin"
  npm install -g @openai/codex@latest --no-fund --no-audit --loglevel=error
}

ensure_codex() {
  local p
  p="$(command -v codex 2>/dev/null || true)"
  if [ -n "$p" ] && command -v brew >/dev/null 2>&1 && case "$p" in "$(brew --prefix 2>/dev/null)"/*) true ;; *) false ;; esac; then
    step "أحدّث Codex (من Homebrew)..."
    brew upgrade codex >/dev/null 2>&1 || brew upgrade --cask codex >/dev/null 2>&1 || true
  else
    if [ -n "$p" ]; then step "أحدّث Codex لآخر نسخة..."; else step "أركّب Codex CLI..."; fi
    npm_global_install || { fail "ما قدرت أركّب Codex عن طريق npm. شيك على النت وجرب مرة ثانية."; return 1; }
  fi
  hash -r
  if ! command -v codex >/dev/null 2>&1; then
    local np; np="$(npm prefix -g 2>/dev/null)/bin"
    [ -x "$np/codex" ] && add_path_to_profiles "$np"
  fi
  if command -v codex >/dev/null 2>&1; then ok "Codex جاهز ($(codex --version 2>/dev/null | head -n1))"; return 0; fi
  fail "Codex تركّب بس ما لقيته بالـ PATH. سكّر الترمنال وافتحه من جديد وشغّل الأداة مرة ثانية."
  return 1
}

# تشغيل أمر مع حد وقت (ماك ما فيه timeout)
run_with_timeout() {
  local secs="$1"; shift
  "$@" & local pid=$!
  ( sleep "$secs"; kill "$pid" 2>/dev/null ) & local w=$!
  wait "$pid"; local rc=$?
  kill "$w" 2>/dev/null; wait "$w" 2>/dev/null
  return $rc
}

# ================= البداية =================
clear 2>/dev/null || true
printf '%s' "$B"
echo "=============================================="
echo "   تركيب Codex على Refuseless  (مزوّد moha)"
echo "=============================================="
printf '%s' "$X"
echo "بتحط مفتاحك بس، والباقي كله أسويه أنا."

if [ ! -f "$CORE" ]; then fail "الملف moha-core.js ناقص. فك الضغط عن الملف كامل وشغّل من جديد."; finish 1; fi

if [ -z "${MOHA_SKIP_PREREQS:-}" ]; then
  step "١) أشيك على البرامج اللازمة..."
  ensure_node || finish 1
  ensure_codex || finish 1
else
  warn "(وضع تجربة: تخطيت تركيب البرامج)"
fi

step "٢) حط مفتاح Refuseless"
echo "الصق المفتاح واضغط Enter (ما بيبان وأنت تكتبه، وهذا طبيعي):"
tries=0
while :; do
  tries=$((tries + 1))
  KEY=""
  IFS= read -r -s KEY || true
  echo
  KEY="$(printf '%s' "$KEY" | tr -d '\r\n\t ')"
  if [ -z "$KEY" ]; then
    if [ "$tries" -ge 3 ]; then fail "ما حطيت مفتاح."; finish 1; fi
    warn "ما وصلني شي، الصق المفتاح مرة ثانية:"; continue
  fi
  step "٣) أضبط Codex وأجيب النماذج وأجرب الاتصال..."
  MOHA_SETUP_KEY="$KEY" node "$CORE"
  rc=$?
  KEY=""
  if [ "$rc" -eq 3 ] && [ "$tries" -lt 3 ]; then
    warn "الصق المفتاح الصحيح مرة ثانية:"; continue
  fi
  break
done
unset KEY
if [ "$rc" -ne 0 ] && [ "$rc" -ne 5 ]; then finish 1; fi

step "٤) أجرب Codex نفسه على نموذجك..."
TESTDIR="$(mktemp -d)"
OUT="$TESTDIR/out.txt"
( cd "$TESTDIR" && run_with_timeout 150 codex exec --skip-git-repo-check --ephemeral -s read-only "Reply with exactly: OK" </dev/null >"$OUT" 2>&1 )
crc=$?
if [ "$crc" -eq 0 ]; then
  ok "Codex اشتغل على Refuseless بنجاح 🎉"
else
  fail "Codex ما قدر يرد. هذي آخر سطور الخطأ:"
  tail -n 8 "$OUT" | sed -E 's/(sk|rl|key)[-_][A-Za-z0-9_-]{8,}/***/g'
  [ "$rc" -eq 5 ] || warn "الإعدادات انحفظت. لو المشكلة من النت أو الرصيد، حلها وشغّل الأداة مرة ثانية."
fi
rm -rf "$TESTDIR"

step "✨ خلاص! طريقة الاستخدام:"
echo "• افتح ترمنال جديد واكتب:  codex"
echo "• تبي نموذج معيّن:          codex -m اسم-النموذج"
echo "• أو بالبروفايل:            codex -p اسم-البروفايل"
echo "• داخل Codex تقدر تغيّر النموذج بـ  /model"
echo "• تطبيق Codex للكمبيوتر يقرا نفس الإعدادات، بس سكّره وافتحه من جديد."
echo
echo "النماذج اللي أضفتها (النموذج ← البروفايل):"
node -e '
const r=require(process.argv[1]);
for (const m of r.models) console.log("  " + (m.s===r.default_model?"⭐ ":"   ") + m.s + "   ←   codex -p " + m.p);
' "$CODEX_DIR/moha-setup-result.json" 2>/dev/null || true
echo
echo "للحذف وإرجاع كل شي: شغّل أداة التنظيف (1-Cleanup)."
if [ "$crc" -eq 0 ]; then finish 0; else finish 2; fi
