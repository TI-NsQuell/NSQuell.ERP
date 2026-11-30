# Calidad LH/RH: liberacion conjunta y Vista Operativa

## Causa

El detalle mostraba dos paginas completas en iframes. La liberacion inicial
ya intentaba modificar dos inspecciones, pero seleccionaba la ultima del
programa sin verificar la ejecucion vigente y rechazaba indiscriminadamente
la contraparte invalidada por fecha de termino. Las rutas anteriores y las
relibraciones podian aplicar una decision parcial.

## Cambio

- Una cabecera con dos tarjetas de inspeccion, seleccion por lado y una
  sola pagina de ancho completo. Enlace a monitoreo individual por lado.
- Un unico POST de liberacion para el grupo; las rutas anteriores tambien
  delegan en el flujo conjunto cuando la OF tiene marcador NSQ_LHRH_PAIR.
- Exactamente dos programas, dos ejecuciones vigentes, misma maquina,
  molde, ventana y fase operativa. Validacion de permisos de Calidad
  equivalente a Vista Operativa (administrador o colaborador de Calidad).
- Requiere prearranque/checklist autorizado y el ultimo intento conforme
  de cada pieza. No copia HCC, HIP, mediciones, primeras piezas, fotos,
  monitoreo, disposiciones, GP12 ni cajas. Un lado ya autorizado conserva
  su estado y los datos de la decision anterior.
- Solo se tolera un cambio de termino para la pareja fisicamente compatible
  y sin cambio de inicio, OF, parte, material, maquina o molde. La
  recuperacion de una invalidacion antigua exige el motivo exacto y el
  historial correspondiente. La confirmacion registra REVISION_HORARIO_LHRH.
  Si falta prearranque o primeras piezas, revisar ajuste de horario reabre
  la inspeccion en preparacion, sin autorizar ni editar evidencias.
- Reliberacion requiere solicitudes del mismo grupo de paro fisico, intentos
  propios posteriores a la solicitud y ausencia de rechazo pendiente.
- Transaccion Serializable y sp_getapplock por grupo; cualquier fallo
  revierte los cambios de ambos lados. No se desactivan las verificaciones
  de InicioSerieOperativa/IniciarSerie. No se modifica esquema ni datos
  directamente. Se preserva la fecha/autor de una liberacion previa.
- No se migra ninguna contraseña ni se toca appsettings.json.

## Validar en TEST

1. Compilar en Release y abrir una pareja vigente desde Calidad o Vista Operativa.
2. Probar navegacion LH/RH, ancho completo, mismo scrollbar y acceso directo
   a monitoreo; comprobar que no existen iframes ni duplicacion de navbar.
3. Con un lado conforme y otro sin intento/NOK, la liberacion debe rechazar
   ambas modificaciones y explicar el lado pendiente.
4. Con ambas validaciones conformes y prearranque autorizado, confirmar
   desde cualquiera de las dos inspecciones. Ambas quedan liberadas; la
   Vista Operativa debe permitir iniciar serie si no hay otros bloqueos.
5. Probar una pareja historica con una liberada y otra invalidada unicamente
   por hora de termino: con evidencia valida, confirmar decision conjunta;
   si falta evidencia, revisar horario y completar las validaciones.
6. Probar cambio de molde/material/inicio, pareja incompleta, corrida
   cancelada, inspeccion historica, otro grupo, contencion y paro abierto.
   Deben seguir bloqueados. Probar usuario sin permiso y doble clic.
7. Con un paro LH/RH que exige reliberacion, guardar el intento de cada lado
   y autorizar una sola vez; un rechazo, paro distinto o intento viejo bloquea.
8. Tras iniciar serie, comprobar monitoreo y fotos separadas, conservar
   historial de cada lado, revisar cajas, sin cambios en cantidades.
9. Ejecutar 08_Diagnostico_Calidad_LHRH_TEST.sql para diagnostico de solo
   lectura. No ejecutar scripts contra PROD ni reutilizar IDs de PROD.

El codigo se reviso estaticamente. No se ha compilado ni validado en IIS/SQL.
