# Radiofrog

**English** | [Deutsch](README.de.md)

**[Download the latest version](https://github.com/thedavidde/radiofrog/releases/latest)**

Playout software for web radio: two players with automation, cartwall, up to four microphones plus a guest line,
talkover, streaming to Icecast/Shoutcast and laut.fm, recording, and control with the AKAI APC mini.
Works with mouse, keyboard and screen readers.

**Accessibility:** During the internal test phase, blind people actively tested the software, and it was
consistently optimised for accessible use.

The app is available in **English and German**. You can switch under
*Sprache / Language* in the settings.

## Screenshots

The screenshots show the German interface.

![Radiofrog on Windows: two players with waveforms, playlist, cartwall, library and mixer](guide/img/windows.jpg)

Show studio and music database (on Linux, with sample tracks):

| Show studio | Music database |
|---|---|
| ![Show studio with timeline and transitions](guide/img/studio-hell.jpg) | ![Music database with search, filters and track list](guide/img/musikdb-hell.jpg) |

## Layout

- `src/` – Windows app (WPF, .NET Framework 4.8 / 4.8.1) and shared core (`src/Core`, `src/Shared`)
- `linux/` – Linux interface (GTK) and engine (.NET 8)
- `tests/` – core tests, no sound card needed
- `installer/` – NSIS installer

## Building

    ./build.sh

Accessibility notes (German): `BARRIEREFREIHEIT.md`. Licenses of bundled components are in `src/Assets/`.

## Manual

Every release includes the manual as a PDF in English (`Radiofrog-Manual-EN.pdf`) and German (`Radiofrog-Anleitung.pdf`). Sources: `guide/guide.en.html` and `guide/guide.html`, build with `node guide/build.mjs`.

Since 1.9.10 Radiofrog updates itself from the GitHub releases (Help → Check for updates), without any login.

## License

GPL-3.0, see `LICENSE`.
