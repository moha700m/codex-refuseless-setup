Codex + Refuseless setup (provider moha)
=======================================

This ZIP has two tools:

  1- Cleanup  = Removes old Codex, all of its settings and files, and the saved key
                (no backup). Node.js is left installed.
  2- Setup    = You paste your API key only. It installs Node.js and Codex if needed,
                fetches all models from your account, configures Codex for Refuseless,
                tests the connection, and tells you [OK] or what went wrong.

Windows:
  1) Right-click the ZIP, then Extract All.
  2) Double-click 1-Cleanup-Windows.bat, type y, and press Enter.
  3) Double-click 2-Setup-Windows.bat, paste your key (right-click), and press Enter.
  If you see "Windows protected your PC", click More info, then Run anyway.

Mac:
  1) Double-click the ZIP to extract it.
  2) Right-click 1-Cleanup-Mac.command -> Open -> Open, then type y.
  3) Right-click 2-Setup-Mac.command -> Open -> Open, then paste your key.

Linux: open a terminal in this folder and run:
  bash 1-Cleanup-Linux.sh
  then
  bash 2-Setup-Linux.sh

After setup:
  - Open a new terminal and type:  codex
  - A specific model:  codex -m deepseek-v4.1-flash-fast
  - Or by profile:     codex -p deepseek-v4_1-flash-fast
  - Inside Codex: /model to switch the model and reasoning effort (low / high / max)
  - The Codex desktop app reads the same settings. Close it and open it again.

Where things are saved:
  - Settings:  ~/.codex/config.toml   (Windows: %USERPROFILE%\.codex\config.toml)
  - API key:   ~/.codex/moha.key  (private file; Codex reads it itself; it is not written in the settings file)
  - Models:    ~/.codex/moha_models.json
