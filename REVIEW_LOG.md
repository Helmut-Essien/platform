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

