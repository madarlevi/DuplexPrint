# Printer settings and profiles

`settings.example.json` is a template, not a machine-specific preference file.
The settings window shows the exact active `settings.json` path.

- Portable ZIP: next to `DuplexPrint.exe` (the `portable.mode` marker selects this).
- Setup and development builds: `%LOCALAPPDATA%\DuplexPrint\settings.json`.

Use UTF-8. To edit manually, close the app, copy the example to the active path
if needed, edit it, and restart. Alternatively use **JSON szerkesztése** and
**Újraolvasás** inside settings, then save. Saving keeps the previous file as
`settings.json.bak`. Malformed/unsupported files load safe HP defaults and show
a warning without silently replacing the original. A successful print attempt
only remembers the selected printer when the existing settings file was valid.

`profile` defines ascending/descending orders independently and a back rotation
of 0° or 180°. The initial HP LaserJet 4250tn profile preserves the author's
original ascending/ascending workflow. It has not been physically revalidated
for a specified tray. A profile is locked for both passes once printing begins.

Settings import/export works on the profile object alone (format 1); see
`profiles/` and `profile.schema.json`. The **Profilok** window uses profile
format 2 (settings plus per-model test status) and also imports format-1 files.
It keeps its files in `Profiles\` next to `settings.json`:

| File | What |
| --- | --- |
| `Profiles\Personal\<id>.json` | Your own profiles: from the setup wizard, the Profile Assistant, import or *Jelenlegi beállítás mentése*. |
| `Profiles\community-catalog.json` | The community catalog last downloaded with *Adatbázis frissítése*. |
| `Profiles\active-profile.json` | Which library profile (and version) is applied, for revocation and update notices. |

The community catalog is fetched only when you click *Adatbázis frissítése*;
releases also bundle it as `catalog\catalog.json` beside the program. See
[docs/COMMUNITY_PROFILES.md](../docs/COMMUNITY_PROFILES.md).
Personal `settings.json`, backups and captured documents are ignored by Git.
