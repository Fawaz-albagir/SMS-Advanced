# PROJECT_HANDOFF — School Management System (SMS)

Updated: 13 Nov 2026. Tree: `SMS_merged_baseline_v4` (= v3 + the changes in FILE_CHANGELOG.md).

## Receipt point
* Received: `files_11.zip` (v3 baseline, STATUS_v3.md, parallel versions NOT in build) and the previous agent's work log (`Pasted_markdown.md`).
* **The Presentation files the log says were copied from `w/baseline`** (PageViewModelBase, Attendance/Backup/Finance/FinanceAccounts/FinanceSetup/FinanceExpenses/Reports ViewModels and Views, Parsing/ReceiptWriter, Backup auto-run timer in App.xaml.cs, MainViewModel/MainWindow wiring, the 488-key string set) **are not in any delivered file**. The log only shows the copy command and some patches, not file contents. They were NOT recreated and must not be assumed present.
* The log also records Exams UI, `FileDatabaseTests` and `Verify-Package.ps1`. The log text has its line breaks collapsed (a `//` comment swallows the rest of the line), so it cannot be copied back verbatim. Only the Exams service/config/tests were rewritten (formatted) from it; Exams UI, FileDatabaseTests and Verify-Package.ps1 are still to be re-created.
* The `Result` "duplicate type" from the old static check is a false positive (`Result` and `Result<T>` share `Result.cs`).

## Done in this session (source only, nothing compiled)
Exams backend completed: error codes, settings keys + seeded defaults, DbSets, EF configurations (marks stored as hundredths), `ExamService`, DI registration, EN/AR error strings, `ExamTests`, `ExamCalculatorTests`. Strengthened the attendance policy test (75% vs default 50%).

## Technical decisions
* Marks/percentages stored as integer hundredths (SQLite has no decimal), like Money.
* Approved exams write append-only `ExamResult` snapshots; the DbContext throws on any change.
* Grade bands are replaced inside one transaction (unique MinPercent index).
* Empty mark save reuses `Attendance.NoEntries` ("nothing to save").

## Known problems / risks
* Never built or run. Expect compile errors on the first Windows build (see BUILD_AND_TEST_STATUS.md).
* Backup auto-run (startup + DispatcherTimer) needs a careful review once its files are re-created: before login, before DB init, permissions, overlapping runs, error handling, timer stop on exit. Backup settings must be gated by the Backup permission, not another one.
* `ServiceBase.Today` uses the machine's local time zone.

## Exact next step
1. Build + test on Windows 11: `scripts\Run-Tests.ps1`; fix compile/test errors first.
2. Re-create Presentation screens (Attendance, Finance x4, Backup incl. auto-backup settings, Reports, Exams) against the existing services, then DI + navigation + EN/AR strings (RTL check).
3. Remaining modules per MISSING_FILES.md.

---

## Update 28 Nov 2026: Phase 10, step 1 (application shell) - read this first

**What happened in this session**
1. `SMS_merged_baseline_v4.zip` (SHA-256 `e18a0282...01db`) was kept untouched as the approved baseline. A read-only source backup `SMS_PRE_UIUX_BACKUP.zip`
   was made before any edit. Work was done on a separate copy.
2. The UI/UX audit was done against the real v4 source: see `UI_UX_AUDIT.md`. Key finding: v4 has only 8 screens and a 3-entry menu; **six finished
   backend services (enrollment/promotion, attendance, finance, exams, backup, staff) have no screen at all.**
3. The shell was rebuilt: grouped, collapsible sidebar (only pages that really exist), top bar with page title, breadcrumb, working student search
   (Ctrl+K), language selector, user menu (sign out), sidebar toggle (Ctrl+B). No service, entity, migration or database file was touched.
4. **Lost work:** a previous working folder was wiped by an environment reset. The Backup page, `DatabaseRecovery`, `FileDatabaseTests`,
   the `SMS.PresentationTests` project, `AutoBackupRunner` and a one-line `BackupService` fix written in that session are **not in this ZIP** (listed in
   `MISSING_FILES.md` to be re-created). Nothing in this ZIP depends on them.

**Nothing has been built or run.** See `BUILD_AND_TEST_STATUS.md` and `UI_UX_TEST_REPORT.md`.

**Next step:** re-create the Backup and restore page (first real use of the new menu: one line in the page registry in `MainViewModel`), then the student workspace.
Three decisions are needed from the owner (end of `UI_UX_AUDIT.md`): which build was found complicated, whether to build the missing backends
(timetable, payroll, library, inventory, user administration, notifications), and PDF/Excel libraries.
