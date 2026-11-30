/*
 NSQ - Inventario de indices para las lecturas optimizadas. SOLO LECTURA.
 Consultar en ERP_TEST primero. No activa Query Store ni modifica indices.
 Las filas son aproximaciones de metadatos; no son tiempos medidos.
*/
SET NOCOUNT ON;
IF DB_NAME() <> N'ERP_QUELL'
    THROW 51000, 'Seleccione ERP_QUELL antes de ejecutar.', 1;

SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) AS Servidor,
       DB_NAME() AS BaseDatos,
       compatibility_level AS Compatibilidad,
       SYSUTCDATETIME() AS FechaUtc
FROM sys.databases WHERE database_id = DB_ID();

;WITH Tablas AS (
    SELECT t.object_id, t.name AS Tabla
    FROM sys.tables t
    WHERE t.schema_id=SCHEMA_ID(N'dbo') AND t.name IN (
      N'Produccion_RegistroHora',N'Produccion_RegistroHoraSegmentos',
      N'Produccion_RegistroHoraAjustesProduccion',N'Produccion_TiempoExtra',
      N'Planeacion_ProgramaProduccion',N'Planeacion_ProgramaOperadores',
      N'Produccion_PersonalTurnoCobertura',N'Produccion_DistribucionOperadores',
      N'Produccion_OperadorExcepciones',N'Produccion_ProgramaPersonalAsignaciones',
      N'RRHH_Turnos',N'Persona',N'SubMenus',N'PermisosPorRol')
)
SELECT t.Tabla, SUM(CONVERT(bigint,p.rows)) AS FilasAproximadas
FROM Tablas t
LEFT JOIN sys.partitions p ON p.object_id=t.object_id AND p.index_id IN (0,1)
GROUP BY t.Tabla ORDER BY t.Tabla;

SELECT t.name AS Tabla, i.name AS Indice, i.type_desc AS Tipo,
       i.is_unique, i.is_disabled, i.has_filter, i.filter_definition,
       c.name AS Columna, ic.key_ordinal, ic.is_included_column, ic.is_descending_key
FROM sys.tables t
JOIN sys.indexes i ON i.object_id=t.object_id AND i.index_id>0
JOIN sys.index_columns ic ON ic.object_id=i.object_id AND ic.index_id=i.index_id
JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
WHERE t.schema_id=SCHEMA_ID(N'dbo') AND t.name IN (
      N'Produccion_RegistroHora',N'Produccion_RegistroHoraSegmentos',
      N'Produccion_RegistroHoraAjustesProduccion',N'Produccion_TiempoExtra',
      N'Planeacion_ProgramaProduccion',N'Planeacion_ProgramaOperadores',
      N'Produccion_PersonalTurnoCobertura',N'Produccion_DistribucionOperadores',
      N'Produccion_OperadorExcepciones',N'Produccion_ProgramaPersonalAsignaciones',
      N'RRHH_Turnos',N'Persona',N'SubMenus',N'PermisosPorRol')
ORDER BY t.name,i.name,ic.key_ordinal,ic.index_column_id;

SELECT actual_state_desc, desired_state_desc
FROM sys.database_query_store_options;
