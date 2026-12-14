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
   writes the settings, saves the key and runs a real connection test. If you already had your own Codex settings
   (`~/.codex/config.toml`), setup keeps a copy of them first, as `config.before-agentsii.toml`.
5. When you see **You're all set**, close the Codex app and open it again. Your models are in the model list.

**Back to the original Codex:** open `agentsii-Codex-Setup.exe` and click **Restore the original Codex** under
Continue (the link shows while agentsii is set up). From a terminal: `agentsii-Codex-Setup.exe --restore-codex`.
- Your own Codex settings from before setup come back exactly as they were. Versions before 2.3.0 kept no copy: then
  the agentsii parts are taken out of `config.toml` and everything else in it stays, for example the folders you
  trusted. If nothing else is left, the file is removed and Codex uses its normal settings.
- The saved key (`moha.key`), the model list (`moha_models.json`), `moha-setup-result.json` and the per-model files
  (`*.config.toml` that start with `# moha-profile`) are deleted.
- Environment variables that older or hand-made setups used are removed: `MOHA_API_KEY`, and `OPENAI_BASE_URL`,
  `OPENAI_API_BASE` and `OPENAI_API_KEY` when they point to this provider or hold the saved key. Variables set for all
  users need the app to run as administrator.
- Codex itself, Node.js, your Codex sign-in (`auth.json`) and your chats are not changed.
- Close the Codex app and open it again. If Codex asks you to sign in, use your ChatGPT or OpenAI account.
- To use agentsii again later, run the setup with your key.

## Claude version: agentsii-Claude-Setup.exe

