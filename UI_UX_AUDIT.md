# UI/UX audit of the existing application (baseline v4)

Audit date: 28 Nov 2026. Subject: `SMS_merged_baseline_v4.zip` (SHA-256 `e18a0282…01db`, preserved unmodified as `SMS_merged_baseline_v4.ORIGINAL.zip`; a second
read-only copy of the source was taken as `SMS_PRE_UIUX_BACKUP.zip` before any change). The database is not part of the source tree: it lives in
`C:\ProgramData\SchoolManagementSystem\Database\sms.db` (installed) or `.\Data\Database\sms.db` (portable) and nothing in this work touches it.

Method: every statement below comes from reading the v4 source (file inventory, `grep` of navigation, services and views). Nothing was run: this
environment has no .NET SDK, no Windows and no display, so **no screen has been seen rendering and no behaviour below is observed, only read from code**.

## 0. The most important finding

The brief describes an application with "numerous independent windows" and screens that are "too complicated". **The v4 code does not match that
description.** v4 has very few screens; its problem is not too many screens but that **most of the finished backend has no screen at all.**

| What exists in v4 | Count |
|---|---|
| Windows/views with a real UI | 8: Login, First-run wizard, Main window (with Home), Students list, Student form (dialog), Status change (dialog), Academic structure (4 tabs) |
| Sidebar entries | 3: Home, Students, Academic structure |
| Backend services | 17 interfaces (students, guardians, enrollment/promotion, academic structure, staff, attendance, finance, exams, backup, auth, …) |
| Backend services that **no Presentation file uses** | `IEnrollmentService`, `IAttendanceService`, `IFinanceService`, `IExamService`, `IBackupService`, `IStaffService` (and `IGuardianService` only inside the student registration form) |

So the question for this phase is not "how do we simplify many screens" but "how do we give the existing, working backend a coherent workspace".
If the build you installed and found complicated is **not** v4, please tell me which version it is; the audit would then need to be redone against it.

## 1. Interface problems (as found in the code)

1. **Home is technical, not useful.** It shows school name, academic year, database health, "installed/portable", and the data folder path. It shows no
   counts, no alerts and no shortcuts to daily tasks. (The services needed for a real dashboard already exist: student search counts, `GetDailySummaryAsync`
   for attendance, `GetFinancialSummaryAsync`/`GetOutstandingAsync` for money, `IBackupService.GetHistoryAsync` for backup age.)
2. **The main window has none of the shell elements the brief asks for:** no language selector (language can only be changed on the login and
   first-run windows), no user menu (only a name and a Sign-out button at the bottom of the sidebar), no global search, no breadcrumb, no
   notifications, a fixed 248 px non-collapsible sidebar, and no page title.
3. **A student record opens as an edit dialog, not a profile.** There is no place that shows a student's guardians, enrollment history, attendance,
   fees or results together.
4. **Guardians can only be entered at registration (one guardian).** `IGuardianService` supports many guardians per student, primary/emergency flags,
   linking and unlinking, but there is no screen to do any of that afterwards.
5. **Class changes and yearly promotion have no screen** (`IEnrollmentService`). The only way to place a student in a class is the optional class box
   in the registration dialog.
6. **The student list lacks filters the brief requires:** academic year, stage and grade filters (the service query already accepts `YearId` and
   `GradeId`; the screen only exposes status, current-year class, archived and text).
7. **Academic structure is four long tab pages** of grid + form stacked vertically. Classrooms and homeroom teachers are supported by the service but not
   editable. No progress indicator is shown while these tabs load or save.
8. **Keyboard and accessibility:** `IsDefault`/`IsCancel` exist only on dialogs. The main window and the academic page have no tab order work and no
   `AutomationProperties`. No access keys or shortcuts anywhere.
9. **Empty states exist only on the student list.** Other pages show an empty grid.
10. **No printing at all.** The only output is a CSV export of students (UTF-8 with BOM, formulas neutralised). There is no receipt, report card,
    ID card, list or report printing, and no PDF or Excel generation (no package for either is referenced).
11. **Number and currency display is not centralised.** `Money` prints with Latin digits and two decimals; there is no shared "show as SDG" formatter yet.
12. Strengths worth keeping: errors are stable codes with Arabic and English messages (311 strings in each language, parity checked); delete
    confirmations exist; dialogs set default/cancel buttons; RTL/LTR flips from one resource; permissions hide or disable actions.

## 2. Navigation problems

* Flat list of three entries; no grouping; no expand/collapse.
* Pages replace one another with no history, no breadcrumb and no way back to "where I was".
* No links between modules (student → guardian, student → fees, teacher → timetable). Each page would have to be reopened and searched again.
* Dialogs (student form, status change) are used where the brief asks for a contextual panel.

## 3. Workflow complexity

| Task | Today in v4 |
|---|---|
| Register a student with a guardian | Open Students → "Register student" → one long dialog (personal data, one guardian, optional class, photo) → Save. Works, but all sections are on screen at once. |
| Add a second guardian / change the primary contact | **Impossible from the UI.** |
| Change a student's class, promote a class | **Impossible from the UI.** |
| Take attendance | **No screen.** |
| Record a payment and print a receipt | **No screen, no printing.** |
| Enter marks, approve results, print a report card | **No screen, no printing.** |
| Make or restore a backup | **No screen.** |
| Manage users and roles; edit settings | **No screen, and no user-administration service exists.** |

