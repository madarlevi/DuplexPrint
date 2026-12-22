# Community printer profiles: architecture and plan

DuplexPrint ships one built-in profile (HP LaserJet 4250tn, original order). This
document describes the community profile system: a separate GitHub repository of
data-only profiles, a profile manager in the app, the Profile Assistant, in-app
submission, and release integration. It uses only what the project already uses:
.NET's own JSON and HTTP classes in the app, Python's standard library and GitHub
Actions in the profile repository. There is no server of our own.

## Overview

```
 madarlevi/duplexprint-profiles (GitHub, public)
 ├── profiles/<id>.json        one file per profile (format 2)
 ├── revoked.json              withdrawn profile versions
 ├── schema/profile.schema.json
 ├── scripts/validate.py       schema + policy checks (stdlib only)
 ├── scripts/build_catalog.py  profiles/*.json + revoked.json -> catalog.json
 └── .github/
     ├── ISSUE_TEMPLATE/profile-submission.yml   the in-app "Submit" target
     └── workflows/
         ├── validate.yml    every push and pull request
         ├── submission.yml  issue opened/edited: validate, comment, label
         ├── approve.yml     maintainer adds "approved": commit profile, publish
         └── publish.yml     push to main / dispatch: release catalog-<n>

 GitHub Release "catalog-<n>" (latest)  ── catalog.json, catalog.json.sha256
        │                        │
        │ build.yml downloads    │ "Adatbázis frissítése" in the app
        ▼                        ▼
 DuplexPrint package:            %LOCALAPPDATA%\DuplexPrint\Profiles\community-catalog.json
  catalog\catalog.json            (portable: Profiles\ beside the exe)
        └──────────────┬─────────┘
                       ▼
     ProfileLibrary: newest valid catalog (higher sequence wins)
       + Personal\*.json (own and assistant-corrected profiles)
       + the built-in HP profile
                       │ apply
                       ▼
     settings.json "profile" (unchanged format 1) + active-profile.json (origin)
```

## Profile format 2

A profile separates the **settings** (shared by every printer it lists) from the
**printers** it claims to support, each with its own status and test reports.

```json
{
  "formatVersion": 2,
  "id": "hp-laserjet-4250-tray2",
  "version": 3,
  "name": "HP LaserJet 4250 · 2. tálca",
  "description": "Plain text, up to 1000 characters.",
  "authors": ["madarlevi"],
  "minAppVersion": "1.1.0",
  "basedOn": { "id": "hp-laserjet-4250tn", "version": 1 },
  "settings": {
    "frontOrder": "ascending",
    "backOrder": "ascending",
    "backRotationDegrees": 0,
    "reinsertionInstructions": "Várd meg, amíg …"
  },
  "printers": [
    {
      "model": "HP LaserJet 4250tn",
      "status": "verified",
      "tests": [
        { "date": "2026-12-20", "tester": "madarlevi", "appVersion": "1.1.0",
          "tray": "2. tálca", "paper": "A4 80 g/m²", "pages": 5,
          "result": "pass", "notes": "Párosítás és irány jó." }
      ]
    },
    { "model": "HP LaserJet 4250n", "status": "untested", "tests": [] }
  ]
}
```

