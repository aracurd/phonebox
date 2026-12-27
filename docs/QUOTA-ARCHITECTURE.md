# AI accounts and quotas: target architecture

Status: agreed direction for the quota series ([#1711](https://github.com/ersinkoc/phonebox/pull/1711),
[#1712](https://github.com/ersinkoc/phonebox/pull/1712), [#1716](https://github.com/ersinkoc/phonebox/pull/1716),
[#1717](https://github.com/ersinkoc/phonebox/pull/1717), [#1718](https://github.com/ersinkoc/phonebox/pull/1718),
[#1744](https://github.com/ersinkoc/phonebox/pull/1744)). Parts are merged; the remaining steps in section 7 build it.
The fixes already requested in those reviews stay requested; this only changes where the code lands.

Progress: step 1 (#1711), the `layout` option of step 5 (#1716), `ShowsQuota` (#1717), and the shared keyed reader for Z.ai, Ollama, OpenCode Go, Kimi and StepFun are merged. Still to do: MiniMax on the keyed reader, the registry that replaces the lists, `QuotaMatch`, the Settings table, and `IQuotaReader` adapters for Claude and Codex (#1744).

### 1. What was wrong before the shared reader

- **One reader per provider, copied.** The pre-merge Z.ai, Ollama, MiniMax, Grok, Vibe and Cline readers totalled 1,220
  lines. After renaming the provider, Ollama differed from Z.ai in 27 of 166 lines, and the OpenCode Go (162 lines) and
  Kimi (153 lines) readers were duplicated in 33 and 34: the same fields, constants, result enum, tick, fetch and
  back-off. Those line counts describe the pre-merge files. Z.ai, Ollama, OpenCode Go, Kimi and StepFun now use the
  shared keyed reader; the remaining standalone MiniMax, Grok, Vibe and Cline readers still carry their own key, site
  or token logic. Claude (schedule files, cache, Keychain), Codex (a child process), Antigravity (a local CLI/server
  probe) and Command Code (a local file) are different machines.
- **A new provider touches twelve lists:** the whitelist in `Config.cs`, the `Snapshot` core array and its exclusion
  list in `QuotaMonitor.cs`, the try/catch ladder in `RunUsageLoopAsync`, a `Show*Quota` method in `Config.cs`,
  `KeepApiKey` and `Redact`, `SetStateForTest`, the `widgets.json` choice lists, the `cb_*` boxes and key fields in
  `settings.html`, `Q_STYLE`, locale, PRIVACY and GUIDE. #1712 changes 21 files for one provider.
- **Every account is a whole `QuotaMonitor`** (`_extraClaude`, #1711's `_extraAccounts`, #1744's `ExtraCodex`), each
  with its own lazily created `HttpClient` that nothing disposes when the account is removed.
- **Behaviour drifts:** the shared keyed reader now parks the last reading while a provider is hidden; legacy MiniMax
  and Cline keep their own parking logic. The refusal window includes the site (#1718, review item 3).

### 2. Data model: provider, account, id

- **Card id stays `<provider>[@<label>]`** (`claude`, `claude@work`, `zai@work`, `codex@work`). The panel, rules, rings
  and saved widgets already use it; it is never renamed.
- `AccountRef(Provider, Label?)` with `CardId`; a null label is the provider's own account (CLI sign-in or the saved
  key). `QuotaAccount(Ref, Id, Credential)`: `Id` is the stable random id that keeps a key through a rename (#1711),
  `Credential` is one of `CliSignIn`, `Folder(dir)` (Claude `CLAUDE_CONFIG_DIR`, Codex `CODEX_HOME`), `ApiKey(key)`
  (write-only) or later `External` (the ai-usagebar source of #371).
- **No migration of shipped keys.** `claude.extraCredentialDirs` (it also drives sessions, hooks and the pet),
  `zai.apiKey`, `ollama.apiKey` and `minimax.apiKey` stay where they are. `quotaAccounts` (#1711) is the one store for
  every account added from now on: `{ provider, label, id, apiKey? | path? }`. `codexBar.extraCodexHomes` remains the
  authoritative Codex profile store until #1744. That migration first adds `codex` to `QuotaAccount.Providers` and
  `QuotaAccount.PathProviders`, then imports each existing `{ label, dir }` entry as a `quotaAccounts` row
  `{ provider: "codex", label, id, path }`, preserving its label and path and assigning a stable id before
  normalization. The migration must first check the combined row count against `QuotaAccountsConfig.MaxAccounts`
  (currently 10): if capacity is insufficient, either raise that limit in the same migration or refuse the migration
  without changing either store. Never normalize a partial import or retire the legacy array until every profile is
  retained; after the migration `quotaAccounts` is authoritative and the legacy array is no longer read for quotas. The
  `opencodeGo` / `kimi` / `stepfun` objects stay as tiny `{ apiKey }` classes until the registry reads and redacts them
  generically. `AiAccounts.All(config)` will be the one view over all of these.

### 3. One reader interface and registry

New files in `agent/PhoneBox.Agent`:

- `QuotaReader.cs`: `interface IQuotaReader { AccountRef Ref; QuotaProvider? Current; Task TickAsync(long now, CancellationToken ct); }`
  and `QuotaProviderDef(Id, Name, Hosts, Wanted, Merge, Create)`. `Merge` is the per-provider CodexBar policy that
  `Snapshot` applies today (`GrokSelect`, `AntigravitySelect`, `CodexSnapshot`, `CodexBar.Select`); the default is
  `GrokSelect`. `QuotaRegistry.Providers` is the ordered list that replaces the core array, the exclusion list, the
  whitelist, the ladder and `SetStateForTest` parameters (tests seed `registry.Seed(ref, reading)`).
- `KeyedQuotaReader.cs`: the one copy of the scaffold: next-check time with the clock-set-back guard, consecutive
  failures and back-off (1 to 15 minutes), offline retries, 429/503 with `Retry-After`, the refusal window (30 minutes,
  identity = key fingerprint + site), unrecognized reply (15 minutes), `Keep(error)`, the parked reading while the
  provider is hidden (the shared reader parks it; legacy MiniMax and Cline keep their own), one shared `HttpClient`. As built, a provider is a `KeyedQuotaSpec`: `Id`, `Name`, `DefaultPlan`, `NoKeyMessage`,
  `Url()` (a function, so a site can follow a setting; the refusal window counts the address), `HealthyMs` (milliseconds), `Parse(body, nowMs)`, and only where a
  provider differs `Decorate(request)`, `IsRefused(status)` and `StatusMessage(status)`. The key source and the "is this provider shown" check stay outside the spec, in the
  provider's partial of `QuotaMonitor` (`ZaiKeySource`, `IsZaiEnabled`), until the registry takes them. `QuotaMonitor.Zai.cs` is the small partial example; the parsers
  (`ZaiQuota.Parse`, `OpenCodeQuota.Parse`) stay as they are.
- **Fits the keyed reader:** Z.ai, Ollama, OpenCode Go, Kimi, StepFun; MiniMax is the next keyed candidate. **Later, as
  key-source variants, only if the diff shrinks:** Vibe, Grok, Cline. **Adapters behind `IQuotaReader`, not rewritten:** Claude (`ClaudeReader`, replacing
  `_extraClaude`), Codex (`CodexReader` per `CODEX_HOME`, replacing `ExtraCodex`), Antigravity, Command Code.
- `QuotaMonitor` keeps `ExecuteAsync`, `Wake`, the overview and the CodexBar merge; the loop becomes
  `foreach reader in registry.Readers(config)` with one try/catch. The registry builds one reader per
  `AccountRef` and drops it when the account goes (nothing nested, one `HttpClient`).
- **Who is asked:** `AgentConfig.ShowsQuota(AccountRef)` is the one predicate (#1717's seed: the exact account id first,
  then the provider; a ring with no provider is `claude`). It replaces the nine `Show*Quota` methods and is used both by
  the readers and by the `quota-stale` rule, so "not polled on purpose" and "not stale" can never disagree.
- Guard test: registry ids equal the `widgets.json` choice lists and the Settings list.

### 4. One Settings home

The existing card (`data-area="ai"`, slug `quotas`, in `settings.html`) becomes **AI accounts & quotas**. Keep the
heading key `s.quotas.title` so `#s/ai/quotas` links survive; change only the text, and add `data-keywords="api key token
account profile claude codex zai ollama minimax kimi opencode"` (card bodies are not searched today, SETTINGS-REDESIGN
section 1). Inside it:

1. **Tracked services** (today's checkboxes, generated from the registry).
2. **Accounts**, one table: Provider | Label | Credential | Status. Each provider's own account is the first, fixed row
   (its key is the existing write-only field, or "CLI sign-in"). "Add an account" adds a row: key providers take a
   write-only key, Claude and Codex a folder. Status is the card's own `error` from `/api/quotas` (no key, refused,
   rate limited, stale). This replaces the three key inputs, #1711's "Other accounts" block, #1712's and #1718's key
   fields and #1744's profile list. Claude rows still read and write `claude.extraCredentialDirs`; the Claude Code card
   keeps a link to them. A save writes each row to its own store, so nothing is migrated.
3. **Display** (rotation, cards at a time, live Codex quota): unchanged.

### 5. The widget: a List layout on the existing widgets

No `subscriptions` widget. `quotas` and `codexbar` (`widgets.json`; `W.codexbar = W.quotas`) get
`layout: cards | list`, default `cards` (today's paging and rotation). `list` shows every card in one vertical scroll,
never rotates or pages, and ignores the rotation options. Keep #1716's `quotaCard()` extraction, the 200 px / 262 px
list heights, the Smart Stack scroller exclusion, the kept `scrollTop` and its tests. The id `subscriptions` never
ships, so there is nothing to migrate. Accounts need nothing else: `quotaWanted` already shows every `zai@...` card
for a widget set to `zai`.

### 6. Rules on the same model

Keep the three conditions of #1717 (`quota-below`, `quota-error`, `quota-stale`, minutes 1 to 10080, age counted whatever
the `error`). The four copies of the `names.Any(Contains(...))` loop (with `quota-above`) become `QuotaMatch.Cards(quotas,
names)`: an exact card id first, then the provider, then the display name. `quota-stale` asks `ShowsQuota`.

### 7. Order, owners, and what each author changes

1. **#1711 — merged.** It gives the model, `quotaAccounts`, the write-only keys and the account tests that guard
   step 2.
2. **Shared quota abstraction — partially merged.** Z.ai, Ollama, OpenCode Go, Kimi and StepFun use
   `KeyedQuotaReader` / `KeyedQuotaSpec`; MiniMax and the registry remain. The existing tests and `QuotaAccountTests`
   pass unchanged.
3. **Settings: AI accounts & quotas — pending.** Section 4, `GET /api/quota-providers` for the registry, the retitled
   card and the one account table.
4. **#1712 / #1718 — merged as OpenCode Go (#1867) and Kimi for Coding (#1871).** Each replaced its duplicated
   scheduling and fetch scaffold with a `KeyedQuotaSpec` registration. Both keep their `QuotaMonitor` partial (key
   source, enabled check and tick method) and their config class (write-only key redaction and save handling); the
   parser, tests, endpoint, PRIVACY and GUIDE also stay. The merged Kimi implementation covers `api.kimi.com`, site in
   the refusal identity, blank environment variables, and the plan name from the embedded JSON.
5. **#1717 / #1716 — merged.** `ShowsQuota` is in use; `QuotaMatch` remains. The `list` layout from #1716 is merged.
6. **#1744 — Codex profile migration pending.** The existing `codexBar.extraCodexHomes` storage and nested
   `ExtraCodex` monitor remain in place. The pending work is to import those profiles into `quotaAccounts` as
   described in section 2, then read them through a `CodexReader` adapter (no nested monitor); the session marking and
   the path redaction stay. Then the maintainer moves `_extraClaude` to `ClaudeReader`.

Each provider after this is one spec, one parser, one registration, tests and docs.
