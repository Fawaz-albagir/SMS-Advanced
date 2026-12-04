# Entity relationship diagram

Solid = implemented. The later-phase tables are shown so the target design is reviewable.

```mermaid
erDiagram
    Users ||--o{ UserRoles : has
    Roles ||--o{ UserRoles : assigned
    Roles ||--o{ RolePermissions : grants
    Permissions ||--o{ RolePermissions : in
    Users ||..o{ AuditLogs : "UserId (no FK)"
    AcademicYears ||--o{ AcademicTerms : contains
    EducationalStages ||--o{ Grades : has
    Grades ||--o{ Classes : has
    AcademicYears ||--o{ Classes : runs
    Students ||--o{ StudentGuardians : has
    Guardians ||--o{ StudentGuardians : has
    Students ||--o{ Enrollments : enrolled
    Classes ||--o{ Enrollments : holds
    Enrollments ||--o{ Transfers : moves
    Students ||--o{ StudentAttendance : attends
    Exams ||--o{ ExamSubjects : includes
    ExamSubjects ||--o{ Marks : scored
    Students ||--o{ Marks : receives
    Students ||--o{ StudentFees : owes
    FeeTypes ||--o{ StudentFees : defines
    Payments ||--o{ PaymentAllocations : split
    StudentFees ||--o{ PaymentAllocations : paid_by
    Employees ||--o| Teachers : may_be
    Employees ||--o{ Salaries : paid
    Salaries ||--o{ SalaryPayments : produces
    Books ||--o{ Borrowings : lent
    InventoryItems ||--o{ StockMovements : moves
    Suppliers ||--o{ StockMovements : supplies
```

Implemented now: `Users`, `Roles`, `Permissions`, `RolePermissions`, `UserRoles`, `AuditLogs`, `SystemSettings`, `NumberSequences`, `BackupHistory`, `AcademicYears`.

Main relationships

* **Security** – many-to-many users↔roles and roles↔permissions. `AuditLogs` deliberately has no foreign key so history survives any user change.
* **Placement** – `Enrollments` ties a student to a class in a year (unique per student and year), preserving history across years.
* **Finance** – a payment is split into allocations against specific `StudentFees`; corrections are reversal rows, never edits. Posted financial rows will be append-only (same mechanism as `AuditLogs`).
