# Sneg na desktopu ❄️

Mala Windows aplikacija za praznike: sneg pada preko celog desktopa, gomila se na gornjim ivicama prozora i na taskbaru, a kad pomeriš ili zatvoriš prozor, sneg sa njega otpadne.

Prozor sa snegom je providan i klikovi prolaze kroz njega, tako da normalno radiš u svemu ispod.

## Šta radi

- Pahulje padaju preko svih monitora, sa malo vetra i ljuljanja. Krupne (bliže) pahulje padaju brže, sitne (dalje) sporije.
- Sneg se skuplja na vrhu otvorenih prozora. Deo ivice koji je prekriven drugim prozorom ne skuplja sneg.
- Taskbar na dnu je "tlo": na njega pada sav sneg, pa se gomila i kad je prozor maksimizovan. Ako je taskbar sakriven (auto-hide), tlo je donja ivica ekrana.
- Kad pomeriš, minimizuješ, maksimizuješ ili zatvoriš prozor, sneg sa njega pada dole.
- Maksimizovani prozori (ivica na samom vrhu ekrana) ne skupljaju sneg, da bi se video sneg kako pada.
- Kad je preko monitora aplikacija na celom ekranu (igra, video, F11 u browseru), sneg se na tom monitoru pauzira.
- **Igra sa snegom** (tray → Igraj se sa snegom, ili **Ctrl+Alt+G**): ekran dobije blagu plavu nijansu i miš tada radi sa snegom, ne sa prozorima ispod.
  - Levi klik na nagomilani sneg i vuci: napraviš grudvu. Kad je vučeš tik iznad snega, grudva legne na sneg, kotrlja se, skuplja ga i raste (do oko 120 piksela).
  - Pusti dugme: grudva pada ili leti u pravcu u kom si vukao, pa se kotrlja po ivici prozora i može da padne preko ivice.
  - Spusti manju grudvu na veću, pa još manju na nju: tri grudve postanu sneško (oči, šargarepa, šešir, šal i ruke).
  - Levi klik na postojeću grudvu: podigneš je i preneseš.
  - Desni klik: lopata. Drži i prevlači preko snega da ga baciš, a desni klik na grudvu je razbije.
  - Kad pomeriš ili zatvoriš prozor, grudve i sneško sa njega padnu.
  - **Esc** ili ponovo **Ctrl+Alt+G**: kraj igre, klikovi opet prolaze do prozora.
- **Meni na vrhu ekrana**: zadrži miš na sredini gornje ivice ekrana (skroz gore) oko trećine sekunde i spusti se meni. U njemu su sve opcije: sneg, igra, jačina, čistači, FPS, način crtanja i Izlaz. Meni se skloni kad odmakneš miš. Ne pojavljuje se dok je preko ekrana igra ili video na celom ekranu.
- **Kamion na tvoje mesto**: u meniju pritisni **🚚 Izvuci kamion** i, dok držiš dugme miša, prevuci kamion gde hoćeš, pa pusti. Kamion padne na prvi prozor ili taskbar ispod i tu vozi tamo-amo i čisti sneg. Svaki kamion (i onaj koji sam dođe) možeš da uhvatiš levim klikom i prevučeš na drugo mesto. **Ukloni kamione** u meniju ih sve skloni.
- **Čistači snega**: kad se na taskbaru ili na vrhu širokog prozora nakupi dosta snega, sam dođe mali narandžasti kamion sa raonikom i rotacionim svetlom. Prođe s kraja na kraj, gura sneg ispred sebe i baca ga u vazduh, a grudve gura preko ivice. Kad prozor pomeriš ili zatvoriš, kamion nestane sa njim.
- Ikonica pahulje u system trayu (desni klik):
  - **Sneg uključen**: pali i gasi sneg (isto radi dupli klik na ikonicu i prečica **Ctrl+Alt+S** bilo gde)
  - **Jačina snega**: Slabo, Srednje, Mećava
  - **Otresi sneg sa prozora**: sav nagomilani sneg padne odjednom
  - **Čistači snega → Čistači snega sami dolaze**: pali i gasi automatske kamione
  - **Čistači snega → Pošalji čistače odmah**: kamion krene na svaku ivicu gde ima snega
  - **Napredno → Prikaži FPS i CPU**: u gornjem levom uglu glavnog monitora piše koliko sličica u sekundi ide i koliko procesora troši aplikacija
  - **Napredno → Brzi režim crtanja (probno)**: crtanje preko grafičke karte, brže na velikim ekranima. Podrazumevano je isključeno. Ako bi sneg u tom režimu počeo da hvata klikove, aplikacija to sama primeti za par sekundi i vrati se na običan režim
  - **Izlaz**
- Podešavanja se pamte u `%AppData%\DesktopSnow\settings.json`.

