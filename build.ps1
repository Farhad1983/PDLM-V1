$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$exe = Join-Path $PSScriptRoot 'dist\PDLM.exe'
$running = @(Get-Process -Name PDLM -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -eq $exe } catch { $false }
})
if ($running.Count -gt 0) {
    throw "PDLM.exe is running (PID: $($running.Id -join ', ')). Close PDLM and run build.ps1 again. No process was stopped."
}
if (Test-Path -LiteralPath $exe) {
    try {
        $stream = [System.IO.File]::Open($exe, [System.IO.FileMode]::Open, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None)
        $stream.Dispose()
    } catch {
        throw "Cannot replace '$exe'. Close PDLM and check file permissions or antivirus locks. Details: $($_.Exception.Message)"
    }
}

# DacFx requires physical assembly paths. Publish to a clean folder.
$dist = Join-Path $PSScriptRoot 'dist'
if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
dotnet publish src/PDLM.Desktop/PDLM.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o dist
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
$version = (Get-Item -LiteralPath $exe).VersionInfo
Write-Host "PDLM version: $($version.ProductVersion)"
Write-Host "File version: $($version.FileVersion)"
Write-Host "Executable: $exe"
