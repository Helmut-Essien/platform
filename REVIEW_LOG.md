# Review Log

## 2026-12-16 — Slice: editable service code (`feat/product-plans`)

### Snapshot

- Repo: `/home/helmut/Documents/My Projects/platform`
- Branch: `feat/product-plans`
- Working tree at start: 9 modified files (API, Shared, Client, API.Tests, docs/skills), no untracked files.
- Diff: 156 insertions / 10 deletions, plus one cache-invalidation test added during review.
- Runtime: .NET SDK 10.0.404 building `net9.0` projects; Docker has no Postgres running and `PLATFORM_TEST_DB` is unset, so Postgres-backed tests were not exercised (the default suite runs without them).
- Commit authorization: granted by the RALPH prompt (mode `balanced`, commit `authorized`).

### Gate state

| Gate | State | Command / evidence |
|------|-------|--------------------|
| Build | PASS | `dotnet build Platform.slnx --nologo` → `Build succeeded. 0 Warning(s) 0 Error(s)` |
| Lint | PASS | No dedicated linter/config in repo; Roslyn analyzers ran in the build with 0 warnings; `git diff --check` clean |
| Test | PASS | `dotnet test Platform.slnx --no-build` → API 717/717, Client 162/162 |
| Performance | N/A | Classification C: admin-only update endpoint, no hot path or stated budget; no benchmark harness |
| Postgres-backed tests | BLOCKED | No Postgres container and `PLATFORM_TEST_DB` unset; not required by the repo's default test command |

### Pass ledger

| Pass | State | Tools | Findings | Dismissals |
|------|-------|-------|----------|------------|
| 1 — Bugs & control flow | PASS | `git diff`, `read`, `grep` | Rename path had no regression test for cache invalidation (P2/Medium) → fixed | Tracked entity left modified on pre-check failure is safe (request-scoped context) |
| 2 — Edge cases & boundaries | PASS | `dotnet test --filter`, `read` | None | Null/blank code = unchanged is deliberate; duplicate/case/whitespace covered by tests |
| 3 — Security | PASS | `git diff \| grep -Ei 'secret\|password\|api[_-]?key'`, controller read | None | Authorization unchanged (`AdminOnly`); audit JSON escapes the code; cache clears stale code |
| 4 — Senior developer | PASS | `git diff --name-only \| grep -i migrat`, build/test, docs read | None | No migration needed (column + unique index already exist); optional `Code` keeps API compatibility; optional cache injection matches existing `IntegrationKeyService` pattern |
| 5 — UI / UX | PASS | Dialog read, `grep` | None | Required + auto-uppercase field with helper text/caption; no a11y regression |

### Findings

**Fixed**

- P2/Medium — the new rename cache-invalidation behaviour had no regression coverage. Added
  `API.Tests/ServiceProductServiceTests.cs:220` (`UpdateAsync_InvalidatesIntegrationKeyCache_WhenCodeChanges`);
  targeted suite 10/10 pass.

**Dismissed**

- Blank/whitespace `code` is treated as "unchanged" rather than rejected — intentional backward compatibility,
  documented in `Shared/Dtos/ServiceProducts/UpdateServiceProductRequest.cs:11-16` and tested at
  `API.Tests/ServiceProductServiceTests.cs:203`.
- Optional `IntegrationKeyCache?` injection — consistent with the existing optional cache parameter in
  `API/Services/IntegrationKeyService.cs:16`; the cache is always registered in
  `API/Extensions/RedisServiceExtensions.cs:49`.

**Open**

- None at P0/P1.

**Out of scope / limitations**

- In-process `IntegrationKeyCache` invalidation is local to one app instance; another instance can serve the old
  product code for up to `IntegrationKeyCacheSeconds` (default 60 s). This is the pre-existing behaviour for key
  revocation/rotation and is bounded by the TTL (`API/Services/Licensing/IntegrationKeyCache.cs:29`).
- Product codes still accept arbitrary characters (pre-existing create behaviour); a rename can therefore produce
  awkward key strings. Not introduced by this slice.
- No extra confirmation dialog for renames that break hard-coded `serviceCode` clients; a caption and helper text
  were added instead (P3 UX note).
- Postgres-backed tests were not run in this environment (see gate table).

### Teardown

- No temporary or sentinel files were created; `.cursor/ralph/` does not exist. Working tree contains only the
  slice changes and this log.

### Residual notes

- Commit created for the slice; all mandatory gates green at commit time.

---

