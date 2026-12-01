#requires -Version 5.1
<#
Ejecutar LOCALMENTE en el servidor IIS como administrador, solo en ventana PROD autorizada.
Sin -Aplicar ni -Revertir solo valida el paquete y la instalacion.
-Aplicar respalda exclusivamente archivos que va a sobreescribir.
-Revertir restaura ese respaldo (solo si la version instalada coincide).
Conserva appsettings*, web.config, App_Data, datos y portal externo.
Solo ERP NSQUELL. Requiere el mismo paquete instalado y validado en TEST. No ejecuta SQL ni reinicia IIS globalmente.
#>
param([switch]$Aplicar,[switch]$Revertir,[switch]$TestValidado,[switch]$RespaldoSqlConfirmado)
$ErrorActionPreference='Stop'
if ($Aplicar -and $Revertir) {throw 'Seleccione una sola operacion.'}
. (Join-Path $PSScriptRoot 'Publicacion-ERP-Comun.ps1')
Import-Module WebAdministration
$incoming='C:\NSQ-Deploy\Incoming'
$backupRoot='C:\NSQ-Deploy\Backups\PROD'
$package=[IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\')
if (![IO.Path]::GetDirectoryName($package).Equals($incoming,[StringComparison]::OrdinalIgnoreCase)) {
    throw 'Ejecutar desde un paquete de C:\NSQ-Deploy\Incoming.'
}
if (!(Test-Path (Join-Path $package 'READY') -PathType Leaf)) {throw 'Transferencia no confirmada.'}
$m=Get-Content -LiteralPath (Join-Path $package 'manifest.json') -Raw | ConvertFrom-Json
if ($m.Id -ne (Split-Path $package -Leaf) -or $m.Id -notmatch '^\d{8}-\d{6}-[0-9a-f]{12}-[0-9a-f]{8}$' -or
    $m.Branch -ne 'Rama_Adrian' -or $m.Commit -notmatch '^[0-9a-f]{40}$' -or
    (Get-Content -LiteralPath (Join-Path $package 'READY') -Raw).Trim() -ne $m.Commit) {
    throw 'Manifest o marca de transferencia invalidos.'
}
$site=Get-Website -Name 'ERP NSQUELL'
if (!$site) {throw 'No existe el sitio ERP NSQUELL.'}
$root=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.physicalPath)).TrimEnd('\')
if ($root -ine 'C:\inetpub\ERP_NSQUELL') {throw "Ruta IIS PROD inesperada: $root. No se modifico."}
if (!(@($site.bindings.Collection | Where-Object {$_.protocol -eq 'https' -and $_.bindingInformation -match ':erp\.quell\.nsgroup\.com\.mx$'}).Count)) {
    throw 'No se encontro el binding HTTPS PROD esperado.'
}
$pool=$site.applicationPool
if (!$pool) {throw 'No se encontro pool PROD.'}
$others=@(
    Get-Website | Where-Object {$_.Name -ne 'ERP NSQUELL' -and $_.applicationPool -eq $pool}
    foreach ($w in Get-Website) {Get-WebApplication -Site $w.Name | Where-Object {$_.applicationPool -eq $pool}}
)
if ($others.Count -gt 0) {throw 'El pool PROD es compartido. No se modifico.'}
if (!(Test-Path (Join-Path $root 'appsettings.json') -PathType Leaf) -or !(Test-Path (Join-Path $root 'web.config') -PathType Leaf)) {
    throw 'Falta configuracion de IIS/ERP. No se modifico.'
}
if (Test-Path (Join-Path $root 'app_offline.htm')) {throw 'El ERP ya esta fuera de linea por otra operacion.'}
$children=@(Get-WebApplication -Site $site.Name | ForEach-Object {
    [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($_.physicalPath)).TrimEnd('\')
})
$payload=Join-Path $package 'payload'
$backup=Join-Path $backupRoot $m.Id
$backupFiles=Join-Path $backup 'files'
$planPath=Join-Path $backup 'plan.json'
$seen=@{}
$plan=@()
foreach ($f in @($m.Files)) {
    $rel=[string]$f.Path
    if ($seen.ContainsKey($rel.Replace('\','/'))) {throw 'Archivo duplicado en manifest.'}
    $seen[$rel.Replace('\','/')]=$true
    $from=Assert-ArchivoPlano $payload $rel
    $to=Assert-ArchivoPlano $root $rel
    foreach ($child in $children) {
        if ($to -ieq $child -or $to.StartsWith($child+'\',[StringComparison]::OrdinalIgnoreCase)) {
            throw 'El paquete contiene archivos dentro de una subaplicacion IIS.'
        }
    }
    if (!(Test-Path -LiteralPath $from -PathType Leaf) -or
        $f.Sha256 -notmatch '^[A-Fa-f0-9]{64}$' -or
        (Get-FileHash -LiteralPath $from -Algorithm SHA256).Hash -ne $f.Sha256) {
        throw "Paquete incompleto o alterado: $rel"
    }
    if ((Test-Path -LiteralPath $to) -and !(Test-Path -LiteralPath $to -PathType Leaf)) {throw "Conflicto de ruta: $rel"}
    $plan+= [pscustomobject]@{Path=$rel;Sha256=[string]$f.Sha256;Existed=(Test-Path -LiteralPath $to -PathType Leaf)}
}
foreach ($required in @('ERP.NSQuell.dll','ERP.NSQuell.deps.json','ERP.NSQuell.runtimeconfig.json','Lib.Net.Http.WebPush.dll','wwwroot/nsq-notificaciones-sw.js','wwwroot/manifest-nsq.json')) {
    if (!$seen.ContainsKey($required)) {throw "Falta archivo requerido: $required"}
}
[pscustomobject]@{Sitio=$site.Name;Pool=$pool;Ruta=$root;Commit=$m.Commit;Archivos=$plan.Count;Respaldo=$backup} | Format-List | Out-Host
if (!$Aplicar -and !$Revertir) {Write-Host 'Validacion correcta. No se realizaron cambios. Usar -Aplicar para instalar.';return}

if ($Aplicar) {
    if (!$TestValidado -or !$RespaldoSqlConfirmado) {
        throw 'Requiere -TestValidado y -RespaldoSqlConfirmado despues de verificar ambos requisitos.'
    }
    $testRoot='C:\inetpub\ERP_QUELL_TEST'
    $testMarker=Join-Path (Join-Path 'C:\NSQ-Deploy\Backups' $m.Id) 'INSTALLED'
    if (!(Test-Path -LiteralPath $testMarker -PathType Leaf) -or
        (Get-Content -LiteralPath $testMarker -Raw).Trim() -ne $m.Commit) {
        throw 'Este paquete aun no tiene instalacion confirmada en TEST.'
    }
    foreach ($r in $plan) {
        $validated=Assert-ArchivoPlano $testRoot $r.Path
        if (!(Test-Path -LiteralPath $validated -PathType Leaf) -or
            (Get-FileHash -LiteralPath $validated -Algorithm SHA256).Hash -ne $r.Sha256) {
            throw "TEST no contiene exactamente este paquete: $($r.Path)"
        }
    }
    if (!(Test-Path 'C:\NSQ-Deploy\Backups' -PathType Container)) {throw 'Falta directorio de respaldo protegido.'}
    New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
}
if (!(Test-Path -LiteralPath $backupRoot -PathType Container)) {throw 'Falta carpeta de respaldo PROD.'}
$lockPath='C:\NSQ-Deploy\ERP_NSQUELL.lock'
$lock=$null
$stopped=$false
$copyStarted=$false
$restoreFailed=$false
function Stop-PoolSeguro {
    $state=(Get-WebAppPoolState -Name $pool).Value
    if ($state -eq 'Started') {Stop-WebAppPool -Name $pool}
    elseif ($state -ne 'Stopped') {throw "Estado inesperado del pool: $state"}
    for ($i=0;$i -lt 30;$i++) {
        if ((Get-WebAppPoolState -Name $pool).Value -eq 'Stopped') {return}
        Start-Sleep -Seconds 1
    }
    throw 'No se pudo detener el pool PROD.'
}
function Copy-ConReintento([string]$Source,[string]$Dest) {
    New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($Dest)) -Force | Out-Null
    for ($i=0;$i -lt 5;$i++) {
        try {Copy-Item -LiteralPath $Source -Destination $Dest -Force -ErrorAction Stop;return}
        catch {if ($i -eq 4) {throw};Start-Sleep -Seconds 2}
    }
}
function Restore-Archivos($Rows) {
    foreach ($r in $Rows) {
        $dest=Assert-ArchivoPlano $root $r.Path
        if ($r.Existed) {
            $src=Assert-ArchivoPlano $backupFiles $r.Path
            if (!(Test-Path -LiteralPath $src -PathType Leaf) -or
                (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash -ne $r.PreviousHash) {throw "Respaldo invalido: $($r.Path)"}
            Copy-ConReintento $src $dest
        } elseif (Test-Path -LiteralPath $dest -PathType Leaf) {
            # Quitar solo archivos que no existian antes de ESTE paquete.
            Remove-Item -LiteralPath $dest -Force
        }
    }
}

try {
    $lock=[IO.File]::Open($lockPath,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    if ((Get-WebAppPoolState -Name $pool).Value -ne 'Started') {throw 'El pool PROD no esta iniciado. Revisar antes de publicar.'}
    if ($Aplicar) {
        if (Test-Path -LiteralPath $backup) {throw 'Ya existe respaldo para este paquete; no sobrescribir.'}
        New-Item -ItemType Directory -Path $backupFiles -Force | Out-Null
    } else {
        if (!(Test-Path -LiteralPath (Join-Path $backup 'INSTALLED'))) {throw 'No existe instalacion confirmada para revertir.'}
        $previous=Get-Content -LiteralPath $planPath -Raw | ConvertFrom-Json
        if ($previous.Commit -ne $m.Commit -or $previous.Site -ne $site.Name -or $previous.Root -ine $root) {throw 'Respaldo no corresponde al sitio/commit.'}
        $rows=@($previous.Files)
        if ($rows.Count -ne $plan.Count) {throw 'Plan de respaldo incompleto.'}
        foreach ($r in $rows) {
            $dest=Assert-ArchivoPlano $root $r.Path
            if (!$seen.ContainsKey($r.Path.Replace('\','/')) -or !(Test-Path -LiteralPath $dest -PathType Leaf) -or
                (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $r.Sha256) {
                throw 'La version instalada cambio despues de este paquete. No se revierte automaticamente.'
            }
            if ($r.Existed) {
                $src=Assert-ArchivoPlano $backupFiles $r.Path
                if (!(Test-Path -LiteralPath $src -PathType Leaf) -or
                    (Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash -ne $r.PreviousHash) {throw 'Respaldo incompleto.'}
            }
        }
    }

    Stop-PoolSeguro
    $stopped=$true
    if ($Aplicar) {
        foreach ($r in $plan) {
            $dest=Assert-ArchivoPlano $root $r.Path
            $exists=Test-Path -LiteralPath $dest -PathType Leaf
            $hash=$null
            if ($exists) {
                $saved=Assert-ArchivoPlano $backupFiles $r.Path
                Copy-ConReintento $dest $saved
                $hash=(Get-FileHash -LiteralPath $saved -Algorithm SHA256).Hash
            }
            $r.Existed=$exists
            $r | Add-Member -NotePropertyName PreviousHash -NotePropertyValue $hash
        }
        [pscustomobject]@{Commit=$m.Commit;Site=$site.Name;Root=$root;Files=$plan} |
            ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $planPath -Encoding UTF8
        $copyStarted=$true
        foreach ($r in $plan) {
            $from=Assert-ArchivoPlano $payload $r.Path
            $dest=Assert-ArchivoPlano $root $r.Path
            Copy-ConReintento $from $dest
            if ((Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash -ne $r.Sha256) {throw "Copia no validada: $($r.Path)"}
        }
        Start-WebAppPool -Name $pool
        $stopped=$false
        Set-Content -LiteralPath (Join-Path $backup 'INSTALLED') -Value $m.Commit -Encoding ASCII
        Write-Host "ERP PROD instalado. Commit $($m.Commit). Verificar login y flujos desde el navegador." -ForegroundColor Green
        Write-Host "Para revertir este paquete: & '$PSCommandPath' -Revertir"
    } else {
        Restore-Archivos $rows
        Start-WebAppPool -Name $pool
        $stopped=$false
        Remove-Item -LiteralPath (Join-Path $backup 'INSTALLED')
        Write-Host 'Respaldo restaurado en ERP_NSQUELL. Verificar el sitio.' -ForegroundColor Green
    }
} catch {
    $originalError=$_.Exception.Message
    if ($Aplicar -and $copyStarted) {
        try {
            Stop-PoolSeguro
            $stopped=$true
            Restore-Archivos $plan
            if (Test-Path (Join-Path $backup 'INSTALLED')) {Remove-Item -LiteralPath (Join-Path $backup 'INSTALLED')}
            Write-Warning 'La copia fallo. Se restauraron los archivos respaldados.'
        } catch {
            $restoreFailed=$true
            Write-Warning 'Fallo la restauracion. Mantener ERP_NSQUELL detenido y recuperar desde el respaldo.'
        }
    } elseif ($Revertir -and $stopped) {$restoreFailed=$true}
    if ($stopped -and !$restoreFailed) {Start-WebAppPool -Name $pool}
    throw $originalError
} finally {
    if ($lock) {$lock.Dispose()}
}
