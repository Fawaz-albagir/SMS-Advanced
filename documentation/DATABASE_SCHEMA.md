# Database schema

SQLite, created by EF Core migrations. All tables have integer primary keys unless noted.
Common columns on `BaseEntity` tables: `CreatedAtUtc`, `CreatedBy`, `UpdatedAtUtc`, `UpdatedBy`, `Version` (concurrency token).
Soft-delete tables also have `IsDeleted`, `DeletedAtUtc`.

## Implemented (Phases 2-3)

| Table | Purpose | Notable constraints |
|---|---|---|
| `Users` | Staff accounts (soft delete) | unique `NormalizedUsername`; `PasswordHash` holds an Argon2id string |
| `Roles` | Role definitions (soft delete) | unique `Name`; `IsSystem` roles cannot be deleted |
| `Permissions` | Fixed permission codes | unique `Code` (e.g. `Finance.Create`) |
| `RolePermissions` | Role ↔ permission | composite PK (`RoleId`, `PermissionId`), FKs cascade |
| `UserRoles` | User ↔ role | composite PK, FK to role is `RESTRICT` |
| `AuditLogs` | Append-only trail | no FK to Users on purpose; indexed by time, (entity, record), user; cannot be updated or deleted by the app |
| `SystemSettings` | Key/value settings | PK `Key` |
| `NumberSequences` | Student / receipt numbering | PK `Name`; `Version` concurrency token |
| `BackupHistory` | Backup log (used from Phase 7) | index on `CreatedAtUtc` |
| `AcademicYears` | Minimal year from setup (soft delete) | unique `Name`; partial unique index guarantees one current year |

## Money strategy

All amounts will be stored as `INTEGER` minor units (piastres) and handled with `SMS.Shared.Money`. Display shows 2 decimals.

## Implemented in Phase 4A (written, not yet migrated)
| Table | Purpose | Notable constraints |
|---|---|---|
| `AcademicTerms` | Terms inside a year | unique (year, name) |
| `EducationalStages` | Stages (names are data) | unique `NameAr` |
| `Grades` | Grades with `NextGradeId` promotion chain | unique (stage, `NameAr`); self-reference RESTRICT |
| `Classrooms` | Physical rooms | unique `Name` |
| `Classes` | Section of a grade in a year | unique (year, grade, name) |
| `Subjects` | Subjects | unique `Code` |
| `GradeSubjects` | Subjects per grade, weekly periods | PK (grade, subject) |
| `Students` | Student records (soft delete) | unique `StudentNumber`; unique `NationalId` when present |
| `Guardians` | Guardians (soft delete) | unique `NationalId` when present; index on `Phone` |
| `StudentGuardians` | Student ↔ guardian with flags | PK (student, guardian); **filtered unique index: one primary contact per student** |
| `StudentDocuments` | Attached files (soft delete) | file path relative to Attachments, SHA-256 |
| `Enrollments` | Student in class for a year, with history | **filtered unique index: one ACTIVE enrollment per student per year** |
| `Transfers` | Class changes and transfers out (append-only) | rows cannot be edited or deleted |
| `Employees` | Staff (soft delete) | unique `EmployeeNumber`; unique `NationalId` when present |
| `EmployeeQualifications` | Degrees | |
| `Teachers` | Teaching profile, 1:0..1 with employee | unique `EmployeeId` |
| `TeacherSubjects` | Subjects a teacher may teach | PK (teacher, subject) |
| `TeacherAssignments` | Teacher + class + subject | **unique (class, subject)** |

All foreign keys are `RESTRICT`: nothing historical disappears through a cascade; services delete dependants explicitly.

## Planned (later phases)

StudentAttendance, StaffAttendance, Exams, ExamSubjects, Marks, Results, FeeTypes, StudentFees, Payments, PaymentAllocations, Expenses, Accounts, CashTransactions, Salaries, SalaryPayments, Timetables, Books, Borrowings, InventoryItems, StockMovements, Suppliers, Notifications; plus FeeInstallments, Leaves, Holidays, GradingScales. Each is added with its module, together with a migration and tests.

## Schema version

`SystemSettings['Db.SchemaVersion']` plus the EF `__EFMigrationsHistory` table.
