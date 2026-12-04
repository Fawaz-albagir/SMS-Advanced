# Backup and restore guide

## Status
The built-in backup and restore module (daily automatic backup, verification, safe restore) is **not part of this build yet** (planned Phase 7).
Until it ships, use the manual method below. Do not rely on the program for backups yet.

## Manual backup (safe method)
1. Close the School Management System on every user session (check Task Manager).
2. Copy the entire folder `C:\ProgramData\SchoolManagementSystem` (installed) or `Data` (portable) to a USB drive or another computer.
   Copy the whole **Database** folder, not only `sms.db`.
3. Label it with the date. Keep at least three recent copies, and keep one away from the school.
4. Do this daily during term and after any big task (fees, results).

## Manual restore
1. Close the program.
2. Rename the current `Database` folder to `Database_old_<date>` (keep it until you are sure the restore worked).
3. Copy the backed-up `Database` folder into place.
4. Start the program and sign in. Check that recent records are present.

Never copy a database file while the program is open: recent changes may be missing from the copy.

## When the module ships
It will back up using SQLite's online backup, verify each backup (integrity check and checksum), store backups outside the install folder,
take an automatic safety copy before any restore, and require confirmation. This guide will be updated then.
