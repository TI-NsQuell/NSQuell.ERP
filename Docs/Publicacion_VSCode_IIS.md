# Publicacion controlada de ERP desde VS Code

El perfil historico FolderProfile1 apunta al directorio activo TEST por C$ y FolderProfile2 a PROD. No usarlos para escribir directamente sobre IIS. Este flujo empaqueta HEAD de Rama_Adrian en un worktree temporal aislado, copia solo archivos publicables y los transfiere a una carpeta intermedia. Se excluyen appsettings, web.config, App_Data, documentos subidos, scripts SQL y el portal externo. La copia no borra archivos antiguos ajenos al paquete. No usar robocopy /MIR.

## Preparar una vez (servidor IIS)
En PowerShell elevado, crear C:\NSQ-Deploy con ACL exclusiva de SYSTEM y administradores, sin acceso de usuarios normales. Crear Incoming y Backups bajo ese directorio. Comprobar que C$ funciona con una cuenta administrativa autorizada; no modificar firewall, SMB ni politicas de dominio para ampliar acceso. No colocar estas carpetas bajo wwwroot.

## PC (VS Code)
Abrir D:\Proyectos-Desarrollo\NSQuell.ERP, actualizar Rama_Adrian con git pull --ff-only origin Rama_Adrian. Ejecutar tarea ERP: Empaquetar y enviar a TEST (Ctrl+Shift+B) o Scripts\PowerShell\Empaquetar-ERP-TEST.ps1 -ConEnviar en Windows PowerShell. El worktree contiene el commit, no cambios locales sin commit; dotnet publish restaura y compila. Si hay error de compilacion o copia no hay publicacion sobre IIS. El paquete se conserva local y en C:\NSQ-Deploy\Incoming\<id>, con hashes SHA256, instalador y marca READY. No contiene las configuraciones locales.

## Servidor
Ejecutar el instalador del paquete desde la ruta que imprime la tarea, primero sin parametros (solo valida). -Aplicar exige sitio ERP_QUELL_TEST, ruta exacta C:\inetpub\ERP_QUELL_TEST, binding HTTPS erpnsqt.nsgroup.com.mx, pool exclusivo y archivos requeridos. Detiene solo ese pool, respalda los archivos que reemplaza, verifica hashes, vuelve a iniciar. Si falla la copia intenta rollback y no arranca una version parcialmente restaurada. -Revertir permite restaurar ese paquete si el contenido instalado sigue coincidiendo; no restaura SQL ni borra datos de negocio. No ejecutar iisreset. Mantener respaldo y paquete protegidos. No elimina DLL o vistas obsoletas; revisar si una futura version exige limpieza explicita. No modifica configuracion IIS, permisos ni appsettings.json. Los perfiles antiguos se conservan por compatibilidad, no los uses para este flujo.

## Paso a PROD
No promovido automaticamente. Antes de producir: compilar y comprobar TEST, login, Calidad LH/RH, planeacion/calendario, RH, correo exclusivo TI, Autoauditoria, archivos, kioscos y Web Push. Comparar esquemas SQL, revisar las migraciones/FK y datos de PROD, respaldar base y carpeta activa, confirmar remitentes y destinatarios reales. Web Push esta deliberadamente bloqueado a ERP_TEST en codigo: para PROD requiere ampliar de forma explicita el entorno autorizado, tablas y claves VAPID separadas, configuracion y pruebas. No copiar las claves ni la conexion de TEST a PROD. Los scripts actuales solo despliegan TEST; preparar el despliegue PROD despues de verificar estos requisitos.

El flujo no ha sido ejecutado en Windows/IIS desde el repositorio. No afirmar compilacion ni instalacion antes de ver los resultados.

## Promocion de un paquete a PROD (actualizado)
El paquete incluye ahora instalador PROD, configuradores independientes, mantenimiento de pool y SQL de produccion. No se recompila entre TEST y PROD: se prueba el paquete nuevo en TEST, luego se usa exactamente el mismo ID. La promocion exige marca INSTALLED de TEST y hashes actuales coincidentes para todos los archivos. El sitio autorizado es ERP NSQUELL, ruta C:\inetpub\ERP_NSQUELL, binding HTTPS erp.quell.nsgroup.com.mx y pool exclusivo. Antes de -Aplicar, contar con respaldo SQL y probar los flujos en TEST, en una ventana acordada. Invocar Instalar-ERP-PROD.ps1 sin parametros para prevalidar, luego -Aplicar -TestValidado -RespaldoSqlConfirmado. El respaldo de archivos PROD queda en C:\NSQ-Deploy\Backups\PROD\<id>; -Revertir restaura solo ese paquete. Los JSON y web.config se preservan. No promueve SQL ni datos, no ejecuta iisreset. Para habilitar Web Push PROD seguir Docs/Publicacion_WebPush_PROD.md. Las FK candidatas y otros cambios SQL no se aplican automaticamente.


## Empaquetado con revision exacta
Opcionalmente ejecutar Scripts/PowerShell/Empaquetar-ERP-TEST.ps1 -ConEnviar -CommitEsperado <SHA completo de 40 caracteres>. Si HEAD no coincide, aborta antes de crear el worktree o copiar archivos. Continúa el flujo existente de prevalidación e instalación TEST, y promoción del mismo paquete a PROD.
