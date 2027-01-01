# Radiofrog

[English](README.md) | **Deutsch**

**[Download der aktuellen Version](https://github.com/thedavidde/radiofrog/releases/latest)**

Sendesoftware für Webradio: zwei Player mit Automation, Cartwall, bis zu vier Mikrofone plus Gäste-Leitung,
Talkover, Stream an Icecast/Shoutcast und laut.fm, Aufnahme, Steuerung mit dem AKAI APC mini.
Bedienbar mit Maus, Tastatur und Screenreader.

**Barrierefreiheit:** Blinde Menschen haben die Software in der internen Testphase aktiv getestet, und sie
wurde durchgehend auf die barrierefreie Nutzung optimiert.

Das Programm gibt es auf **Deutsch und Englisch**. Umschalten kannst du in den Einstellungen unter
*Sprache / Language*.

## Bildschirmfotos

![Radiofrog unter Windows: zwei Player mit Wellenform, Playlist, Cartwall, Bibliothek und Mischpult](guide/img/windows.jpg)

Sendungs-Studio und Musikdatenbank (unter Linux, mit Beispieltiteln):

| Sendungs-Studio | Musikdatenbank |
|---|---|
| ![Sendungs-Studio mit Zeitleiste und Übergängen](guide/img/studio-hell.jpg) | ![Musikdatenbank mit Suche, Filtern und Titelliste](guide/img/musikdb-hell.jpg) |

## Aufbau

- `src/` – Windows-App (WPF, .NET Framework 4.8 / 4.8.1) und gemeinsamer Kern (`src/Core`, `src/Shared`)
- `linux/` – Linux-Oberfläche (GTK) und Engine (.NET 8)
- `tests/` – Tests des Kerns, laufen ohne Soundkarte
- `installer/` – NSIS-Installer

## Bauen

    ./build.sh

Siehe auch `BARRIEREFREIHEIT.md`. Lizenzen mitgelieferter Bestandteile liegen in `src/Assets/`.

## Anleitung

Die Anleitung als PDF liegt auf Deutsch (`Radiofrog-Anleitung.pdf`) und Englisch (`Radiofrog-Manual-EN.pdf`) bei jeder Release. Quellen: `guide/guide.html` und `guide/guide.en.html`, bauen mit `node guide/build.mjs`.

Ab 1.9.10 aktualisiert sich Radiofrog aus den GitHub-Releases (Hilfe → Nach Updates suchen), ohne Anmeldung.

## Lizenz

GPL-3.0, siehe `LICENSE`.
