#requires -Version 5.1
<#
Configura appsettings.json de la aplicacion IIS PROD en Windows.
Por defecto habilita solamente UsuarioPiloto. -TodosUsuariosActivos amplia
la elegibilidad a colaboradores activos que concedan permiso. Nunca usa claves TEST.
No publica, no reinicia, no imprime claves. El respaldo contiene secretos:
mantener ACL restringida, fuera de wwwroot y de archivos compartidos.
#>
param(
    [Parameter(Mandatory=$true)][string]$RutaAppSettings,
    [Parameter(Mandatory=$true)][string]$UsuarioPiloto,
    [switch]$TodosUsuariosActivos,
    [switch]$SoloDiagnostico
)
$ErrorActionPreference='Stop'
$path=(Resolve-Path -LiteralPath $RutaAppSettings).Path
if ((Split-Path $path -Leaf) -ne 'appsettings.json' -or $path -match '[\\/]wwwroot[\\/]') {
    throw 'Selecciona appsettings.json de la raiz de la aplicacion IIS PROD.'
}
if ($path -ine 'C:\inetpub\ERP_NSQUELL\appsettings.json') {
    throw 'El configurador PROD solo acepta C:\inetpub\ERP_NSQUELL\appsettings.json.'
}
Import-Module WebAdministration
$site=Get-Website -Name 'ERP NSQUELL'
if (!$site -or [IO.Path]::GetFullPath([Environment]::ExpandEnvironmentVariables($site.physicalPath)).TrimEnd('\') -ine 'C:\inetpub\ERP_NSQUELL') {
    throw 'Sitio IIS ERP NSQUELL o ruta fisica incorrectos. No se modifico.'
}
if (!(@($site.bindings.Collection | Where-Object {$_.protocol -eq 'https' -and $_.bindingInformation -match ':erp\.quell\.nsgroup\.com\.mx$'}).Count)) {
    throw 'No se encontro el binding HTTPS PROD autorizado.'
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

# Reutilizar el diagnostico compilado del ERP (Microsoft.Data.SqlClient).
# No interpretar la cadena con System.Data.SqlClient de .NET Framework,
# que no admite todas las opciones del proveedor moderno.
# Program.cs, NSQ_AA_DIAGNOSTICO=1: consulta identidad SQL y retorna
# ANTES de registrar/iniciar el servidor web, workers o SMTP.
$root=[IO.Path]::GetDirectoryName($path)
$dll=Join-Path $root 'ERP.NSQuell.dll'
$runtime=Join-Path $root 'ERP.NSQuell.runtimeconfig.json'
if (-not (Test-Path -LiteralPath $dll -PathType Leaf) -or
    -not (Test-Path -LiteralPath $runtime -PathType Leaf)) {
    throw 'No se encontro ERP.NSQuell.dll y su runtimeconfig junto a appsettings.json. Verifica la ruta publicada de IIS PROD. No se modifico.'
}
# Comprobar que el binario publicado incorpora el modo de diagnostico
# antes de invocarlo. Las cadenas CLI pueden comenzar en offset par o impar.
# Si no existe, no arriesgar iniciar una version antigua del ERP.
$bytes=[IO.File]::ReadAllBytes($dll)
$unicode=[System.Text.Encoding]::Unicode
$even=$unicode.GetString($bytes)
$odd=$unicode.GetString($bytes,1,$bytes.Length-1)
foreach ($marker in @('NSQ_AA_DIAGNOSTICO','Instancia real: ','Base real: ')) {
    if (-not $even.Contains($marker) -and -not $odd.Contains($marker)) {
        throw 'El ERP publicado no contiene el diagnostico SQL requerido. Publica primero el paquete validado en ERP NSQUELL. No se modifico.'
    }
}
Remove-Variable bytes,even,odd
$dotnet=Get-Command dotnet.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if ($dotnet) {
    $exe=$dotnet.Source
} else {
    $exe=Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
}
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw 'No se encontro el host dotnet.exe de la aplicacion publicada. No se modifico.'
}
$psi=New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName=$exe
$psi.Arguments='"'+$dll+'"'
$psi.WorkingDirectory=$root
$psi.UseShellExecute=$false
$psi.CreateNoWindow=$true
$psi.RedirectStandardOutput=$true
$psi.RedirectStandardError=$true
# Solo modificar el ambiente del proceso hijo; no el servidor ni el pool.
# La cadena original viaja en memoria, nunca en argumentos, consola o Git.
# Quitar posibles alias heredados que tambien representan DefaultConnection.
foreach ($name in @($psi.EnvironmentVariables.Keys)) {
    $canonical=$name.Replace('__',':')
    if ($canonical -ieq 'ConnectionStrings:DefaultConnection' -or
        $name -match '^(SQLCONNSTR|SQLAZURECONNSTR|MYSQLCONNSTR|CUSTOMCONNSTR)_DefaultConnection$') {
        $psi.EnvironmentVariables.Remove($name)
    }
}
$psi.EnvironmentVariables['ConnectionStrings__DefaultConnection']=[string]$config.ConnectionStrings.DefaultConnection
$psi.EnvironmentVariables['NSQ_AA_DIAGNOSTICO']='1'
$psi.EnvironmentVariables['NSQ_AUTOAUDITORIA_PUBLICA']='0'
$psi.EnvironmentVariables['ASPNETCORE_ENVIRONMENT']='Production'
$psi.EnvironmentVariables['DOTNET_ENVIRONMENT']='Production'
$psi.EnvironmentVariables['ASPNETCORE_PREVENTHOSTINGSTARTUP']='true'
$psi.EnvironmentVariables.Remove('DOTNET_STARTUP_HOOKS')
$psi.EnvironmentVariables.Remove('ASPNETCORE_HOSTINGSTARTUPASSEMBLIES')

$proc=New-Object System.Diagnostics.Process
$proc.StartInfo=$psi
try {
    if (-not $proc.Start()) {throw 'No se inicio el diagnostico.'}
    # Leer las dos salidas de forma asincrona para evitar bloqueo de tuberias.
    $stdout=$proc.StandardOutput.ReadToEndAsync()
    $stderr=$proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit(30000)) {
        try {$proc.Kill()} catch {}
        throw 'Tiempo de espera del diagnostico agotado.'
    }
    $out=$stdout.GetAwaiter().GetResult()
    $err=$stderr.GetAwaiter().GetResult()
    $exit=$proc.ExitCode
} catch {
    # No imprimir salida original: podria contener detalles sensibles.
    throw 'No se pudo ejecutar el diagnostico SQL compilado del ERP. No se modifico. Verificar runtime .NET, ruta publicada y conectividad SQL.'
} finally {
    $proc.Dispose()
    $psi.EnvironmentVariables.Remove('ConnectionStrings__DefaultConnection')
}
if ($exit -ne 0) {
    $tipo=[regex]::Match($err, '(?m)(?:Microsoft\.Data\.SqlClient\.)?(SqlException|ArgumentException|FileNotFoundException|InvalidOperationException|JsonException|PlatformNotSupportedException)\b').Value
    $codigo=[regex]::Match($err, '(?i)Error Number:\s*(-?\d+)')
    $detalle="codigo de salida $exit"
    if ($tipo) {$detalle+="; $tipo"}
    if ($codigo.Success) {$detalle+="; codigo SQL "+$codigo.Groups[1].Value}
    throw "El diagnostico SQL del ERP fallo ($detalle). No se modifico. Revisar DefaultConnection y configuracion efectiva de IIS."
}
# El diagnostico existente devuelve el nombre real completo y DB_NAME.
# Exigir coincidencia exacta con los dos valores; el worker adicionalmente
# verifica InstanceName y existencia de tablas antes de registrar/enviar.
$servers=[regex]::Matches($out,'(?m)^Instancia real:[ \t]*([^\r\n]+)\r?$')
$dbs=[regex]::Matches($out,'(?m)^Base real:[ \t]*([^\r\n]+)\r?$')
if ($servers.Count -ne 1 -or $dbs.Count -ne 1) {
    throw 'El diagnostico no devolvio una identidad SQL inequivoca. No se modifico.'
}
$servidorReal=$servers[0].Groups[1].Value.Trim()
$baseReal=$dbs[0].Groups[1].Value.Trim()
$prodAutorizado=($servidorReal -ieq 'WIN-FJ96BA1UR50\ERP_PROD' -and $baseReal -ieq 'ERP_QUELL')
$mostrarServidor=if ($servidorReal -match '^[a-zA-Z0-9_.\\-]{1,128}$') {$servidorReal} else {'[no mostrado]'}
$mostrarBase=if ($baseReal -match '^[a-zA-Z0-9_.-]{1,128}$') {$baseReal} else {'[no mostrada]'}
[pscustomobject]@{
    Proveedor='Microsoft.Data.SqlClient (ERP publicado)'
    ServidorSQL=$mostrarServidor
    BaseDatos=$mostrarBase
    ERPProdAutorizado=$prodAutorizado
} | Format-List | Out-Host
if (-not $prodAutorizado) {
    throw 'La identidad real no corresponde a ERP_PROD autorizado. No se modifico. Revisar configuracion IIS.'
}
if ($SoloDiagnostico) {
    Write-Host 'Diagnostico de solo lectura completado. No se modifico ningun archivo.'
    return
}
# El worker volvera a comprobar la conexion SQL efectiva de IIS.

