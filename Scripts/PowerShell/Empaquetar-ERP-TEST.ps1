#requires -Version 5.1
<#
Empaqueta una revision confirmada de Rama_Adrian desde la PC de desarrollo.
No incluye appsettings locales ni publica sobre la carpeta activa de IIS.
-ConEnviar copia el paquete a un directorio intermedio en el servidor TEST.
#>
param([switch]$ConEnviar,[ValidatePattern('^[0-9a-fA-F]{40}
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Publicacion-ERP-Comun.ps1')

$repo=(git -C $PSScriptRoot rev-parse --show-toplevel)
if ($LASTEXITCODE -ne 0) {throw 'No se encontro el repositorio.'}
$branch=(git -C $repo rev-parse --abbrev-ref HEAD)
if ($LASTEXITCODE -ne 0 -or $branch -ne 'Rama_Adrian') {throw 'Cambiar a Rama_Adrian antes de empaquetar.'}
$commit=(git -C $repo rev-parse HEAD)
if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[0-9a-f]{40}$') {throw 'Revision Git invalida.'}
if ($CommitEsperado -and $commit -ine $CommitEsperado) {
    throw "El commit HEAD ($commit) no coincide con la revision esperada ($CommitEsperado)."
}
$changes=@(git -C $repo status --porcelain)
if ($LASTEXITCODE -ne 0) {throw 'No se pudo revisar Git.'}
if ($changes.Count -gt 0) {Write-Warning 'Hay cambios locales sin commit. El paquete solo contiene HEAD de Git.'}
$id=(Get-Date -Format yyyyMMdd-HHmmss)+'-'+$commit.Substring(0,12)+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
$base=Join-Path $env:LOCALAPPDATA 'NSQ-Deploy'
$job=Join-Path $base $id
$src=Join-Path $job 'source'
$out=Join-Path $job 'build'
$package=Join-Path $job 'package'
$payload=Join-Path $package 'payload'
New-Item -ItemType Directory -Path $payload -Force | Out-Null
$created=$false
try {
    Write-Host "Empaquetando commit: $commit"
    git -C $repo worktree add --detach $src $commit
    if ($LASTEXITCODE -ne 0) {throw 'No se pudo crear el worktree temporal.'}
    $created=$true
    # El repositorio tiene algunos ejemplos historicos en App_Data;
    # no deben formar parte del paquete de codigo.
    $data=Join-Path $src 'App_Data'
    if (Test-Path -LiteralPath $data) {Remove-Item -LiteralPath $data -Recurse -Force}
    dotnet publish (Join-Path $src 'ERP.NSQuell.csproj') -c Release -o $out --self-contained false
    if ($LASTEXITCODE -ne 0) {throw 'Fallo dotnet publish. No se ha copiado nada al servidor.'}
    $files=@()
    $excluded=0
    foreach ($file in Get-ChildItem -LiteralPath $out -Recurse -File -Force) {
        $rel=$file.FullName.Substring($out.Length+1).Replace('\','/')
        if (!(Test-ArchivoPublicable $rel)) {$excluded++;continue}
        $dest=Assert-ArchivoPlano $payload $rel
        New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($dest)) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
        $files+= [pscustomobject]@{Path=$rel;Sha256=(Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash;Length=$file.Length}
    }
    foreach ($required in @('ERP.NSQuell.dll','ERP.NSQuell.deps.json','ERP.NSQuell.runtimeconfig.json','Lib.Net.Http.WebPush.dll','wwwroot/nsq-notificaciones-sw.js','wwwroot/manifest-nsq.json')) {
        if (!(Test-Path -LiteralPath (Join-Path $payload $required) -PathType Leaf)) {throw "Publicacion incompleta: $required"}
    }
    $manifest=[pscustomobject]@{Id=$id;Commit=$commit;Branch=$branch;Files=$files}
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $package 'manifest.json') -Encoding UTF8
    foreach ($script in @('Instalar-ERP-TEST.ps1','Instalar-ERP-PROD.ps1','Publicacion-ERP-Comun.ps1','Configurar-WebPush-TEST.ps1','Configurar-WebPush-PROD.ps1','Mantener-ERP-Activo.ps1')) {
        Copy-Item -LiteralPath (Join-Path $src ('Scripts/PowerShell/'+$script)) -Destination $package
    }
    $sqlDir=Join-Path $package 'SQL'
    New-Item -ItemType Directory -Path $sqlDir -Force | Out-Null
    foreach ($script in @('13_Prevalidar_ERP_PROD.sql','14_Instalar_WebPush_PROD.sql','15_Diagnostico_WebPush_PROD.sql','96_Rollback_WebPush_PROD.sql')) {
        Copy-Item -LiteralPath (Join-Path $src ('Scripts/SQL/Mantenimiento/'+$script)) -Destination $sqlDir
    }
    Write-Host "Paquete local: $package"
    Write-Host "Archivos incluidos: $($files.Count). Excluidos: $excluded."
    if ($ConEnviar) {
        $remoteRoot='\\10.10.10.10\c$\NSQ-Deploy\Incoming'
        if (!(Test-Path -LiteralPath $remoteRoot -PathType Container)) {
            throw "No se encontro la carpeta intermedia protegida. Crearla primero en el servidor: C:\NSQ-Deploy\Incoming. Paquete local conservado: $package"
        }
        $target=Join-Path $remoteRoot $id
        if (Test-Path -LiteralPath $target) {throw 'El destino del paquete ya existe.'}
        New-Item -ItemType Directory -Path $target | Out-Null
        robocopy $package $target /E /COPY:DAT /DCOPY:DAT /R:2 /W:2 /XJ /NP
        if ($LASTEXITCODE -ge 8) {throw 'Fallo la transferencia. No instalar un paquete incompleto.'}
        # La marca se escribe exclusivamente al completar la copia.
        Set-Content -LiteralPath (Join-Path $target 'READY') -Value $commit -Encoding ASCII
        Write-Host "Paquete transferido: C:\NSQ-Deploy\Incoming\$id" -ForegroundColor Green
        Write-Host "En servidor ejecutar: & 'C:\NSQ-Deploy\Incoming\$id\Instalar-ERP-TEST.ps1' -Aplicar"
    }
} finally {
    if ($created) {
        git -C $repo worktree remove --force $src
        if ($LASTEXITCODE -ne 0) {Write-Warning "No se elimino el worktree temporal: $src"}
    }
}
)][string]$CommitEsperado)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'Publicacion-ERP-Comun.ps1')

