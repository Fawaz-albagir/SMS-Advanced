# Changelog

## [Unreleased] - 1.0.0 in development
### Added (Phase 4B, partial)
- Navigation framework, Students list/register/edit/status screens, Academic structure page (Arabic/English).
### Added (Phase 4A)
- Academic structure, student, guardian, enrollment/promotion and staff/teacher services with permissions, audit, validation, concurrency and tests.
- 69 localized error messages (Arabic/English).
### Added (earlier)
- Solution structure, central package management, build/installer/portable scripts, Inno Setup script.
- Domain: users, roles, permissions (14 modules x applicable actions), nine role templates, audit log, settings, number sequences, backup history, academic year.
- Persistence: AppDbContext (UTC, soft delete, append-only guard, concurrency), seeding, auth with lockout, first-run service, number sequences.
- Infrastructure: Argon2id hasher, data-folder resolution (installed/portable), logging.
- WPF: design tokens, login, five-step first-run wizard, main window with idle sign-out, Arabic/English with RTL.
- Unit and integration tests (written, not yet executed).
