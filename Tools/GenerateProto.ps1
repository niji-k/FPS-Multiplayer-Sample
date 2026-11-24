# Generates C# from the server's .proto files (task P1, decision D1).
# Usage:  powershell -ExecutionPolicy Bypass -File Tools\GenerateProto.ps1 [-OutDir <dir>]
# Uses the server's vcpkg protoc (3.21.12). The Unity Google.Protobuf runtime must be 3.21.x.

param(
    [string]$ProtoDir = (Join-Path $PSScriptRoot '..\..\FPS-Multiplayer-Sample-Server\proto'),
    [string]$OutDir   = (Join-Path $PSScriptRoot '..\Assets\Scripts\Generated\Proto'),
    [string]$VcpkgDir = (Join-Path $PSScriptRoot '..\..\FPS-Multiplayer-Sample-Server\FPS-Multiplayer-Sample-Server\vcpkg_installed\x64-windows\x64-windows')
)

$ErrorActionPreference = 'Stop'
$ExpectedVersion = 'libprotoc 3.21.12'

$protoc  = Join-Path $VcpkgDir 'tools\protobuf\protoc.exe'
$include = Join-Path $VcpkgDir 'include'

if (-not (Test-Path $protoc))   { throw "protoc not found: $protoc. Build the server once so vcpkg installs it." }
if (-not (Test-Path $ProtoDir)) { throw "Proto folder not found: $ProtoDir" }

$version = (& $protoc --version).Trim()
if ($version -ne $ExpectedVersion) { throw "Expected '$ExpectedVersion', got '$version'." }

$ProtoDir = (Resolve-Path $ProtoDir).Path
$protos = @(Get-ChildItem -Path $ProtoDir -Filter *.proto -Recurse)
if ($protos.Count -eq 0) { throw "No .proto files in $ProtoDir" }

# Start clean so deleted .proto files don't leave stale C# behind. Keep Unity .meta files.
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
Get-ChildItem -Path $OutDir -Filter *.cs -Recurse | Remove-Item -Force

$relative = @($protos | ForEach-Object { $_.FullName.Substring($ProtoDir.Length + 1) })
& $protoc "--proto_path=$ProtoDir" "--proto_path=$include" "--csharp_out=$OutDir" @relative
if ($LASTEXITCODE -ne 0) { throw "protoc failed with exit code $LASTEXITCODE" }

# Remove .meta files whose .cs is gone.
Get-ChildItem -Path $OutDir -Filter *.cs.meta -Recurse |
    Where-Object { -not (Test-Path ($_.FullName -replace '\.meta$', '')) } |
    Remove-Item -Force

Write-Host "${version}: generated $($protos.Count) file(s) into $OutDir"
