# Development progress

Legend: **Written** = source exists. **Verified** = built and tested on Windows with results recorded in TEST_REPORT.md.
At the time of writing **nothing is Verified**: the code was authored in a Linux sandbox with no .NET SDK, no NuGet access and no Windows.

## Status as of 13 Nov 2026 (v4)
Values: complete-in-source / complete-and-tested / partial / not started. **Nothing is complete-and-tested** (no build was possible).

| Area | Status |
|---|---|
| Foundation, auth, settings | complete in source |
| Students, guardians, enrollment, academic structure, staff (services) | complete in source |
| Attendance (service + tests) | complete in source; UI not started |
| Finance (service + tests) | complete in source; UI not started |
| Backup/restore (service + tests) | complete in source; UI + auto-run not started |
| Exams (service, EF, DI, tests) | complete in source (v4); UI not started |
| Timetable, Library, Inventory, Reports | not started |
| EF migrations, installer, portable ZIP | scripts only; generate/build on Windows |

(Older phase table below is historical.)

| Phase | Scope | Status |
|---|---|---|
| 1 Requirements & design | Architecture, ERD, schema, navigation | Written (ARCHITECTURE.md, ERD.md, DATABASE_SCHEMA.md) |
| 2 Foundation | Solution, projects, EF Core, DI, MVVM, logging, startup | Written |
| 3 Authentication & settings | Login, lockout, first-run wizard, roles/permissions model, language | Written. Missing: user-management UI, roles editor, settings screen, change-password |
| 4A Student & academic backend | Students, guardians, years/terms, stages, grades, classes, subjects, enrollment, promotion, employees, teachers, assignments | **Written** (services, EF configs, permissions, audit, tests). Not compiled, not run. EF migration not generated yet. |
| 4B Student & academic screens | WPF screens, ID card + QR print, Excel export | **Partly written.** Done (unverified): navigation framework; Students list (search, filters, paging, CSV export); student registration/edit form; status-change dialog; **Academic structure page** (years/terms, stages/grades with promotion chain, classes with copy-to-year, subjects and per-grade subject periods). **Still missing:** guardian management screen, student profile (enrollment history, class change, documents), promotion screen, staff/teacher/assignment screens, ID card print with QR image, Excel export. |
| 5A/5B Operations & finance | Attendance, timetable, exams/results, fees, payments, receipts, expenses | Not started |
| 6A/6B Library, inventory, reporting | Library, inventory, PDF/Excel reports | Not started |
| 7A/7B Finalization & release | Backup/restore, integrity, performance, Windows build, installer, portable ZIP | Scripts and Inno script written; **installer NOT built; portable ZIP NOT built; PDFs NOT built** |

## Phase 2-3 file list

Root: `SchoolManagementSystem.sln`, `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.gitignore`, `README.md`
`src/SMS.Shared`: `Money.cs`, `Result.cs`
`src/SMS.Domain`: `Common/BaseEntity.cs`, `Security/User.cs` (User, Role, Permission, RolePermission, UserRole), `Security/PermissionCatalog.cs`, `Security/RoleTemplates.cs`, `Auditing/AuditLog.cs`, `Settings/SystemSettings.cs`, `Academics/AcademicYear.cs`
`src/SMS.Application`: `Abstractions/Abstractions.cs`, `Security/Session.cs`, `Security/PasswordPolicy.cs`, `Setup/FirstRunRequest.cs`
`src/SMS.Persistence`: `AppDbContext.cs`, `Configurations/EntityConfigurations.cs`, `DatabaseInitializer.cs`, `DesignTimeDbContextFactory.cs`, `PersistenceServiceCollectionExtensions.cs`, `Services/{SmallServices,AuthService,FirstRunService,SchoolInfoService}.cs`
`src/SMS.Infrastructure`: `Security/Argon2idPasswordHasher.cs`, `Environment/{AppPaths,SystemClock,LoggingSetup}.cs`, `InfrastructureServiceCollectionExtensions.cs`
`src/SMS.Presentation`: `App.xaml(.cs)`, `Themes/{Colors,Controls}.xaml`, `Localization/{LocalizationService.cs,Strings.en.xaml,Strings.ar.xaml}`, `Services/UiServices.cs`, `ViewModels/{ViewModelBase,LoginViewModel,FirstRunWizardViewModel,MainViewModel}.cs`, `Views/{LoginWindow,FirstRunWizardWindow,MainWindow}.xaml(.cs)`
`tests/SMS.UnitTests`: Money, PasswordPolicy, Permission/RoleTemplates, PasswordHasher, Session/AppPaths
`tests/SMS.IntegrationTests`: TestDb helper, DatabaseInitializer, FirstRun, Auth, NumberSequence, DataIntegrity
`scripts`: `Build-Release.ps1`, `Add-Migration.ps1`, `Package-Portable.ps1`, `Build-Docs.ps1`, `Run-Tests.ps1`
`installer`: `SchoolManagementSystem.iss`

