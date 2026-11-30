# Mantenimiento ERP NS Quell - etapa 1

## IMPORTANTE: configurar antes de actualizar o publicar

La cadena de conexion ya no se versiona en appsettings.json. El ERP normal
requiere ConnectionStrings:DefaultConnection. No se cambia el destino SQL
automaticamente. El portal independiente mantiene NSQ_AA_PUBLIC_SQL y su
configuracion de aislamiento (NSQ_AA_MODE, servidor, base y host).

### Desarrollo (Windows)

Conservar la cadena autorizada de TEST en un lugar seguro antes de actualizar.
Si ya esta configurada en User Secrets o en el entorno, no repetir este paso.
Desde la raiz del proyecto, con el SDK .NET 8:

```powershell
$secreto = Read-Host 'Cadena de conexion completa de ERP_QUELL TEST' -AsSecureString
$ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secreto)
try {
    $cadena = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)
    @{ 'ConnectionStrings:DefaultConnection' = $cadena } |
        ConvertTo-Json -Compress |
        dotnet user-secrets set --project .\ERP.NSQuell.csproj
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo guardar la configuracion.' }
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr)
    Remove-Variable cadena,secreto,ptr -ErrorAction SilentlyContinue
}
```

User Secrets se usa en Development y almacena datos sin cifrar en el perfil
local de Windows. Proteger dicho perfil. No copiar ni compartir el listado
de secretos. Reiniciar las terminales o el IDE si se cambia el entorno.

### IIS (ERP TEST y ERP PROD)

Configurar ConnectionStrings__DefaultConnection por aplicacion/pool con la
cadena de su ambiente, o mediante un proveedor seguro de configuracion.
No configurar una variable global compartida entre TEST y PROD. No publicar
hasta verificar la configuracion y disponer de un respaldo de la publicacion
anterior. Conservar el proveedor SFTP y la configuracion de correo actuales.
El portal externo usa NSQ_AA_PUBLIC_SQL, no esta variable del ERP normal.
Si falta DefaultConnection, el ERP normal se detiene con un mensaje claro.

El repositorio aun puede contener credenciales en su historial y otras ramas.
Rotarlas de forma coordinada y revisar exposicion, permisos, copias e historial.
Convertirlo en privado no sustituye la rotacion. No versionar volcados PROD.

## Notificaciones

- Autenticacion requerida y proteccion antiforgery conservada.
- Destinatario personal exclusivo, aunque exista EmpresaId.
- Expiracion evaluada en UTC, consistente con los defaults SQL.
- Paginacion maximo 100, orden por FechaCreacion e Id, sin overflow de offset.
- Lecturas individuales y masivas mediante INSERT SELECT parametrizado,
  NOT EXISTS y bloqueos de concurrencia; conservar el indice unico
  IX_NotificacionLecturas_NotificacionId_UsuarioId.
- Creacion manual limitada a administradores activos (RolID=1).
- Se mantienen rutas y nombres de campos JSON que consume el navbar.
- No se cambia el envio de avisos de los servicios de negocio.

## SQL

1. Scripts/SQL/Mantenimiento/01_Diagnostico_Integridad_Notificaciones.sql:
   solo lectura, ejecutar primero en TEST.
2. 02_Indices_Notificaciones.sql: candidatos, simulacion por defecto.
   Comparar planes, lecturas y tiempos antes y despues en TEST.
3. 99_Rollback_Indices_Notificaciones.sql: solo los dos indices de esta etapa,
   simulacion por defecto.
4. No agregar FK ni eliminar registros sin revisar reglas de negocio,
   datos historicos, nulabilidad y retencion.

## Pruebas de aceptacion

- dotnet restore; dotnet build -c Release.
- Arranque en Development con conexion TEST y mensaje claro si falta.
- Login, cierre de sesion y navbar.
- Dos usuarios de una empresa: aviso personal solo al destinatario.
- Aviso global y aviso de empresa sin destinatario conservan visibilidad.
- Aviso vencido no aparece; listado pagina=0, tamanio=0 y tamanio=5000.
- Pagina fuera de rango; marcado individual y masivo dos veces y en dos pestanas.
- Usuario normal no crea avisos manuales; administrador activo si.
- Revisar diagnostico SQL y medir antes/despues de los indices.
- Validar Compras, Produccion y AutoAuditoria sin cambiar datos reales.

## Reversion

Revertir el commit mediante git revert sin reintroducir cadenas de conexion
con credenciales; conservar appsettings.json saneado y los secretos locales.
Para revertir solo las notificaciones restaurar el controlador de la version
anterior mediante un nuevo commit. En SQL usar el rollback de indices.
No hay migracion de datos ni cambios en procedimientos de negocio.
