/*
 NSQ - Diagnostico de trazabilidad operativa. SOLO LECTURA.
 21 relaciones y 12 comparaciones de identificadores redundantes,
 basadas en el esquema SQL PROD exportado el 30/11/2026.
 Sin datos personales, sin DML ni DDL sobre tablas de negocio.
 NULL no equivale a huerfano ni implica un error funcional.
*/
SET NOCOUNT ON;
IF DB_NAME() <> N'ERP_QUELL'
    THROW 51000, 'Seleccione ERP_QUELL antes de ejecutar.', 1;

SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) AS Servidor,
       DB_NAME() AS BaseDatos, SYSUTCDATETIME() AS FechaUtc;

-- 1. Relaciones directas, incluyendo registros historicos e inactivos.
SELECT N'Planeacion_ProgramaProduccion.SolicitudProduccionID -> SolicitudesProduccion.SolicitudProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Planeacion_ProgramaProduccion] AS c
LEFT JOIN dbo.[SolicitudesProduccion] AS p ON p.[SolicitudProduccionID] = c.[SolicitudProduccionID]
UNION ALL
SELECT N'Planeacion_ProgramaProduccion.SolicitudProduccionDetalleID -> SolicitudesProduccionDetalle.SolicitudProduccionDetalleID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Planeacion_ProgramaProduccion] AS c
LEFT JOIN dbo.[SolicitudesProduccionDetalle] AS p ON p.[SolicitudProduccionDetalleID] = c.[SolicitudProduccionDetalleID]
UNION ALL
SELECT N'Planeacion_ProgramaProduccion.MaquinaID -> ERP_Maquinas.MaquinaID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[MaquinaID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[MaquinaID] IS NOT NULL AND p.[MaquinaID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Planeacion_ProgramaProduccion] AS c
LEFT JOIN dbo.[ERP_Maquinas] AS p ON p.[MaquinaID] = c.[MaquinaID]
UNION ALL
SELECT N'Planeacion_ProgramaProduccion.ParteID -> ERP_Partes.ParteID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[ParteID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[ParteID] IS NOT NULL AND p.[ParteID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Planeacion_ProgramaProduccion] AS c
LEFT JOIN dbo.[ERP_Partes] AS p ON p.[ParteID] = c.[ParteID]
UNION ALL
SELECT N'Planeacion_ProgramaProduccion.ReleaseID -> Planeacion_Releases.ReleaseID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[ReleaseID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[ReleaseID] IS NOT NULL AND p.[ReleaseID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Planeacion_ProgramaProduccion] AS c
LEFT JOIN dbo.[Planeacion_Releases] AS p ON p.[ReleaseID] = c.[ReleaseID]
UNION ALL
SELECT N'Planeacion_ProgramaProduccion.ReleaseDetalleID -> Planeacion_ReleaseDetalle.ReleaseDetalleID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[ReleaseDetalleID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[ReleaseDetalleID] IS NOT NULL AND p.[ReleaseDetalleID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Planeacion_ProgramaProduccion] AS c
LEFT JOIN dbo.[Planeacion_ReleaseDetalle] AS p ON p.[ReleaseDetalleID] = c.[ReleaseDetalleID]
UNION ALL
SELECT N'Produccion_Ejecucion.ProgramaProduccionID -> Planeacion_ProgramaProduccion.ProgramaProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Ejecucion] AS c
LEFT JOIN dbo.[Planeacion_ProgramaProduccion] AS p ON p.[ProgramaProduccionID] = c.[ProgramaProduccionID]
UNION ALL
SELECT N'Produccion_Ejecucion.SolicitudProduccionID -> SolicitudesProduccion.SolicitudProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Ejecucion] AS c
LEFT JOIN dbo.[SolicitudesProduccion] AS p ON p.[SolicitudProduccionID] = c.[SolicitudProduccionID]
UNION ALL
SELECT N'Produccion_Ejecucion.SolicitudProduccionDetalleID -> SolicitudesProduccionDetalle.SolicitudProduccionDetalleID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Ejecucion] AS c
LEFT JOIN dbo.[SolicitudesProduccionDetalle] AS p ON p.[SolicitudProduccionDetalleID] = c.[SolicitudProduccionDetalleID]
UNION ALL
SELECT N'Produccion_Cajas.EjecucionProduccionID -> Produccion_Ejecucion.EjecucionProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NOT NULL AND p.[EjecucionProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Cajas] AS c
LEFT JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'Produccion_Cajas.ProgramaProduccionID -> Planeacion_ProgramaProduccion.ProgramaProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Cajas] AS c
LEFT JOIN dbo.[Planeacion_ProgramaProduccion] AS p ON p.[ProgramaProduccionID] = c.[ProgramaProduccionID]
UNION ALL
SELECT N'Produccion_Cajas.SolicitudProduccionID -> SolicitudesProduccion.SolicitudProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Cajas] AS c
LEFT JOIN dbo.[SolicitudesProduccion] AS p ON p.[SolicitudProduccionID] = c.[SolicitudProduccionID]
UNION ALL
SELECT N'Produccion_Cajas.MovimientoPTID -> AlmacenPT_Movimientos.MovimientoID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[MovimientoPTID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[MovimientoPTID] IS NOT NULL AND p.[MovimientoID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Cajas] AS c
LEFT JOIN dbo.[AlmacenPT_Movimientos] AS p ON p.[MovimientoID] = c.[MovimientoPTID]
UNION ALL
SELECT N'Calidad_Inspecciones.EjecucionProduccionID -> Produccion_Ejecucion.EjecucionProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NOT NULL AND p.[EjecucionProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Calidad_Inspecciones] AS c
LEFT JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'AlmacenPT_Cajas.CajaProduccionID -> Produccion_Cajas.CajaProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[CajaProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[CajaProduccionID] IS NOT NULL AND p.[CajaProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[AlmacenPT_Cajas] AS c
LEFT JOIN dbo.[Produccion_Cajas] AS p ON p.[CajaProduccionID] = c.[CajaProduccionID]
UNION ALL
SELECT N'AlmacenPT_Movimientos.SolicitudProduccionID -> SolicitudesProduccion.SolicitudProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[AlmacenPT_Movimientos] AS c
LEFT JOIN dbo.[SolicitudesProduccion] AS p ON p.[SolicitudProduccionID] = c.[SolicitudProduccionID]
UNION ALL
SELECT N'AlmacenPT_Movimientos.SolicitudProduccionDetalleID -> SolicitudesProduccionDetalle.SolicitudProduccionDetalleID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[AlmacenPT_Movimientos] AS c
LEFT JOIN dbo.[SolicitudesProduccionDetalle] AS p ON p.[SolicitudProduccionDetalleID] = c.[SolicitudProduccionDetalleID]
UNION ALL
SELECT N'AlmacenMP_Movimientos.SolicitudProduccionID -> SolicitudesProduccion.SolicitudProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[AlmacenMP_Movimientos] AS c
LEFT JOIN dbo.[SolicitudesProduccion] AS p ON p.[SolicitudProduccionID] = c.[SolicitudProduccionID]
UNION ALL
SELECT N'AlmacenMP_Movimientos.SolicitudProduccionDetalleID -> SolicitudesProduccionDetalle.SolicitudProduccionDetalleID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[AlmacenMP_Movimientos] AS c
LEFT JOIN dbo.[SolicitudesProduccionDetalle] AS p ON p.[SolicitudProduccionDetalleID] = c.[SolicitudProduccionDetalleID]
UNION ALL
SELECT N'Produccion_DistribucionOperadores.OperadorID -> Persona.PersonaID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[OperadorID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[OperadorID] IS NOT NULL AND p.[PersonaID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_DistribucionOperadores] AS c
LEFT JOIN dbo.[Persona] AS p ON p.[PersonaID] = c.[OperadorID]
UNION ALL
SELECT N'Produccion_DistribucionOperadores.ProgramaProduccionID -> Planeacion_ProgramaProduccion.ProgramaProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_DistribucionOperadores] AS c
LEFT JOIN dbo.[Planeacion_ProgramaProduccion] AS p ON p.[ProgramaProduccionID] = c.[ProgramaProduccionID];

