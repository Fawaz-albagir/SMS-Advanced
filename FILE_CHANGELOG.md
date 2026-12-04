# FILE_CHANGELOG (v3 -> v4)

| File | Change | Reason |
|---|---|---|
| src/SMS.Application/Common/Common.cs | + 10 `ErrorCodes.Exam*` | Exam service failures |
| src/SMS.Domain/Settings/SystemSettings.cs | + `ExamOverallPassPercent`, `ExamRequireAllSubjectsPass` | pass rules are school settings |
| src/SMS.Persistence/DatabaseInitializer.cs | seed defaults for the two exam settings (50, false) | idempotent defaults |
| src/SMS.Persistence/AppDbContext.cs | + `using SMS.Domain.Exams`, DbSets Exams, ExamSubjects, Marks, GradeBands, ExamResults | persistence |
| src/SMS.Persistence/Configurations/ExamConfigurations.cs | NEW | EF mapping, unique indexes, hundredths storage |
| src/SMS.Persistence/Services/ExamService.cs | NEW | implements `IExamService` |
| src/SMS.Persistence/PersistenceServiceCollectionExtensions.cs | + `using SMS.Application.Exams`, `AddScoped<IExamService, ExamService>` | DI |
| src/SMS.Presentation/Localization/Strings.{en,ar}.xaml | + 10 `Err_Exam_*` (312 keys each, parity checked) | error text |
| tests/SMS.IntegrationTests/ExamTests.cs | NEW (8 tests) | |
| tests/SMS.UnitTests/ExamCalculatorTests.cs | NEW | |
| tests/SMS.IntegrationTests/AttendanceTests.cs | policy test now sets Late=true+Excused=true and expects 75 (default case 50) | old test asserted 50 in both cases and proved nothing |
| PROJECT_HANDOFF.md, FILE_CHANGELOG.md, BUILD_AND_TEST_STATUS.md, MISSING_FILES.md, documentation/DEVELOPMENT_PROGRESS.md | NEW/updated | mandatory docs |

Do not replace: Backup/Attendance files in this tree (they carry the v3 fixes: usings, CS0136, portable folder, live-connection backup, WAL->DELETE, restore audit). Files in `my_parallel_versions_NOT_IN_BUILD.zip` must stay out of the build.

---

## 28 Nov 2026: Phase 10, step 1 (application shell). Compared by hash with v4.

| Status | File | What |
|---|---|---|
| NEW | `UI_UX_AUDIT.md` | Audit of v4 UI, navigation, workflows, gaps, plan |
| NEW | `UI_UX_TEST_REPORT.md` | Honest test status (nothing executed) |
| NEW | `src/SMS.Application/Navigation/NavigationCatalog.cs` | Menu map: groups, entries, permissions; `Build()` shows only registered pages the user may see |
| NEW | `tests/SMS.UnitTests/NavigationCatalogTests.cs` | 8 test methods (menu rules, role visibility). Not run |
| MODIFIED | `src/SMS.Presentation/ViewModels/MainViewModel.cs` | Rewritten around sections/items, breadcrumb, search, sidebar state. Load/health/logo logic reused verbatim |
| MODIFIED | `src/SMS.Presentation/Views/MainWindow.xaml` | New layout: sidebar groups, top bar, workspace. Home cards kept |
| MODIFIED | `src/SMS.Presentation/Views/MainWindow.xaml.cs` | Ctrl+K / Ctrl+B, user-menu click. Idle sign-out unchanged |
| MODIFIED | `src/SMS.Presentation/Localization/Strings.en.xaml`, `Strings.ar.xaml` | +11 keys each (group names, top-bar texts); 323 keys, parity checked |
| MODIFIED | `PROJECT_HANDOFF.md`, `FILE_CHANGELOG.md`, `BUILD_AND_TEST_STATUS.md`, `MISSING_FILES.md`, `documentation/DEVELOPMENT_PROGRESS.md` | This update |
| REMOVED | none | |