Rules (enforced identically by `validate.py` and the app's `ProfileValidator`):

| Rule | Why |
| --- | --- |
| Only the listed properties; JSON objects, strings, integers and enums; no duplicate keys; file ≤ 64 KiB, catalog ≤ 2 MiB | Profiles are data. Nothing in them is executed, opened, downloaded or interpreted. |
| Strings: length limits, no control characters except line breaks in the instructions and description | Text is only shown as plain text. |
| `id`: lowercase words joined by `-`, ≤ 80 characters, equals the file name | Safe as a file name, stable identity. |
| `version`: integer ≥ 1; a change to an existing profile must raise it | Versioning and rollback detection. |
| `status`: `verified`, `testing` or `untested` per printer model | Filtering. |
| `verified` needs at least one test of that model with `result: pass`; `testing` needs at least one test; `untested` may have none | Only really tested models are Verified. |
| `minAppVersion`: `major.minor.patch` | Compatibility check: an older app shows the profile as "needs a newer DuplexPrint" and does not apply it. |
| 1–20 printer models, 0–20 tests each, model names unique | Bounded size. |

The applied settings map 1:1 to today's `PrintProfile`, so printing, `settings.json`
(format 1) and the existing import/export stay as they are; format-1 profile files
can still be imported.

## Catalog and revocation

`catalog.json` is built by CI from the repository:

```json
{ "formatVersion": 2, "sequence": 14, "generatedAt": "2026-12-22T10:00:00Z",
  "profiles": [ …latest version of every profile… ],
  "revoked": [ { "id": "x", "upToVersion": 2, "reason": "Rossz sorrend 6+ oldalnál." } ] }
```

- `sequence` is one more than the previous published catalog's. It only grows. The app never replaces a
  catalog with one of a lower sequence (rollback protection) and prefers the higher
  of the bundled and the downloaded catalog.
- A revoked version stays visible but marked, cannot be applied, and if it is the
  active profile, the main window warns. Revocation is a pull request to
  `revoked.json`; history stays in Git.

## In the app

| Piece | Job |
| --- | --- |
| `ProfileDocument`, `ProfileCatalog`, `ProfileValidator` | Format 2 model and all the rules above. |
| `ProfileLibrary` | Loads bundled + downloaded catalog and personal profiles; search, status filter; personal profiles CRUD; remembers the active profile's origin (`active-profile.json`). |
| `CatalogDownloader` | `HttpClient` GET of one fixed HTTPS URL on `github.com`, 2 MiB limit, 30 s timeout, then full validation, sequence check and an atomic replace. Nothing is applied automatically. |
| `ProfilesWindow` (**Profilok** button) | *Közösségi* tab: search by model or name, Ellenőrzött / Tesztelés alatt / Nem tesztelt filters, details with per-model tests, **Alkalmazás**, **Nem működik jól…**, **Adatbázis frissítése**. *Saját profilok* tab: apply, import, export, delete, **Beküldés…**. |
| Profile Assistant | The setup wizard started from a profile: first asks what went wrong (the same pictures: upside down, wrong sheet, same side, …), changes order/rotation/instructions, prints a check test, and saves the result **as a new personal profile** (`basedOn` = the original). Catalog files are never written by the app. |
| Submission dialog | Builds a format-2 profile from a personal profile plus the user's test report (model, tray, paper, result), validates it, then opens the repository's issue form in the browser with the JSON filled in. No token or GitHub API in the app; the user submits with their own GitHub account. If the address would be too long, the JSON goes to the clipboard and the form opens empty. |

## Moderation and approval (GitHub only)

1. The issue form contains the JSON. `submission.yml` reads the issue from the event
   file (never through shell interpolation), validates it against the schema, the
   policy and the current repository (new id, or higher version of an existing one),
   comments the result and labels the issue `valid` or `invalid`. The comment
   quotes the checked JSON in a code fence its content cannot close, and carries the
   profile's SHA-256. Editing the issue runs the check again and removes `approved`.
2. A maintainer reviews the issue (wording, plausible tests) and adds `approved`.
   `approve.yml` checks the label was set by someone with write access, validates
   again, requires the profile to match the SHA-256 in the newest bot comment (so
   an edit after the review is not published), commits `profiles/<id>.json` (a fix
   keeps the earlier authors), closes the issue and starts `publish.yml`.
   Submission rules: the submitter is among the authors; a new id starts at version 1
   and is not a revoked id; a fix keeps the id, names the *current* version in
   `basedOn`, and raises the version.
3. Pull requests from forks remain possible; `validate.yml` checks them, and the
   maintainer merges.

## Release integration

- `publish.yml` (push to `main` touching profiles, or dispatch) builds and validates
  `catalog.json`, then creates the release `catalog-<sequence>` marked latest.
- DuplexPrint's `build.yml` downloads the latest `catalog.json`, validates it with the
  app's own validator (`DuplexPrint.Tests.exe --validate-catalog`) and puts it into
  `catalog\catalog.json` of the ZIP and the setup. So every DuplexPrint release
  contains all approved profiles of that moment; a build without network or without
  a catalog still works with the built-in profile.
- Between releases, **Adatbázis frissítése** in the app fetches the latest catalog.

## Security summary

- Data only: closed schema, no URLs, scripts, paths or commands in profiles; text is
  displayed, never executed.
- Download: one fixed HTTPS address, size limit, complete validation before use,
  atomic replace, rollback protection by sequence, nothing applied without a click.
- Trust: the catalog is as trustworthy as the GitHub repository and its maintainers.
  It is not signed separately: a malicious catalog could at worst suggest wrong page
  order or wrong instructions, which the user sees before printing. Signing with an
  ECDSA key (built into .NET) can be added later without a format change.
- Workflows: issue text is untrusted input, read from the event file; workflows have
  least permissions; only collaborators' `approved` label publishes.

## Implementation phases

1. Format 2 model, validator and tests (app). Built-in profile expressed as format 2.
2. `ProfileLibrary` (bundled/downloaded catalog, personal profiles, active origin) and
   `CatalogDownloader`, with tests using local files only.
3. `ProfilesWindow`: browse, search, filter, apply, personal profiles, import/export.
4. Profile Assistant on top of the setup wizard; saves personal profiles only.
5. Submission dialog and issue-form link.
6. Profile repository: schema 2, `validate.py`, `build_catalog.py`, workflows, issue
   form; create `madarlevi/duplexprint-profiles`, publish the first catalog.
7. DuplexPrint CI: download and validate the catalog into the packages.
8. Documentation (README, this file, CONTRIBUTING in the profile repository).

Existing behaviour is kept: printing, the setup wizard, settings and its import/export,
and the built-in HP profile work as before, also offline and without any catalog.
