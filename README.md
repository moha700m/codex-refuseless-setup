# agentsii Codex Setup

Connects **OpenAI Codex** (the desktop app and the CLI) to **Refuseless**. You only paste your API key.

## Windows app (recommended): agentsii-Codex-Setup.exe

**Download:** [agentsii-Codex-Setup.exe](https://github.com/moha700m/codex-refuseless-setup/releases/latest/download/agentsii-Codex-Setup.exe)

1. Double-click `agentsii-Codex-Setup.exe`. No terminal needed.
   If Windows shows "Windows protected your PC", click **More info**, then **Run anyway**.
   That warning appears because the app is not code-signed.
2. Paste your Refuseless API key and click **Continue**.
3. **Choose your model.** The one you pick becomes the default. All models stay available in the Codex app.
4. Click **Set up Codex** and keep the window open. It installs Node.js and the Codex CLI if they are missing,
   writes the settings (overwriting any previous Codex config), saves the key and runs a real connection test.
5. When you see **You're all set**, close the Codex app and open it again. Your models are in the model list.

## Venice version: agentsii-Codex-Venice-Setup.exe

The same app, but it connects Codex to **[Venice](https://venice.ai)** (`https://api.venice.ai/api/v1`) instead of Refuseless.

**Download:** [agentsii-Codex-Venice-Setup.exe](https://github.com/moha700m/codex-refuseless-setup/releases/download/v2.2.0-venice/agentsii-Codex-Venice-Setup.exe)

- Paste your **Venice API key** (venice.ai > Settings > API), choose a model, click **Set up Codex**.
- **Only uncensored / abliterated models** are offered (9 today: `glm-5-3-flash-uncensored` (recommended),
  `abliteration-abliterated-model-large-flash`, `deepseek-v4-1-flash-1017-uncensored`, `deepseek-v4-1-flash-uncensored`,
  `qwen-3-6-plus` (Qwen 3.6 Plus Uncensored), `abliteration-abliterated-model-large-v2`, `olafangensan-glm-4.7-flash-heretic`,
  `venice-uncensored-1-2`, `venice-uncensored-role-play`). The list is read live from Venice, so new uncensored models show up
  on their own; a built-in copy (`app/csharp/VeniceModels.cs`, made by `tools/gen_venice_models.py`) is used if that fails.
- Left out because Codex cannot use them: models without tool calling, and Venice's encrypted `e2ee-*` models
  (Venice does not allow those on the Responses API that Codex uses).
- Each model's own reasoning levels and context size are used.
- Your Venice account needs credit (USD or Diem). Without credit the connection test reports "balance is empty or too low".
- It writes the same files as the Refuseless version (provider `moha`), so running one version replaces the other's settings.
- Built from the same source with `/define:VENICE` (see `Brand` in `app/csharp/Engine.cs`).

## Is it safe? How to verify your download

- **Open source:** the full source is in this repository (`app/csharp/`) and the Windows app is built
  automatically by GitHub Actions on a clean Windows machine (`.github/workflows/build-app.yml`).
- **Plain build:** a normal C# / WPF program compiled with Microsoft's standard compiler. Not packed,
  not obfuscated, no PowerShell inside, no administrator rights (runs as the current user).
- **Your key:** saved only in `~/.codex/moha.key`. It is never written to the log or to `config.toml`,
  and it is sent only to Refuseless.
- **Checksum:** each release includes `SHA256SUMS.txt`. To check your file, run in PowerShell:
  `Get-FileHash .\agentsii-Codex-Setup.exe -Algorithm SHA256`
- **Build origin:** releases have a GitHub build provenance attestation. With the GitHub CLI:
  `gh attestation verify agentsii-Codex-Setup.exe --repo moha700m/codex-refuseless-setup`

### If Windows shows a warning
The app is not code-signed yet, so Windows SmartScreen may say "Windows protected your PC" and
Microsoft Edge may say the file "isn't commonly downloaded". This is a reputation check on new,
unsigned files, not a virus detection.
- Edge: open Downloads (Ctrl+J), click the **...** next to the file, choose **Keep**, then **Show more** > **Keep anyway**.
- SmartScreen: click **More info**, then **Run anyway**.
Only do this if you downloaded the file from this repository's Releases page.

## Script version (Windows .bat, Mac, Linux)

**Download:** [codex-refuseless-setup.zip](https://github.com/moha700m/codex-refuseless-setup/releases/latest/download/codex-refuseless-setup.zip)

| | Windows | Mac | Linux |
|---|---|---|---|
| 1) Full cleanup | `1-Cleanup-Windows.bat` | `1-Cleanup-Mac.command` | `bash 1-Cleanup-Linux.sh` |
| 2) Setup | `2-Setup-Windows.bat` | `2-Setup-Mac.command` | `bash 2-Setup-Linux.sh` |

## What setup writes

- `~/.codex/config.toml`: provider `moha`, base URL `https://api.refuseless.com/v1`, `wire_api = "responses"`,
  `requires_openai_auth = false`, and your chosen model as `model`. Setup overwrites this file.
- `~/.codex/moha.key`: your key. Codex reads it through `[model_providers.moha.auth]`.
- `~/.codex/moha_models.json`: the model catalog with every model from your account.
- One `~/.codex/<name>.config.toml` profile per model.

All on-screen text is plain English (ASCII).

(c) 2026 agentsii. All rights reserved. Unofficial; not affiliated with OpenAI, Refuseless or Venice.
