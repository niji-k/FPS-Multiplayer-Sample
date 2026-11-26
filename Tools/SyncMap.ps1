# Copies the server's shared map into the client (task C8, decision A15).
# Usage:  powershell -ExecutionPolicy Bypass -File Tools\SyncMap.ps1
# The server repo owns config/arena.map. The client loads it at runtime from
# Resources/Maps/arena.map.txt (".txt" so Unity imports it as a TextAsset) and builds the arena.

param(
    [string]$MapFile = (Join-Path $PSScriptRoot '..\..\FPS-Multiplayer-Sample-Server\config\arena.map'),
    [string]$OutFile = (Join-Path $PSScriptRoot '..\Assets\Resources\Maps\arena.map.txt')
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $MapFile)) { throw "Map not found: $MapFile" }

New-Item -ItemType Directory -Force -Path (Split-Path $OutFile) | Out-Null
Copy-Item -Path $MapFile -Destination $OutFile -Force

$hash = (Get-FileHash -Algorithm SHA256 $OutFile).Hash.Substring(0, 12)
Write-Host "Synced $((Resolve-Path $MapFile).Path) -> $((Resolve-Path $OutFile).Path) (sha256 $hash)"
