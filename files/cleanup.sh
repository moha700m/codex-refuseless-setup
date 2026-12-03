#!/usr/bin/env bash
# أداة تنظيف Codex بالكامل قبل التركيب — ماك ولينكس
# تحذف Codex CLI وكل إعداداته وملفاته والمفتاح المحفوظ. Node.js يبقى زي ما هو.
set -u

if [ -t 1 ] && [ -z "${NO_COLOR:-}" ]; then
  G=$'\033[32m'; Y=$'\033[33m'; C=$'\033[36m'; B=$'\033[1m'; X=$'\033[0m'
else
  G=""; Y=""; C=""; B=""; X=""
fi
ok()   { printf '%s✅ %s%s\n' "$G" "$1" "$X"; }
warn() { printf '%s⚠️  %s%s\n' "$Y" "$1" "$X"; }
step() { printf '\n%s%s%s\n' "$B$C" "$1" "$X"; }
finish() {
  echo
  if [ -t 0 ] && [ -z "${MOHA_NO_PAUSE:-}" ]; then read -r -p "اضغط Enter عشان تقفل..." _ || true; fi
  exit "${1:-0}"
}
REMOVED=()
removed() { REMOVED+=("$1"); ok "$1"; }

# المجلدات اللي بتنحذف
DIRS=("$HOME/.codex")
if [ -n "${CODEX_HOME:-}" ] && [ "${CODEX_HOME%/}" != "$HOME/.codex" ] && [ "${CODEX_HOME%/}" != "$HOME" ] && [ "${CODEX_HOME%/}" != "/" ]; then
  DIRS+=("${CODEX_HOME%/}")
fi
PROFILES=("$HOME/.zshrc" "$HOME/.zprofile" "$HOME/.zshenv" "$HOME/.bashrc" "$HOME/.bash_profile" "$HOME/.profile" "$HOME/.config/fish/config.fish")

clear 2>/dev/null || true
printf '%s' "$B"
echo "=============================================="
echo "      تنظيف Codex بالكامل (قبل التركيب)"
echo "=============================================="
printf '%s' "$X"
echo "بحذف التالي:"
echo "  • برنامج Codex CLI (npm / Homebrew)"
for d in "${DIRS[@]}"; do echo "  • المجلد $d (الإعدادات، auth.json، المحادثات، السجلات، الكاش)"; done
echo "  • كاش npm"
echo "  • المتغير MOHA_API_KEY، و OPENAI_API_KEY / OPENAI_BASE_URL لو كانت على refuseless"
echo "  • بسكّر أي Codex شغّال"
echo "Node.js ما بلمسه."
echo
printf '%s' "${Y}متأكد تبي تحذف كل هذا؟ ما فيه نسخة احتياطية. (y/n): ${X}"
ANS=""
IFS= read -r ANS || true
case "$ANS" in
  y|Y|yes|YES|Yes|ن|نعم|اي|ايه|إيه) ;;
  *) warn "لغيت. ما حذفت شي."; finish 0 ;;
esac

step "١) أسكّر Codex لو شغّال..."
killed=0
for name in codex Codex codex-cli; do
  if pkill -x "$name" 2>/dev/null; then killed=1; fi
done
if pkill -f "@openai/codex" 2>/dev/null; then killed=1; fi
if [ "$killed" -eq 1 ]; then sleep 1; removed "سكّرت عمليات Codex الشغّالة"; else ok "ما فيه Codex شغّال"; fi

step "٢) أحذف برنامج Codex CLI..."
found=0
if command -v npm >/dev/null 2>&1; then
  if npm ls -g --depth=0 @openai/codex >/dev/null 2>&1; then
    npm uninstall -g @openai/codex --loglevel=error >/dev/null 2>&1 && { removed "حذفت Codex من npm"; found=1; }
  fi
  for pfx in "$HOME/.npm-global" "/usr/local" "/opt/homebrew"; do
    if [ -d "$pfx/lib/node_modules/@openai/codex" ]; then
      npm uninstall -g --prefix "$pfx" @openai/codex --loglevel=error >/dev/null 2>&1 && { removed "حذفت Codex من $pfx"; found=1; }
    fi
  done
