#requires -Version 7.0
<#
Configura únicamente un appsettings.json de la aplicación IIS TEST.
Usar PowerShell 7 en el servidor. No publica, no reinicia, no muestra claves.
La copia de respaldo contiene secretos y se guarda junto al archivo original,
fuera de wwwroot, con los mismos controles de acceso del directorio IIS.
#>
param(
    [Parameter(Mandatory=$true)][string]$RutaAppSettings,
    [Parameter(Mandatory=$true)][string]$UsuarioPiloto
)
$ErrorActionPreference='Stop'
$path=(Resolve-Path -LiteralPath $RutaAppSettings).Path
if ((Split-Path $path -Leaf) -ne 'appsettings.json' -or $path -match '[\\/]wwwroot[\\/]') {
    throw 'Selecciona appsettings.json de la raiz de la aplicacion IIS TEST.'
}
$config=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
if (-not $config.ConnectionStrings.DefaultConnection) {throw 'Falta la conexion SQL de TEST.'}
$builder=[System.Data.Common.DbConnectionStringBuilder]::new()
$builder.ConnectionString=$config.ConnectionStrings.DefaultConnection
$server=$null
foreach ($name in @('Data Source','Server','Address','Addr','Network Address')) {
    if ($builder.ContainsKey($name)) {$server=[string]$builder[$name];break}
}
if ($server -notmatch '(?i)\\ERP_TEST(?:,\d+)?$') {
    throw 'El appsettings seleccionado no declara la instancia ERP_TEST. No se modifico.'
}
if ($UsuarioPiloto -notmatch '^[a-zA-Z0-9._-]{1,100}$') {throw 'Usuario piloto no valido.'}
if (-not $config.Contains('Push')) {$config.Push=@{}}
$pub=[string]$config.Push.PublicKey
$priv=[string]$config.Push.PrivateKey
function ConvertTo-Base64Url([byte[]]$bytes) {
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
}
if ([string]::IsNullOrWhiteSpace($pub) -and [string]::IsNullOrWhiteSpace($priv)) {
    $ec=[System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve]::NamedCurves.nistP256)
    try {
        $p=$ec.ExportParameters($true)
        $pub=ConvertTo-Base64Url ([byte[]](@(4)+$p.Q.X+$p.Q.Y))
        $priv=ConvertTo-Base64Url $p.D
    } finally {$ec.Dispose()}
} elseif ($pub -notmatch '^[A-Za-z0-9_-]{87}$' -or $priv -notmatch '^[A-Za-z0-9_-]{43}$') {
    throw 'Claves VAPID incompletas o invalidas. No se rotaran automaticamente.'
}
$config.Push=@{Enabled=$true;UsuariosPiloto=$UsuarioPiloto;PublicKey=$pub;PrivateKey=$priv}
$backup="$path.push-backup-$(Get-Date -Format yyyyMMdd-HHmmss).bak"
Copy-Item -LiteralPath $path -Destination $backup
# Escritura de archivo existente (conserva ACL). La copia permite revertir.
$config | ConvertTo-Json -Depth 100 | Set-Content -LiteralPath $path -Encoding utf8
Write-Host 'Web Push configurado. Verifica que el pool IIS TEST use esta configuracion y recicla solo ese pool.'
Write-Host "Respaldo protegido: $backup"
