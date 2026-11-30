#requires -Version 5.1
<#
Configura appsettings.json de la aplicacion IIS TEST en Windows.
No publica, no reinicia, no imprime claves. El respaldo contiene secretos:
mantener ACL restringida, fuera de wwwroot y de archivos compartidos.
#>
param(
    [Parameter(Mandatory=$true)][string]$RutaAppSettings,
    [Parameter(Mandatory=$true)][string]$UsuarioPiloto,
    [switch]$SoloDiagnostico
)
$ErrorActionPreference='Stop'
$path=(Resolve-Path -LiteralPath $RutaAppSettings).Path
if ((Split-Path $path -Leaf) -ne 'appsettings.json' -or $path -match '[\\/]wwwroot[\\/]') {
    throw 'Selecciona appsettings.json de la raiz de la aplicacion IIS TEST.'
}
# Windows PowerShell 5.1 no acepta comentarios JSON. ASP.NET Core si.
# Conservar las posiciones para editar solo la propiedad Push, sin
# reserializar conexiones, SMTP, contrasenas ni otros valores.
function Remove-JsonComments([string]$Text) {
    $pattern = '"(?:\\.|[^"\\])*"|//[^\r\n]*|/\*[\s\S]*?\*/'
    [regex]::Replace($Text, $pattern, [System.Text.RegularExpressions.MatchEvaluator]{
        param($m)
        if ($m.Value.StartsWith('"')) { return $m.Value }
        return [regex]::Replace($m.Value, '[^\r\n]', ' ')
    })
}

function Normalize-Jsonc([string]$WithoutComments) {
    $pattern = '"(?:\\.|[^"\\])*"|,(?=\s*[}\]])'
    [regex]::Replace($WithoutComments, $pattern, [System.Text.RegularExpressions.MatchEvaluator]{
        param($m)
        if ($m.Value.StartsWith('"')) { return $m.Value }
        # No convertir un objeto/array con solo una coma en uno vacio.
        $previous = $WithoutComments.Substring(0,$m.Index).TrimEnd()
        if ($previous.Length -eq 0 -or $previous[$previous.Length-1] -in @('{','[',',',':')) {
            return $m.Value
        }
        return ' '
    })
}

function Read-JsonConfig([string]$Clean) {
    try {
        $obj = ConvertFrom-Json -InputObject $Clean -ErrorAction Stop
        if ($Clean.TrimStart()[0] -ne '{' -or $obj -isnot [pscustomobject]) {
            throw 'La raiz debe ser un objeto.'
        }
        return $obj
    } catch {
        # ConvertFrom-Json puede incluir la configuracion completa en el
        # error. No imprimir ese error ni los valores del archivo.
        throw 'appsettings.json no es JSON/JSONC valido. No se modifico. Revisar sintaxis localmente sin compartir credenciales.'
    }
}

function Set-PushJson([string]$Original,[string]$WithoutComments,[string]$Clean,
                      [string]$PushJson,[bool]$HasPush) {
    $tokens = [regex]::Matches($Clean, '"(?:\\.|[^"\\])*"|[{}\[\]:,]|[^\s{}\[\]:,"]+')
    if ($tokens.Count -lt 2 -or $tokens[0].Value -ne '{' -or
        $tokens[$tokens.Count-1].Value -ne '}') { throw 'Raiz JSON inesperada.' }

    $depth=0
    $start=-1
    $end=-1
    for ($i=0; $i -lt $tokens.Count; $i++) {
        $value=$tokens[$i].Value
        if ($depth -eq 1 -and $value -ieq '"Push"' -and
            $i+2 -lt $tokens.Count -and $tokens[$i+1].Value -eq ':') {
            if ($start -ge 0) {throw 'Seccion Push duplicada. No se modifico.'}
            $start=$tokens[$i+2].Index
            $nest=0
            $end=$start
            for ($j=$i+2; $j -lt $tokens.Count; $j++) {
                $part=$tokens[$j].Value
                if ($nest -eq 0 -and $part -in @(',','}')) {break}
                if ($part -in @('{','[')) {$nest++}
                elseif ($part -in @('}',']')) {$nest--}
                $end=$tokens[$j].Index+$tokens[$j].Length
            }
            if ($end -le $start) {throw 'Valor Push inesperado. No se modifico.'}
        }
        if ($value -in @('{','[')) {$depth++}
        elseif ($value -in @('}',']')) {$depth--}
    }
    if ($start -ge 0) {
        return $Original.Substring(0,$start)+$PushJson+$Original.Substring($end)
    }
    if ($HasPush) {throw 'No se identifico de forma segura la propiedad Push. No se modifico.'}

    # Insertar al final del objeto sin mover los comentarios de otras claves.
    $close=$tokens[$tokens.Count-1].Index
    $last=$tokens[$tokens.Count-2]
    $after=$last.Index+$last.Length
    $prefix=$Original.Substring(0,$close)
    if ($last.Value -ne '{' -and
        $WithoutComments.Substring($after,$close-$after) -notmatch ',') {
        $prefix=$prefix.Insert($after,',')
    }
    $nl=if ($Original.Contains([string][char]13+[char]10)) {[string][char]13+[char]10} else {[string][char]10}
    return $prefix+$nl+'  "Push": '+$PushJson+$nl+$Original.Substring($close)
}

