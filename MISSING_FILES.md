# MISSING_FILES (13 Nov 2026, v4)

## Lost / not delivered (must be re-created)
* Presentation: PageViewModelBase; Attendance, Backup (+auto-backup settings), Finance, FinanceAccounts, FinanceSetup, FinanceExpenses, Reports ViewModels and Views; Services Parsing.cs, ReceiptWriter.cs; auto-backup startup/timer in App.xaml.cs; nav wiring in MainViewModel/MainWindow.xaml; their ~190 EN/AR UI strings.
* Exams UI: ExamsViewModel, ExamsView, ReportCardWriter + strings.
* Tests: FileDatabaseTests (real-file backup/restore, restart persistence). Scripts: Run-Tests.ps1, Verify-Package.ps1.

## Not started
Staff/teacher/user/role/settings screens; Timetable; Library; Inventory; Reports service; guardians screen, student profile, promotion; ID card + QR; Excel export; EF migrations (generate on Windows); app.ico, bundled Arabic fonts, Arabic.isl; built installer + portable ZIP; PDFs of the guides.

## Needs verification
Everything (never compiled).

---

## 28 Nov 2026 update

**Still to be re-created** (written in an earlier session whose working folder was wiped; not present in this ZIP):
`FileDb.cs` + `FileDatabaseTests.cs` (real file-database backup/restore/recovery tests), `DatabaseRecovery.cs` (restore when the live database is damaged and the
program cannot start), `AutoBackupRunner`, `PageViewModelBase`, the Backup page (view model + view + strings), extra dialog methods (`PickFolder`,
`PickOpenFile`, `PickSaveFile`) and `IApplicationControl`, `SMS.PresentationTests` project, a one-line `BackupService` change (pre-restore safety copy always
goes to the default Backups folder), `Run-Tests.ps1`, `Verify-Package.ps1`.

**Screens for finished services (backend exists, no UI):** guardians (beyond the registration form), class change and promotion, attendance, fees/payments/
expenses/receipts, exams and report cards, staff, backup, dashboard, reports, printing.

**Pages that need a NEW backend first (not UI-only):** timetable, payroll, library, inventory, user administration, notifications; settings screen only partly.
These stay out of the sidebar until built (the menu never lists a page that does not exist).

**Done in this update:** application shell (sidebar groups, top bar, breadcrumb, search, language selector, user menu).
