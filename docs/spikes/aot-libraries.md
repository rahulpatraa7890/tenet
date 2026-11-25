# Spike T0.5 — Native AOT with the risky libraries

Date: 2026-11-25. Machine: Windows 11 x64, .NET SDK 10.0.404 (runtime 10.0.15), VS 2026 Build Tools (MSVC 14.52).
Code: `spikes/AotSpike` (throw-away; versions in `spikes/Directory.Packages.props`, not the product's).

## Result

`dotnet publish spikes/AotSpike -c Release -r win-x64 -warnaserror` (PublishAot) → **0 warnings, 0 errors**.
The native binary (13 MB, plus `e_sqlite3.dll` 1.9 MB beside it) passes every check:

| Check | Library | Result |
|---|---|---|
| SQLite: `journal_mode=WAL`, `busy_timeout=5000`, `foreign_keys=ON`, write + read | Microsoft.Data.Sqlite 10.0.15 (SQLite 3.53.3) | pass |
| YAML round trip with the static (source-generated) context | YamlDotNet 18.1.0 + Vecc.YamlDotNet.Analyzers.StaticGenerator 18.1.0 | pass |
| YAML: an unknown key (`llm:`) throws `YamlException` | same | pass — the default already gives SPEC §5.2's "unknown key = error" |
| JSON round trip, source generation | System.Text.Json (in box) | pass |
| Claude Messages API called directly, behind an `IChatClient` adapter, custom base URL, through a proxy | `HttpClient` + source-generated JSON, Microsoft.Extensions.AI 11.0.1 | pass |
| OpenAI-compatible base URL (gateway) through a proxy | Microsoft.Extensions.AI.OpenAI 11.0.1 (`OpenAIClient` with `Endpoint`, `.AsIChatClient()`) | pass |
| No request body contains `"tools"` | both clients | pass |

`tenet` itself: `dotnet publish src/Tenet.Cli -c Release -r win-x64 -p:PublishAot=true -warnaserror` → 0 warnings, 3 MB, `tenet --version` runs.

## Findings

1. **The Anthropic C# SDK (13.14.0) is not AOT-safe.** It serialises with reflection-based System.Text.Json. With `IsAotCompatible` (which turns reflection-based JSON off) every call fails at run time with *"Reflection-based serialization has been disabled for this application"*, directly and through its `AsIChatClient()`. The build itself shows no warning, so only a run catches it. **Owner decision (2026-11-25, option 1):** call the Messages API directly with `HttpClient` and source-generated JSON behind Tenet's own `IChatClient` adapter. TECH_STACK.md and PLAN.md T0.5 were updated first (commit 27f230f).
2. **Direct Messages API shape that worked:** `POST {base}/v1/messages`, headers `x-api-key`, `anthropic-version: 2026-10-21`, `content-type: application/json`; snake_case body via `JsonSourceGenerationOptions(PropertyNamingPolicy = SnakeCaseLower)`. Send the body as pre-serialised UTF-8 bytes (exact `Content-Length`), not `JsonContent` (chunked); it is simpler to redact-check and works with strict proxies.
3. **Proxy:** both clients honour `HTTP_PROXY` / `HTTPS_PROXY` through .NET's default proxy with no extra code. The test endpoint host (`llm.spike.invalid`) does not resolve, so a pass proves the request went through the proxy. Not covered: `NO_PROXY` and `SSL_CERT_FILE` / private CAs; they belong in T2.5 tests.
4. **SQLite native library:** side-by-side `e_sqlite3.dll` works under AOT with no extra setup. Static linking was **not** tried; v1 ships the library beside the executable (allowed by TECH_STACK.md "otherwise shipped beside the executable"). Release archives (T6.1) must include it for every RID.
5. **YamlDotNet static context** needs classes with a parameterless constructor and settable properties marked `[YamlSerializable]`, and a `partial class … : StaticContext` marked `[YamlStaticContext]`. Records with `init` only were not used. The generator package `Vecc.YamlDotNet.Analyzers.StaticGenerator` is required; it is part of "YamlDotNet with its static context" in TECH_STACK.md.
6. **Microsoft.Data.Sqlite version:** use the 10.0.x line (matches .NET 10 LTS); 11.0.0 belongs to .NET 11.
7. **Dev machine setup (Windows):** after installing the VS Build Tools, the AOT link step calls `vswhere.exe`, which is not on `PATH`. Add `C:\Program Files (x86)\Microsoft Visual Studio\Installer` to `PATH` (or publish from a "Developer PowerShell"). CI runners already have it.

## Not verified here

- Other RIDs (macOS, Linux glibc and musl, arm64): covered by the CI AOT job only for `tenet --version`; the libraries above are checked on win-x64 only.
- Hook start time (T0.6) and ast-grep (T0.7) are separate spikes.
