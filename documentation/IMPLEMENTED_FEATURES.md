# Implemented features

"Written" = source and tests exist. **Nothing below has been built or run yet** (no .NET SDK in the authoring environment).
"UI" = a WPF screen exists for it. Until Phase 4B ships, Phase 4 features are reachable only through the service layer and tests.

## Phase 2-3 (foundation, security)
| Feature | Backend | UI |
|---|---|---|
| Argon2id passwords, lockout, audit of sign-in | Written | Login window |
| First-run wizard (school, logo, admin, academic year, DB check) | Written | Wizard window |
| Roles/permissions model, 9 role templates | Written | no editor yet |
| Arabic/English, RTL/LTR, design tokens | n/a | Written |
| Idle sign-out, single instance, portable/installed data folders | Written | Written |

## Phase 4A (student and academic management backend)
| Area | Features | UI |
|---|---|---|
| Academic structure | Years (one current, overlap checks), terms, stages, grades with configurable promotion chain, classrooms, classes, subjects, grade-subject periods, copy classes to a new year | **Written, unverified:** one page with tabs for years/terms, stages/grades, classes (with copy), subjects and grade subjects. Classrooms and homeroom teacher have no screen yet |
| Students | Registration with auto number (S-000001), Arabic/English names, validation, duplicate detection, profile update with audit diff, search (name, number, phone, guardian phone) with filters and paging, status lifecycle (withdraw, transfer out, graduate, archive, re-admit), soft delete guard, photo and documents (signature-checked), CSV export, ID card data + QR payload | **Written, unverified:** list/search/paging/export page, register + edit form (with first guardian, class, photo), status-change dialog. Pending: documents, ID card print |
| Guardians | CRUD, many students per guardian, many guardians per student, primary/emergency/financial/pick-up flags, primary-contact rule enforced by the database, safe unlink | not yet |
| Enrollment | Enroll with capacity, class change with history and transfer record, class roster, promotion workflow (promote/repeat/graduate, all-or-nothing, capacity-checked) | not yet |
| Staff | Employees with auto number (E-000001), employment details and status, qualifications, teacher profiles and subjects, teacher-class-subject assignments (grade-subject check, qualification check, weekly-load limit per year, one teacher per class subject) | not yet |

## Cross-cutting rules in force for every Phase 4A operation
* Permission check per operation (`Students.*`, `Academics.*`, `Staff.*`); denied calls return `Auth.Forbidden` and change nothing.
* Audit row written in the same transaction as the change (old/new values for updates).
* Optimistic concurrency: editing from a stale copy returns `Common.Conflict`.
* Input cleaned (whitespace) and validated; stable error codes with Arabic and English messages.
* Historical records kept: enrollments, transfers and status changes are never overwritten; deletes are soft or refused when history exists.

## Not implemented yet
Phase 4B (all Phase 4 screens, ID card printing with QR image, Excel export), attendance, timetable, exams and results, fees and payments, expenses, library, inventory, reporting (PDF/Excel), backup/restore, user and role management screens, settings screen, installer build, portable ZIP build.

## Policy defaults you may want to change (all editable in the database / later in Settings)
| Rule | Default |
|---|---|
| A student needs at least one guardian | on (`Students.RequireGuardian`) |
| Teacher must be qualified for the subject being assigned | on (`Academics.RequireTeacherQualification`) |
| Promotion and class-structure approval | `Academics.Approve` (Principal, Administrator) |
| Student number / employee number format | `S-000001` / `E-000001` (sequence table) |
| Searching Arabic names | exact letters; no alef/ya normalisation yet |