-- 2. Correspondencia entre las referencias redundantes.
SELECT N'Planeacion_ProgramaProduccion.SolicitudProduccionID vs SolicitudesProduccionDetalle.SolicitudProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NOT NULL
                            AND c.[SolicitudProduccionID] <> p.[SolicitudProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionID] IS NULL AND p.[SolicitudProduccionID] IS NOT NULL)
                            OR (c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Planeacion_ProgramaProduccion] AS c
JOIN dbo.[SolicitudesProduccionDetalle] AS p ON p.[SolicitudProduccionDetalleID] = c.[SolicitudProduccionDetalleID]
UNION ALL
SELECT N'Planeacion_ProgramaProduccion.ReleaseID vs Planeacion_ReleaseDetalle.ReleaseID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[ReleaseID] IS NOT NULL AND p.[ReleaseID] IS NOT NULL
                            AND c.[ReleaseID] <> p.[ReleaseID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[ReleaseID] IS NULL AND p.[ReleaseID] IS NOT NULL)
                            OR (c.[ReleaseID] IS NOT NULL AND p.[ReleaseID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Planeacion_ProgramaProduccion] AS c
JOIN dbo.[Planeacion_ReleaseDetalle] AS p ON p.[ReleaseDetalleID] = c.[ReleaseDetalleID]
UNION ALL
SELECT N'Produccion_Ejecucion.SolicitudProduccionID vs Planeacion_ProgramaProduccion.SolicitudProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NOT NULL
                            AND c.[SolicitudProduccionID] <> p.[SolicitudProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionID] IS NULL AND p.[SolicitudProduccionID] IS NOT NULL)
                            OR (c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Produccion_Ejecucion] AS c
