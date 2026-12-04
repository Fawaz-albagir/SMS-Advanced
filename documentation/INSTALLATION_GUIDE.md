# Installation guide

## Requirements
Windows 10 (1809 or later) or Windows 11, 64-bit. About 400 MB free disk space. No internet and no .NET installation are needed.
Administrator rights are needed only to install.

## Install
1. Copy `SchoolManagementSystem_Setup.exe` to the computer (USB drive is fine).
2. Double-click it and accept the administrator prompt.
3. Keep the default folder (`C:\Program Files\SchoolManagementSystem`). Tick **Create a desktop shortcut** if wanted. Click **Install**.
4. Tick **Launch** on the last page, or open **School Management System** from the Start menu.

## First start
A setup wizard opens in Arabic (switch to English at the top). It asks for: school name, address/phone/email, logo (PNG or JPG up to 2 MB),
the administrator's name, username and password, and the academic year name and dates. The program then creates and checks the database.
**There is no default password.** Choose one only you know (8+ characters, letters and digits). It cannot be recovered; write it down and keep it safe.

## Where the data is
`C:\ProgramData\SchoolManagementSystem` with folders Database, Backups, Logs, Reports, Exports, Attachments. All Windows users of the computer can use the program.

## Portable edition
Extract `SchoolManagementSystem_Portable.zip` to a normal folder (not inside the ZIP) and run `SchoolManagementSystem.exe`. Data stays in the `Data` folder beside it, separate from any installed copy.

## Update
Run the newer Setup over the old version. School data is not touched.

## Uninstall
Settings → Apps → School Management System → Uninstall. You are asked whether to keep the school data; the default is **keep**.
Deleting needs two confirmations. For silent uninstall, data is kept unless you pass `/DELETEDATA`.

## Troubleshooting
* "Already open" – close the other copy (check Task Manager).
* The program cannot start – read the newest file in `C:\ProgramData\SchoolManagementSystem\Logs`.
* "Database failed its integrity check" – do not enter more data; restore the latest backup (see the backup guide) or contact support.
