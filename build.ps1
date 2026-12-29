$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
dotnet publish src/PDLM.Desktop/PDLM.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Write-Host "Executable: $PSScriptRoot\dist\PDLM.exe"