JOIN dbo.[Planeacion_ProgramaProduccion] AS p ON p.[ProgramaProduccionID] = c.[ProgramaProduccionID]
UNION ALL
SELECT N'Produccion_Ejecucion.SolicitudProduccionDetalleID vs Planeacion_ProgramaProduccion.SolicitudProduccionDetalleID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NOT NULL
                            AND c.[SolicitudProduccionDetalleID] <> p.[SolicitudProduccionDetalleID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionDetalleID] IS NULL AND p.[SolicitudProduccionDetalleID] IS NOT NULL)
                            OR (c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Produccion_Ejecucion] AS c
JOIN dbo.[Planeacion_ProgramaProduccion] AS p ON p.[ProgramaProduccionID] = c.[ProgramaProduccionID]
UNION ALL
SELECT N'Produccion_Cajas.ProgramaProduccionID vs Produccion_Ejecucion.ProgramaProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NOT NULL
                            AND c.[ProgramaProduccionID] <> p.[ProgramaProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[ProgramaProduccionID] IS NULL AND p.[ProgramaProduccionID] IS NOT NULL)
                            OR (c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Produccion_Cajas] AS c
JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'Produccion_Cajas.SolicitudProduccionID vs Produccion_Ejecucion.SolicitudProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NOT NULL
                            AND c.[SolicitudProduccionID] <> p.[SolicitudProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionID] IS NULL AND p.[SolicitudProduccionID] IS NOT NULL)
                            OR (c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Produccion_Cajas] AS c
JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'Produccion_Cajas.SolicitudProduccionDetalleID vs Produccion_Ejecucion.SolicitudProduccionDetalleID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NOT NULL
                            AND c.[SolicitudProduccionDetalleID] <> p.[SolicitudProduccionDetalleID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionDetalleID] IS NULL AND p.[SolicitudProduccionDetalleID] IS NOT NULL)
                            OR (c.[SolicitudProduccionDetalleID] IS NOT NULL AND p.[SolicitudProduccionDetalleID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Produccion_Cajas] AS c
JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'Calidad_Inspecciones.ProgramaProduccionID vs Produccion_Ejecucion.ProgramaProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NOT NULL
                            AND c.[ProgramaProduccionID] <> p.[ProgramaProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[ProgramaProduccionID] IS NULL AND p.[ProgramaProduccionID] IS NOT NULL)
                            OR (c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Calidad_Inspecciones] AS c
JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'Calidad_Inspecciones.SolicitudProduccionID vs Produccion_Ejecucion.SolicitudProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NOT NULL
                            AND c.[SolicitudProduccionID] <> p.[SolicitudProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionID] IS NULL AND p.[SolicitudProduccionID] IS NOT NULL)
                            OR (c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[Calidad_Inspecciones] AS c
JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'AlmacenPT_Cajas.SolicitudProduccionID vs Produccion_Cajas.SolicitudProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NOT NULL
                            AND c.[SolicitudProduccionID] <> p.[SolicitudProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionID] IS NULL AND p.[SolicitudProduccionID] IS NOT NULL)
                            OR (c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[AlmacenPT_Cajas] AS c
JOIN dbo.[Produccion_Cajas] AS p ON p.[CajaProduccionID] = c.[CajaProduccionID]
UNION ALL
SELECT N'AlmacenMP_Movimientos.SolicitudProduccionID vs SolicitudesProduccionDetalle.SolicitudProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NOT NULL
                            AND c.[SolicitudProduccionID] <> p.[SolicitudProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionID] IS NULL AND p.[SolicitudProduccionID] IS NOT NULL)
                            OR (c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[AlmacenMP_Movimientos] AS c
JOIN dbo.[SolicitudesProduccionDetalle] AS p ON p.[SolicitudProduccionDetalleID] = c.[SolicitudProduccionDetalleID]
UNION ALL
SELECT N'AlmacenPT_Movimientos.SolicitudProduccionID vs SolicitudesProduccionDetalle.SolicitudProduccionID' AS Validacion,
       COUNT_BIG(*) AS Vinculados,
       COUNT_BIG(CASE WHEN c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NOT NULL
                            AND c.[SolicitudProduccionID] <> p.[SolicitudProduccionID] THEN 1 END) AS Discrepancias,
       COUNT_BIG(CASE WHEN (c.[SolicitudProduccionID] IS NULL AND p.[SolicitudProduccionID] IS NOT NULL)
                            OR (c.[SolicitudProduccionID] IS NOT NULL AND p.[SolicitudProduccionID] IS NULL) THEN 1 END) AS ReferenciaParcial
FROM dbo.[AlmacenPT_Movimientos] AS c
JOIN dbo.[SolicitudesProduccionDetalle] AS p ON p.[SolicitudProduccionDetalleID] = c.[SolicitudProduccionDetalleID];

-- 3. Llaves foraneas existentes: comprobar habilitacion y confianza.
SELECT OBJECT_NAME(fk.parent_object_id) AS TablaHija,
       COL_NAME(fc.parent_object_id, fc.parent_column_id) AS ColumnaHija,
       OBJECT_NAME(fk.referenced_object_id) AS TablaPadre,
       COL_NAME(fc.referenced_object_id, fc.referenced_column_id) AS ColumnaPadre,
       fk.name AS Restriccion, fk.is_disabled, fk.is_not_trusted,
       fk.delete_referential_action_desc AS AlEliminar,
       fk.update_referential_action_desc AS AlActualizar
FROM sys.foreign_keys fk
JOIN sys.foreign_key_columns fc ON fc.constraint_object_id = fk.object_id
WHERE fk.parent_object_id IN (
 OBJECT_ID(N'dbo.Planeacion_ProgramaProduccion'),
 OBJECT_ID(N'dbo.Produccion_Ejecucion'),
 OBJECT_ID(N'dbo.Produccion_Cajas'),
 OBJECT_ID(N'dbo.Calidad_Inspecciones'),
 OBJECT_ID(N'dbo.AlmacenPT_Cajas'),
 OBJECT_ID(N'dbo.AlmacenPT_Movimientos'),
 OBJECT_ID(N'dbo.AlmacenMP_Movimientos'),
 OBJECT_ID(N'dbo.Produccion_DistribucionOperadores')
)
ORDER BY TablaHija, Restriccion, fc.constraint_column_id;
