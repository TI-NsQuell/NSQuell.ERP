/*
 NSQ - diagnostico de liberacion LH/RH. SOLO LECTURA, SOLO ERP_TEST.
 @Grupo NULL muestra los grupos activos; especificar grupo si se conoce.
 No presupone que los IDs de PROD existan en TEST.
*/
SET NOCOUNT ON;
IF DB_NAME()<>N'ERP_QUELL' OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'')<>N'ERP_TEST'
    THROW 51000,'Conectese a ERP_QUELL de ERP_TEST.',1;
DECLARE @Grupo int = NULL;

SELECT pp.ProgramaProduccionID,pp.NumeroParte,pp.MaquinaID,pp.MoldeID,
       pp.FechaInicioProgramada AS InicioVigente,pp.FechaFinProgramada AS FinVigente,
       e.EjecucionProduccionID,e.EstatusID AS EstatusEjecucion,
       ci.InspeccionID,ci.Estado,ci.Liberado,ci.ResultadoCalidad,ci.Etiqueta,
       ci.ConfiguracionInvalidada,ci.MotivoInvalidacion,ci.FechaFinProgramada AS FinInspeccion,
       ci.FechaInicioProgramada AS InicioInspeccion,ci.RequiereReliberacion,
       ci.ChecklistValidado,c.EstatusID AS EstatusChecklist,
       ci.FechaAutorizacionPrearranque,ci.FechaLiberacionProduccion,
       intento.NumeroIntento,intento.Resultado AS ResultadoIntento,
       intento.CincoDisparosSegregados,intento.CantidadDisparosPresentados,
       intento.ValidacionDimensional,intento.ValidacionApariencia,intento.ValidacionGauge,intento.ValidacionConductividad,
       rel.Resultado AS ResultadoReliberacion,rel.ParoID,
       hist.EstadoAnterior AS EstadoAntesInvalidacion
FROM dbo.Planeacion_ProgramaProduccion pp
OUTER APPLY (SELECT TOP(1) x.EjecucionProduccionID,x.EstatusID FROM dbo.Produccion_Ejecucion x
    WHERE x.ProgramaProduccionID=pp.ProgramaProduccionID AND x.Activo=1 AND x.EstatusID NOT IN(9,99)
    ORDER BY x.EjecucionProduccionID DESC) e
OUTER APPLY (SELECT TOP(1) x.* FROM dbo.Calidad_Inspecciones x
    WHERE x.ProgramaProduccionID=pp.ProgramaProduccionID AND x.EjecucionProduccionID=e.EjecucionProduccionID
    ORDER BY x.InspeccionID DESC) ci
LEFT JOIN dbo.Produccion_ChecklistArranque c ON c.ChecklistArranqueID=ci.ChecklistArranqueID AND c.Activo=1
OUTER APPLY (SELECT TOP(1) x.* FROM dbo.Calidad_PrimerasPiezasIntentos x
    WHERE x.InspeccionID=ci.InspeccionID AND x.Activo=1 ORDER BY x.NumeroIntento DESC,x.FechaInicio DESC) intento
OUTER APPLY (SELECT TOP(1) x.Resultado,x.ParoID FROM dbo.Calidad_Reliberaciones x
    WHERE x.InspeccionID=ci.InspeccionID AND x.Activo=1 ORDER BY x.NumeroReliberacion DESC,x.ReliberacionID DESC) rel
OUTER APPLY (SELECT TOP(1) x.EstadoAnterior FROM dbo.Calidad_InspeccionHistorial x
    WHERE x.InspeccionID=ci.InspeccionID AND x.Movimiento=N'CONFIGURACION_INVALIDADA'
    ORDER BY x.FechaMovimiento DESC,x.HistorialID DESC) hist
WHERE pp.Activo=1 AND pp.Observaciones LIKE N'%NSQ_LHRH_PAIR:%'
  AND (@Grupo IS NULL OR pp.Observaciones LIKE N'%NSQ_LHRH_PAIR:'+CONVERT(nvarchar(20),@Grupo)+N';%')
ORDER BY pp.MaquinaID,pp.FechaInicioProgramada,pp.ProgramaProduccionID;
