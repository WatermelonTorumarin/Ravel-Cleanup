# Recompila o app nesta mesma pasta (app\x64, app\x86 e Ravel-Cleanup.exe). Feche o app antes.
# -Saida gera em outro lugar.
param([string]$Dotnet = "$env:USERPROFILE\.dotnet-sdk\dotnet.exe", [string]$Saida = $PSScriptRoot)
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
foreach ($a in 'x64', 'x86') {
    $d = Join-Path $saida "app\$a"
    if (Test-Path $d) { Remove-Item $d -Recurse -Force }
    & $Dotnet publish "$raiz\src\RavelCleanup\Ravel-Cleanup.csproj" -c Release -r "win-$a" --self-contained true -p:PublishReadyToRun=true -p:DebugType=none -v q --nologo -o $d
    if ($LASTEXITCODE -ne 0) { throw "Falhou: $a" }
}
# O csc.exe do .NET Framework vem com o Windows.
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /target:winexe /platform:anycpu /r:System.Windows.Forms.dll "/win32icon:$raiz\icone\ravel-cleanup.ico" "/out:$saida\Ravel-Cleanup.exe" "$raiz\lancador\Lancador.cs"
if ($LASTEXITCODE -ne 0) { throw 'Falhou: executável da raiz' }
if ((Resolve-Path $saida).Path -ne $raiz) { Copy-Item "$raiz\licencas" $saida -Recurse -Force }
"Pronto: $saida"
