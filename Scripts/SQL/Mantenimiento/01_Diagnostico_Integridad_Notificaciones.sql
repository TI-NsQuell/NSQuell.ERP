/*
 NSQ - Diagnostico de integridad y rendimiento. SOLO LECTURA.
 Compatible con la estructura de ERP_QUELL exportada el 30/11/2026.
 No corrige datos, no agrega restricciones, no muestra datos personales.
*/
SET NOCOUNT ON;
IF DB_NAME() <> N'ERP_QUELL'
    THROW 51000, 'Seleccione ERP_QUELL antes de ejecutar.', 1;

SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ServerName')) AS Servidor,
       DB_NAME() AS BaseDatos, SYSUTCDATETIME() AS FechaUtc;

SELECT N'Programa -> OF' AS Relacion, COUNT_BIG(*) AS Huerfanos
FROM dbo.Planeacion_ProgramaProduccion p
LEFT JOIN dbo.SolicitudesProduccion o ON o.SolicitudProduccionID = p.SolicitudProduccionID
WHERE p.SolicitudProduccionID IS NOT NULL AND o.SolicitudProduccionID IS NULL
UNION ALL
SELECT N'Programa -> Detalle OF', COUNT_BIG(*)
FROM dbo.Planeacion_ProgramaProduccion p
LEFT JOIN dbo.SolicitudesProduccionDetalle d ON d.SolicitudProduccionDetalleID = p.SolicitudProduccionDetalleID
WHERE p.SolicitudProduccionDetalleID IS NOT NULL AND d.SolicitudProduccionDetalleID IS NULL
UNION ALL
SELECT N'Ejecucion -> Programa', COUNT_BIG(*)
FROM dbo.Produccion_Ejecucion e
LEFT JOIN dbo.Planeacion_ProgramaProduccion p ON p.ProgramaProduccionID = e.ProgramaProduccionID
WHERE e.ProgramaProduccionID IS NOT NULL AND p.ProgramaProduccionID IS NULL
UNION ALL
SELECT N'Caja -> Ejecucion', COUNT_BIG(*)
FROM dbo.Produccion_Cajas c
LEFT JOIN dbo.Produccion_Ejecucion e ON e.EjecucionProduccionID = c.EjecucionProduccionID
WHERE c.EjecucionProduccionID IS NOT NULL AND e.EjecucionProduccionID IS NULL
UNION ALL
SELECT N'Distribucion -> Programa', COUNT_BIG(*)
FROM dbo.Produccion_DistribucionOperadores d
LEFT JOIN dbo.Planeacion_ProgramaProduccion p ON p.ProgramaProduccionID = d.ProgramaProduccionID
WHERE d.ProgramaProduccionID IS NOT NULL AND p.ProgramaProduccionID IS NULL
UNION ALL
SELECT N'Distribucion -> Persona', COUNT_BIG(*)
FROM dbo.Produccion_DistribucionOperadores d
LEFT JOIN dbo.Persona p ON p.PersonaID = d.OperadorID
WHERE d.OperadorID IS NOT NULL AND p.PersonaID IS NULL
UNION ALL
SELECT N'Lectura -> Notificacion', COUNT_BIG(*)
FROM dbo.NotificacionLecturas l
LEFT JOIN dbo.Notificaciones n ON n.Id = l.NotificacionId
WHERE n.Id IS NULL
UNION ALL
SELECT N'Empresa de aviso -> Notificacion', COUNT_BIG(*)
FROM dbo.NotificacionEmpresas ne
LEFT JOIN dbo.Notificaciones n ON n.Id = ne.NotificacionId
WHERE n.Id IS NULL;

-- No corregir automaticamente: validar primero los casos historicos.
SELECT N'Programa OF diferente de la OF de su detalle' AS Validacion, COUNT_BIG(*) AS Casos
FROM dbo.Planeacion_ProgramaProduccion p
JOIN dbo.SolicitudesProduccionDetalle d ON d.SolicitudProduccionDetalleID = p.SolicitudProduccionDetalleID
WHERE p.SolicitudProduccionID IS NOT NULL AND d.SolicitudProduccionID <> p.SolicitudProduccionID
UNION ALL
SELECT N'Ejecucion OF diferente de la OF del programa', COUNT_BIG(*)
FROM dbo.Produccion_Ejecucion e
JOIN dbo.Planeacion_ProgramaProduccion p ON p.ProgramaProduccionID = e.ProgramaProduccionID
WHERE e.SolicitudProduccionID IS NOT NULL AND p.SolicitudProduccionID IS NOT NULL
  AND e.SolicitudProduccionID <> p.SolicitudProduccionID;

DECLARE @Ahora datetime = GETUTCDATE();
SELECT COUNT_BIG(*) AS Total,
       SUM(CONVERT(bigint, CASE WHEN FechaEliminacion IS NULL AND FechaExpiracion > @Ahora THEN 1 ELSE 0 END)) AS Vigentes,
       SUM(CONVERT(bigint, CASE WHEN FechaExpiracion <= @Ahora THEN 1 ELSE 0 END)) AS Vencidas,
       SUM(CONVERT(bigint, CASE WHEN UsuarioId IS NOT NULL AND EmpresaId IS NOT NULL THEN 1 ELSE 0 END)) AS PersonalesConEmpresa
FROM dbo.Notificaciones;

SELECT COUNT_BIG(*) AS ParesDuplicados
FROM (SELECT NotificacionId, UsuarioId FROM dbo.NotificacionLecturas
      GROUP BY NotificacionId, UsuarioId HAVING COUNT_BIG(*) > 1) AS d;

SELECT OBJECT_SCHEMA_NAME(i.object_id) AS Esquema, OBJECT_NAME(i.object_id) AS Tabla,
       i.name AS Indice, i.is_unique, i.has_filter, i.filter_definition, i.is_disabled,
       ic.key_ordinal, ic.is_included_column, c.name AS Columna
FROM sys.indexes i
LEFT JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
LEFT JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
WHERE i.object_id IN (OBJECT_ID(N'dbo.Notificaciones'), OBJECT_ID(N'dbo.NotificacionLecturas'),
                      OBJECT_ID(N'dbo.NotificacionEmpresas'))
ORDER BY Tabla, Indice, ic.key_ordinal, ic.index_column_id;
