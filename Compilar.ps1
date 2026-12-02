param([string] $CarpetaSalida = (Join-Path $PSScriptRoot 'build'))
$ErrorActionPreference = 'Stop'
$framework = if ([Environment]::Is64BitOperatingSystem) { 'Framework64' } else { 'Framework' }
$compiler = Join-Path $env:WINDIR "Microsoft.NET/$framework/v4.0.30319/csc.exe"
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'No se encontró el compilador de .NET Framework para Windows.'
}
$gac = Join-Path $env:WINDIR 'Microsoft.NET/assembly/GAC_MSIL'
$referencias = foreach ($assembly in 'UIAutomationClient', 'UIAutomationTypes', 'WindowsBase') {
    $dll = Get-ChildItem (Join-Path $gac $assembly) -Recurse -Filter "$assembly.dll" | Select-Object -First 1
    if (!$dll) { throw "No se encontró $assembly.dll." }
    "/reference:$($dll.FullName)"
}
$source = Join-Path $PSScriptRoot 'src'
New-Item -ItemType Directory -Force -Path $CarpetaSalida | Out-Null
$destination = (Resolve-Path -LiteralPath $CarpetaSalida).Path
$versionSource = Get-Content -Raw -LiteralPath (Join-Path $source 'Instalacion.cs')
$version = [regex]::Match($versionSource, 'Version = "([0-9.]+)"').Groups[1].Value
if (!$version) { throw 'No se encontró la versión en Instalacion.cs.' }
$app = Join-Path $destination 'CorrectorEspanol.exe'
$setup = Join-Path $destination "Instalar-Corrector-Espanol-$version.exe"
$icon = Join-Path $source 'Corrector.ico'
$common = @('/nologo', '/target:winexe', '/optimize+', '/codepage:65001', "/win32icon:$icon")
$appFiles = 'Corrector.cs', 'DiccionarioWindows.cs', 'EntradaWindows.cs', 'Instalacion.cs' |
    ForEach-Object { Join-Path $source $_ }
& $compiler @common "/out:$app" @referencias @appFiles
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar el corrector.' }
& $compiler @common "/out:$setup" "/resource:$app,CorrectorEspanol.exe" (Join-Path $source 'Setup.cs') (Join-Path $source 'Instalacion.cs')
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar el instalador.' }
$test = Start-Process -FilePath $setup -ArgumentList '--self-test' -Wait -PassThru
if ($test.ExitCode -ne 0) { throw "La prueba del instalador devolvió $($test.ExitCode)." }
Write-Output $setup