## Known gaps / risks to check on the first Windows build

1. **Not compiled.** Expect some compile errors; package versions in `Directory.Packages.props` were chosen without NuGet access.
2. **No EF migration files yet.** `Build-Release.ps1` generates `InitialCreate`; commit the result.
3. No application icon (`app.ico`) and no bundled Arabic fonts yet. The UI uses Segoe UI/Tahoma (both render Arabic). Bundled fonts are needed for Arabic PDFs in the reporting phase.
4. If the database fails its integrity check the app stops; the restore screen does not exist yet (Phase 7).
5. Windows Arabic installer text needs `Arabic.isl` added to Inno Setup; the installer is English-only otherwise.
6. PDF guides need pandoc + a PDF engine; otherwise Markdown copies are produced.


## Phase 4A file list (added)
`src/SMS.Domain`: `Common/Gender.cs`, `Academics/AcademicStructure.cs`, `Students/StudentEntities.cs`, `Staff/StaffEntities.cs`; settings keys and sequences extended; Teacher role can view academics.
`src/SMS.Application`: `Common/Common.cs` (ErrorCodes, PagedResult, InputRules, StudentQr), `Academics/IAcademicStructureService.cs`, `Students/IStudentServices.cs`, `Staff/IStaffService.cs`.
`src/SMS.Persistence`: `Configurations/{Academic,Student,Staff}Configurations.cs`, `Services/{ServiceBase,AttachmentStore,StudentRules,AcademicStructureService,StudentService,GuardianService,EnrollmentService,StaffService}.cs`; `AppDbContext` (new sets, soft-delete filters, append-only rows are now stamped), `DatabaseInitializer` (employee sequence, new settings), DI registrations.
`src/SMS.Presentation/Localization`: 69 new `Err_*` strings in Arabic and English (parity checked).
`tests`: `Fx.cs`, `AcademicStructureTests`, `StudentTests`, `GuardianTests`, `EnrollmentTests`, `StaffTests`, `RolePermissionTests`, `Phase4RulesTests`.

## Verification status of Phase 4A
Static checks done here: XML validity, bracket balance, every `ErrorCodes` member used and defined, every interface method implemented, EN/AR string parity, every service registered. **Not done (impossible here): compilation, test execution, EF migration generation.**

## Phase 4B files written so far
`src/SMS.Presentation`: `ViewModels/{Option,StudentsViewModel,StudentFormViewModel,StatusChangeViewModel}.cs`, `Views/{StudentsView,StudentFormWindow,StatusChangeWindow}.xaml(.cs)`, navigation in `MainViewModel`/`MainWindow.xaml`, `DialogService.ShowWindow<T>`, 166 new Arabic/English UI strings.
Static checks only (XML validity, bracket balance, every resource key defined in both languages). **Windows verification pending for every screen**: layout in Arabic RTL and English LTR, DataGrid headers, combo boxes, date pickers, dialogs, keyboard flow.

### Phase 4B addition: academic structure screens
`ViewModels/AcademicViewModels.cs` (tab base class, years/terms, stages/grades, classes, subjects + grade subjects, page VM), `Views/AcademicStructureView.xaml(.cs)`; sidebar entry shown only with `Academics.View`; 44 more Arabic/English strings. Static checks: XML valid, bracket balance, all resource keys defined in both languages, every command and binding used in the XAML exists on the view models.

---

## 28 Nov 2026: Phase 10 (UI/UX redesign), step 1: shell

| Step | Status |
|---|---|
| Backup of source + audit (`UI_UX_AUDIT.md`) | Done (read-only backup `SMS_PRE_UIUX_BACKUP.zip`; audit from source, nothing executed) |
| Shell: grouped collapsible sidebar, top bar, breadcrumb, search, language, user menu | **Written, static checks only. Not built, not run.** |
| Menu rules unit tests | Written (8 methods), not run |
| Backup page, student workspace, finance, attendance, exams, dashboard, reports | Not started in this ZIP |
