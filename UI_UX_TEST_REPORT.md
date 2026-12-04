# UI/UX test report

**Status: no UI test has been executed.** This environment has no .NET SDK, no Windows and no display, so nothing was built, started or looked at.
Rows marked "static" were checked by reading/parsing files; they say nothing about how the application behaves at run time.

## Phase 10, step 1: application shell (sidebar, top bar, search, language, user menu)

| # | Check | Result |
|---|---|---|
| 1 | XAML files are well-formed XML (all views, themes, both string dictionaries) | **Static: pass** |
| 2 | Bracket balance of every C# file | **Static: pass** |
| 3 | Arabic and English string dictionaries have identical keys (323 each) | **Static: pass** |
| 4 | Every `DynamicResource` key used by the new main window exists | **Static: pass** |
| 5 | Every binding in the new main window has a matching view-model member or command | **Static: pass** (the only unmatched token is the `RelativeSource` path to the window's own command) |
| 6 | No remaining code refers to the removed `NavItems` member | **Static: pass** |
| 7 | Menu rules (group order, one entry per page, permission codes exist, only registered pages shown, role-by-role visibility) | **Written as 8 unit-test methods (`NavigationCatalogTests`), NOT RUN** |
| 8 | Solution compiles | **NOT RUN** |
| 9 | Sidebar shows grouped entries; groups expand/collapse | NOT RUN |
| 10 | Selected page is highlighted in the sidebar | NOT RUN |
| 11 | Top-bar page title and breadcrumb ("Home › Group") update on navigation; separator points the right way in Arabic and English | NOT RUN |
| 12 | Global search (Enter) opens Students with the text; works when already on Students | NOT RUN |
| 13 | Ctrl+K focuses search, Ctrl+B hides/shows the sidebar | NOT RUN |
| 14 | Language selector in the top bar flips text and direction immediately | NOT RUN |
| 15 | User menu opens; Sign out returns to login | NOT RUN |
| 16 | Segoe MDL2 glyphs (menu, chevrons, search, user) render on Windows 10 and 11 | NOT RUN |
| 17 | Layout at 1366x768 and 1920x1080, RTL and LTR | NOT RUN |
| 18 | Existing Students and Academic structure pages still work inside the new shell | NOT RUN |
| 19 | Existing records still load (no database or service code was changed) | Not applicable to this step by construction: no entity, service, migration or database file was touched; **not exercised** |

## Not covered because the pages do not exist yet
Student workspace, guardians, class change and promotion, attendance, fees/payments/receipts, expenses, exams and report cards, dashboard, reports,
backup and restore, printing, permissions screens. See `UI_UX_AUDIT.md` section 8 and `MISSING_FILES.md`.

## Known behaviour to verify on first run
* A language chosen in the top bar lasts for the session only; the next sign-in uses the user's saved language (there is no service yet to store a per-user preference).
* A user without the dashboard permission still lands on the Home page content, with no Home entry in the menu.
