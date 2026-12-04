# Architecture

## Layers (dependencies point inward)

```
Presentation (WPF, MVVM) ──► Application ──► Domain ──► Shared
Infrastructure ───────────► Application
Persistence ──────────────► Application, Domain
```

* **Domain** – entities, `PermissionCatalog`, `RoleTemplates`. No framework dependencies.
* **Application** – interfaces (`IAuthService`, `IFirstRunService`, `INumberSequenceService`, `IAuditService`, ...), `UserSession`, `PasswordPolicy`.
* **Persistence** – `AppDbContext` and the services that need it. Business workflows that touch data live here as services behind Application interfaces.
* **Infrastructure** – Argon2id hasher, clock, data-folder resolution, Serilog setup.
* **Presentation** – Views contain no data access. ViewModels reach services only through `IScopedExecutor`, which gives every operation its own DI scope (one DbContext per operation).

Deviation from the specification: no generic repository layer. EF Core's `DbContext` is already a unit of work, and services expose use-case methods instead. This keeps transactions simple and avoids a pass-through abstraction.

## Key decisions

| Topic | Decision | Why |
|---|---|---|
| Money | `long` minor units (1 SDG = 100). `Money` struct; decimals with >2 places are rejected, never rounded. | No float/decimal rounding errors in SQLite. |
| Time | UTC everywhere in storage (converter on every `DateTime`); local time only in UI. | Consistent timestamps. |
| Numbering | `NumberSequences` table, incremented in the caller's transaction, guarded by a concurrency token. | Gap-free receipt numbers; a rolled-back operation does not burn a number. |
| Integrity rules | `AppDbContext.SaveChanges` blocks edits/deletes of append-only entities (`AuditLog`; posted finance records later), converts deletes of soft-deletable entities to archive, stamps audit columns, bumps `Version`. | One place, cannot be bypassed by UI code. |
| Concurrency | `Version` column as optimistic token. | Second writer gets an exception, not silent overwrite. |
| SQLite | `Foreign Keys=True`, `Pooling=False` (releases file for backup/restore), WAL, `synchronous=FULL` (power cuts). | Integrity first. |
| Passwords | Argon2id, 32 MiB, 3 iterations, 2 lanes, 16-byte salt; parameters stored in the hash; re-hash on login if weaker. | Offline, no external dependency beyond one library. |
| Login | Generic error for unknown user vs wrong password, constant-time work for unknown users, lock after 5 failures for 15 minutes (both configurable in settings), audit of every attempt without secrets. | |
| Authorization | Permission codes `Module.Action`, loaded at login. Roles are data (editable). Services will check permissions, not only hide buttons. | |
| Localization | `Strings.ar.xaml` / `Strings.en.xaml` swapped at runtime, `DynamicResource` everywhere, `AppFlowDirection` flips RTL/LTR. Service errors are stable codes mapped to `Err_*` strings. | |
| Single instance | Named mutex per data folder (installed vs each portable copy). | Protect the database from two writers. |
| Migrations | `scripts\Add-Migration.ps1` generates them; `DatabaseInitializer` migrates, and falls back to `EnsureCreated` only when no migrations exist (tests, fresh source tree). | Release builds always use migrations. |

## Startup flow

mutex → resolve paths → create/verify folders (write probe) → logging → host/DI → Arabic UI → initialize DB (migrate, pragmas, seed permissions/roles/sequences/settings) → integrity check (stop if unhealthy) → saved language → first-run wizard if no users → login loop → main window (idle timer signs out).

## Not built yet

Student, academic, staff, attendance, exam, finance, timetable, library, inventory, reporting, user-management UI, backup/restore, settings UI, dashboard figures. See `DEVELOPMENT_PROGRESS.md`.