## Preuzimanje gotovog programa

Ne moraš da buildaš kod:

- **Release:** na stranici [Releases](../../releases) skini `DesktopSnow-win-x64.zip`, raspakuj i pokreni `DesktopSnow.exe`.
- **Najnoviji build sa grane main:** na kartici [Actions](../../actions) otvori poslednje zeleno pokretanje i skini artefakt `DesktopSnow-win-x64` (treba da budeš ulogovan na GitHub).

Program radi bez instaliranog .NET-a. Pošto `.exe` nije digitalno potpisan, Windows SmartScreen može da prikaže upozorenje: klikni **More info** pa **Run anyway**.

Novi Release se pravi na jedan od dva načina, a GitHub sam doda zip sa exe fajlom:

- Na GitHubu: **Releases → Draft a new release**, upiši novi tag (npr. `v0.1.0`), pa **Publish release**.
- Iz gita: `git tag v0.1.0` pa `git push origin v0.1.0`.

## Build iz koda

### Šta ti treba

- Windows 10 ili 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (za build i `dotnet run`)

Proveri da li je SDK instaliran:

```powershell
dotnet --list-sdks
```

Treba da vidiš red koji počinje sa `8.0`.

### Pokretanje

Iz korena repoa:

```powershell
dotnet run --project src/DesktopSnow -c Release
```

Sneg odmah počinje da pada, a pahulja se pojavi u trayu (možda je u skrivenim ikonicama, strelica `^`).

### Pravljenje .exe fajla

Jedan `.exe` kome treba instaliran .NET 8 Desktop Runtime:

```powershell
dotnet publish src/DesktopSnow -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

Jedan `.exe` koji radi i bez instaliranog .NET-a (veći fajl):

```powershell
dotnet publish src/DesktopSnow -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

Rezultat je `publish\DesktopSnow.exe`.

Da se pokreće sa Windowsom: `Win + R`, upiši `shell:startup` i tu stavi prečicu do `DesktopSnow.exe`.

## Kako radi

- `OverlayWindow.cs`: za svaki monitor po jedan providan prozor, uvek na vrhu, sa stilovima `WS_EX_LAYERED | WS_EX_TRANSPARENT` (klikovi prolaze) i `WS_EX_TOOLWINDOW` (nije u taskbaru ni u Alt+Tab). Providnost ide preko DWM-a (`DwmExtendFrameIntoClientArea`), pa se sve crta na GPU-u. Pahulje iste providnosti su jedna geometrija, pa je sličica svega nekoliko poziva crtanja. Crta se u fizičkim pikselima, pa radi i sa različitim skaliranjem (DPI) na monitorima.
- `WindowScanner.cs`: oko 10 puta u sekundi prolazi kroz prozore (`EnumWindows`, redom po z-orderu) i uzima stvarne granice prozora preko `DwmGetWindowAttribute(DWMWA_EXTENDED_FRAME_BOUNDS)`. Preskače nevidljive, minimizovane i "cloaked" prozore i sopstvene prozore. Taskbar (`Shell_TrayWnd`, `Shell_SecondaryTrayWnd`) se uvek računa.
- `SnowEngine.cs`: pahulje, vetar i visinska mapa snega za svaku ivicu prozora (kolone od ~3 px). Sneg se razliva kad je nagib prestrm i tanji je na krajevima prozora.
- `SnowController.cs`: tajmer od ~30 sličica u sekundi, praćenje promene monitora i komande iz traya.
- `TrayIcon.cs`: ikonica i meni (WinForms `NotifyIcon`), ikonica pahulje se crta u kodu.

Brzinu animacije menjaš konstantom `FrameIntervalMs` u `SnowController.cs`, a jačine snega u `SnowEngine.cs` (odeljak "Jačina snega").

## Ako nešto ne radi

- **Ne možeš da klikneš ništa (taskbar, prozori):** pritisni **Ctrl+Alt+S** da ugasiš sneg. Ako ni to ne radi, ugasi `DesktopSnow.exe` u Task Manageru (Ctrl+Shift+Esc). Aplikacija i sama proverava na svake 2 sekunde da li hvata klikove i ugasi se ako je tako.
- **Ekran postane crn ili čudno obojen:** pritisni **Ctrl+Alt+S** da ugasiš sneg, pa u trayu isključi **Napredno → Brzi režim crtanja** i ponovo upali sneg.
- **Laguje:** uključi **Napredno → Prikaži FPS i CPU** i javi brojeve, rezoluciju i broj monitora.

## Build van Windowsa

Projekat ima `EnableWindowsTargeting`, pa se može buildovati i na Linuxu/macOS-u sa zvaničnim .NET 8 SDK-om od Microsofta. Pokretanje radi samo na Windowsu.
