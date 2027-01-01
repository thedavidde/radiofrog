# Bedienung für blinde Nutzer

Alle Funktionen müssen ohne Maus und ohne visuelle Auswertung erreichbar sein. Dies gilt auch für neue Funktionen und den Adminbereich. Die technische Grundlage ist WPF UI Automation; Ansagen nutzen NVDA, JAWS oder Windows UIA. Die alternative Weboberfläche verwendet HTML-Bedienelemente und ARIA.

## Zugänge und überprüfte Umsetzung

| Bereich | Bedienweg / Rückmeldung |
|---|---|
| Tastaturhilfe | Strg+F1; lesbares Textfeld mit festen und konfigurierbaren Tasten |
| Bereiche | Alt+P Playlist, Alt+C Cartwall, Alt+B Bibliothek, Alt+X Mischpult; Strg+F6 Bereichswechsel |
| Player, Stream, Aufnahme, Automation | Benannte Schaltflächen und konfigurierbare Sendungstasten; Alt+1/2/R/N/S liest Status und Zeiten |
| Playlist | Pfeiltasten, Eingabe, F2, Entf, Strg+Pfeiltasten, Kontextmenü-Taste; Strg+Umschalt+P öffnet Aktionen, darunter Hinzufügen, Füllen, Öffnen, Speichern, Gespielte entfernen |
| laut.fm | Warntext im UIA-Namen und Hilfetext jedes Titels; geänderte Konflikte werden angesagt; Alt+G liest Status und gewählten Titel, Strg+Umschalt+R öffnet lesbare Details |
| Cue-Editor | Benannte editierbare Zeitfelder statt Wellenform; Strg+Leertaste hört ab gewähltem Feld vor, Strg+Umschalt+Leertaste das Ende, Strg+Punkt stoppt. Ungültige Zeiten erhalten Fehlermeldung und Fokus |
| Cartwall | Benannte Tasten mit Zustand; Pfeile, Eingabe/Leertaste, F2, Plus/Minus und Kontextmenü statt Ziehen oder Lautstärkebalken |
| Cart-Direktzugriff | Alle 64 Carts und direkte Seitenwahl in der Tastaturauswahl; frei belegbare Kombinationen und Vorlagen ohne Überschreiben. Auslösung auf der aktiven Seite erhält den Playlist-Fokus; Seitenwechsel wird bestätigt. |
| VST3 | Native beschriftete Parameterwahl, lesbarer Istwert, editierbarer Wert in Plugin-Einheiten, Übernehmen, Standardwert, Bypass, Speichern und lesbare Fehler. Sprache-/Braille-Rückmeldungen verwenden dieselbe Ausgabe wie die Hauptoberfläche. Originaleditor optional; dessen Accessibility hängt vom Plugin ab. |
| Mischpult | Benannte Regler mit UIA-Wert in dB; Pfeiltasten, Bild auf/ab, Pos1 und Ende; Alt+V liest Pegel |
| Einstellungen und APC-LEDs | Benannte Standardfelder, Klapplisten mit Zustands- und Farbnamen, Kontrollkästchen. LED-Farbe ist zusätzliche Rückmeldung; Softwarezustände bleiben als Text zugänglich |
| Freischaltung, Start, Feedback | Benannte Eingaben, Passwortfeld, Live-Region-Ereignisse für Ergebnisse, Fehler und Startfortschritt |
| Website-Admin | Native HTML-Knöpfe und Überschriften, Nutzername im zugänglichen Knopfnamen, Passwort mit aria-expanded/aria-controls, Live-Rückmeldung und Fokus auf Aktionsergebnis; Passwort wird anfangs verborgen |

## Prüfstatus 2.1.2

195 Engine-/Modelltests bestanden, darunter zugängliche Warntexte und Änderungsbenachrichtigungen. Windows-Build für x64 und ARM64; technische Prüfung der neuen Tastaturwege in Wine, Browserprüfung der Admin-Bedienung mit Tastatur und ARIA. Audiotests prüfen isoliertes Vorhören. Diese Prüfungen beweisen keine vollständige Screenreader-Kompatibilität.

Eine vollständige Abnahme aller Funktionen mit echtem NVDA, JAWS und Windows-Sprachausgabe unter Windows steht aus. Dabei insbesondere Fokus beim Öffnen/Schließen von Dialogen, Fehler, Gerätauswahl, MIDI-Lernen, Befüllen/Umordnen der Playlist und laufender Sendebetrieb prüfen. Physische APC-Geräte können hier nicht geprüft werden. Die Software darf bis dahin nicht als vollständig geprüft oder zertifiziert bezeichnet werden.

Alternative Weboberfläche: wiederholtes Öffnen des Cue-Editors, ungültige Zeit mit Tastatur korrigieren, Vorhörkürzel und Cart-Seite per F2 umbenennen als Browser-Smoke-Test bestanden (`node tools/test-web-accessibility.mjs`).

## Radiofrog 1.0.3
Eigene Alt-/Strg-Funktionstasten mit normierten Schreibweisen und Capture-Button. Eigene Belegung vor interner Hilfe; Hilfe bleibt im Menü. OS-registrierte Windows-Tasten nur im aktiven Hauptfenster, Konfliktmeldung bei reservierten Kombinationen. Kein Auslösen durch gehaltene Taste oder R in Texteingaben. NVDA brailleMessage für Status- und Restzeitmeldungen; nur Braille führt weder Speak noch JAWS/UIA-Sprachausgabe aus. Fokusansage ist Sache des Screenreaders. Braille-Test in Einstellungen.
Linux: native GTK-Standardsteuerelemente mit ATK-Namen, Tabellen, Textwarnungen und erreichbarem Statusfeld; eigene Oberfläche. Direkte NVDA-Anbindung nur Windows, Orca/Braille unter Linux systemseitig. Noch kein Praxistest mit echter Braillezeile/Orca/NVDA.

Moderation direkt aufnehmen (Windows/Linux): Playlist-Knopf und Aktionen-Menü mit eindeutigen Start-/Stop-Namen, Strg+Umschalt+F9 ohne Tastenwiederholung und mit Vorrang eigener Belegungen. Die Dauer ist fokussierbar, wird aber nicht sekündlich angesagt; Start, Mikrofon, Abschluss und Fehler laufen über die konfigurierte Statusausgabe. Der Fokus bleibt beim Umschalten erhalten. Die Aufnahme ändert den Mikrofon-Sendeschalter nicht.
