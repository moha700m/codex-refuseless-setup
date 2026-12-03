أداة Codex + Refuseless (مزوّد moha)
=====================================

فيها أداتين:
  1- Cleanup  = تنظيف: تحذف Codex القديم وكل إعداداته وملفاته والمفتاح المحفوظ (بدون نسخة احتياطية). Node.js ما تلمسه.
  2- Setup    = تركيب: تحط مفتاحك بس، وهي تركّب Node.js و Codex لو ناقصين، وتجيب كل النماذج من حسابك،
                وتضبط Codex على Refuseless، وتجرب الاتصال وتقولك ✅ أو وش المشكلة.

ويندوز:
  1) كليك يمين على الملف المضغوط ← Extract All (فك الضغط).
  2) دبل كليك على 1-Cleanup-Windows.bat ← اكتب y وEnter.
  3) دبل كليك على 2-Setup-Windows.bat ← الصق المفتاح (كليك يمين) وEnter.
  لو طلع لك "Windows protected your PC" اضغط More info ← Run anyway.

ماك:
  1) دبل كليك على الملف المضغوط عشان ينفك.
  2) كليك يمين على 1-Cleanup-Mac.command ← Open ← Open، واكتب y.
  3) كليك يمين على 2-Setup-Mac.command ← Open ← Open، والصق المفتاح.

لينكس: افتح ترمنال بالمجلد واكتب: bash 1-Cleanup-Linux.sh  ثم  bash 2-Setup-Linux.sh

بعد التركيب:
  • افتح ترمنال جديد واكتب: codex
  • نموذج معيّن:  codex -m deepseek-v4.1-flash-fast
  • أو بروفايل:   codex -p deepseek-v4_1-flash-fast
  • داخل Codex: /model عشان تغيّر النموذج وقوة التفكير (low / high / max)
  • تطبيق Codex للكمبيوتر يقرا نفس الإعدادات (سكّره وافتحه من جديد).

وين انحفظت الأشياء:
  • الإعدادات:  ~/.codex/config.toml   (ويندوز: %USERPROFILE%\.codex\config.toml)
  • المفتاح:    ~/.codex/moha.key  (ملف خاص فيك، Codex يقراه بنفسه، ومو مكتوب داخل الإعدادات)
  • النماذج:    ~/.codex/moha_models.json
