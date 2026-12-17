param(
    [Parameter(Mandatory = $true)]
    [string]$PublishDir
)

# La barra final de PublishDir puede dejar una comilla dentro de la ruta.
$PublishDir = $PublishDir.Trim().Trim('"').TrimEnd('\', '/')

$version = [DateTime]::UtcNow.ToString("yyyyMMddHHmmss")
$wwwroot = Join-Path $PublishDir "wwwroot"
if (-not (Test-Path $wwwroot)) {
    $wwwroot = $PublishDir
}

$index = Join-Path $wwwroot "index.html"
$versionFile = Join-Path $wwwroot "version.json"

if (Test-Path $index) {
    $html = [System.IO.File]::ReadAllText($index)
    $html = $html.Replace("__GSVER__", $version)
    [System.IO.File]::WriteAllText($index, $html)
}

$json = "{`r`n  `"version`": `"$version`"`r`n}`r`n"
[System.IO.File]::WriteAllText($versionFile, $json)