## 2026-12-16 — Follow-up on residual notes

### Items addressed

- **Rename confirmation** — `ServiceProductEditDialog` now shows a warning when the code actually changes and
  requires an explicit checkbox before Save is enabled (`Client/Components/ServiceProductEditDialog.razor:11-17`,
  `:39-45`, `:66`, `:86-90`).
- **Code format** — codes are normalized (trim + uppercase) and must match `^[A-Z0-9][A-Z0-9_-]*$`; invalid values
  return 400 `Code can only contain letters, digits, hyphens and underscores.`
  (`API/Services/ServiceProductService.cs:17-22`, `:71`, `:119`). An unchanged legacy code with other characters is
  still editable so old rows are not locked out.
- **Postgres concurrency path** — added `ConcurrentCodeRenames_UniqueIndexAllowsOnlyOneWinner`
  (`API.Tests/PostgresBehaviorTests.cs:266`), run against a temporary `postgres:16-alpine` container. The full suite
  passed with `PLATFORM_TEST_DB` set (730 API + 162 client), and the container was removed afterwards.
- **Multi-instance cache** — kept as a documented, pre-existing limitation: `IntegrationKeyCache` is in-process, so
  another instance may serve the old code for up to `IntegrationKeyCacheSeconds` (60 s). Cross-instance invalidation
  would need a Redis pub/sub or shared-generation mechanism; it is outside this slice and also affects key
  revocation/rotation.

### Gate state (follow-up)

| Gate | State | Command / evidence |
|------|-------|--------------------|
| Build | PASS | `dotnet build Platform.slnx --nologo` → 0 warnings, 0 errors |
| Lint | PASS | Roslyn analyzers in build; `git diff --check` clean; Postman JSON validated with `jq` |
| Test | PASS | Default suite: 730 API + 162 client. With temporary Postgres: 730 API + 162 client |
| Performance | N/A | Classification C (admin-only update path); no harness |
| Postgres | PASS | Temp `postgres:16-alpine` on `:55432`, `PLATFORM_TEST_DB` set, new race test passed; container removed |

### Teardown

- Temporary container `ralph-pg-review` stopped and auto-removed; `docker ps` shows only the pre-existing
  `sql_dev_2019`. No temporary files or sentinel files created.

---

## 2026-12-16 — Second RALPH run: unpushed commits

### Snapshot

- Repo: `/home/helmut/Documents/My Projects/platform`
- Branch: `feat/product-plans`, upstream `origin/feat/product-plans`
- Slice: 2 unpushed commits `8321b40..1a9021c` (`git log @{u}..HEAD`), cumulative diff vs
  `origin/feat/product-plans`: 12 files, 459 insertions / 15 deletions.
- Working tree at start: clean.
- Runtime: .NET SDK 10.0.404 building `net9.0`; temporary PostgreSQL available via Docker.
- Commit authorization: granted by the RALPH prompt.

### Gate state

| Gate | State | Command / evidence |
|------|-------|--------------------|
| Build | PASS | `dotnet build Platform.slnx --nologo` → `0 Warning(s) 0 Error(s)` |
| Lint | PASS | No dedicated linter; Roslyn analyzers clean; `git diff --check` → `DIFF_CHECK_OK`; Postman JSON valid |
| Test | PASS | Default: API 730/730, Client 162/162 |
| Test (Postgres) | PASS | Temp `postgres:16-alpine` on `:55433`, `PLATFORM_TEST_DB` set: API 730/730, Client 162/162 |
| Performance | N/A | Classification C: admin-only update path, no harness |

### Pass ledger

| Pass | State | Tools | Findings | Dismissals |
|------|-------|-------|----------|------------|
| 1 — Bugs & control flow | PASS | `git diff`, `read` | `CodeChanged` compared a normalized model against the raw stored code, so a legacy lowercase/spaced code would silently block Save after normalization (P2/High) → fixed | Server-side uniqueness/cache paths unchanged and correct |
| 2 — Edge cases & boundaries | PASS | .NET 10 file-based snippet, targeted tests | None | Unicode uppercase does not expand/escape the regex (`ß`, `ﬃ`, `ǰ`, 50-char repeats stay non-matching and length-stable); trailing newline is removed by `Trim()` |
| 3 — Security | PASS | diff scan, controller read | None | Only false positive: the word `secret` appears in this log's own grep-command line; no credential in the slice |
| 4 — Senior developer | PASS | `git diff --name-only`, build/test, docs | None | No migration (column/index already exist); optional `Code` preserves API compatibility; legacy unchanged codes remain editable |
| 5 — UI / UX | PASS | dialog read | Stale acknowledgement: after checking the rename box, further edits kept it checked (P3) → fixed in the same change | Charset is server-validated only; the dialog shows the 400 message instead of pre-validating (P3, matches existing duplicate-code UX) |

