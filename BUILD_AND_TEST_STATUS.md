# BUILD_AND_TEST_STATUS

## Real results
**Build: NOT RUN. Tests: NOT RUN.** The environment has no .NET SDK, no NuGet and no Windows.

## Commands (Windows 10/11 x64, .NET SDK 10.0.100+)
```
.\scripts\Run-Tests.ps1                      # restore, build Release, run all tests
.\scripts\Run-Tests.ps1 -Filter "FullyQualifiedName~Exam"
.\scripts\Add-Migration.ps1                  # generate EF migrations
.\scripts\Build-Release.ps1                  # installer + portable ZIP (needs Inno Setup 6)
```
`scripts/Run-Tests.ps1` is listed in docs but was **absent from the delivered v3 ZIP**; it must be re-created.

## Static checks done on v4 (text/regex only)
No duplicate type definitions; every `ErrorCodes.*` used is defined and has EN+AR text (312 keys per language, identical sets); every `SettingKeys.*` used is defined; every `Db.<Set>` used by services is a DbSet; both string XAMLs are valid XML; DI registrations reference existing types.

## Not verified / expected risks
Compilation of everything; test execution; EF model validity (decimal value converters, unique indexes); SQLite transactions inside `SetGradeBandsAsync`; time-zone dependence of `Today`; all XAML/RTL behaviour; backup/restore on a real file; installer.

---

## 28 Nov 2026: Phase 10, step 1

* **Build: not run. Tests: not run.** No .NET SDK in the environment.
* Static checks that passed: XAML/XML well-formedness, C# bracket balance, string-key parity (323/323), all `DynamicResource` keys defined, all shell bindings
  have a matching member, no references to the removed `NavItems`.
* New tests written, never executed: `NavigationCatalogTests` (8 methods).
* To verify on Windows (list in `UI_UX_TEST_REPORT.md`): compile, the 8 tests, layout in RTL/LTR, glyph rendering, shortcuts, search flow, language switch,
  user menu, Students and Academic pages inside the new shell.
* Risk notes for the first build: the new `MainViewModel` uses `using System.Windows;` for `FlowDirection`; if a name clash with the `SMS.Application`
  namespace appears, qualify the type.
