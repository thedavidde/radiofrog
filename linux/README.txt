Radiofrog 1.9.1 · Linux amd64 · Debian / Ubuntu

Installation:
  sudo apt install ./Radiofrog-Linux-amd64.deb
Danach im Anwendungsmenü „Radiofrog“ oder im Terminal radiofrog starten.
Das Paket bringt die .NET-8-Laufzeit mit. Abhängigkeiten installiert apt:
Python 3, GTK 3, FFmpeg, PulseAudio-Werkzeuge sowie MIDI-Anbindung.
Unterstützte Basis: Debian 12/13, Ubuntu 22.04/24.04 oder neuer, amd64.
Für Ton muss in der eigenen Desktop-Sitzung PulseAudio oder PipeWire mit
pipewire-pulse laufen. Radiofrog nicht als root starten.

Bitte gib Radiofrog nicht an andere weiter und stelle es nicht öffentlich vor.
Eine Aktivierung oder ein Lizenzschlüssel ist nicht nötig.

Bedienung:
Seit 1.0.8 hat Linux dieselbe Oberfläche und dieselben Funktionen wie Windows:
Kopfleiste mit Menü (Datei, Live, Ansicht, Hilfe; F10), Player A/B mit Wellenform,
Restzeit, Intro-Countdown und Fadern, Playlist mit Ziehen und Ablegen, Cartwall
8 × 8 mit Seiten und Reglern, Bibliothek/Ordner/Protokoll/Encoder, Mischpult,
Cue-Editor mit Vorhören und „Gesangseinsatz setzen“, Sendung füllen (Strg+L),
Frogmix, Systemsteuerung mit allen Bereichen, Tastenhilfe (Strg+F1) und Einführung.
Engine und Bedienlogik sind dieselben wie unter Windows (gemeinsamer Programmcode).
Tastatur wie unter Windows: Leertaste = Weiter, F1–F12 Sendungstasten, Alt+1/2/R/N/E/
M/S/V/W/G/U liest vor, Alt+P/C/B/X springt, F6 oder Strg+F6 wechselt Bereiche.
Eigene Tasten unter Datei > Systemsteuerung > Tastatur (mit „Erfassen“).
Super-/Windows-Kombinationen kann die Desktopumgebung reservieren. Diese
Reservierungen werden nicht umgangen. Buchstaben lösen in Textfeldern nichts aus.
Eine gehaltene Sendungstaste löst nicht wiederholt aus.
VST3-Plugins gibt es vorerst nur unter Windows.

Audio:
Sendeausgang, eigener Vorhörausgang und Mikrofone unter Einstellungen > Audio.
Vorhören wird bei fehlendem Vorhörgerät mit verständlicher Meldung abgewiesen.
Player, Cue-Editor und Frogmix-Vorhören gelangen nicht auf den Stream.
Für Discord/Teams kann ein PulseAudio/PipeWire-Monitor-Eingang gewählt werden;
nicht den eigenen Sendeausgang als Eingang verwenden (Rückkopplung).
MP3/AAC-Streaming und Aufnahmen über FFmpeg; WAV-Aufnahmen ohne Kompression.
Ein ausgefallener Audioausgang stoppt Stream und Aufnahme nicht.

Frogmix:
Mehrere Playlist-Titel auswählen und Frogmix öffnen. Übergänge automatisch
setzen oder Einsätze mit Früher/Später verschieben, Sprache unter Ramp legen,
Details mit Zeiten/Pegeln bearbeiten. Rückgängig/Wiederholen, Übergang vorhören,
Projekt speichern/laden und vollständige Sendung als WAV exportieren. Export
kann abgebrochen werden. Beschriftete Felder statt Mauszwang.

laut.fm:
Im Encoder laut.fm oder einen erkannten laut.fm-Host und Stations-Mountpoint
hinterlegen. Stationsname kann ausdrücklich ergänzt werden. Die letzten und
der aktuelle API-Titel werden automatisch alle 30 Sekunden abgefragt, bekannte
Songs lokal für drei Stunden gesammelt. Wiederholungen und Grenzkonflikte
erscheinen rot UND als Warntext in der Playlist. API-Fehler und fehlende Daten
stehen im Prüfstatus. Die öffentliche API liefert nur einen Verlaufsausschnitt;
eine vollständige rechtliche Freigabe lässt sich daraus nicht ableiten.
Alle laut.fm-Funktionen lassen sich in den Einstellungen abschalten.

APC Mini:
MIDI-Ein-/Ausgang werden automatisch erkannt oder ausdrücklich gewählt.
LED-Einstellungen unter Einstellungen > APC Mini. Eine eigene MIDI-Belegung
kann aus einer INI-Datei importiert werden. Ohne physisches Gerät hier noch
kein Hardware-Praxistest. Bei Bedarf im eigenen System MIDI-Zugriffsrechte prüfen.

Barrierefreiheit:
Alle Bedienelemente sind native GTK-Elemente mit Namen und Hinweisen für Orca
(AT-SPI). Fader melden ihren Wert in dB. Radiofrogs eigene Ansagen (Titelwechsel,
Restzeit, Mikrofone, Stream, Werbung, Alt-Abfragen) gehen als Barrierefreiheits-
Meldung an Orca (Sprache und Braille-Blitzmeldung nach Orca-Einstellung) oder
wahlweise direkt an speech-dispatcher. NVDA/JAWS sind Windows-Funktionen.
Geprüft mit AT-SPI-Baum und Ereignissen; ein Praxistest mit Orca und echter
Braillezeile steht noch aus.

Daten liegen im eigenen Benutzerprofil unter ~/.config/Radiolist und
~/.local/share/Radiolist, die Aktivierung unter ~/.config/radiofrog.
Die internen alten Profilnamen dienen der Kompatibilität. Das Paket entfernt
bei Deinstallation keine eigenen Einstellungen, Musik oder Aufnahmen.
