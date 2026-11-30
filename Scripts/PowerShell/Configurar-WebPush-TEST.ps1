#requires -Version 5.1
<#
Configura appsettings.json de la aplicacion IIS TEST en Windows.
No publica, no reinicia, no imprime claves. El respaldo contiene secretos:
mantener ACL restringida, fuera de wwwroot y de archivos compartidos.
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
$config=Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
if (-not $config.ConnectionStrings.DefaultConnection) {throw 'Falta la conexion SQL de TEST.'}
$builder=New-Object System.Data.Common.DbConnectionStringBuilder
$builder.ConnectionString=$config.ConnectionStrings.DefaultConnection
$server=$null
foreach ($name in @('Data Source','Server','Address','Addr','Network Address')) {
    if ($builder.ContainsKey($name)) {$server=[string]$builder[$name];break}
}
if ($server -notmatch '(?i)\\ERP_TEST(?:,\d+)?$') {
    throw 'El appsettings seleccionado no declara ERP_TEST. No se modifico.'
}
if ($UsuarioPiloto -notmatch '^[a-zA-Z0-9._-]{1,100}$') {throw 'Usuario piloto no valido.'}
$pub=[string]$config.Push.PublicKey
$priv=[string]$config.Push.PrivateKey
function ConvertTo-Base64Url([byte[]]$bytes) {
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
}
if ([string]::IsNullOrWhiteSpace($pub) -and [string]::IsNullOrWhiteSpace($priv)) {
    # API CNG de Windows: P-256, formato ECCPRIVATEBLOB:
    # cabecera de 8 bytes, X, Y y D de 32 bytes cada uno.
    $cp=New-Object System.Security.Cryptography.CngKeyCreationParameters
    $cp.ExportPolicy=[System.Security.Cryptography.CngExportPolicies]::AllowPlaintextExport
    $key=[System.Security.Cryptography.CngKey]::Create(
        [System.Security.Cryptography.CngAlgorithm]::ECDsaP256,$null,$cp)
    try {
        $blob=$key.Export([System.Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
        if($blob.Length -ne 104 -or [BitConverter]::ToUInt32($blob,4) -ne 32) {
            throw 'Formato P-256 inesperado. No se modifico el archivo.'
        }
        $point=New-Object byte[] 65
        $secret=New-Object byte[] 32
        $point[0]=4
        [Array]::Copy($blob,8,$point,1,64)
        [Array]::Copy($blob,72,$secret,0,32)
        $pub=ConvertTo-Base64Url $point
        $priv=ConvertTo-Base64Url $secret
    } finally {
        if($blob){[Array]::Clear($blob,0,$blob.Length)}
        if($secret){[Array]::Clear($secret,0,$secret.Length)}
        $key.Dispose()
    }
} elseif ($pub -notmatch '^[A-Za-z0-9_-]{87}$' -or $priv -notmatch '^[A-Za-z0-9_-]{43}$') {
    throw 'Claves VAPID incompletas o invalidas. No se rotaran automaticamente.'
}
$config | Add-Member -NotePropertyName Push -NotePropertyValue ([pscustomobject]@{
    Enabled=$true;UsuariosPiloto=$UsuarioPiloto;PublicKey=$pub;PrivateKey=$priv
}) -Force
$json=$config | ConvertTo-Json -Depth 100
# Validar la serializacion antes de tocar el original.
$null=$json | ConvertFrom-Json
$backup="$path.push-backup-$(Get-Date -Format yyyyMMdd-HHmmss)-$([Guid]::NewGuid().ToString('N')).bak"
$acl=Get-Acl -LiteralPath $path
Copy-Item -LiteralPath $path -Destination $backup
Set-Acl -LiteralPath $backup -AclObject $acl
try {
    [IO.File]::WriteAllText($path,$json,(New-Object System.Text.UTF8Encoding($false)))
} catch {
    Copy-Item -LiteralPath $backup -Destination $path -Force
    throw
}
Write-Host 'Web Push configurado. Recicla exclusivamente el pool de ERP_TEST.'
Write-Host "Respaldo protegido: $backup"
