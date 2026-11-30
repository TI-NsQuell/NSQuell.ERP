# Notificaciones del ERP en celulares: diseño Web Push / PWA

Estado: el frontend de avisos nativos y service worker de alcance dedicado se incorporan para escritorio. La propuesta de entrega remota Web Push sigue pendiente de implementación y validación en ERP_TEST; todavía no habilita la recepción con todas las páginas cerradas. La campana web y SMTP permanecen independientes.

Ver [Notificaciones de escritorio](Notificaciones_Escritorio.md) para activación, alcance y pruebas de Windows. El mismo logo oficial se reutiliza en los avisos y favicon.

## Punto de partida

- Controllers/NotificacionesController.cs resuelve destinatarios personales, globales y por empresa mediante QueryVisiblesPara; Contar y Listar consultan NotificacionLecturas.
- Views/Shared/_TopNavbar.cshtml actualiza el contador cada 30 segundos mientras la página está abierta.
- Models/Notificacion.cs ya conserva ID, destinatario, empresa, vigencia, evento, URL y lecturas. No se propone copiar los avisos a otro sistema ni depender de Persona.Correo.
- Debe compartirse la política de visibilidad entre el endpoint actual y el nuevo trabajador. Revisar explícitamente EsArchivada (el filtro actual de QueryVisiblesPara no lo comprueba); los avisos archivados, eliminados, vencidos o leídos antes del despacho no deben generar un push. No cambiar indiscriminadamente el histórico de la campana.

## Arquitectura propuesta

Notificaciones SQL existentes -> cola durable por notificación/dispositivo -> trabajador ASP.NET Core -> Web Push HTTPS -> service worker en celular -> abrir ERP autenticado.

PWA del propio dominio: manifest con iconos y display standalone, service worker dedicado al ERP interno (no incluir portal externo de Autoauditoría), solicitud de activación no bloqueante al ingresar al ERP, botón "Activar notificaciones" con gesto explícito y alternativa "Ahora no"; recuperación del permiso desde la campana si falta o fue bloqueado. Una vez activo, mostrar estado sin botones de prueba ni interruptor de desactivación dentro de la campana, respetando siempre la revocación desde navegador y sistema operativo. No almacenar páginas autenticadas, fotos, datos de producción ni respuestas API en caché del service worker. Android: navegador compatible con Push API y permiso; iPhone/iPad: iOS/iPadOS 16.4 o posterior y web app añadida a pantalla de inicio, solicitar permiso en respuesta a gesto del usuario. Sin app nativa ni tienda. La disponibilidad real depende del navegador, permisos, red y sistema operativo. No prometer entrega inmediata ni crítica garantizada.

## Integración y seguridad

