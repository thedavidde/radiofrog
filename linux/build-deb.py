"""Build one bounded self-contained amd64 package; no daemon or system configuration changes."""
from pathlib import Path
import os,shutil,subprocess,tempfile
root=Path(__file__).resolve().parents[1]
os.nice(10)
version=subprocess.check_output(['node','--input-type=module','-e',f"import {{APP_VERSION}} from '{root}/src/web/js/changelog.js';console.log(APP_VERSION)"],text=True).strip()
if shutil.disk_usage(root).free<160*1024*1024:raise SystemExit('Mindestens 160 MiB frei für Paketbau erforderlich.')
with tempfile.TemporaryDirectory(prefix='radiofrog-deb-') as tmp:
 stage=Path(tmp);app=stage/'usr/lib/radiofrog';(app/'engine').mkdir(parents=True)
 shutil.copyfile(root/'linux/publish/Radiofrog.Linux',app/'engine/Radiofrog.Linux');(app/'engine/Radiofrog.Linux').chmod(0o755)
 shutil.copytree(root/'src/web',app/'engine/web',ignore=shutil.ignore_patterns('mock.js'))
 shutil.copyfile(root/'linux/i18n.py',app/'i18n.py');(app/'languages').mkdir();shutil.copyfile(root/'translations/en.json',app/'languages/en.json');
 # GTK-Oberfläche (gui/*.py) – ohne Prüfhilfen oder Zwischenstände
 (app/'gui').mkdir()
 for source in sorted((root/'linux/gui').glob('*.py')):shutil.copyfile(source,app/'gui'/source.name)
 shutil.copyfile(root/'src/Assets/icon-256.png',app/'icon.png')
 bindir=stage/'usr/bin';bindir.mkdir(parents=True)
 launcher=bindir/'radiofrog';launcher.write_text('#!/bin/sh\nexport DOTNET_EnableDiagnostics=0\nexec /usr/bin/python3 /usr/lib/radiofrog/gui/main.py "$@"\n');launcher.chmod(0o755)
 apps=stage/'usr/share/applications';apps.mkdir(parents=True)
 (apps/'radiofrog.desktop').write_text('[Desktop Entry]\nType=Application\nName=Radiofrog\nComment=Radio-Sendesoftware mit Frogmix\nExec=radiofrog\nIcon=radiofrog\nTerminal=false\nCategories=AudioVideo;Audio;\nStartupNotify=true\n')
 icons=stage/'usr/share/icons/hicolor/256x256/apps';icons.mkdir(parents=True);shutil.copyfile(root/'src/Assets/icon-256.png',icons/'radiofrog.png')
 doc=stage/'usr/share/doc/radiofrog';doc.mkdir(parents=True);shutil.copyfile(root/'linux/README.txt',doc/'README')
 (doc/'copyright').write_text('Drittanbieter: .NET Runtime (MIT), NAudio (MIT), Newtonsoft.Json (MIT), TagLibSharp (LGPL-2.1).\nFFmpeg, GTK, PulseAudio und Python werden als Systempakete installiert.\nLizenztexte der Systempakete: /usr/share/doc/<Paket>/copyright.\n')
 # Bundle third-party license notices supplied by NuGet/.NET, never private source or credentials.
 notices=doc/'third-party';notices.mkdir()
 for package in ['naudio.core','newtonsoft.json','taglibsharp','microsoft.netcore.app.runtime.linux-x64']:
  for source in (Path(os.environ.get('NUGET_PACKAGES',str(Path.home()/'.nuget/packages')))/package).rglob('*'):
   if source.is_file() and source.name.lower() in ('license','license.txt','license.md','thirdpartynotices.txt','thirdpartynotices.md'):
    shutil.copyfile(source,notices/(package+'-'+source.name))
 control=stage/'DEBIAN';control.mkdir()
 (control/'control').write_text(f'''Package: radiofrog
Version: {version}
Section: sound
Priority: optional
Architecture: amd64
Maintainer: Radiofrog
Depends: libc6 (>= 2.31), libgcc-s1, libstdc++6, zlib1g, libssl3 | libssl3t64, python3 (>= 3.9), python3-gi, python3-gi-cairo, gir1.2-gtk-3.0, at-spi2-core, ffmpeg, pulseaudio-utils, python3-mido, python3-rtmidi
Recommends: pipewire-pulse | pulseaudio, orca, speech-dispatcher, xdg-utils
Homepage: https://github.com/thedavidde/radiofrog-open
Installed-Size: {sum(f.stat().st_size for f in stage.rglob('*') if f.is_file())//1024}
Description: Radiofrog - Radio playout and Frogmix production
 Native GTK desktop with the same functions as the Windows version: two players,
 playlist with automation, 8x8 cartwall, library, microphones with talkover,
 Icecast/Shoutcast streaming, recording, laut.fm ads and news, APC mini MIDI,
 cue editor, show filler and Frogmix. Screen reader support via Orca (AT-SPI).
''')
 subprocess.run(['dpkg-deb','--root-owner-group','-Zxz','-z6','--build',str(stage),str(root/'out/Radiofrog-Linux-amd64.deb')],check=True)
print('Radiofrog-Linux-amd64.deb '+version+' gebaut.')
