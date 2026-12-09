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

Puts your **Refuseless** models into **Claude Code** (Anthropic's coding agent) and into the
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
4. Sets up the **Claude desktop app** (third-party inference, gateway mode).
   Claude Desktop only accepts model names that look like Anthropic models (`claude-...`) and rejects names such as
   glm, deepseek, kimi or qwen. So setup installs a small local bridge and lists each Refuseless model under a
   Claude-style alias:
   - `%LOCALAPPDATA%\agentsii\agentsii-bridge.exe` (a copy of this app, run with `--bridge`) listens on
     `127.0.0.1:47821` only. It starts when you sign in to Windows (`HKCU\...\Run`, entry "agentsii Claude bridge";
     no admin rights).
   - Each model gets a fixed alias such as `claude-sonnet-agentsii-6435`. The model menu shows the real name
     (`labelOverride`). For each request, the bridge puts the real Refuseless model ID back and forwards it to
     `api.refuseless.com`. It also changes an effort level the model doesn't support to the nearest one it does.
   - The bridge stores no key. Claude Desktop sends your key with each request and the bridge passes it on.
     It logs request lines (no content) to `%LOCALAPPDATA%\agentsii\bridge.log`.
   - To remove it, run `agentsii-Claude-Setup.exe --remove-bridge`.

   - **Nothing to do in Claude Desktop.** Setup saves the configuration in Claude Desktop's own configuration
     library (`%LOCALAPPDATA%\Claude-3p\configLibrary\`, plus the Store app's folder if it has one). It marks it as
     applied, the same as **Apply Changes** in the app. The entry is called "Refuseless (agentsii)". It uses
     `deploymentMode: 3p`, so the app opens straight into it instead of the Claude.ai sign-in screen. If Claude Desktop
     is running, setup closes it and opens it again, because the app reads its configuration only at start. The key is
     written unencrypted, and Claude Desktop encrypts it at its next launch (Anthropic's documented behavior for tools
     that write the key). Developer mode is not needed.
   - `--remove-bridge` also removes this entry. Claude Desktop then goes back to the configuration that was applied
     before setup, or to the Claude.ai sign-in if there was none.

   **Back to your Claude account (and back again):** open `agentsii-Claude-Setup.exe` and click
   **Use my Claude account instead** under Continue. Claude Desktop restarts on the Claude.ai sign-in. Claude Code gets
   back the settings it had before setup; if it asks, sign in with `/login`. Your Refuseless setup is kept. The same link
   then reads **Switch Claude back to Refuseless**, which needs no key. From a terminal, use `--use-claude-account` or
   `--use-refuseless`.

   As a fallback, setup also writes `~/.claude/claude-desktop-refuseless.json`. You can import it by hand:
   1. **Help > Troubleshooting > Enable Developer Mode**
   2. **Developer > Configure Third-Party Inference**
   3. Open the configuration picker (top right) and choose **Import configuration...**
   4. Pick the file, then click **Apply Changes** and **Relaunch now**.

   The file contains your key, so don't share it.

After setup, open a new terminal and run `claude`. Switch models with `/model`.

Good to know:
- Anthropic does not officially support non-Claude models in Claude Code. It works through Claude Code's
  LLM-gateway settings (`ANTHROPIC_BASE_URL`), but a future Claude Code update could change something. If that happens,
  run the setup again.
- Claude Code may show a note that it doesn't recognize the model and assumes a 1M-token context window. That is expected,
  and Refuseless models do have a 1M window.
- Auto mode is turned off in the desktop file, because its safety check would run on a Refuseless model instead of Claude.
- Claude Code (the terminal) talks to Refuseless directly and doesn't need the bridge.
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
