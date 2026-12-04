# Test report

## Status: NO TESTS HAVE BEEN RUN

The automated tests are written but have **not been executed**. The authoring environment has no .NET SDK, no network and no Windows.
No installer exists yet, so no installation test has been performed. Nothing here is a pass/fail result.

## Automated tests written (121 test methods; Theory methods run several cases each)

| Project | File | Facts | Theories |
|---|---|---|---|
| UnitTests | MoneyTests.cs | 6 | 1 |
| UnitTests | PasswordHasherTests.cs | 6 | 1 |
| UnitTests | PasswordPolicyTests.cs | 1 | 2 |
| UnitTests | PermissionTests.cs | 7 | 0 |
| UnitTests | Phase4RulesTests.cs | 3 | 6 |
| UnitTests | SessionAndPathsTests.cs | 4 | 0 |
| IntegrationTests | AcademicStructureTests.cs | 8 | 0 |
| IntegrationTests | AuthTests.cs | 9 | 1 |
| IntegrationTests | DataIntegrityTests.cs | 9 | 0 |
| IntegrationTests | DatabaseInitializerTests.cs | 5 | 0 |
| IntegrationTests | EnrollmentTests.cs | 6 | 0 |
| IntegrationTests | FirstRunTests.cs | 8 | 1 |
| IntegrationTests | GuardianTests.cs | 5 | 0 |
| IntegrationTests | NumberSequenceTests.cs | 5 | 0 |
| IntegrationTests | RolePermissionTests.cs | 4 | 0 |
| IntegrationTests | StaffTests.cs | 8 | 0 |
| IntegrationTests | StudentTests.cs | 15 | 0 |

### What they cover
* Phase 2-3: Money, password policy/hashing, sessions, data folders, seeding, first-run setup, login/lockout, number sequences, audit immutability, soft delete, concurrency, FK/unique constraints, Arabic round-trip.
* Phase 4A (all against real SQLite with foreign keys on, through the real services and permission checks):
  * Academic structure: current-year uniqueness, term overlap/range, grade promotion chain loops, class uniqueness/capacity/delete guards, copy classes, grade subjects, stale-version conflicts, permission enforcement, audit rows.
  * Students: registration (atomic, guardians, enrollment), gap-free numbering after a failed registration, guardian-required setting, input validation, duplicate detection, update + audit diff + concurrency, search/filter/paging/archived, status lifecycle and transfer records, Archive permission, soft delete guard, photo/document validation (disguised and oversized files), CSV export (BOM, formula escaping, permission), ID card data and QR round trip.
  * Guardians: siblings share one guardian, primary/emergency rules, unlink rules, validation, concurrency, permissions.
  * Enrollment: capacity, one active enrollment per year, class change history and transfer record, promotion (promote/repeat/graduate), all-or-nothing validation, target capacity, permissions.
  * Staff: employee numbering/validation/duplicates/search, status transitions and assignment blocking, qualifications, teacher profiles, assignment rules (grade subject, qualification setting, duplicates, weekly load per year, on-leave), read-only access for teachers.
  * Role templates exercised against real services (student affairs, accountant, HR, principal, administrator).

### Not yet covered (modules not built)
Attendance, timetable, exams/results, fees/payments/receipts, expenses, library, inventory, reports, backup/restore, WPF UI/UI automation, installer.

## How to run
`.\scripts\Run-Tests.ps1` on Windows (or `dotnet test` anywhere the .NET 10 SDK and NuGet are available), then record the results below.

## Results

| Date | Machine / OS | Passed | Failed | Notes |
|---|---|---|---|---|
| (none yet) | | | | |

## Known risks to check on the first run
EF Core translation of a few LINQ shapes (group-join projections, `Db` used inside projection expressions, composite-key joins) and SQLite filtered unique indexes are the most likely sources of first-run failures. They are covered by tests; fix whatever the first run reports.
