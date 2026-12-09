<p align="center"><img src="docs/images/og.png" alt="HomeWindow: je Homey Pro in de Windows-taakbalk, met het hoofdvenster en het paneel bij de klok" width="800"></p>

# HomeWindow – for Homey Pro

*[English](README.md)* · **Nederlands** · **[Website en download](https://wnijhof.github.io/homewindow/)**

Bedien je **Homey Pro** vanuit het Windows-systeemvak. Eén klik op het icoon bij de klok en je zet lampen aan, start een flow of kiest een sfeer. Het hoofdvenster laat de rest zien: apparaten per kamer, energie, batterijen, meldingen en de gezondheid van je Homey.

> **Alpha.** HomeWindow is nieuw en volop in ontwikkeling. Het werkt goed op de Homeys waarmee het getest is, maar verwacht nog ruwe randjes en veranderingen. Meld wat je tegenkomt bij de [issues](https://github.com/WNijhof/homewindow/issues).

HomeWindow is geïnspireerd op [HomeBar](https://www.homebar.pro/) voor de Mac, maar is een eigen project zonder band met HomeBar of met Athom. Homey is een merk van Athom.

## Welke Homey

| Homey | Werkt |
|---|---|
| Homey Pro (2023) en Homey Pro mini | Ja |
| Homey Self-Hosted Server | Waarschijnlijk wel (zelfde API, niet getest) |
| Homey (met Homey Bridge, zonder Pro) | Nee: die heeft geen API-keys |
| Homey Pro (Early 2019) en oudere Homey Pro | Waarschijnlijk wel, door in te loggen met je Homey-account (nieuw in 0.4.3, nog niet op zo'n Homey getest) |

HomeWindow werkt met de Web API van Homey. Je logt in met je Homey-account: de browser opent de inlogpagina van Homey, en HomeWindow vult je Homey zelf in. Voor een paar onderdelen is een API-key nodig, die je maakt in my.homey.app (Homey Pro 2023 en mini): de Systeem-pagina, updates, apps herstarten, meldingen wissen en het weer. Die rechten geeft Athom niet aan apps die met een account inloggen.

| Paneel bij de klok | Hoofdvenster |
|---|---|
| <img src="docs/images/paneel-favorieten.png" width="300" alt="Het paneel bij de klok met favoriete apparaten en flows"> | <img src="docs/images/overzicht.png" width="520" alt="Het overzicht in het hoofdvenster met weer, energie, aanwezigheid en favorieten"> |

## Wat kan het

- **Paneel bij de klok** (klik op het icoon of druk op **Ctrl + Alt + H**): favorieten, kamers, flows en sferen, met het weer, het verbruik van nu en wie er thuis is. Als lijst of als tegels.
- **Tegels zoals in de Homey-app**: een rond snelknopje, een gekleurde status (aan, vermogen, muziek, verwarmen, op slot) en tot twee metingen die je per apparaat kiest. Vier tegelgroottes.
- **Bedienen**: aan/uit, dimmen, kleurtemperatuur, thermostaat, rolluiken, speakers en sloten. Per apparaat zijn ook alle andere instellingen en metingen te zien.
- **Favorieten**: je eigen, of overgenomen uit de Homey-app.
- **Pincode**, zodat collega’s of gasten op je laptop je huis niet kunnen bedienen.
- **Hoofdvenster** met een overzicht en pagina's voor apparaten (zoeken, filteren op soort, kamers inklappen), flows per map (zoeken, alleen de flows die je kunt starten), sferen, variabelen, energie, batterijen, meldingen en systeem (apps met hun icoon, herstarten).
- **Energie**: verbruik, zon, net en thuisbatterij op dit moment (ook in de taakbalk, met teruglevering in het groen), de grootste verbruikers, totalen van vandaag en deze maand, en een grafiek van de laatste 14 dagen. Je ziet welke meter als het net telt, en kiest zo nodig een andere of geen. Apparaten zonder eigen vermogensmeter, zoals lampen of een camera met een vast verbruik in Homey, tellen mee met de schatting van Homey Energie.
- **Thuis en onderweg**: lokaal via het IP-adres van je Homey en automatisch via de cloud van Athom als je niet thuis bent. Meerdere Homeys mogelijk.
- **Uiterlijk**: licht, donker of volgens Windows, de stijl van het Homey-energiedashboard of een van vijf andere achtergronden (Papier, Aurora, Schemer, Oceaan, Glas), eigen pictogrammen per apparaat, tekstgrootte. Nederlands en Engels.
- Nieuwe Homey-meldingen en alarmen (rook, water, en als je wilt ook beweging en deuren) als Windows-melding, starten met Windows, en een **demomodus** om alles te bekijken zonder Homey.

Hoe je alles gebruikt staat in de **[handleiding](docs/HANDLEIDING.md)**.

## Installeren

1. Download `HomeWindow-Setup-<versie>.exe` bij de nieuwste [release](https://github.com/WNijhof/homewindow/releases/latest).
2. Start het bestand. Windows kan waarschuwen dat de uitgever onbekend is (de installer is niet digitaal ondertekend): kies **Meer informatie → Toch uitvoeren**.
3. HomeWindow installeert voor jouw Windows-account, zonder beheerdersrechten, en zet zichzelf in het Start-menu. .NET zit in de installer; je hoeft niets anders te installeren.
4. Bij de eerste start opent Instellingen. Klik **Inloggen bij Homey…** en log in de browser in met je Homey-account; HomeWindow vult daarna je Homey en het IP-adres zelf in. Klik **Opslaan**. Liever een API-key, ook voor de Systeem-pagina, updates en het weer? Kies **API-key** in plaats van *Homey-account*; de [handleiding](docs/HANDLEIDING.md#een-api-key-maken) legt uit hoe je die maakt.

HomeWindow zoekt daarna zelf naar nieuwe versies en installeert die stil (uit te zetten bij Instellingen → Updates). Verwijderen gaat via **Windows-instellingen → Apps**.

Eerst rondkijken zonder Homey? Start `HomeWindow.exe --demo`.

## Geen verbinding?

- **"Windows blokkeert de verbinding"** (of, in oudere versies, *"Er is geprobeerd toegang te krijgen tot een socket op een manier die niet is toegestaan door de bijbehorende toegangsmachtigingen"*): een firewall of virusscanner houdt HomeWindow van het netwerk, dus hij komt niet bij je Homey. Open de firewall van je beveiligingsprogramma, zoek HomeWindow bij de geblokkeerde toepassingen, zet hem op *Toestaan* en start HomeWindow opnieuw (sluit hem ook in het systeemvak). Dit kan na een update opnieuw gebeuren, omdat de nieuwe versie voor de scanner een nieuw bestand is.
- **De cloud werkt niet:** HomeWindow leert het Homey-ID bij de eerste verbinding thuis. Ben je niet thuis, of lukte de lokale verbinding nooit, vul dan zelf **Homey-ID (cloud)** in. Je vindt het in de adresbalk op [my.homey.app](https://my.homey.app) (`/homeys/<id>/`), of daar in de instellingen van je Homey.
- Meer in de [handleiding](docs/HANDLEIDING.md#8-problemen-oplossen).

## Privacy

HomeWindow praat met je eigen Homey: rechtstreeks in je netwerk, of via de cloud-doorgang van Athom (`<homey-id>.connect.athom.com`) als je niet thuis bent. Daarnaast vraagt hij bij GitHub of er een nieuwe versie is. Inloggen gaat via de eigen inlogpagina van Athom (`api.athom.com`); HomeWindow ziet en bewaart je wachtwoord nooit. Voor een pictogram dat je in de Homey-app voor een apparaat hebt gekozen, haalt hij dat pictogram op bij `my.homey.app` van Athom; daarbij gaat alleen de naam van het pictogram mee. Verder gaat er geen informatie over je Homey naar andere partijen. Je instellingen staan in `%APPDATA%\HomeWindow\settings.json`; de sleutel om te verbinden (een API-key of de inlog) is daarin versleuteld met je Windows-account.

## Code signing policy

Gratis code signing door [SignPath.io](https://about.signpath.io), certificaat van [SignPath Foundation](https://signpath.org).

- Auteurs en reviewers: [WNijhof](https://github.com/WNijhof)
- Goedkeuring van releases: [WNijhof](https://github.com/WNijhof)

Alleen wat GitHub Actions uit deze repository bouwt wordt ondertekend; elke release keurt de beheerder apart goed. Zie [docs/SIGNING.md](docs/SIGNING.md).

Privacy: HomeWindow stuurt geen informatie naar andere systemen in het netwerk, behalve waar je er zelf om vraagt of wat hierboven bij [Privacy](#privacy) staat: je eigen Homey, Athom (inloggen, cloud-doorgang, pictogrammen) en GitHub om te zien of er een nieuwe versie is (uit te zetten bij Instellingen → Updates).

## Licentie

HomeWindow is open source onder de [GNU General Public License v3.0](LICENSE): je mag het gebruiken, aanpassen en verder verspreiden, zolang je aangepaste versies ook onder GPL-3.0 en met broncode deelt.

Versie 0.4.0 is uitgebracht onder de PolyForm Noncommercial License 1.0.0; vanaf 0.4.1 is het weer GPL-3.0.

## Ontwikkelen

```
cd HomeWindow
dotnet run                                    # starten
dotnet run -- --demo                          # met het voorbeeldhuis
dotnet run -- --snapshot ..\.shots\x [--dark] [--en]  # alle schermen van de demo als PNG
cd ..
dotnet test                                   # de tests in HomeWindow.Tests
```

De tests draaien ook op GitHub bij elke push (`.github/workflows/test.yml`) en vóór elke release.

Zelf bouwen vraagt de [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). De installer bouw je met [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`):

```
powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 [-Version 0.2.0] [-SelfContained]
```

Zonder `-SelfContained` is de installer klein en heeft de pc de .NET 10 Desktop Runtime nodig (de installer controleert dat). Met `-SelfContained` zit .NET erin; daarvoor moet NuGet de runtime-pakketten kunnen downloaden.

### Een nieuwe versie uitbrengen

```
git tag v0.2.0
git push origin v0.2.0
```

Staat er een bestand `docs/releases/<versie>.md`, dan worden dat de releasenotes; de eerste regel (`# ...`) is de titel. De workflow `.github/workflows/release.yml` bouwt dan de installer (met .NET erin) en zet hem als release op GitHub. Geïnstalleerde exemplaren van HomeWindow vinden die binnen zes uur en werken zichzelf bij. GitHub laat releases alleen zonder inloggen zien bij een **openbare** repository; bij een privé-repository vindt HomeWindow geen updates.

| Map | Inhoud |
|---|---|
| `HomeWindow/Core` | Verbinding met Homey (`HomeyClient`), ophalen en bijhouden van gegevens (`HomeyStore`), modellen, thema, systeemvak, vertalingen, demohuis |
| `HomeWindow/Views` | Het paneel (`FlyoutWindow`), het hoofdvenster met de pagina's, stijlen en sjablonen |
| `HomeWindow.Tests` | Tests (xUnit) van de rekenregels, het lezen van Homey-gegevens, de favorieten, de instellingen en het demohuis |
| `site` | De website (GitHub Pages, via `.github/workflows/pages.yml`) |
| `installer` | Het Inno Setup-script van de installer |
| `scripts` | `build-installer.ps1` bouwt de installer, `make-icon.ps1` maakt het logo, `strings.js` toont teksten zonder Engelse vertaling, `screenshot.ps1` maakt een schermafbeelding van een venster |

Teksten staan in het Nederlands in de code; `HomeWindow/Core/Loc.En.cs` vertaalt ze naar het Engels. HomeWindow gebruikt de Web API van Homey Pro (`/api/manager/...`) met een API-key en haalt elke paar seconden nieuwe gegevens op terwijl een venster open is.

## Steunen

HomeWindow is gratis. Vind je het handig, dan kun je een kop koffie doneren:

[![Steun op Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wnijhof)
