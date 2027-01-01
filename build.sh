#!/bin/sh
# Baut Radiofrog aus dem Quelltext (.NET SDK 8 oder neuer, unter Linux oder Windows mit sh).
set -eu
cd "$(dirname "$0")"
dotnet run --project tests
mkdir -p out
dotnet build src -c Release
cp src/bin/Release/net48/Radiofrog.exe out/Radiofrog.exe
cp src/bin/Release/net481/Radiofrog.exe out/Radiofrog-ARM64.exe
dotnet publish linux/Radiofrog.Linux.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o linux/publish
echo "Fertig: out/ (Windows), linux/publish/ (Linux; Paket mit: python3 linux/build-deb.py)"
