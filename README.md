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

## Claude version: agentsii-Claude-Setup.exe

Puts your **Refuseless** models into **Claude Code** (Anthropic's coding agent) and makes a one-time import file for the
**Claude desktop app**. Same app, same steps: paste your Refuseless key, choose a model, click **Set up Claude**.

**Download:** [agentsii-Claude-Setup.exe](https://github.com/moha700m/codex-refuseless-setup/releases/latest/download/agentsii-Claude-Setup.exe)

What it does:
1. Installs Node.js 22+ and Claude Code (`npm install -g @anthropic-ai/claude-code`) if they are missing or too old
   (falls back to `winget install Anthropic.ClaudeCode`).
2. Merges Refuseless into `~/.claude/settings.json`. Your other settings stay, and the first original file is kept as
   `settings.before-agentsii.json`. What it sets:
   - `env.ANTHROPIC_BASE_URL = https://api.refuseless.com`
   - `env.ANTHROPIC_AUTH_TOKEN` = your key
   - `model` = your chosen model
   - `modelPicker`: only your Refuseless models appear in `/model`
   - `ANTHROPIC_DEFAULT_OPUS/SONNET/FABLE_MODEL` point to your chosen model, so subagents that ask for those use Refuseless.
   - `ANTHROPIC_DEFAULT_HAIKU_MODEL` points to a fast Refuseless model (for example
     `deepseek-v4.1-flash-abliterated-fast`), used for background tasks.
   - `CLAUDE_CODE_DISABLE_EXPERIMENTAL_BETAS=1`
   - It removes `ANTHROPIC_API_KEY`, `ANTHROPIC_MODEL`, `apiKeyHelper` and the Bedrock/Vertex/Foundry switches, because
     those would send requests elsewhere.
3. Tests the key on `POST /v1/messages`. If Refuseless rejects Claude Code's reasoning or effort fields for your model,
   setup turns them off (`CLAUDE_CODE_DISABLE_THINKING`, `CLAUDE_CODE_EFFORT_LEVEL=auto`). It then runs
   `claude -p "Reply with exactly: OK"` as a real end-to-end test.
4. Writes `~/.claude/claude-desktop-refuseless.json` for the Claude desktop app (third-party inference, gateway mode).
   To use it in the Claude desktop app:
   1. **Help > Troubleshooting > Enable Developer Mode**
   2. **Developer > Configure Third-Party Inference**
   3. Open the configuration picker (top right) and choose **Import configuration...**
   4. Pick the file, then click **Apply Changes** and **Relaunch now**.

   The done screen has a button that shows the file. The file contains your key, so don't share it.

After setup, open a new terminal and run `claude`. Switch models with `/model`.

Good to know:
- Anthropic does not officially support non-Claude models in Claude Code. It works through Claude Code's
  LLM-gateway settings (`ANTHROPIC_BASE_URL`), but a future Claude Code update could change something. If that happens,
  run the setup again.
- Claude Code may show a note that it doesn't recognize the model and assumes a 1M-token context window. That is expected,
  and Refuseless models do have a 1M window.
- Auto mode is turned off in the desktop file, because its safety check calls `claude-sonnet-5`, which Refuseless doesn't serve.
- Your key is stored in `~/.claude/settings.json` (and in the desktop import file). It is never written to the log.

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

(c) 2026 agentsii. All rights reserved. Unofficial; not affiliated with OpenAI, Anthropic or Refuseless.
