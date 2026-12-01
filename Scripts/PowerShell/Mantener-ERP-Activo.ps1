#requires -Version 5.1
param([Parameter(Mandatory=$true)][ValidateSet('TEST','PROD')][string]$Ambiente,
      [switch]$Aplicar)
$ErrorActionPreference='Stop'
Import-Module WebAdministration
$siteName=if ($Ambiente -eq 'TEST') {'ERP_QUELL_TEST'} else {'ERP NSQUELL'}
$expectedRoot=if ($Ambiente -eq 'TEST') {'C:\inetpub\ERP_QUELL_TEST'} else {'C:\inetpub\ERP_NSQUELL'}
$expectedHost=if ($Ambiente -eq 'TEST') {'erpnsqt.nsgroup.com.mx'} else {'erp.quell.nsgroup.com.mx'}
$site=Get-Website -Name $siteName
if (!$site) {throw 'No existe sitio autorizado.'}
$root=[IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.physicalPath)).TrimEnd('\')
if ($root -ine $expectedRoot -or !(Test-Path (Join-Path $root 'Lib.Net.Http.WebPush.dll') -PathType Leaf)) {
    throw 'Ruta IIS incorrecta o Web Push no publicado.'
}
if (!(@($site.bindings.Collection | Where-Object {$_.protocol -eq 'https' -and $_.bindingInformation.EndsWith(':'+$expectedHost,[StringComparison]::OrdinalIgnoreCase)}).Count)) {
    throw 'Binding HTTPS no autorizado.'
}
$pool=$site.applicationPool
$others=@(
    Get-Website | Where-Object {$_.Name -ne $siteName -and $_.applicationPool -eq $pool}
    foreach ($w in Get-Website) {Get-WebApplication -Site $w.Name | Where-Object {$_.applicationPool -eq $pool}}
)
if (!$pool -or $others.Count -gt 0) {throw 'Pool no exclusivo. No se modifico.'}
if (!(Get-WindowsFeature Web-AppInit).Installed) {throw 'Falta Application Initialization. Instalar por separado.'}
$filter="system.applicationHost/sites/site[@name='$siteName']/application[@path='/']"
$p=Get-ItemProperty "IIS:\AppPools\$pool"
$before=[pscustomobject]@{Site=$siteName;Pool=$pool;StartMode=[string]$p.startMode;IdleTimeout=[string]$p.processModel.idleTimeout;
 Preload=[bool](Get-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name preloadEnabled).Value}
$before | Format-List | Out-Host
if (!$Aplicar) {return}
$backup='C:\NSQ-Deploy\Backups'
if (!(Test-Path -LiteralPath $backup -PathType Container)) {throw 'Falta directorio protegido de respaldos.'}
$before | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $backup ('IIS-'+$Ambiente+'-'+(Get-Date -Format yyyyMMdd-HHmmss)+'.json')) -Encoding UTF8
try {
    Set-ItemProperty "IIS:\AppPools\$pool" -Name startMode -Value AlwaysRunning
    Set-ItemProperty "IIS:\AppPools\$pool" -Name processModel.idleTimeout -Value '00:00:00'
    Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name preloadEnabled -Value $true
    if ((Get-WebAppPoolState -Name $pool).Value -eq 'Started') {Restart-WebAppPool -Name $pool}
    else {Start-WebAppPool -Name $pool}
} catch {
    Set-ItemProperty "IIS:\AppPools\$pool" -Name startMode -Value $before.StartMode
    Set-ItemProperty "IIS:\AppPools\$pool" -Name processModel.idleTimeout -Value $before.IdleTimeout
    Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Filter $filter -Name preloadEnabled -Value $before.Preload
    throw
}
Get-ItemProperty "IIS:\AppPools\$pool" | Select-Object Name,State,startMode,@{N='IdleTimeout';E={$_.processModel.idleTimeout}}
Write-Host "Pool $Ambiente configurado. Comprobar HTTPS y worker."
