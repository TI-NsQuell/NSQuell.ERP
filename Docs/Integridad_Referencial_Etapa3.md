# Etapa 3: integridad referencial y trazabilidad

## Evidencia de partida

Analisis offline del volcado ERP_QUELL - PROD(7).sql del 30/11/2026.
Se comprobaron 21 relaciones con referencias no nulas y 12 comparaciones
entre claves redundantes. No se detectaron huerfanos en esas relaciones ni
discrepancias entre las claves redundantes cuando ambas estaban informadas.
No representa el estado en tiempo real de SQL Server.

- Programas: 124, 9 sin OF.
- Ejecuciones: 36, todas con programa valido.
- Cajas de produccion: 2, ambas con ejecucion valida.
- Inspecciones: 35, 1 con ejecucion nula (se conserva).
- Almacen PT: 259 cajas sin CajaProduccionID; no rellenar sin evidencia.
- Movimientos MP: 673, 596 sin SolicitudProduccionID y 673 sin detalle OF.
- Movimientos PT: 259, todos sin referencia OF/detalle en esta exportacion.
- Distribuciones: 68, 56 sin programa, 28 sin operador.

Los valores NULL no son automaticamente errores. Pueden representar
inventario inicial, movimientos independientes, personal no asignado o
estados previos del flujo. No inventar asociaciones ni borrar historicos.

## Primera proteccion (solo TEST)

Las tres relaciones candidatas actualmente carecen de FK saliente en el
esquema exportado. Los procesos principales de cancelacion de OF e
interrupcion revisados conservan historicos mediante cambios de estado.
No se ha certificado todo el codigo ni las integraciones externas.

| Hija | Padre | Regla |
| --- | --- | --- |
| Produccion_Ejecucion.ProgramaProduccionID | Planeacion_ProgramaProduccion.ProgramaProduccionID | NO ACTION |
| Produccion_Cajas.EjecucionProduccionID | Produccion_Ejecucion.EjecucionProduccionID | NO ACTION |
| Calidad_Inspecciones.EjecucionProduccionID | Produccion_Ejecucion.EjecucionProduccionID | NO ACTION; NULL permitido |

## Procedimiento

1. Respaldar ERP_TEST y coordinar una ventana de pruebas.
2. Abrir `Scripts/SQL/Mantenimiento/04_Diagnostico_Trazabilidad_Operativa.sql`
   en SSMS sobre ERP_QUELL de ERP_TEST. Revisar huerfanos, discrepancias y
   restricciones existentes. No aplicar si hay resultados inesperados.
3. Ejecutar `05_Protecciones_Integridad_TEST.sql` sin cambiar variables.
   Es una simulacion de solo lectura. Copiar el servidor real que reporta.
4. En una ventana autorizada TEST, definir @ServidorEsperado con el nombre
   exacto de SERVERPROPERTY('ServerName') y @Aplicar=1. El script bloquea
   PROD y cualquier instancia que no termine en \\ERP_TEST. Aplica las tres
   FK mediante WITH CHECK, NO ACTION, en una transaccion; si falla, revierte.
   Si ya existe una FK equivalente confiable y sin cascada, no la duplica.
5. Repetir diagnostico y validar: programacion sin OF, creacion de OF,
   inicio de produccion, cambio de turno, caja, inspeccion antes de iniciar,
   liberacion de calidad, interrupcion, cierre y cancelacion permitida de OF.
   Confirmar que los registros historicos permanecen consultables.
6. Si una operacion legitima queda bloqueada, registrar el error y usar
   `98_Rollback_Protecciones_Integridad_TEST.sql` con la misma autorizacion
   de TEST. No utilizar NOCHECK ni eliminar registros para forzar la FK.
7. Solo despues de aprobar todos los flujos, preparar un script especifico
   PROD con respaldo, ventana, nombre exacto de instancia y revision de
   dependencias externas. Este paquete no permite ejecutar DDL en PROD.

No se modifican controladores, credenciales, estados, cantidades,
inventarios ni la opcion de hashing. No se requiere ejecutar los scripts
para compilar el ERP.
