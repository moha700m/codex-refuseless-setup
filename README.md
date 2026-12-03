# codex-refuseless-setup

أداة بضغطة وحدة تشغّل **OpenAI Codex** (CLI وتطبيق الكمبيوتر) على **Refuseless** — تحط المفتاح بس.

**التحميل:** من [Releases](../../releases/latest) نزّل `codex-refuseless-setup.zip`.

| | ويندوز | ماك | لينكس |
|---|---|---|---|
| 1) تنظيف كامل | `1-Cleanup-Windows.bat` | `1-Cleanup-Mac.command` | `bash 1-Cleanup-Linux.sh` |
| 2) تركيب | `2-Setup-Windows.bat` | `2-Setup-Mac.command` | `bash 2-Setup-Linux.sh` |

What setup does: installs Node.js (if missing) and `@openai/codex`, fetches every model from `GET /v1/models`
(falls back to the known list), writes `~/.codex/config.toml` with a `moha` provider
(`wire_api = "responses"`, `requires_openai_auth = false`, key read from `~/.codex/moha.key` via `[model_providers.moha.auth]`),
a `model_catalog_json` with all models (efforts low/high/max) and one `~/.codex/<name>.config.toml` profile per model,
then runs a real `/v1/responses` call and a real `codex exec`.

Cleanup: closes Codex, uninstalls the CLI (npm / winget / Homebrew), deletes `~/.codex`, cleans the npm cache and removes
`MOHA_API_KEY` plus `OPENAI_*` vars that point to Refuseless. Node.js is kept. No backup.

Tests: `tests/mock_server.py` imitates `/v1/models` + `/v1/responses`; `MOHA_BASE_URL` overrides the base URL.
Unofficial; not affiliated with OpenAI or Refuseless.
