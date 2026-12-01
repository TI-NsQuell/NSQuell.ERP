# Politica compartida: solo codigo/recursos de publicacion, nunca datos de usuarios,
# configuracion de servidor, respaldos, subaplicaciones IIS o credenciales.
function Test-ArchivoPublicable([string]$Rel) {
    if ([string]::IsNullOrWhiteSpace($Rel) -or $Rel -match '(^[/\\]|:|(^|[/\\])\.\.?(?:[/\\]|$))') {return $false}
    $p=$Rel.Replace('\','/')
    if ($p -match '(^|/)(appsettings[^/]*\.json|web\.config|app_offline\.htm|\.env[^/]*|[^/]*\.(bak|sql|pfx|key|pem|mdf|ldf|trn|bacpac|user))$') {return $false}
    if ($p -match '^(App_Data|logs|Uploads|FormularioExterno|Scripts|Docs|\.git|\.vs)(/|$)') {return $false}
    if ($p -match '^wwwroot/') {
        return $p -match '^wwwroot/(Imagenes/|css/|js/|lib/|favicon\.ico$|manifest-nsq\.json$|nsq-notificaciones-sw\.js$)'
    }
    if ($p -match '^(Views|Areas|Pages)/') {return $p -match '\.(cshtml|css|js|html)$'}
    if ($p -match '^(runtimes|refs|ref|Rotativa)/') {return $true}
    if ($p -match '^[^/]+/[^/]+\.resources\.dll$') {return $true}
    return $p -match '^[^/]+\.(dll|exe|pdb|deps\.json|runtimeconfig\.json|xml)$'
}

function Assert-ArchivoPlano([string]$Root,[string]$Relative) {
    if (!(Test-ArchivoPublicable $Relative)) {throw "Ruta de paquete no autorizada: $Relative"}
    $base=[IO.Path]::GetFullPath($Root).TrimEnd('\')
    $full=[IO.Path]::GetFullPath((Join-Path $base $Relative))
    if (!$full.StartsWith($base+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'Ruta fuera del destino.'}
    $p=$full
    while ($p.Length -ge $base.Length) {
        if (Test-Path -LiteralPath $p) {
            $item=Get-Item -LiteralPath $p -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Punto de reanalisis no autorizado: $p"
            }
        }
        if ($p -ieq $base) {break}
        $p=[IO.Path]::GetDirectoryName($p)
    }
    return $full
}