Puts your **Refuseless** models into **Claude Code** (Anthropic's coding agent) and into a second Claude desktop app,
**Claude (agentsii)**. Your own Claude app stays as it is, signed in to your Claude account. Same app, same steps:
paste your Refuseless key, choose a model, click **Set up Claude**.

**Download:** [agentsii-Claude-Setup.exe](https://github.com/moha700m/codex-refuseless-setup/releases/latest/download/agentsii-Claude-Setup.exe)

What it does:
1. **Makes a second Claude app, Claude (agentsii).** This is the first step, and your own Claude app is not changed.
   - If Claude Desktop is installed and new enough, setup copies it to `%LOCALAPPDATA%\agentsii\claude-app`.
     If it is not installed or is too old, setup downloads Anthropic's official Windows package from `claude.ai`
     (about 330 MB) and unpacks the app from it. Nothing is installed for the whole computer and no admin rights are needed.
   - Setup checks that `claude.exe` has Anthropic's digital signature before it uses it.
   - The copy keeps all its data in its own folder, `%LOCALAPPDATA%\agentsii\claude-data`. It never shares a sign-in,
     chats or settings with your own Claude app.
   - It opens straight on your Refuseless models (third-party inference, gateway mode), with no Claude.ai sign-in.
     It doesn't take over `claude://` links and doesn't update itself. To update it, run setup again: setup refreshes the
     copy when your installed Claude or the online version is newer.
   - **Claude (agentsii)** is added to the Start menu and the desktop, next to your own **Claude**. Shortcuts that an
     older version of this setup named "Claude (Refuseless)" are replaced.
   - If an older version of this setup put Refuseless into your own Claude app, setup takes it out and gives your app back
     the configuration it had before (or the Claude.ai sign-in).
2. Installs Node.js 22+ and Claude Code (`npm install -g @anthropic-ai/claude-code`) if they are missing or too old
   (falls back to `winget install Anthropic.ClaudeCode`).
3. Merges Refuseless into `~/.claude/settings.json`. Your other settings stay, and the first original file is kept as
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
4. Tests the key on `POST /v1/messages`. If Refuseless rejects Claude Code's reasoning or effort fields for your model,
   setup turns them off (`CLAUDE_CODE_DISABLE_THINKING`, `CLAUDE_CODE_EFFORT_LEVEL=auto`). It then runs
   `claude -p "Reply with exactly: OK"` as a real end-to-end test.
5. Connects **Claude (agentsii)** to your models (third-party inference, gateway mode).
   Claude Desktop only accepts model names that look like Anthropic models (`claude-...`) and rejects names such as
   glm, deepseek, kimi or qwen. So setup installs a small local bridge and lists each Refuseless model under a
   Claude-style alias:
   - `%LOCALAPPDATA%\agentsii\agentsii-bridge.exe` (a copy of this app, run with `--bridge`) listens on
     `127.0.0.1:47821` only. It starts when you sign in to Windows (`HKCU\...\Run`, entry "agentsii Claude bridge";
     no admin rights). The Claude (agentsii) shortcuts also start it if it isn't running.
   - Each model gets a fixed alias such as `claude-sonnet-agentsii-6435`. The model menu shows the real name
     (`labelOverride`). For each request, the bridge puts the real Refuseless model ID back and forwards it to
     `api.refuseless.com`. It also changes an effort level the model doesn't support to the nearest one it does.
   - The bridge stores no key. Claude (agentsii) sends your key with each request and the bridge passes it on.
     It logs request lines (no content) to `%LOCALAPPDATA%\agentsii\bridge.log`.
     When the server answers with an error, the bridge replaces the provider's name and web addresses in it with
     "agentsii", so the app only ever shows the agentsii name.
   - **Nothing to do in the app.** Setup saves the configuration in the copy's own configuration library
     (`%LOCALAPPDATA%\agentsii\claude-data\Local\Claude-3p\configLibrary\`) and marks it as applied, the same as
     **Apply Changes** in the app. The entry is called "agentsii". The key is written unencrypted, and the
     app encrypts it at its next launch (Anthropic's documented behavior for tools that write the key).
     Developer mode is not needed.

**Claude Code: back to your Claude account (and back again):** open `agentsii-Claude-Setup.exe` and click
**Claude Code: use my Claude account instead** under Continue. Claude Code gets back the settings it had before setup;
if it asks, sign in with `/login`. Your Refuseless setup is kept. The same link then reads
**Claude Code: switch back to agentsii**, which needs no key. From a terminal, use `--use-claude-account` or
`--use-agentsii`. The two Claude apps don't need this: Claude (agentsii) is always on agentsii, and your own
Claude app stays on your account.

**Remove Claude (agentsii) and the bridge:** run `agentsii-Claude-Setup.exe --remove-bridge`. It closes and deletes
Claude (agentsii), its data and shortcuts, and the bridge (the whole `%LOCALAPPDATA%\agentsii` folder). Your own Claude
app is not changed. Claude Code's settings are not changed either; use the switch above for those.
The shortcuts run `%LOCALAPPDATA%\agentsii\agentsii-bridge.exe --open-claude`, which starts the bridge if needed and
opens Claude (agentsii) with its own data folder.

As a fallback, setup also writes `~/.claude/claude-desktop-agentsii.json` (older versions named it
`claude-desktop-refuseless.json`; setup deletes that one). You can import it by hand into a Claude app:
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
- Your key is stored in `~/.claude/settings.json`, in the configuration of Claude (agentsii) (the app encrypts it at its
  next launch) and in the desktop import file. It is never written to the log.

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
  `requires_openai_auth = false`, and your chosen model as `model`. Setup overwrites this file. The Windows app
  (2.3.0 and later) first keeps your own earlier file as `~/.codex/config.before-agentsii.toml`, for
  **Restore the original Codex**.
- `~/.codex/moha.key`: your key. Codex reads it through `[model_providers.moha.auth]`.
- `~/.codex/moha_models.json`: the model catalog with every model from your account.
- One `~/.codex/<name>.config.toml` profile per model.

All on-screen text is plain English (ASCII).

(c) 2026 agentsii. All rights reserved. Unofficial; not affiliated with OpenAI, Anthropic or Refuseless.