### Findings

**Fixed**

- P2/High — `Client/Components/ServiceProductEditDialog.razor:91` compared `NormalizeCode(_model.Code)` with a
  raw `Product.Code`. A stored lowercase/spaced legacy code became `CodeChanged` only when `SaveAsync` normalized
  the model, so the confirmation guard returned silently and Save did nothing. Both sides are now normalized via
  `NormalizeCode`, and `OnCodeEdited` resets the acknowledgement on every edit.
- P3 — the rename acknowledgement could survive a later code edit; `OnCodeEdited` now clears `_confirmCodeChange`.

**Dismissed**

- Unicode case-mapping could change length or bypass `^[A-Z0-9][A-Z0-9_-]*$` — tested on .NET 10: `ß`, `ﬃ`, `ǰ`
  and 50-character repeats remain 1/1 and non-matching. No bypass.
- `$` matches a trailing newline, but `Trim()` removes it before matching; internal newlines do not match.
- No client-side charset validator — server returns a 400 whose message is shown in the existing dialog error alert;
  consistent with duplicate-code handling.

**Out of scope / open**

- Multi-instance integration-key cache invalidation remains an in-process, 60 s-bounded limitation (pre-existing;
  affects key revocation too).
- No automated bUnit coverage for the dialog confirmation gate; the logic is small and build-verified.

### Teardown

- Temporary container `ralph-pg-review-2` stopped and auto-removed; only the pre-existing `sql_dev_2019` remains.
- No temporary files were created. Working tree contains only the dialog fix and this log before commit.

### Result

- Commit created for this run (fix + log); mandatory gates green, no open P0/P1 findings.

---

## 2026-12-16 — Third RALPH run: unpushed commits

### Snapshot

- Repo: `/home/helmut/Documents/My Projects/platform`
- Branch: `feat/product-plans`, upstream `origin/feat/product-plans`
- Slice: 3 unpushed commits (`8321b40`, `1a9021c`, `fd5ef25`), cumulative diff vs `origin/feat/product-plans`.
- Working tree at start: clean.
- Runtime: .NET SDK 10.0.404 (`net9.0`); temporary PostgreSQL available via Docker.
- Commit authorization: granted by the RALPH prompt.

### Gate state

| Gate | State | Command / evidence |
|------|-------|--------------------|
| Build | PASS | `dotnet build Platform.slnx --nologo` → `0 Warning(s) 0 Error(s)` |
| Lint | PASS | Roslyn analyzers clean; `git diff --check` clean; Postman JSON valid |
| Test | PASS | Default: API 730/730, Client 162/162 |
| Test (Postgres) | PASS | Temp `postgres:16-alpine` on `:55434`, `PLATFORM_TEST_DB` set: API 730/730, Client 162/162 |
| Performance | N/A | Classification C: admin-only update path, no harness |

### Pass ledger

| Pass | State | Tools | Findings | Dismissals |
|------|-------|-------|----------|------------|
| 1 — Bugs & control flow | PASS | `git diff`, `read` | A stale edit dialog resubmitted its prefilled code, so saving an unrelated field could silently rename the product back after another admin renamed it (P2/High) → fixed | Server uniqueness/cache/format paths unchanged |
| 2 — Edge cases & boundaries | PASS | tests, `read` | None | Legacy lowercase/spaced codes still compare equal via `NormalizeCode`; blank code remains unchanged; retry keeps the entered code because the request is built as a copy |
| 3 — Security | PASS | diff scan, controller read | None | Format validation narrows key-string inputs; authorization unchanged (`AdminOnly`); audit JSON escapes the code |
| 4 — Senior developer | PASS | `git diff --name-only`, build/test | None | No migration; missing `code` still means unchanged for older clients; tests and docs kept in sync |
| 5 — UI / UX | PASS | dialog read | Retry after a failed save would have emptied the code if the model were mutated → avoided with a request copy | Charset is server-validated only (400 shown in the dialog); no bUnit dialog test (P3) |

### Findings

**Fixed**

- P2/High — `Client/Components/ServiceProductEditDialog.razor:146-157`: build the submitted request as a copy and set
  `Code` to `null` unless it actually changed. A stale dialog can no longer revert another admin's rename, and a failed
  save keeps the field populated because `_model` is not mutated.

