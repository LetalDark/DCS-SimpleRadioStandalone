# SC-Radio: descargas ligeras de cada release, a partir de la carpeta que deja publish.ps1.
# Ademas del ZIP completo genera, y despues comprueba:
#   SC-Radio-Client-<version>.zip   toda la carpeta Client/
#   SC-Radio-Exe-<version>.zip      solo Client/SR-ClientRadio.exe
#   SC-Radio-Files-<version>.json   version y, por cada archivo de Client/, ruta, tamano y sha256
# No toca Client/ ni el ZIP completo. Cualquier diferencia es un error (throw).
#
# En local: .\ScRadioLightDownloads.ps1 -Version 2.5.0.0-sc.1 -PackagePath .\install-build
# -CheckOnly comprueba los tres archivos ya generados sin rehacerlos.
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$PackagePath = ".\install-build",
    [string]$OutputPath,
    [switch]$CheckOnly
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

if ($Version -notmatch '^[0-9A-Za-z][0-9A-Za-z.\-]*$') { throw "Version no valida: '$Version'" }

$exePath = 'Client/SR-ClientRadio.exe'
$package = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($PackagePath)
$client = Join-Path $package 'Client'
if (-not (Test-Path -LiteralPath (Join-Path $client 'SR-ClientRadio.exe') -PathType Leaf)) {
    throw "No hay Client\SR-ClientRadio.exe en $package"
}
if (-not $OutputPath) { $OutputPath = $package }
$output = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($OutputPath)

$clientZip = Join-Path $output "SC-Radio-Client-$Version.zip"
$exeZip = Join-Path $output "SC-Radio-Exe-$Version.zip"
$manifest = Join-Path $output "SC-Radio-Files-$Version.json"

function Get-ScRadioHash([System.IO.Stream]$stream) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { return [System.BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose(); $stream.Dispose() }
}

# Lo que hay en Client/ ahora mismo: ruta con '/' -> archivo, tamano y sha256.
function Get-ScRadioClientFiles {
    $files = New-Object 'System.Collections.Generic.SortedDictionary[string,object]' ([System.StringComparer]::Ordinal)
    $root = (Get-Item -LiteralPath $client).FullName.TrimEnd('\', '/')
    foreach ($file in Get-ChildItem -LiteralPath $root -Recurse -File -Force) {
        $path = 'Client/' + $file.FullName.Substring($root.Length + 1).Replace('\', '/')
        $files[$path] = [pscustomobject]@{
            FullName = $file.FullName
            size     = $file.Length
            sha256   = Get-ScRadioHash ([System.IO.File]::OpenRead($file.FullName))
        }
    }
    return , $files
}

# Las entradas se escriben una a una: Compress-Archive de Windows PowerShell 5.1 las nombra con '\'.
function New-ScRadioZip([string]$zipPath, $files, [string[]]$paths) {
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $paths) {
            [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $zip, $files[$path].FullName, $path, [System.IO.Compression.CompressionLevel]::Optimal)
        }
    }
    finally { $zip.Dispose() }
}

# El ZIP tiene exactamente las rutas esperadas, cada una con el tamano y el sha256 de la lista.
function Test-ScRadioZip([string]$zipPath, $expected, [string[]]$paths) {
    $name = Split-Path $zipPath -Leaf
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::Ordinal)
    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        foreach ($entry in $zip.Entries) {
            $path = $entry.FullName
            if ($paths -cnotcontains $path) { throw "${name}: sobra '$path'" }
            if (-not $seen.Add($path)) { throw "${name}: '$path' esta repetido" }
            if ($entry.Length -ne $expected[$path].size) { throw "${name}: '$path' no tiene el tamano de la lista" }
            if ((Get-ScRadioHash $entry.Open()) -cne $expected[$path].sha256) { throw "${name}: '$path' no tiene el sha256 de la lista" }
        }
    }
    finally { $zip.Dispose() }
    foreach ($path in $paths) {
        if (-not $seen.Contains($path)) { throw "${name}: falta '$path'" }
    }
}

function Test-ScRadioDownloads {
    foreach ($file in $manifest, $clientZip, $exeZip) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Falta $file" }
    }
    $bytes = [System.IO.File]::ReadAllBytes($manifest)
    if ($bytes.Length -eq 0 -or $bytes[0] -ne [byte][char]'{') { throw "El json esta vacio o lleva BOM" }
    $json = [System.Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
    if ($json.version -cne $Version) { throw "El json dice version '$($json.version)' y se esperaba '$Version'" }

    $listed = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([System.StringComparer]::Ordinal)
    foreach ($item in @($json.files)) {
        if ($listed.ContainsKey($item.path)) { throw "El json repite '$($item.path)'" }
        $listed[$item.path] = $item
    }
    if (-not $listed.ContainsKey($exePath)) { throw "El json no lista $exePath" }

    # La lista es la carpeta Client/ (la misma que lleva el ZIP completo), ni mas ni menos.
    $disk = Get-ScRadioClientFiles
    if ($disk.Count -ne $listed.Count) { throw "El json lista $($listed.Count) archivos y Client/ tiene $($disk.Count)" }
    foreach ($path in $disk.Keys) {
        if (-not $listed.ContainsKey($path)) { throw "El json no lista '$path'" }
        if ($listed[$path].size -ne $disk[$path].size -or $listed[$path].sha256 -cne $disk[$path].sha256) {
            throw "El json no coincide con Client/ en '$path'"
        }
    }

    Test-ScRadioZip $clientZip $listed ([string[]]@($listed.Keys))
    Test-ScRadioZip $exeZip $listed ([string[]]@($exePath))
}

if (-not $CheckOnly) {
    [void](New-Item -ItemType Directory -Force -Path $output)
    $files = Get-ScRadioClientFiles
    $paths = [string[]]@($files.Keys)
    New-ScRadioZip $clientZip $files $paths
    New-ScRadioZip $exeZip $files ([string[]]@($exePath))
    $data = [ordered]@{
        version = $Version
        files   = @(foreach ($path in $paths) {
                [ordered]@{ path = $path; size = $files[$path].size; sha256 = $files[$path].sha256 }
            })
    }
    [System.IO.File]::WriteAllText($manifest, (ConvertTo-Json $data -Depth 3 -Compress), (New-Object System.Text.UTF8Encoding($false)))
}

Test-ScRadioDownloads

foreach ($file in $clientZip, $exeZip, $manifest) {
    Write-Host ("OK {0}: {1:N0} bytes" -f (Split-Path $file -Leaf), (Get-Item -LiteralPath $file).Length)
}
