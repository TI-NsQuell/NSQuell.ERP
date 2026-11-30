# Notificaciones nativas de escritorio y marca NS Quell

## Alcance

- Chrome y Edge de escritorio en Windows 10/11, en HTTPS o localhost. Tras iniciar sesión se muestra una solicitud no bloqueante si la cuenta aún no tiene avisos activos; se puede pulsar Activar notificaciones o Ahora no. El permiso nativo requiere un gesto del usuario. La campana permite volver a solicitar o recuperar el permiso. No se generan avisos de prueba.
- Si hay una página ERP autenticada abierta, el evento del sondeo existente de 30 segundos consulta avisos nuevos no leídos, vigentes, no archivados y visibles para esa cuenta. Si Windows o el navegador suspenden la página, el aviso puede retrasarse. Las notificaciones se agrupan para evitar saturación.
- Los avisos muestran el logo oficial de NS Quell y un resumen sin datos de clientes, números de parte, OF ni información privada en la pantalla de bloqueo. El clic abre Menu/Index y la campana sin marcar todos los avisos automáticamente.
- Una vez activos, la campana solo muestra su estado; no hay interruptor para desactivarlos dentro del ERP ni botón de prueba. El usuario conserva el control del permiso de navegador y sistema operativo: puede rechazarlo, revocarlo o silenciar avisos. No se intenta evadir esos permisos. Si están bloqueados, Recuperar permiso explica cómo restaurarlos desde Ajustes. La preferencia permanece local por origen y cuenta/empresa.
- No es Web Push remoto: no hay proveedor Push, suscripciones, VAPID ni trabajador servidor todavía. No se puede prometer recibir nuevos avisos si se cierra toda página del ERP. El service worker está limitado a Notificaciones, no intercepta solicitudes ni guarda respuestas privadas; ofrece notificaciones persistentes y la acción al hacer clic.
- Se conserva la navegación cerrada de los portales de operarios y choferes; su middleware actual no permite la API de la campana. No se abre esa restricción ni se ofrecen avisos en esos portales en esta fase. Las otras vistas con navbar normal sí tienen el control.
- Se incorpora favicon explícito y apple-touch-icon en layouts internos, almacén, menú de grupos y login usando Imagenes/logo-quell.png. Los iconos se cargan desde el ERP, no CDN. Los recursos se resuelven respecto al origen/ruta de aplicación.
- No se modifica PROD ni se requiere DDL. El nuevo endpoint reutiliza QueryVisiblesPara y comprueba identidad de página, sesión, usuario activo y empresa. La autorización de trabajo sigue siendo del ERP.
- Se utiliza Web Locks y cursor guardado por cuenta/empresa para no duplicar avisos entre pestañas. Se fija una línea base al habilitar; no se muestran todos los avisos viejos. El sondeo solo se hace con avisos activados, una vez por ventana de ~25 s y como máximo al ciclo existente de 30 s en condiciones normales. Los nuevos avisos insertados con ID mayor se agrupan. Las lecturas/archivado/expiración se vuelven a consultar. No se pretende garantizar despacho de cada cambio retrospectivo en un mismo ID ni orden de confirmación concurrente.
- Tras restaurar ERP_TEST con IDs inferiores, TI puede restablecer el cursor local de esa cuenta para fijar una nueva línea base con autorización expresa. Cerrar sesión evita nuevas consultas autorizadas de la página anterior; no revoca el permiso de origen del navegador. El marcador de ingreso es solo de interfaz y limita el aviso introductorio a una vez por ingreso, incluso al navegar entre módulos.

## Pruebas TEST

1. git pull --ff-only origin Rama_Adrian; compilar y arrancar. En localhost:5053 iniciar sesión con usuario de escritorio.
2. Con permiso sin conceder, iniciar sesión; comprobar solicitud introductoria. Pulsar Activar notificaciones -> Permitir. Comprobar que no existen botones de prueba ni de desactivación. Generar un aviso real TEST y verificar logo, texto, centro de notificaciones Windows y clic al ERP sin marcar todos como leídos.
3. Abrir varias pestañas con la misma cuenta. Generar mediante un flujo válido TEST una notificación nueva de su departamento; comprobar un único aviso agrupado al siguiente sondeo (puede retrasarse si pestaña suspendida).
4. Probar con notificación de otro usuario/empresa, archivada, leída antes del sondeo, vencida y con sesión cerrada/cambiada. No debe mostrarse.
5. Probar Ahora no y navegar por varios módulos: no repetir la solicitud introductoria durante el mismo ingreso; la campana permite activar. Bloquear desde permisos del navegador: los avisos nativos cesan y la campana ofrece Recuperar permiso. Permitir de nuevo desde Ajustes y volver al ERP. Verificar que el ingreso posterior reconoce una cuenta previamente activada sin volver a pedir consentimiento.
6. Verificar bloqueo de permiso de sitio, modo No molestar de Windows, origen HTTP inseguro y API sin sesión. La campana debe permanecer funcional.
7. Verificar favicon tras Ctrl+F5, inicio de sesión, menú de grupos, catálogos y almacén.
8. Repetir después de publicar en IIS ERP_TEST; el permiso del sitio localhost es distinto del permiso en HTTPS ERP_TEST.

## Pendiente

No se ha ejecutado la aplicación, ni se ha comprobado visualmente la notificación en Windows ni compilado C#. No instalar en producción antes de validar TEST. Para recibir nuevos avisos con el navegador cerrado y móvil, continuar con el diseño Web Push y VAPID separado por ambiente.


## Actualización: Web Push en TEST
Con el piloto configurado y autorizado, el mismo control de campana registra una suscripción remota y deshabilita el sondeo local de avisos para evitar duplicados. En localhost y otros ambientes sigue aplicando la implementación de escritorio descrita arriba. Ver Notificaciones_Moviles_WebPush_TEST.md para instalación y pruebas de segundo plano. No se ha habilitado PROD.
