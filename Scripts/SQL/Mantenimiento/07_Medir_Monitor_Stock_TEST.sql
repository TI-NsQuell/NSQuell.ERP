/*
 NSQ - Medicion del monitor de stock exclusivamente ERP_TEST, solo lectura.
 Query Store agrega por intervalos. Se incluyen intervalos totalmente
 comprendidos en la ventana, para no sumar ejecuciones previas al cambio.
 Cambiar @Desde y @Hasta a una ventana representativa si se desea.
 No limpia Query Store ni modifica configuracion.
*/
SET NOCOUNT ON;
IF DB_NAME() <> N'ERP_QUELL'
   OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'') <> N'ERP_TEST'
    THROW 51000, 'Conectese a ERP_QUELL de ERP_TEST.', 1;

DECLARE @Hasta datetimeoffset = SYSDATETIMEOFFSET();
DECLARE @Desde datetimeoffset = DATEADD(HOUR,-4,@Hasta);

SELECT @Desde AS Desde, @Hasta AS Hasta,
       actual_state_desc, interval_length_minutes
FROM sys.database_query_store_options;

SELECT i.start_time AS InicioIntervalo, i.end_time AS FinIntervalo,
       q.query_id AS ConsultaID,
       SUM(rs.count_executions) AS Ejecuciones,
       CAST(SUM(rs.avg_duration*rs.count_executions)/NULLIF(SUM(rs.count_executions),0)/1000.0 AS decimal(19,2)) AS PromedioMs,
       CAST(SUM(rs.avg_duration*rs.count_executions)/1000.0 AS decimal(19,2)) AS TiempoTotalMs,
       CAST(SUM(rs.avg_logical_io_reads*rs.count_executions)/NULLIF(SUM(rs.count_executions),0) AS decimal(19,2)) AS LecturasPromedio
FROM sys.query_store_query q
JOIN sys.query_store_plan p ON p.query_id=q.query_id
JOIN sys.query_store_runtime_stats rs ON rs.plan_id=p.plan_id
JOIN sys.query_store_runtime_stats_interval i ON i.runtime_stats_interval_id=rs.runtime_stats_interval_id
WHERE q.object_id=OBJECT_ID(N'dbo.usp_NSQ_AlmacenStockAlertasV1')
  AND rs.execution_type=0
  AND i.start_time>=@Desde AND i.end_time<=@Hasta
GROUP BY i.start_time,i.end_time,q.query_id
ORDER BY i.start_time,TiempoTotalMs DESC;
