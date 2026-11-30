# Rendimiento - monitor de stock (TEST)

## Evidencia de Query Store, 30/11/2026

Las consultas 24491, 24227, 24232, 24229, 24231, 24490, 24488, 24489,
24493 y otras pertenecen a dbo.usp_NSQ_AlmacenStockAlertasV1.
Las consultas principales se repiten aproximadamente 3368 veces en la
ventana consultada; los IDs son locales a Query Store de ERP_TEST.
El worker ejecutaba el procedimiento cada 30 segundos por instancia de ERP.

## Cambio de frecuencia

- ERP_QUELL sobre la instancia SQL ERP_TEST: 120 segundos por defecto.
- Otros ambientes o instancia no verificable: frecuencia original de 30 segundos.
- Verificacion SQL de DB_NAME e InstanceName, sin inferirlo de Development.
- Revision inmediata al iniciar y espera al terminar cada ciclo; sin solapar
  operaciones de un mismo worker. Se vuelve a verificar si cambia la cadena.
- No hay cambio del procedimiento SQL, stock, destinatarios, niveles,
  correo encolado, ni reglas de deteccion/resolucion de alertas.
- No se cambia la frecuencia de recepcion, Autoauditoria ni otros monitores.
- No se cambia el appsettings.json local ni se requieren scripts SQL de instalacion.

En appsettings.json local se puede agregar (opcional):

```json
"Rendimiento": {
  "AlertasStockTestIntervaloSegundos": 120
}
```

Valores admitidos: 30 a 300 segundos. Reiniciar el proceso tras cambiar la
configuracion. Un valor invalido conserva 30 segundos. Con 120 segundos
se pasa de aproximadamente 120 a 30 revisiones por hora por proceso
en condiciones normales (75% menos), sin incluir duracion de la revision.
El costo es un mayor retardo de deteccion/actualizacion de alertas de hasta
aproximadamente dos minutos en condiciones normales; el correo puede tener
su propio retardo de procesamiento. No es una garantia de tiempo real.

Si hay ERP local e IIS TEST activos simultaneamente, ambos pueden ejecutar
el monitor. Este cambio no coordina la frecuencia entre procesos ni elimina
ejecuciones de una version anterior. Actualizar solo instancias TEST
autorizadas y medir; no detener alertas sin comprobar dependencias.
No publicar en PROD.

## Validacion

1. dotnet build -c Release; iniciar en TEST. Buscar el mensaje
   "Monitor de stock ERP_TEST: intervalo de 120 segundos."
2. Probar una alerta de faltante, verificar aviso y correo conforme a
   reglas existentes, y la resolucion tras recuperar existencias.
   Usar material y destinatarios de prueba autorizados.
3. Ejecutar 07_Medir_Monitor_Stock_TEST.sql tras un periodo suficiente.
   Comparar ventanas equivalentes antes y despues del cambio, considerando
   intervalos de Query Store, reinicios y cantidad de procesos activos.
4. Para volver al intervalo anterior en TEST, configurar 30 y reiniciar.
   No hace falta restaurar datos.

## Proxima mejora

Obtener la definicion vigente de dbo.usp_NSQ_AlmacenStockAlertasV1 en
ERP_TEST. Revisar agregaciones y escrituras redundantes sin omitir la
renovacion necesaria de avisos ni alterar las reglas de inventario.
La consulta 24254 necesita su texto SQL completo y plan de ejecucion.
No se ha alterado el procedimiento ni agregado indices.
