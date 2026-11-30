# Mantenimiento ERP NS Quell - etapa 1

## Configuracion local (Windows)

`appsettings.json` es local y no se versiona. Git ignora los archivos
`appsettings*.json` de la raiz, excepto `appsettings.example.json`.
La plantilla conserva la configuracion base y no contiene contrasenas SQL.
No agregar credenciales a la plantilla ni utilizar git add -f para los
archivos de configuracion privados.

### Actualizacion desde una copia anterior

Si ya existe appsettings.json con configuracion local, respaldarlo fuera
del repositorio antes de actualizar: Git va a retirar la version rastreada.
Si el archivo rastreado tiene cambios locales, restaurar SOLO ese archivo
a HEAD despues de respaldarlo, luego realizar git pull --ff-only y devolver
el respaldo a su ruta original. No hacer commit de credenciales.
Comprobar que git ls-files -- appsettings.json no devuelva ninguna ruta y
que git check-ignore -v appsettings.json indique la regla del .gitignore.

### Clon nuevo

Desde la raiz del proyecto:

```powershell
if (-not (Test-Path -LiteralPath 'appsettings.json')) {
    Copy-Item -LiteralPath 'appsettings.example.json' -Destination 'appsettings.json'
}
```

Editar appsettings.json con la cadena autorizada de TEST en
ConnectionStrings:DefaultConnection. ASP.NET Core carga este archivo de
forma habitual. User Secrets sigue siendo opcional: en Development sus
valores, las variables de entorno y los argumentos pueden tener precedencia
sobre appsettings.json. No copiar su contenido a commits ni chats.

### IIS (ERP TEST y ERP PROD)

Cada aplicacion requiere su propia configuracion. Crear su appsettings.json
a partir de la plantilla o utilizar ConnectionStrings__DefaultConnection
por aplicacion/pool u otro proveedor seguro. El portal externo conserva su
conexion independiente NSQ_AA_PUBLIC_SQL y su configuracion de aislamiento.

Gitignore controla Git, no MSBuild ni IIS: la publicacion normal puede
incluir appsettings.json local. Antes de publicar verificar que no se copie
la cadena de TEST a PROD ni la de PROD a TEST. No distribuir publicaciones
con secretos; restringir los permisos del archivo y evitar incluirlo en
paquetes compartidos. No se modifica el mecanismo actual de publicacion.
Si falta DefaultConnection, el ERP normal se detiene con un mensaje claro.

El repositorio puede contener credenciales en el historial y otras ramas.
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
