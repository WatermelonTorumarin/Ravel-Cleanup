# Envia ao SSD externo só o necessário para usar o programa. Os relatórios (logs) que já estão lá não são tocados.
param([string]$Destino = 'G:\a. RAVEL-Cleanup')
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
if (-not (Test-Path -LiteralPath (Split-Path $Destino))) { throw "O SSD não está conectado: $Destino" }
if (Get-Process Ravel-Cleanup -ErrorAction SilentlyContinue) { throw 'Feche o Ravel-Cleanup antes de atualizar.' }
$arquivos = 'Ravel-Cleanup.exe', 'Ravel-Manual.pdf'
New-Item -ItemType Directory -Force -Path $Destino, (Join-Path $Destino 'logs') | Out-Null
foreach ($p in 'app', 'licencas') {
    robocopy (Join-Path $raiz $p) (Join-Path $Destino $p) /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "Falhou ao copiar: $p" }
}
foreach ($a in $arquivos) { Copy-Item -LiteralPath (Join-Path $raiz $a) -Destination $Destino -Force }
# O Explorer mostra pastas antes de arquivos: ocultas, o programa fica em primeiro.
# Só a pasta de cima: o servidor da página não entrega arquivo marcado como oculto.
foreach ($p in 'app', 'licencas', 'logs') { (Get-Item -LiteralPath (Join-Path $Destino $p) -Force).Attributes = 'Directory, Hidden, System' }
# Ícone da pasta: a cópia fica dentro dela e o caminho não tem letra de unidade, para valer em qualquer computador.
$ico = Join-Path $Destino 'pasta.ico'; $ini = Join-Path $Destino 'desktop.ini'
foreach ($a in $ico, $ini) { if (Test-Path -LiteralPath $a) { (Get-Item -LiteralPath $a -Force).Attributes = 'Normal' } }
Copy-Item -LiteralPath (Join-Path $raiz 'icone\ravel-cleanup.ico') -Destination $ico -Force
[IO.File]::WriteAllText($ini, "[.ShellClassInfo]`r`nIconResource=pasta.ico,0`r`nIconFile=pasta.ico`r`nIconIndex=0`r`n", [Text.Encoding]::ASCII)
foreach ($a in $ico, $ini) { (Get-Item -LiteralPath $a -Force).Attributes = 'Hidden, System' }
(Get-Item -LiteralPath $Destino -Force).Attributes = 'Directory, ReadOnly'
$dif = 0
foreach ($p in @('app', 'licencas') + $arquivos) {
    Get-ChildItem -LiteralPath (Join-Path $raiz $p) -Recurse -File | ForEach-Object {
        $c = $Destino + $_.FullName.Substring($raiz.Length)
        if (-not (Test-Path -LiteralPath $c) -or (Get-FileHash -LiteralPath $c).Hash -ne (Get-FileHash -LiteralPath $_.FullName).Hash) { $dif++; "Diferente: $c" }
    }
}
if ($dif) { throw "$dif arquivo(s) não conferem." }
"Pronto: $Destino"
exit 0