fi
if command -v brew >/dev/null 2>&1; then
  if brew list --formula codex >/dev/null 2>&1; then brew uninstall --formula codex >/dev/null 2>&1 && { removed "حذفت Codex من Homebrew"; found=1; }; fi
  if brew list --cask codex >/dev/null 2>&1; then brew uninstall --cask codex >/dev/null 2>&1 && { removed "حذفت Codex (cask) من Homebrew"; found=1; }; fi
fi
# نسخ مستقلة (سكربت التركيب الرسمي)
for f in "$HOME/.local/bin/codex" "$HOME/bin/codex"; do
  if [ -e "$f" ] && "$f" --version 2>/dev/null | grep -qi "codex"; then rm -f "$f" && { removed "حذفت $f"; found=1; }; fi
done
hash -r
[ "$found" -eq 1 ] || ok "Codex CLI مو مركّب أصلاً"

step "٣) أحذف مجلد الإعدادات والملفات..."
for d in "${DIRS[@]}"; do
  if [ -e "$d" ]; then rm -rf "$d" && removed "حذفت $d"; else ok "$d مو موجود"; fi
done

step "٤) أنظف كاش npm..."
if command -v npm >/dev/null 2>&1; then
  npm cache clean --force >/dev/null 2>&1 && removed "نظفت كاش npm"
  rm -rf "$HOME/.npm/_npx" 2>/dev/null || true
else
  ok "npm مو موجود"
fi

step "٥) أشيل المفاتيح من متغيرات البيئة..."
for f in "${PROFILES[@]}"; do
  [ -f "$f" ] || continue
  tmp="$(mktemp)"
  # يشيل: MOHA_API_KEY دايماً، و OPENAI_* لو فيها refuseless.
  # لو OPENAI_BASE_URL بنفس الملف على refuseless يشيل OPENAI_API_KEY كمان.
  if grep -Eiq '^[[:space:]]*(export[[:space:]]+|set[[:space:]]+-gx[[:space:]]+)?OPENAI_BASE_URL[=[:space:]].*refuseless' "$f"; then rmok=1; else rmok=0; fi
  awk -v rmok="$rmok" '
    BEGIN{IGNORECASE=1}
    {
      line=$0; low=tolower(line)
      if (line ~ /^[ \t]*(export[ \t]+|set[ \t]+-gx[ \t]+)?MOHA_API_KEY[= \t]/) next
      if (line ~ /^[ \t]*(export[ \t]+|set[ \t]+-gx[ \t]+)?OPENAI_(BASE_URL|API_BASE|API_KEY)[= \t]/ && (index(low,"refuseless")>0 || (rmok==1 && line ~ /OPENAI_API_KEY/))) next
      print
    }' "$f" > "$tmp"
  if ! cmp -s "$f" "$tmp"; then cat "$tmp" > "$f" && removed "شلت المفاتيح من $f"; fi
  rm -f "$tmp"
done
if [ "$(uname -s)" = "Darwin" ] && command -v launchctl >/dev/null 2>&1; then
  launchctl unsetenv MOHA_API_KEY 2>/dev/null || true
  case "$(launchctl getenv OPENAI_BASE_URL 2>/dev/null)" in *refuseless*) launchctl unsetenv OPENAI_BASE_URL; launchctl unsetenv OPENAI_API_KEY; removed "شلت OPENAI_* من launchctl" ;; esac
fi
ok "خلصت المتغيرات (افتح ترمنال جديد عشان يطبّق)"

step "✨ التنظيف خلص"
if [ "${#REMOVED[@]}" -eq 0 ]; then
  echo "ما كان فيه شي ينحذف، الجهاز نظيف."
else
  echo "اللي انحذف:"
  for r in "${REMOVED[@]}"; do echo "  - $r"; done
fi
echo
echo "Node.js باقي زي ما هو. الحين شغّل أداة التركيب (2-Setup)."
finish 0
