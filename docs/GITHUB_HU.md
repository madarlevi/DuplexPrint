# Feltöltés GitHubra és automatikus kiadások

Célrepo: **madarlevi/DuplexPrint**. Az előkészítés nem hozott létre repót, nem
pusholt, és nem indított publikus kiadást. A helyi projekt gyökerében jelenleg
nincs `.git` könyvtár. Az `artifacts/` alatti ellenőrző Git-munkaterületet ne töltsd fel.

## Első feltöltés üres repóba

1. GitHubon jelentkezz be `madarlevi` néven. Hozd létre a **DuplexPrint** repót,
   ha még nem létezik. Üres repónál ne generáltass új README-t, licencet vagy
   gitignore-t: ezek már készen vannak.
2. Nyiss PowerShellt a projekt gyökerében, ahol a `DuplexPrint.slnx` található.
3. Ha nincs még Git-előzményed ebben a mappában:

```powershell
git init -b main
git add .
git diff --cached --stat
git ls-files
```

Ellenőrizd a listát: ne legyen benne `artifacts`, `.vs`, `bin`, `obj`, privát
`settings.json`, PDF-dokumentum, EXE/DLL/ZIP vagy tanúsítvány/kulcs.
A `.github` mappát viszont töltsd fel, és a `packages.lock.json` fájlokat tartsd meg.
A közösségi profilok külön repóban vannak (`madarlevi/duplexprint-profiles`), ide nem kerülnek.

Ha Git nevet/e-mailt kér, a saját GitHubos nevedet és ellenőrzött vagy GitHub
által adott no-reply címedet állítsd be; személyes címet nem szükséges publikálnod.
Ezután:

```powershell
git commit -m "Prepare DuplexPrint for GitHub"
git remote add origin https://github.com/madarlevi/DuplexPrint.git
git push -u origin main
```

GitHub-bejelentkezéshez használd a Git Credential Managert vagy GitHub CLI-t;
jelszót/tokenértéket ne írj forrásfájlba vagy remote URL-be.

**Ha a GitHub-repóban már vannak commitok:** előbb klónozd egy külön mappába,
majd másold bele az előkészített forrásokat és a `.github` fájlokat, a generált
mappák nélkül. Onnan commitolj/pusholj. Ne írj felül létező `.git` mappát, és
ne használj force push-t. Meglévő helyi Gitnél előbb `git status` és
`git remote -v`; ilyenkor nincs szükség új `git init` vagy ismételt remote add lépésre.

## Mit csinál automatikusan a GitHub?

- A `.github/workflows/build.yml` branch pushra, pull requestre és kézi indításra
  restore-t, Debug/Release buildet, nyomtatás nélküli teszteket és csomagolást futtat.
- A ZIP és az Inno Setup telepítő (`*-setup.exe`) önálló .NET runtime-mal készül,
  aláíró kulcs nélkül. A csomagok SHA-256 fájlt kapnak.
- A sikeres futás **Actions → futás → Artifacts → DuplexPrint-win-x64** alatt
  tölthető le. A branch push önmagában nem hoz létre Release-t.

Az online CI ezen a gépen nem lett elindítva. A helyi hálózati korlátozás miatt
az önálló runtime-csomagok letöltése itt nem sikerült; ezt az első GitHub Actions
futásnak még igazolnia kell. A helyben készült `framework-dependent` csomaghoz
.NET 10 Desktop Runtime x64 szükséges.

## Automatikus prerelease verziócímkével

Előbb várd meg a zöld buildet, nézd át a csomagot, és végezd el a dokumentált
kézi nyomtatópróbát. Ha kiadást szeretnél létrehozni:

```powershell
git tag -a v1.1.0 -m "DuplexPrint 1.1.0"
git push origin v1.1.0
```

**A tag push publikálási művelet:** elindítja a `release.yml` workflow-t.
Ez újra lefuttatja az ellenőrzéseket, majd automatikusan **GitHub prerelease-t**
hoz létre a ZIP, a setup EXE és a SHA-256 fájlok feltöltésével. Tagformátum: `vX.Y.Z`. Már kiadott taget
ne mozgass; javításhoz új verziót használj. Az alapverziót a `.csproj`-ban,
szkriptekben, build workflow-ban és példákban is frissítsd.

A prerelease jelölés szándékos: a valódi HP papírút valódi nyomtatón még kézi
ellenőrzést igényel. Ezek után a GitHub Release szerkesztésével lehet stabilnak
jelölni.

## A telepítő EXE Authenticode-aláírása (opcionális)

Aláírás nélkül is telepíthető: a Windows SmartScreen ilyenkor „A Windows
megvédte a számítógépet” üzenetet mutathat, ahol **További információ →
Futtatás mindenképp** a teendő. Ez az üzenet csak érvényes kódaláíró
tanúsítvánnyal (és idővel gyűlő „hírnévvel”) tűnik el. A tanúsítvány beszerzése
a te döntésed. Önaláírt tanúsítvány erre nem alkalmas: a SmartScreen csak
elismert hitelesítőtől kapott tanúsítványt fogad el.

A repo **Settings → Secrets and variables → Actions** felületén:

| Típus | Név | Tartalom |
| --- | --- | --- |
| Secret | `CODE_SIGNING_CERTIFICATE_BASE64` | A kódaláíró PFX fájl Base64 kódolt tartalma |
| Secret | `CODE_SIGNING_CERTIFICATE_PASSWORD` | A PFX jelszava |
| Variable, opcionális | `CODE_SIGNING_TIMESTAMP_URL` | Időbélyegző URL; alapból `http://timestamp.digicert.com` |

PFX-et és privát kulcsot ne commitolj. A release job a futtató ideiglenes
mappájában írja ki a tanúsítványt, aláírja és ellenőrzi a setup EXE-t, frissíti
a SHA-256 fájlt, majd törli az ideiglenes fájlt. Titkok nélkül a setup
aláíratlanul kerül a prerelease-be.

## Külön profilrepo

A közösségi profilok a **madarlevi/duplexprint-profiles** repóban vannak (MIT).
Ott a profilok `profiles/<id>.json` fájlok, a visszavonások a `revoked.json`-ban.
A beküldés GitHub-issue-űrlapon jön; a `Check submission` workflow ellenőriz és
hozzászól, te az **`approved`** címkével hagyod jóvá, az `Approve submission`
beírja a profilt, a `Publish catalog` pedig kiadja a `catalog-<n>` release-t.
A DuplexPrint buildje ezt a legfrissebb katalógust tölti le, ellenőrzi és
csomagolja be. Részletek: `docs/COMMUNITY_PROFILES.md` és a profilrepó README-je.
