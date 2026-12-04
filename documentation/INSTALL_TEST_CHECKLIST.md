# Installation and acceptance checklist

Run on a **clean Windows 10 or 11 x64 machine** (a fresh VM is ideal) with **no .NET installed** and **internet disconnected**.
Record result (Pass/Fail), date, tester, and notes. Do not tick a line you did not perform.

Installer: `release\SchoolManagementSystem_Setup.exe`  |  Version: ____  |  Machine/OS: ____  |  Tester: ____

| # | Test | Expected | Result | Notes |
|---|---|---|---|---|
| 1 | Confirm .NET is NOT installed (`dotnet --list-runtimes` fails) | none listed | | |
| 2 | Disconnect network, run Setup as standard user | UAC prompt for admin; wizard opens | | |
| 3 | Choose install, tick Desktop shortcut | Installs under `C:\Program Files\SchoolManagementSystem` | | |
| 4 | Check shortcuts | Start Menu entry; Desktop icon present only if ticked | | |
| 5 | Check `C:\ProgramData\SchoolManagementSystem` | Database, Backups, Logs, Reports, Exports, Attachments exist | | |
| 6 | Launch app | Arabic RTL first-run wizard appears; no error | | |
| 7 | Switch language Arabic ⇄ English in wizard | Text and direction change immediately | | |
| 8 | Complete wizard (name, logo, contacts, admin, year) | Finishes without error; database check passes | | |
| 9 | Confirm `Database\sms.db` created and no password appears in `Logs\` | file exists; log clean | | |
| 10 | Try weak admin password / mismatched confirm in the wizard | Clear Arabic/English message, cannot continue | | |
| 11 | Sign in with the new admin | Home page shows school, year, "Healthy", signed-in name | | |
| 12 | Wrong password 5 times | Account locked message; correct password refused until lockout ends | | |
| 13 | Idle for the session timeout (or set to 1 minute in `SystemSettings`) | Signed out with message | | |
| 14 | Start a second copy | "Already open" message | | |
| 15 | Close; reopen | Goes to login (not the wizard); language remembered | | |
| 16 | Run as a different standard Windows user | App works; can read/write data folder | | |
| 17 | Uninstall: choose to KEEP data | Program removed; `C:\ProgramData\SchoolManagementSystem` intact | | |
| 18 | Reinstall | Existing school data is picked up; login works | | |
| 19 | Uninstall: choose delete, confirm twice | Data folder removed | | |
| 20 | Silent: `Setup /VERYSILENT` then `unins000.exe /VERYSILENT` | Data kept; with `/DELETEDATA` it is removed | | |
| 21 | Portable ZIP: extract to `D:\SMS`, run | Data in `D:\SMS\Data`; installed copy's database untouched; both can run together | | |

## Modules not available in this version (cannot be tested yet)
Student registration, payment registration, Arabic PDF printing, backup and restore. These lines are added to this checklist when the modules ship.
