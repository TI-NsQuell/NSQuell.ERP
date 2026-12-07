# Avisos operativos y responsive — diciembre 2026

La campana y Web Push utilizan los mismos registros NSQ_OPERATIVO, con OF, máquina, acción y bloque horario. Solo estos textos operativos personales se muestran fuera del ERP; otros avisos conservan el texto genérico en el sistema operativo. Al pulsar se resuelve el ID en /Notificaciones/Abrir, con autorización de destinatario.

## Activación y límites
- El worker se activa en TEST/PROD si Push:Ambiente y el servidor/instancia ERP_QUELL coinciden con el candado existente de Web Push. TEST solo recibe el usuario piloto configurado; PROD usa departamentos, puestos y asignaciones actuales. No añade correos.
- Se puede detener la generación con NotificacionesOperativas:Enabled=false; no modifica datos de producción.
- Pendientes calculados cada 45 s desde la agenda y el estado real de Calidad; se archivan al dejar de aplicar, conservando historial SQL. Cada captura vinculada se avisa una vez por destinatario; recuperación de capturas de las últimas dos horas. El reloj horario usa las mismas filas que RegistrarHora (no un temporizador de horas de reloj). Solo avisa el primer bloque vencido capturable.
- No ejecutar SQL de negocio: no se alteran OF, checklists, permisos, moldes o liberaciones. Se reutilizan las tablas de notificaciones existentes.
- Verificar los nombres de departamentos y cargos en TEST antes de pasar a PROD. Los dispositivos pueden mostrar datos de OF y máquina en la pantalla bloqueada; evaluar la política de privacidad de cada equipo.

## Validaciones antes de publicar
1. Compilar Release; validar sesiones administrador, auxiliar, encargado, operador puro y chofer.
2. Probar prearranque, devolución, primeras piezas, liberación, reliberación, hora normal, hora cruzando medianoche, paro, relevo, LH/RH y tiempo extra. Confirmar destinatarios y que una actualización repetida no duplique.
3. Confirmar los destinos: calendario abre el Centro Operativo de la OF; Kiosko recibe EjecucionProduccionID; Calidad abre detalle y la sección/monitoreo correspondiente.
4. Probar el panel en 320, 390, 768 y escritorio, móvil iOS/Android y Edge/Chrome; permiso concedido/rechazado y cierre de pestaña. Validar contraste del modo oscuro en módulos críticos y ausencia de regresiones en claro.
5. Validar primero ERP_TEST, sin conectar a ERP_PROD. Conservar el paquete anterior para reversión. No se requiere cambio de esquema para este worker.

- Se incluyen entregas MP, purga y embalaje pendientes de recepción y cajas reales pendientes de Calidad, devueltas o liberadas. La URL selecciona la OF y, donde la vista expone la acción, abre ese paso; Calidad navega a su tarjeta de caja o monitoreo.
- Los enlaces de avisos nativos se reanudan tras login normal. El operador puro solo ve avisos operativos personales dirigidos a su Kiosko; el portal del chofer conserva sus restricciones.
- HCC: los tres tiros se presentan verticalmente por cavidad en pantallas pequeñas. Pruebas visuales y de captura siguen siendo obligatorias.