$repo=(git -C $PSScriptRoot rev-parse --show-toplevel)
if ($LASTEXITCODE -ne 0) {throw 'No se encontro el repositorio.'}
$branch=(git -C $repo rev-parse --abbrev-ref HEAD)
if ($LASTEXITCODE -ne 0 -or $branch -ne 'Rama_Adrian') {throw 'Cambiar a Rama_Adrian antes de empaquetar.'}
$commit=(git -C $repo rev-parse HEAD)
if ($LASTEXITCODE -ne 0 -or $commit -notmatch '^[0-9a-f]{40}$') {throw 'Revision Git invalida.'}
$changes=@(git -C $repo status --porcelain)
if ($LASTEXITCODE -ne 0) {throw 'No se pudo revisar Git.'}
if ($changes.Count -gt 0) {Write-Warning 'Hay cambios locales sin commit. El paquete solo contiene HEAD de Git.'}
$id=(Get-Date -Format yyyyMMdd-HHmmss)+'-'+$commit.Substring(0,12)+'-'+[Guid]::NewGuid().ToString('N').Substring(0,8)
$base=Join-Path $env:LOCALAPPDATA 'NSQ-Deploy'
$job=Join-Path $base $id
$src=Join-Path $job 'source'
$out=Join-Path $job 'build'
$package=Join-Path $job 'package'
$payload=Join-Path $package 'payload'
New-Item -ItemType Directory -Path $payload -Force | Out-Null
$created=$false
try {
    Write-Host "Empaquetando commit: $commit"
    git -C $repo worktree add --detach $src $commit
    if ($LASTEXITCODE -ne 0) {throw 'No se pudo crear el worktree temporal.'}
    $created=$true
    # El repositorio tiene algunos ejemplos historicos en App_Data;
    # no deben formar parte del paquete de codigo.
    $data=Join-Path $src 'App_Data'
    if (Test-Path -LiteralPath $data) {Remove-Item -LiteralPath $data -Recurse -Force}
    dotnet publish (Join-Path $src 'ERP.NSQuell.csproj') -c Release -o $out --self-contained false
    if ($LASTEXITCODE -ne 0) {throw 'Fallo dotnet publish. No se ha copiado nada al servidor.'}
    $files=@()
    $excluded=0
    foreach ($file in Get-ChildItem -LiteralPath $out -Recurse -File -Force) {
        $rel=$file.FullName.Substring($out.Length+1).Replace('\','/')
        if (!(Test-ArchivoPublicable $rel)) {$excluded++;continue}
        $dest=Assert-ArchivoPlano $payload $rel
        New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($dest)) -Force | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $dest -Force
        $files+= [pscustomobject]@{Path=$rel;Sha256=(Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash;Length=$file.Length}
    }
    foreach ($required in @('ERP.NSQuell.dll','ERP.NSQuell.deps.json','ERP.NSQuell.runtimeconfig.json','Lib.Net.Http.WebPush.dll','wwwroot/nsq-notificaciones-sw.js','wwwroot/manifest-nsq.json')) {
        if (!(Test-Path -LiteralPath (Join-Path $payload $required) -PathType Leaf)) {throw "Publicacion incompleta: $required"}
    }
    $manifest=[pscustomobject]@{Id=$id;Commit=$commit;Branch=$branch;Files=$files}
    $manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $package 'manifest.json') -Encoding UTF8
    foreach ($script in @('Instalar-ERP-TEST.ps1','Instalar-ERP-PROD.ps1','Publicacion-ERP-Comun.ps1','Configurar-WebPush-TEST.ps1','Configurar-WebPush-PROD.ps1','Mantener-ERP-Activo.ps1')) {
        Copy-Item -LiteralPath (Join-Path $src ('Scripts/PowerShell/'+$script)) -Destination $package
    }
    $sqlDir=Join-Path $package 'SQL'
    New-Item -ItemType Directory -Path $sqlDir -Force | Out-Null
    foreach ($script in @('13_Prevalidar_ERP_PROD.sql','14_Instalar_WebPush_PROD.sql','15_Diagnostico_WebPush_PROD.sql','96_Rollback_WebPush_PROD.sql')) {
        Copy-Item -LiteralPath (Join-Path $src ('Scripts/SQL/Mantenimiento/'+$script)) -Destination $sqlDir
    }
    Write-Host "Paquete local: $package"
    Write-Host "Archivos incluidos: $($files.Count). Excluidos: $excluded."
    if ($ConEnviar) {
        $remoteRoot='\\10.10.10.10\c$\NSQ-Deploy\Incoming'
        if (!(Test-Path -LiteralPath $remoteRoot -PathType Container)) {
            throw "No se encontro la carpeta intermedia protegida. Crearla primero en el servidor: C:\NSQ-Deploy\Incoming. Paquete local conservado: $package"
        }
        $target=Join-Path $remoteRoot $id
        if (Test-Path -LiteralPath $target) {throw 'El destino del paquete ya existe.'}
        New-Item -ItemType Directory -Path $target | Out-Null
        robocopy $package $target /E /COPY:DAT /DCOPY:DAT /R:2 /W:2 /XJ /NP
        if ($LASTEXITCODE -ge 8) {throw 'Fallo la transferencia. No instalar un paquete incompleto.'}
        # La marca se escribe exclusivamente al completar la copia.
        Set-Content -LiteralPath (Join-Path $target 'READY') -Value $commit -Encoding ASCII
        Write-Host "Paquete transferido: C:\NSQ-Deploy\Incoming\$id" -ForegroundColor Green
        Write-Host "En servidor ejecutar: & 'C:\NSQ-Deploy\Incoming\$id\Instalar-ERP-TEST.ps1' -Aplicar"
    }
} finally {
    if ($created) {
        git -C $repo worktree remove --force $src
        if ($LASTEXITCODE -ne 0) {Write-Warning "No se elimino el worktree temporal: $src"}
    }
}
