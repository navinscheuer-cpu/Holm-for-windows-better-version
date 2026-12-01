<img src="docs/icon.png" width="72" align="left" alt="Holm Icon">

# Holm for Windows – Better Version

Die Leiste im Stil der „Dynamic Island“ für Windows, mit Gruppenchat, Kalender, Übersetzer und mehr.

Basiert auf [Holm von ademerci](https://github.com/ademerci/Holm) (MIT-Lizenz). Dies ist eine **inoffizielle** Version und gehört nicht zum Holm-Projekt.

**[⬇ Neueste Version herunterladen](https://github.com/navinscheuer-cpu/Holm-for-windows-better-version/releases/latest)**

<p align="center">
  <img src="docs/better/open.png" width="560" alt="Die geöffnete Leiste mit allen Werkzeugen">
</p>

## Neu in dieser Version

- **Gruppenchat** mit bis zu 8 Personen: Reaktionen, GIFs, Dateien, Umfragen, Antworten, @Namen
- **Zeichnen** und **Tic-Tac-Toe** im Chat und in Gruppen
- **Kalender** für jedes Konto (bleibt auf deinem PC)
- **Übersetzer** (Text geht an [MyMemory](https://mymemory.translated.net))
- **Toolbox** mit QR-Code, Passwort-Maker, verschlüsselten Notizen, Text sperren, Umrechner, Datei-Prüfsumme, Notenrechner, Datum, Zufall und Gruppen, Text-Werkzeugen und Prozentrechner
- **Schnellstart**-Knöpfe, Würfel, Münze, zufälliger Freund
- Knöpfe für **Mail** und **Spotify**
- Benachrichtigungen auch für Gmail, Thunderbird, Proton Mail, Instagram und Snapchat
- Anklickbare Links

<p align="center">
  <img src="docs/better/calendar.png" width="460" alt="Der Kalender">
  <img src="docs/better/toolbox.png" width="460" alt="Die Toolbox">
</p>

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

Neue Versionen meldet die App selbst (*Settings › Updates*).

## Gut zu wissen

- Gruppen, Zeichnungen und Spiele brauchen bei allen diese Version. Gruppenmitglieder müssen untereinander befreundet sein.
- Konto, Chat und Dateiversand nutzen die Server des ursprünglichen Holm-Projekts. Diese können sich jederzeit ändern.

## Selbst bauen

Mit dem [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet publish Holm.App/Holm.App.csproj -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:PublishReadyToRun=true -o out
```

## Lizenz

MIT, siehe [LICENSE](LICENSE). Copyright © 2026 ademerci; Änderungen in dieser Version von den Mitwirkenden dieses Repositorys.