1. Configuración por ambiente: Push:Enabled=false inicialmente, identificación real de instancia SQL ERP_TEST antes de habilitar el piloto, origen HTTPS https://erpnsqt.nsgroup.com.mx. Claves VAPID separadas por ambiente, privada solo en configuración local/secretos IIS, no Git, no logs, no cliente. Verificar librería Web Push mantenida y compatible con .NET 8 antes de incorporarla. No autorizar PROD en el piloto.
2. Nuevo endpoint autenticado POST para suscribir/desuscribir, antiforgery, límite de frecuencia y tamaño; derivar usuario de claims/sesión y comprobar usuario y persona activos en SQL. Nunca aceptar UsuarioID arbitrario. Validar endpoint HTTPS de proveedor de push permitido, sin redirecciones, sin destinos privados/loopback, sin credenciales en URL, y aplicar restricciones de salida. No aceptar destinos arbitrarios para peticiones servidor-servidor. Cada endpoint se vincula de forma exclusiva a una cuenta y ambiente.
3. Propuesta de tablas (sin DDL en este documento): NotificacionPushDispositivos con ID, UsuarioID, endpoint protegido, hash único del endpoint, claves de suscripción protegidas, origen, alta, último uso, revocación; NotificacionPushEntregas con NotificacionID, DispositivoID, estado, intentos, próxima ejecución, vigencia, bloqueo temporal y restricción única (NotificacionID,DispositivoID). Índices sobre pendientes y relaciones. Crear migración y rollback TEST explícitos; nunca borrar avisos originales al revertir.
4. Enrolamiento desde sesión válida y gesto; no enviar históricos anteriores al enrolamiento. Permitir varios dispositivos por usuario y revocar uno o todos. Cerrar sesión revoca vínculo del dispositivo/suscripción; un segundo usuario en el mismo navegador no hereda el anterior. Revalidar usuario, empresa y permisos en cada despacho; bajas bloquean futuras entregas. Suscripción no es acceso ERP.
5. Trabajador durable con lotes pequeños, lease transaccional, índices y deduplicación. No iniciar polling por cada sesión de navegador; conservar correo y campana funcionando aunque falle Push. Seleccionar avisos de la misma política de destinatarios de la campana, no por correo. Priorizar pendientes accionables; TTL limitado y reevaluar vigencia/lectura antes de envío. En caso de 404/410 revocar dispositivo; 429/5xx reintentar con backoff; limitar intentos, evitar reintentar indefinidamente. Aceptado por proveedor no equivale a visto por usuario. Entrega de red puede duplicarse; tag por ID y deduplicación persistente mitigan duplicados.
6. Pantalla bloqueada: título genérico NS Quell ERP, mensaje "Tienes una notificación pendiente" y referencia opaca/ID mínimo. Nada de nombres de clientes, piezas, fotos, contraseñas ni tokens de sesión. Clic abre una ruta relativa permitida del ERP interno; comprobar autorización actual al abrir, login si procede. No marcar leído automáticamente al recibir push. Lectura del aviso en ERP usa NotificacionLecturas, sin dar por terminado un pendiente operativo por haber leído el mensaje.
7. La activación requiere consentimiento del usuario mediante los permisos nativos, sin impedir el acceso al ERP si rechaza. Conservar el mecanismo de revocación y baja de dispositivos, especialmente ante cierre de sesión, cambio de cuenta o pérdida del teléfono. Piloto inicial con una cuenta TI autorizada y uno o dos dispositivos. Registrar métricas de enviados aceptados, errores, revocados y retraso sin guardar secretos. Proteger endpoints y claves en base de datos y copias de seguridad.

## Validación requerida antes de habilitar

| Prueba | Resultado esperado |
|---|---|
| Aviso nuevo personal, teléfono con pantalla apagada o ERP cerrado | Push en dispositivo autorizado si la plataforma/red lo permiten |
| Otro departamento / usuario no destinatario | No recibe aviso |
| Usuario sin Persona.Correo pero con acceso activo y suscripción | Recibe push según destinatario, no por SMTP |
| Aviso ya leído/vencido/archivado/eliminado antes del despacho | No se envía |
| Avisos previos a suscripción | No se envían retrospectivamente |
| Cerrar sesión, cambiar cuenta, dar de baja, revocar permiso | No se despachan nuevos avisos al dispositivo anterior |
| Reiniciar IIS y repetir ciclo | Se conserva cola; no se duplican trabajos por ID/dispositivo |
| Endpoint inválido, redirección, destino privado | Bloqueado sin conexión saliente |
| TEST/PROD | Claves, orígenes y suscripciones independientes; PROD no habilitado |
| Android / iPhone | Verificar permiso, pantalla de inicio cuando corresponda, clic y lectura real |

## Referencias

- https://developer.mozilla.org/en-US/docs/Web/API/Push_API
- https://developer.mozilla.org/en-US/docs/Web/API/Service_Worker_API
- https://webkit.org/blog/13878/web-push-for-web-apps-on-ios-and-ipados/

La recepción móvil no está implementada todavía. Para activar se necesita código, migración de SQL exclusivamente TEST, VAPID, IIS HTTPS y pruebas en dispositivos. No confundir este documento con una implementación funcional.