**Dismissed**

- Stale overwrites of `Name`, `Description` and `DefaultMaxDevices` remain possible between concurrent admins — these
  are pre-existing lost-update behaviours outside this slice (no version token exists on `ServiceProduct`).
- Blank/whitespace code still means "unchanged", preserving older-client compatibility; tested.
- Client-side charset pre-validation is not added; the server's 400 is shown through the existing error alert.

**Out of scope / open**

- Multi-instance integration-key cache invalidation remains in-process and 60 s-bounded (pre-existing; also affects
  key revocation/rotation).
- No automated bUnit coverage for the dialog confirmation gate or the stale-dialog omission.

### Teardown

- Temporary container `ralph-pg-review-3` stopped and auto-removed; only the pre-existing `sql_dev_2019` remains.
- No temporary files were created. Working tree contains only the dialog fix and this log before commit.

### Result

- Commit created for this run (fix + log); mandatory gates green, no open P0/P1 findings.

---

## 2026-12-16 — Fourth RALPH run: unpushed commits

### Snapshot

- Repo: `/home/helmut/Documents/My Projects/platform`
- Branch: `feat/product-plans`, upstream `origin/feat/product-plans`
- Slice: 4 unpushed commits (`8321b40`, `1a9021c`, `fd5ef25`, `ce3c087`); cumulative diff vs upstream:
  12 files, 602 insertions / 16 deletions.
- Working tree at start: clean.
- Runtime: .NET SDK 10.0.404 (`net9.0`); temporary PostgreSQL available via Docker.
- Commit authorization: granted by the RALPH prompt.

### Gate state

| Gate | State | Command / evidence |
|------|-------|--------------------|
| Build | PASS | `dotnet build Platform.slnx -c Release --nologo` → `0 Warning(s) 0 Error(s)` |
| Lint | PASS | Roslyn analyzers clean; `git diff --check @{u}..HEAD` → `DIFF_CHECK_OK`; Postman JSON valid (`jq empty`) |
| Test | PASS | `dotnet test Platform.slnx -c Release --no-build --nologo`: API 730/730, Client 162/162 |
| Test (Postgres) | PASS | Temp `postgres:16-alpine` on `:55435`, `PLATFORM_TEST_DB` set, Release: API 730/730, Client 162/162 |
| Performance | N/A | Classification C: admin-only update path, no harness |

### Pass ledger

| Pass | State | Tools | Findings | Dismissals |
|------|-------|-------|----------|------------|
| 1 — Bugs & control flow | PASS | `git diff`, `read` | None new; stale-dialog omission and copy-on-submit re-verified in the final component | Request mapping repeats field names, but is explicit and small |
| 2 — Edge cases & boundaries | PASS | tests, `read` | None | Legacy lowercase/spaced codes, blank code and retry-after-failure keep working; Release suite covers them |
| 3 — Security | PASS | diff scan, controller read | None | Only this log's own grep-command line matched the secret scan; authorization unchanged (`AdminOnly`); format validation narrows key-string inputs |
| 4 — Senior developer | PASS | `git diff --name-only`, Release build/test | None | No migration; missing/`null` code still means unchanged for older clients; docs and tests in sync |
| 5 — UI / UX | PASS | dialog read | None | Charset remains server-validated only (400 shown in the dialog); no bUnit dialog test (P3) |

### Findings

**Fixed**

- None new in this run. The P2/High stale-dialog fix from the third run was re-verified by reading the final component
  and running the Release suite with and without PostgreSQL.

**Dismissed**

- Stale overwrites of `Name`, `Description` and `DefaultMaxDevices` remain possible between concurrent admins — pre-existing
  lost-update behaviour outside this slice.
- Multi-instance `IntegrationKeyCache` invalidation remains in-process and 60 s-bounded (pre-existing; also affects key
  revocation/rotation).
- No client-side charset pre-validation and no automated dialog test — P3 UI notes.
- `Regex` without an explicit timeout is safe here: `[MaxLength(50)]` bounds the input and the pattern is linear.

### Teardown

- Temporary container `ralph-pg-review-4` stopped and auto-removed; only the pre-existing `sql_dev_2019` remains.
- No temporary files were created; `/tmp/opencode` and `.cursor/ralph/` are empty/absent.

### Result

- Log-only commit for this run; no code changes were needed. Mandatory gates green, no open P0/P1 findings.
