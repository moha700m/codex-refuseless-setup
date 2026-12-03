# agentsii Codex Setup

Connects **OpenAI Codex** (the desktop app and the CLI) to **Refuseless**. You only paste your API key.

## Windows app (recommended): agentsii-Codex-Setup.exe

**Download:** [agentsii-Codex-Setup.exe](https://github.com/moha700m/codex-refuseless-setup/releases/download/v2.0.0/agentsii-Codex-Setup.exe)

1. Double-click `agentsii-Codex-Setup.exe`. No terminal needed.
   If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**.
   That warning appears because the app is not code-signed.
2. **Optional, to start clean:** click **Clean up Codex** at the bottom left, then **Clean up**.
   This removes the Codex CLI, all Codex settings, sessions and the saved key. There is no backup. Node.js stays installed.
3. Paste your Refuseless API key and click **Continue**.
4. **Choose your model.** The one you pick becomes the default. All models stay available in the Codex app.
5. Click **Set up Codex** and keep the window open. It installs Node.js and the Codex CLI if they are missing,
   writes the settings, saves the key and runs a real connection test.
6. When you see **You're all set**, close the Codex app and open it again. Your models are in the model list.

## Script version (Windows .bat, Mac, Linux)

**Download:** [codex-refuseless-setup.zip](https://github.com/moha700m/codex-refuseless-setup/releases/latest/download/codex-refuseless-setup.zip)

| | Windows | Mac | Linux |
|---|---|---|---|
| 1) Full cleanup | `1-Cleanup-Windows.bat` | `1-Cleanup-Mac.command` | `bash 1-Cleanup-Linux.sh` |
| 2) Setup | `2-Setup-Windows.bat` | `2-Setup-Mac.command` | `bash 2-Setup-Linux.sh` |

## What setup writes

- `~/.codex/config.toml`: provider `moha`, base URL `https://api.refuseless.com/v1`, `wire_api = "responses"`,
  `requires_openai_auth = false`, and your chosen model as `model`.
- `~/.codex/moha.key`: your key. Codex reads it through `[model_providers.moha.auth]`.
- `~/.codex/moha_models.json`: the model catalog with every model from your account.
- One `~/.codex/<name>.config.toml` profile per model.

All on-screen text is plain English (ASCII).

(c) 2026 agentsii. All rights reserved. Unofficial; not affiliated with OpenAI or Refuseless.
