# Hotspot switch

Malá aplikácia pre Windows 10/11, ktorá zapína a vypína **Mobilný hotspot** s pevne nastaveným SSID a heslom pre 3D tlačiareň Bambu Lab H2S. Pred zapnutím skontroluje, či rovnaké SSID už nevysiela iný počítač v okolí.

- Beží **bez administrátorských práv** (manifest `asInvoker`, žiadna výzva UAC).
- Jeden súbor `Hotspot switch.exe` (asi 110 kB), nevyžaduje inštaláciu ani doinštalovanie runtime. Používa .NET Framework 4.8, ktorý je súčasťou Windows 10 aj 11.
- Rozhranie je v slovenčine, v predvolenom sivočiernom vzhľade. Okno sa dá minimalizovať do systémovej lišty (vedľa hodín) a farba ikony ukazuje stav hotspotu.

## Funkcie

| Funkcia | Popis |
|---|---|
| Zapnúť / Vypnúť hotspot | Ovláda Mobilný hotspot cez WinRT `NetworkOperatorTetheringManager`. Pred spustením nastaví SSID, heslo, pásmo **2,4 GHz** a zabezpečenie **WPA2** (ak to Windows a Wi-Fi adaptér umožňujú; inak zobrazí upozornenie). |
| Kontrola okolia | Wi-Fi sken cez natívne WLAN API (záloha: `netsh wlan show networks mode=bssid`). Ak v okolí vysiela rovnaké SSID, zobrazí varovanie s voľbami **Zrušiť** / **Napriek tomu zapnúť**. |
| Zamknuté údaje | SSID a heslo sú len na čítanie. Heslo je zamaskované a tlačidlo **Zobraziť/Skryť** ho odkryje. Úprava je dostupná až po zadaní bezpečnostného kódu cez **Odomknúť úpravu údajov**, potom **Uložiť a zamknúť**. |
| Zdieľaný stav (voliteľný) | Po nastavení cesty (napr. na sieťovom disku) aplikácia pri zapnutí zapíše do súboru `Používateľ (PC) \| dd.MM.yyyy HH:mm:ss` a pri vypnutí svoj záznam odstráni. Stav zobrazuje v okne. Bez nastavenej cesty sa funkcia ticho preskočí. |
| Stav | Hotspot (Zapnutý/Vypnutý/Nedostupný), počet pripojených zariadení, pásmo, výsledok kontroly okolia (Voľné / Zistený rovnaký SSID v okolí / Chyba), zdieľaný stav. Obnovuje sa každých 5 s. |

**Predvolený bezpečnostný kód je `4826`.** Pred nasadením ho zmeňte (pozri nižšie).

## Zostavenie (build) do `.exe`

Potrebujete **.NET SDK 8** (stačí bez admin práv). Visual Studio nie je potrebné.

1. Nainštalujte .NET 8 SDK, jednou z možností:
   - z https://dotnet.microsoft.com/download/dotnet/8.0 (inštalátor x64), alebo
   - bez admin práv do používateľského priečinka:
     ```powershell
     Invoke-WebRequest https://dot.net/v1/dotnet-install.ps1 -OutFile dotnet-install.ps1
     .\dotnet-install.ps1 -Channel 8.0 -InstallDir "$env:LOCALAPPDATA\Microsoft\dotnet"
     $env:PATH = "$env:LOCALAPPDATA\Microsoft\dotnet;$env:PATH"
     ```
2. V priečinku projektu spustite:
   ```powershell
   .\build.ps1
   ```
   alebo priamo:
   ```powershell
   dotnet publish .\H2SHotspot\H2SHotspot.csproj -c Release -o .\dist
   ```
3. Výsledok: `dist\Hotspot switch.exe` (+ voliteľný `Hotspot switch.exe.config`, ktorý len určuje verziu .NET Framework; exe funguje aj bez neho).

Pri prvom zostavení sa z NuGet stiahnu balíky `Microsoft.Windows.SDK.Contracts` (WinRT API) a `Microsoft.NETFramework.ReferenceAssemblies`. Do výsledného exe sa nepribaľujú.

## Automatické zostavenie cez GitHub Actions

Workflow **Build Windows EXE** (`.github/workflows/build-exe.yml`) zostaví aplikáciu na Windows pri každom pushi, pull requeste alebo ručnom spustení. Používa .NET SDK 8 a existujúci `build.ps1`.