if ($UsuarioPiloto -notmatch '^[a-zA-Z0-9._-]{1,100}$') {throw 'Usuario piloto no valido.'}
$pub=[string]$config.Push.PublicKey
$priv=[string]$config.Push.PrivateKey
if (($pub -or $priv) -and [string]$config.Push.Ambiente -ine 'PROD') {
    throw 'Hay claves previas sin ambiente PROD confirmado. No se reutilizan ni se rotan automaticamente.'
}
# Comprobar que nunca se reutiliza el par de TEST, ni siquiera por error.
$testPath='C:\inetpub\ERP_QUELL_TEST\appsettings.json'
if (!(Test-Path -LiteralPath $testPath -PathType Leaf)) {
    throw 'No se puede verificar el aislamiento de claves TEST. No se modifico.'
}
$testConfig=Read-JsonConfig (Normalize-Jsonc (Remove-JsonComments ([IO.File]::ReadAllText($testPath))))
if ($pub -and $pub -ceq [string]$testConfig.Push.PublicKey) {
    throw 'Las claves coinciden con TEST. No se habilita PROD.'
}
function ConvertTo-Base64Url([byte[]]$bytes) {
    [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
}
if ([string]::IsNullOrWhiteSpace($pub) -and [string]::IsNullOrWhiteSpace($priv)) {
    # API CNG de Windows: P-256, formato ECCPRIVATEBLOB:
    # cabecera de 8 bytes, X, Y y D de 32 bytes cada uno.
    $cp=New-Object System.Security.Cryptography.CngKeyCreationParameters
    $cp.ExportPolicy=[System.Security.Cryptography.CngExportPolicies]::AllowPlaintextExport
    $key=[System.Security.Cryptography.CngKey]::Create(
        [System.Security.Cryptography.CngAlgorithm]::ECDsaP256,[System.Management.Automation.Language.NullString]::Value,$cp)
    try {
        if (-not $key.IsEphemeral) {throw 'CNG no creo una clave efimera. No se modifico el archivo.'}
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
    Enabled=$true;Ambiente='PROD';UsuariosPiloto=$UsuarioPiloto;TodosUsuariosActivos=[bool]$TodosUsuariosActivos;PublicKey=$pub;PrivateKey=$priv
}) -Depth 4 -Compress
$json=Set-PushJson -Original $original -WithoutComments $sinComentarios -Clean $limpio -PushJson $pushJson -HasPush ($null -ne $config.PSObject.Properties['Push'])
# Validar el resultado antes de tocar el original, sin imprimir secretos.
$validado=Read-JsonConfig (Normalize-Jsonc (Remove-JsonComments $json))
if ($validado.ConnectionStrings.DefaultConnection -cne $config.ConnectionStrings.DefaultConnection -or
    $validado.Push.Enabled -ne $true -or $validado.Push.Ambiente -cne 'PROD' -or
    $validado.Push.TodosUsuariosActivos -ne [bool]$TodosUsuariosActivos -or
    $validado.Push.UsuariosPiloto -cne $UsuarioPiloto -or
    $validado.Push.PublicKey -cne $pub -or $validado.Push.PrivateKey -cne $priv) {
    throw 'La validacion de configuracion fallo. No se modifico.'
}
if ([IO.File]::ReadAllText($path) -cne $original) {
    throw 'El archivo cambio durante la lectura. No se modifico; volver a ejecutar.'
}
$configBackupRoot='C:\NSQ-Deploy\Backups\PROD-Configuracion'
if (!(Test-Path 'C:\NSQ-Deploy\Backups' -PathType Container)) {throw 'Falta directorio protegido de respaldos.'}
New-Item -ItemType Directory -Path $configBackupRoot -Force | Out-Null
$backup=Join-Path $configBackupRoot ("appsettings.json.push-backup-$(Get-Date -Format yyyyMMdd-HHmmss)-$([Guid]::NewGuid().ToString('N')).bak")
$acl=Get-Acl -LiteralPath $path
Copy-Item -LiteralPath $path -Destination $backup
# El respaldo conserva la ACL restringida heredada de NSQ-Deploy.
# No otorgar al pool ni a usuarios normales acceso a esta copia.
try {
    [IO.File]::WriteAllText($path,$json,(New-Object System.Text.UTF8Encoding($false)))
} catch {
    Copy-Item -LiteralPath $backup -Destination $path -Force
    throw
}
Write-Host 'Web Push PROD configurado. Recicla exclusivamente el pool de ERP NSQUELL.'
Write-Host "Respaldo protegido: $backup"
