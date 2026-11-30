# Etapa 4 - rendimiento y refactorizacion (primer paquete)

## Alcance

- Produccion / Detalle: lecturas de segmentos y ajustes por lotes de claves.
  Antes: 1 consulta de registros + N de segmentos + N de existencia de
  ajustes + N de ajustes si existe la tabla. Ahora: 1 consulta principal,
  1 comprobacion de existencia de ajustes y hasta 2 consultas por lote
  de 500 IDs (si la tabla de ajustes existe). Sin registros, solo la principal.
  Los lotes preservan los IDs exactos seleccionados, los filtros Activo y
  el orden interno de cada registro. No se cambia el calculo de ciclos.
- Kiosco: historial TOP(20) de tiempo extra y cortes agrupados por los IDs
  devueltos; de hasta 21 consultas a 2 (1 si no hay historial).
  Se conserva la consulta individual con transaccion para operacion activa.
- Bandeja de Produccion: reutiliza comprobaciones de esquema, turnos,
  cobertura por pareja de semanas y nombres de personas dentro de una
  sola lectura. Mantiene prioridad excepcion > distribucion V13 > turno V7
  > base OF y fallback legado. Sin cache compartido ni cache en transacciones.
  La hora de referencia del listado se captura una vez para todos los programas.
  Persisten consultas individuales de asignacion de cada programa: no se
  afirma que todo el N+1 de la bandeja haya sido eliminado.
- Navbar: indexa descriptores MVC por controlador y reutiliza el resultado
  del filtrado de acciones durante esa carga. Permisos siguen consultandose
  en SQL. No se amplian rutas ni se altera el filtrado de propietarios.

## Separacion de responsabilidades

- ProduccionController.Bandeja.cs: Index, PanelCola, PanelEjecuciones,
  PanelProximos y consultas de programas/ejecuciones del listado.
- ProduccionController.RegistrosHoraLectura.cs: historial por hora y segmentos.
- ProduccionOperadorController.HistorialTiempoExtra.cs: historial y cortes.
- IndicadoresController.Produccion.cs: consultas de indicadores de produccion,
  trasladadas sin reescribir sus formulas.
- Helpers/SqlLecturaPorIds.cs: helper interno reutilizable con parametros SQL,
  deduplicacion y lotes de 500. No interpola valores del usuario.

Los controladores siguen siendo los mismos tipos MVC y conservan sus rutas,
acciones, modelos, validaciones y vistas. No es una reescritura completa
de todos los controladores. No cambia appsettings.json, autenticacion,
contraseñas, datos ni restricciones SQL.

## Verificacion local y TEST

1. dotnet build -c Release.
2. Conservar misma instancia TEST, mismo usuario, mismos filtros/OF y
   comparar resultados previos y nuevos. Hacer varias recargas en caliente
   (no comparar una compilacion en frio con una peticion normal).
3. Produccion/Index: operador, turno, orden y pareja LH/RH; verificar
   una excepcion, distribucion de maquina, asignacion de turno y legado.
4. Produccion/Detalle: comparar historial, segmentos, contador, piezas,
   ajustes y orden; probar registros sin segmentos, sin ajustes y multiples.
5. ProduccionOperador/Captura: revisar tiempo extra activo, historial,
   cortes finales, casos sin cortes y turnos que cruzan medianoche.
6. Indicadores/Index?area=produccion: comparar KPIs y totales por periodo.
7. Navbar con los roles habituales: menus, subsecciones y rutas sin cambios.
8. En DevTools Network comparar TTFB y duracion de las mismas solicitudes.
   Capturar al menos 5 peticiones por pantalla y comparar mediana y maximo.
9. Ejecutar 06_Diagnostico_Rendimiento_Lecturas.sql en TEST para inventario
   de indices. Revisar planes reales, lecturas logicas y tiempo de las
   consultas antes de agregar indices. No aplicar indices a ciegas.

Las reducciones de comandos son una deduccion estatica del codigo, no
resultados de un benchmark. Falta compilar y validar en el ambiente real.