$original=[IO.File]::ReadAllText($path)
$sinComentarios=Remove-JsonComments $original
$limpio=Normalize-Jsonc $sinComentarios
$config=Read-JsonConfig $limpio
if (-not $config.ConnectionStrings.DefaultConnection) {throw 'Falta DefaultConnection en este archivo. Revisar las fuentes de configuracion IIS sin compartir credenciales.'}

# Una IP con puerto fijo o un alias SQL puede llegar a ERP_TEST aunque
# Data Source no termine en \ERP_TEST. No cambiar la cadena original.
# Validar la identidad devuelta por SQL con la misma proteccion del worker.
$cn=$null
$cmd=$null
$reader=$null
try {
    $builder=New-Object System.Data.SqlClient.SqlConnectionStringBuilder
    $builder.ConnectionString=[string]$config.ConnectionStrings.DefaultConnection
    # Microsoft.Data.SqlClient cifra por defecto; conservar esa proteccion
    # cuando Encrypt no se especifica en el archivo.
    if (-not $builder.ShouldSerialize('Encrypt')) {$builder.Encrypt=$true}
    $builder.ConnectTimeout=8
    $builder.Pooling=$false
    $cn=New-Object System.Data.SqlClient.SqlConnection
    $cn.ConnectionString=$builder.ConnectionString
    $cn.Open()
    $cmd=$cn.CreateCommand()
    $cmd.CommandTimeout=5
    $cmd.CommandText=@'
SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) AS Servidor,
       CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')) AS Instancia,
       DB_NAME() AS BaseDatos;
'@
    $reader=$cmd.ExecuteReader()
    if (-not $reader.Read()) {throw 'Sin identidad SQL.'}
    $servidorReal=[string]$reader['Servidor']
    $instanciaReal=[string]$reader['Instancia']
    $baseReal=[string]$reader['BaseDatos']
} catch {
    # No mostrar excepciones originales: pueden contener datos de conexion.
    $e=$_.Exception
    while ($e.InnerException) {$e=$e.InnerException}
    $detalle=$e.GetType().Name
    if ($e -is [System.Data.SqlClient.SqlException]) {
        $detalle+='; codigo SQL '+$e.Number
    }
    throw "No se pudo verificar SQL con DefaultConnection de appsettings.json ($detalle). No se modifico. Revisar conectividad, TLS y fuentes de configuracion IIS."
} finally {
    if ($reader) {$reader.Dispose()}
    if ($cmd) {$cmd.Dispose()}
    if ($cn) {$cn.Dispose()}
}
$testAutorizado=($servidorReal -ieq 'WIN-FJ96BA1UR50\ERP_TEST' -and
                 $instanciaReal -ieq 'ERP_TEST' -and $baseReal -ieq 'ERP_QUELL')
[pscustomobject]@{
    ServidorSQL=$servidorReal
    InstanciaSQL=$instanciaReal
    BaseDatos=$baseReal
    ERPTestAutorizado=$testAutorizado
} | Format-List | Out-Host
if (-not $testAutorizado) {
    throw 'La identidad real no corresponde a ERP_TEST autorizado. No se modifico. Revisar configuracion IIS.'
}
if ($SoloDiagnostico) {
    Write-Host 'Diagnostico de solo lectura completado. No se modifico ningun archivo.'
    return
}
# El worker volvera a comprobar el destino SQL efectivo al ejecutar IIS.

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
$pushJson=ConvertTo-Json -InputObject ([pscustomobject]@{
    Enabled=$true;UsuariosPiloto=$UsuarioPiloto;PublicKey=$pub;PrivateKey=$priv
}) -Depth 4 -Compress
$json=Set-PushJson -Original $original -WithoutComments $sinComentarios -Clean $limpio -PushJson $pushJson -HasPush ($null -ne $config.PSObject.Properties['Push'])
# Validar el resultado antes de tocar el original, sin imprimir secretos.
$validado=Read-JsonConfig (Normalize-Jsonc (Remove-JsonComments $json))
if ($validado.ConnectionStrings.DefaultConnection -cne $config.ConnectionStrings.DefaultConnection -or
    $validado.Push.Enabled -ne $true -or $validado.Push.UsuariosPiloto -cne $UsuarioPiloto -or
    $validado.Push.PublicKey -cne $pub -or $validado.Push.PrivateKey -cne $priv) {
    throw 'La validacion de configuracion fallo. No se modifico.'
}
if ([IO.File]::ReadAllText($path) -cne $original) {
    throw 'El archivo cambio durante la lectura. No se modifico; volver a ejecutar.'
}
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