## 4. Redundant screens

There are no genuinely redundant screens in v4. Overlaps that will matter once more screens exist: the student *status* dialog versus the student *edit*
dialog (both change a student), and Home versus a future dashboard. The module `Academic structure` and the future `Promotion` page both operate on
classes and years and should share the year selector.

## 5. Opportunities to combine related operations

* **Student workspace** (profile with tabs): overview, personal data, guardians, enrollment/class history, attendance, financial account, results, documents,
  history (audit). Every tab can use a service that already exists.
* **Student financial account + payment + receipt** as one flow (the brief's six-step payment sequence maps directly to `GetStudentAccountAsync` →
  `RecordPaymentAsync` → `GetReceiptAsync`).
* **Academic structure + promotion** under one "Academic" group sharing the year selector.
* **Reports hub** that reads existing summary services.

## 6. Components to redesign

1. Main window shell (`MainWindow.xaml`, `MainViewModel`, `NavItem`): grouped, collapsible sidebar; top bar with title, breadcrumb, language, user menu, global search.
2. Home → real dashboard from existing summary services.
3. Students list/form → student workspace.
4. Academic structure page: keep the logic, add loading feedback and the missing fields.
5. New pages for services that have none (attendance, fees/payments, exams, staff, promotion, backup, reports).

## 7. Must remain unchanged (do not touch without approval)

Domain entities, EF configurations and the database schema (no migration is needed for any UI-only work); all services and their business rules;
`PermissionCatalog`/`RoleTemplates` and permission checks inside services; Argon2id authentication, lockout and idle sign-out; number sequences;
finance rules (append-only payments and expenses, reversal instead of edit, overpayment and duplicate-payment guards, discount limits, database CHECK
constraints); backup/restore logic and its file-level safety steps; audit logging; the first-run wizard; the installer and data-folder layout; all
existing tests. A feature is never judged unnecessary because its screen is missing.

## 8. The requested sidebar versus what can honestly be built

A menu entry may only appear when it leads to real functionality (rule 12). Status of each requested entry:

| Requested entry | Backend in v4 | Screen in v4 | Can be built as UI-only? |
|---|---|---|---|
| Dashboard | summary services exist | Home (info cards only) | **Yes** |
| Students | yes | **yes** (list, form, status) | Yes (workspace redesign) |
| Guardians | `IGuardianService` | only inside registration | **Yes** |
| Teachers and employees | `IStaffService` | none | **Yes** |
| Academic structure | yes | **yes** | Yes |
| Academic promotion | `IEnrollmentService.PromoteAsync` | none | **Yes** |
| **Timetable** | **none** (permission name only) | none | **No: needs a new backend (entities, rules, tests)** |
| Attendance | `IAttendanceService` | none | **Yes** |
| Examinations and results | `IExamService` | none | **Yes** |
| Student fees / Payments and receipts / Expenses | `IFinanceService` | none | **Yes** (receipt printing needs new print code) |
| Cash management | daily cash report only | none | Partly (daily cash report view) |
| **Payroll** | **none** | none | **No: new backend** |
| **Library, Inventory** | **none** (permission names only) | none | **No: new backends** |
| Reports (academic, student, financial, administrative) | data from existing services | none | Partly (on-screen + print; PDF/Excel need new code) |
| **Users and permissions** | **no user-administration service** (roles are seeded; users exist only via first-run) | none | **No: new service needed** |
| **Settings** | `ISettingsService` raw get/set only | none | Partly (school info/backup settings have validated services; others do not) |
| Backup and restore | `IBackupService` | none | **Yes** |
| **Notifications** | **no notification service** | none | **No** (but real alerts can be derived, e.g. stale backup, overdue fees) |

Consequence: the sidebar will list only entries that lead somewhere. Entries in **bold "No"** stay out of the menu until their backend is approved and built;
adding them as empty pages would be exactly the decorative screens the brief forbids. They are listed in `MISSING_FILES.md`.

## 9. Proposed order of work (each step compiles into the previous one)

1. **Shell** (this delivery): grouped, collapsible RTL sidebar with only real entries, top bar (page title, breadcrumb, language selector, user menu,
   working global student search), keyboard access, theme tokens kept.
2. **Backup and restore page** (service ready) + recovery of a damaged database at startup.
3. **Student workspace**: profile with tabs; guardians tab; enrollment/class change; later attendance, finance and results tabs as those pages land.
4. **Fees, payments and receipts** with the six-step payment flow and receipt printing (WPF `FlowDocument`, no new dependency).
5. **Attendance**, then **Exams and report cards**.
6. **Dashboard** from existing summaries; **Reports** (on-screen and print; native PDF/Excel is a separate dependency decision).
7. New backends only after your approval: Timetable, Payroll, Library, Inventory, User administration, Settings, Notifications.

## 10. Decisions needed from you (nothing below is assumed)

1. Which build did you install and find complicated? (v4 as audited has the three-entry menu described above.)
2. Approve building the **missing backends** (Timetable, Payroll, Library, Inventory, User administration, Notifications), or keep them out of this release?
3. PDF/Excel: approve adding one library for each (a dependency decision; the brief says no unnecessary dependencies), or keep "print to PDF via Windows" and CSV?
