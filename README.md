<img src="docs/icon.png" width="72" align="left" alt="Holm Icon">

# Holm for Windows – Better Version

Die Leiste im Stil der „Dynamic Island“ für Windows, mit Gruppenchat, Kalender, Toolbox, Kamera-Überwachung und mehr.

Basiert auf [Holm von ademerci](https://github.com/ademerci/Holm) (MIT-Lizenz). Dies ist eine **inoffizielle** Version und gehört nicht zum Holm-Projekt.

**[⬇ Neueste Version herunterladen](https://github.com/navinscheuer-cpu/Holm-for-windows-better-version/releases/latest)**

<p align="center">
  <img src="docs/better/open.png" width="560" alt="Die geöffnete Leiste mit allen Werkzeugen">
</p>

## Neu in dieser Version

- **VPN & Wi-Fi:** schaltet die kostenlose WARP-App von Cloudflare, wählt über das Tor-Netzwerk ein Land und misst die Geschwindigkeit
- **Lesson notes:** schreibt mit, was gesagt wird (auf deinem PC, nur mit Einverständnis aller), und **USB key**
- **Kamera-Überwachung:** wechselt dein Fenster, wenn jemand Fremdes ins Kamerabild kommt (Gesichter, ganze Personen per KI, Veränderungen im Hintergrund) und geht danach zurück
- **Gruppenchat** (in derselben Liste wie die Einzelchats) mit bis zu 8 Personen: Reaktionen, GIFs, Dateien, Umfragen, Antworten, @Namen
- **Zeichnen** und **Tic-Tac-Toe** im Chat und in Gruppen
- **Kalender** für jedes Konto (bleibt auf deinem PC)
- **Toolbox** mit QR-Code, Passwort-Maker, verschlüsselten Notizen, Text sperren, Umrechner, Datei-Prüfsumme, Notenrechner, Datum, Zufall und Gruppen, Text-Werkzeugen und Prozentrechner
- **Übersetzer** (Text geht an [MyMemory](https://mymemory.translated.net)), Schnellstart-Knöpfe, Würfel, Münze
- Knöpfe für **Mail**, **Spotify** und **Kalender**; Benachrichtigungen auch für Gmail, Thunderbird, Proton Mail, Instagram und Snapchat
- **Suche** in den Einstellungen (Strg+F), Animationen, aufgeräumte Seitenleiste
- **Updates** beim Start und alle 5 Minuten, mit **„Was ist neu?“** und **„Problem melden“**

<p align="center">
  <img src="docs/better/calendar.png" width="460" alt="Der Kalender">
  <img src="docs/better/toolbox.png" width="460" alt="Die Toolbox">
</p>

## Kamera-Überwachung

Unter **Tools › Camera watch** schaut die Kamera auf deinen Platz. Kommt jemand Fremdes ins Bild, bringt Holm ein Fenster deiner Wahl nach vorn, zeigt den Desktop oder drückt Alt+Tab, und wenn die Person weg ist, geht es zu deinem Fenster zurück.

1. **Lernen:** Du gehst kurz aus dem Bild und setzt dich dann hin. Holm lernt den leeren Raum (Poster mit Gesichtern werden ignoriert) und dich.
2. **Überwachen:** Du bekommst einen grünen Rahmen, jeder andere einen roten.
3. **Wählbar:** Kameramodus (Weitwinkel), Empfindlichkeit, welche Erkennungen zählen und wohin gewechselt wird.

<p align="center">
  <img src="docs/better/camera.png" width="640" alt="Die Seite der Kamera-Überwachung">
</p>

Alles läuft **auf deinem PC**: Die Kamerabilder werden nur im Arbeitsspeicher ausgewertet und weder gespeichert noch verschickt. Die Gesichter findet Windows; für ganze Personen lädt Holm auf Wunsch einmal ein KI-Modell (YOLOX, Apache-2.0) von GitHub und prüft seine Prüfsumme (siehe [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)). Bitte nutze die Überwachung nicht dort, wo eine Prüfung oder eine Regel es verbietet.

## Von Holm

Musiksteuerung (Spotify, YouTube, VLC …), Notizen, Erinnerungen, Rechner, Zwischenablage, Farbpipette, Wetter, Downloads, Bluetooth, Dateien senden (Beam), Chat und Achievements.

<p align="center">
  <img src="docs/expanded.png" width="420" alt="Musiksteuerung">
  <img src="docs/today.png" width="420" alt="Übersicht für heute">
</p>
<p align="center">
  <img src="docs/chat.png" width="640" alt="Chat">
</p>

*Die Bilder in diesem Abschnitt stammen aus dem Originalprojekt.*

## Installation

1. Auf der [Release-Seite](https://github.com/navinscheuer-cpu/Holm-for-windows-better-version/releases/latest) die ZIP-Datei herunterladen und entpacken.
2. Eine andere laufende Holm-Version beenden.
3. `Holm.exe` an einen festen Ort legen und starten.

Windows (x64) ab Windows 10 Version 2004. Die App ist **nicht signiert**, deshalb kann Windows warnen. Starte sie nur, wenn du der Quelle vertraust.

Neue Versionen meldet die App selbst (*Settings › Updates*). Änderungen stehen in [CHANGES.md](CHANGES.md).

## Gut zu wissen

- Gruppen, Zeichnungen und Spiele brauchen bei allen diese Version. Gruppenmitglieder müssen untereinander befreundet sein.
- Konto, Chat und Dateiversand nutzen die Server des ursprünglichen Holm-Projekts. Diese können sich jederzeit ändern.
- **Problem gefunden?** In der App unter *Settings › Updates › Report a problem*, oder direkt als [neue Meldung](https://github.com/navinscheuer-cpu/Holm-for-windows-better-version/issues/new).

## Selbst bauen

Mit dem [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet publish Holm.App/Holm.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:PublishReadyToRun=true -o out
```

Bei einem Tag wie `v2.19.0` baut, testet und veröffentlicht GitHub Actions das Release selbst ([.github/workflows/build.yml](.github/workflows/build.yml)). Der Tag muss zur Version in `Holm.App/Holm.App.csproj` passen.

## Lizenz

MIT, siehe [LICENSE](LICENSE). Copyright © 2026 ademerci; Änderungen in dieser Version von den Mitwirkenden dieses Repositorys. Fremde Bestandteile: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