1. Otvorte [Actions → Build Windows EXE](https://github.com/bucala/Hotspot-switch/actions/workflows/build-exe.yml).
2. Vyberte úspešný beh alebo kliknite na **Run workflow** pre ručné zostavenie.
3. V časti **Artifacts** stiahnite **Hotspot-switch-windows**. ZIP obsahuje `Hotspot switch.exe` a jeho `.config` súbor. Artefakt je dostupný 30 dní; na stiahnutie sa prihláste do GitHubu.

Workflow hotspot nespúšťa ani nemení sieťové nastavenia. EXE nie je digitálne podpísané, preto Windows môže zobraziť upozornenie SmartScreen.

## Nasadenie pre viacerých používateľov

1. Skopírujte `Hotspot switch.exe` do spoločného priečinka (napr. `C:\Program Files\H2S Hotspot\` cez softvérovú distribúciu, alebo na sieťový disk) a vytvorte zástupcu.
2. Vedľa exe vložte súbor **`H2SHotspot.defaults.json`** so spoločnými údajmi (vzor: `H2SHotspot.defaults.sample.json`):
   ```json
   {
     "ssid": "Firma-H2S",
     "password": "****************",
     "sharedLockPath": "\\\\server\\zdielane\\Tlac\\H2S-hotspot.lock",
     "unlockCodeHash": "pbkdf2-sha256$100000$...$..."
   }
   ```
   Všetky položky sú voliteľné. JSON nesmie obsahovať komentáre. Spätné lomky v ceste treba zdvojiť.
3. Hash vlastného kódu vytvoríte príkazom:
   ```powershell
   & '.\Hotspot switch.exe' --hash 739155 | Out-String
   ```
   (Pri spustení bez presmerovania výstupu, napr. dvojklikom zo zástupcu s parametrom, sa hash zobrazí v okne a skopíruje do schránky.) Hodnotu vložte do `unlockCodeHash`.

### Kde sú uložené nastavenia

Poradie (posledné vyhráva):

1. vstavané hodnoty v aplikácii (SSID `H2S-Hotspot`, heslo `BambuH2S-2026`, kód `4826`),
2. `H2SHotspot.defaults.json` vedľa exe (spravuje IT; jediné miesto, kde sa dá zmeniť kód),
3. `%APPDATA%\H2SHotspot\config.json`, ktorý vznikne až po **Uložiť a zamknúť** v aplikácii. Heslo je v ňom zašifrované cez Windows DPAPI (iba pre daného používateľa).

Zmena cez aplikáciu teda platí len pre aktuálneho používateľa. Spoločnú zmenu pre všetkých urobte v `H2SHotspot.defaults.json`. Ak má používateľ starší vlastný `config.json`, jeho hodnoty majú prednosť; ak ich chcete zrušiť, súbor vymažte.

> Zámok údajov chráni pred náhodnou zmenou v bežnom používaní. Nie je to bezpečnostná hranica: používateľ s prístupom k svojmu profilu môže súbory upraviť alebo heslo zobraziť tlačidlom **Zobraziť**.

## Diagnostika

```powershell
& '.\Hotspot switch.exe' --diag            # otvorí správu v Poznámkovom bloku
& '.\Hotspot switch.exe' --diag C:\temp\h2s.txt
```

Správa obsahuje verziu Windows, informáciu, či proces beží so zvýšenými právami, dostupnosť hotspotu podľa sieťových profilov, aktuálne pásmo a podporované pásma, výsledok skenu a stav zdieľaného súboru. Heslo do správy nezapisuje, uvádza len jeho dĺžku.

## Časté hlásenia a riešenia

| Hlásenie | Príčina / riešenie |
|---|---|
| *Wi-Fi je vypnutá…* | Zapnite Wi-Fi v rýchlych nastaveniach. |
| *Windows neumožnil prečítať zoznam okolitých Wi-Fi sietí…* | Od Windows 11 24H2 vyžaduje sken Wi-Fi povolenú polohu: Nastavenia → Ochrana osobných údajov a zabezpečenie → Poloha → zapnite *Služby určovania polohy* a *Povoliť aplikáciám pracovnej plochy prístup k polohe*. |
| *Mobilný hotspot je zakázaný firemnou politikou…* | Hotspot blokuje Group Policy/Intune (`NC_ShowSharedAccessUI` a pod.). Musí to povoliť IT. |
| *Počítač nie je pripojený k žiadnej sieti…* | Windows spustí Mobilný hotspot iba vtedy, keď má aktívne pripojenie (ethernet, Wi-Fi alebo mobilné dáta), ktoré môže zdieľať. |
| *Windows odmietol prepnúť pásmo na 2,4 GHz…* | Pri jednom Wi-Fi adaptéri musí hotspot často bežať v rovnakom pásme ako aktuálne Wi-Fi pripojenie. Pripojte notebook cez ethernet alebo k 2,4 GHz sieti, prípadne nastavte pásmo ručne v Nastaveniach. |
| *Táto verzia Windows neumožňuje nastaviť pásmo programovo…* | Na Windows 10 chýba API pre pásmo. Nastavte 2,4 GHz raz ručne: Nastavenia → Sieť a internet → Mobilný hotspot → Upraviť. |
| *Zdieľaný priečinok neodpovedá / neexistuje…* | Sieťový disk je nedostupný (VPN, oprávnenia). Hotspot funguje ďalej, iba sa nezapíše zdieľaný stav. |
| *Hotspot bol vypnutý mimo aplikácie…* | Windows vypína hotspot po 5 minútach bez pripojeného zariadenia (úspora energie). Dá sa to vypnúť v Nastaveniach → Mobilný hotspot → *Úspora energie*. |

## Štruktúra projektu

```
build.ps1                         zostavenie do dist\
H2SHotspot.defaults.sample.json   vzor spoločnej konfigurácie
H2SHotspot\
  H2SHotspot.csproj               WinForms, .NET Framework 4.8, WinRT cez Microsoft.Windows.SDK.Contracts
  app.manifest                    asInvoker (bez UAC), DPI
  Program.cs                      vstup, jedna inštancia, --hash, --diag
  MainForm.cs                     okno, systémová lišta, logika tlačidiel
  HotspotService.cs               WinRT Mobilný hotspot (SSID, heslo, pásmo, WPA2, štart/stop)
  WifiScanner.cs                  sken okolia (wlanapi.dll, záloha netsh)
  SharedLock.cs                   zdieľaný stavový súbor s časovým limitom
  AppSettings.cs                  konfigurácia, DPAPI, validácia
  CodeProtector.cs                PBKDF2-SHA256 hash kódu
  Dialogs.cs, IconFactory.cs, Tools.cs
```
