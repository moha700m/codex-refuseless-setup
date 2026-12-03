# codex-refuseless-setup

One-click setup that runs **OpenAI Codex** (CLI and the desktop app) on **Refuseless**. You only paste your API key.

All on-screen text is plain English (ASCII) so it displays correctly in the Windows console.

**Download:** from [Releases](../../releases/latest) get `codex-refuseless-setup.zip`.

| | Windows | Mac | Linux |
|---|---|---|---|
| 1) Full cleanup | `1-Cleanup-Windows.bat` | `1-Cleanup-Mac.command` | `bash 1-Cleanup-Linux.sh` |
| 2) Setup | `2-Setup-Windows.bat` | `2-Setup-Mac.command` | `bash 2-Setup-Linux.sh` |

What setup does: installs Node.js (if missing) and `@openai/codex`, fetches every model from `GET /v1/models`
(falls back to the known list), writes `~/.codex/config.toml` with a `moha` provider
(`wire_api = "responses"`, `requires_openai_auth = false`, key read from `~/.codex/moha.key` via `[model_providers.moha.auth]`),
a `model_catalog_json` with all models (efforts low/high/max) and one `~/.codex/<name>.config.toml` profile per model,
then runs a real `/v1/responses` call and a real `codex exec`.

After a fresh Node.js install it refreshes PATH, runs npm with visible progress (this can take 1-3 minutes),
times out after 6 minutes and retries, and falls back to a per-user npm folder if the global install cannot write or hangs.
npm stdin is redirected so postinstall cannot sit on a hidden prompt. It then checks `codex --version`.

Cleanup: closes Codex, uninstalls the CLI (npm / winget / Homebrew), deletes `~/.codex`, cleans the npm cache and removes
`MOHA_API_KEY` plus `OPENAI_*` vars that point to Refuseless. Node.js is kept. No backup.

Tests: `tests/mock_server.py` imitates `/v1/models` + `/v1/responses`; `MOHA_BASE_URL` overrides the base URL.
Unofficial; not affiliated with OpenAI or Refuseless.
