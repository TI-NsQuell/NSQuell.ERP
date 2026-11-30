using ERP.NSQuell.Models;
using ERP.NSQuell.Servicios.Planeacion;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using static ERP.NSQuell.Models.ProduccionEjecucionVm;


namespace ERP.NSQuell.Controllers
{
    public sealed partial class ProduccionController
    {
        [HttpGet]
        public async Task<IActionResult> Index(string? busqueda = null, int? maquinaId = null, int? estatusId = null, DateTime? fechaDesde = null, DateTime? fechaHasta = null)
        {
            if (!UsuarioEnSesion())
                return RedirectToAction("Login", "Login");

            var vm = new ProduccionBandejaVm
            {
                Busqueda = string.IsNullOrWhiteSpace(busqueda) ? null : busqueda.Trim(),
                MaquinaID = maquinaId,
                EstatusID = estatusId,
                FechaDesde = fechaDesde,
                FechaHasta = fechaHasta
            };

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync();

            // NSQ_PREPARACION_MOLDE_INDEX_V1
            ViewBag.EstadosCambioMolde =
                await ObtenerEstadosCambioMoldeBandejaAsync(cn);

            vm.Maquinas = await CargarMaquinasAsync(cn);
            vm.Estatus = await CargarEstatusProduccionAsync(cn);
            ViewBag.OperadoresProduccion = await CargarOperadoresProduccionAsync(cn);

            vm.ProgramasDisponibles = await ObtenerProgramasDisponiblesAsync(busqueda, maquinaId, fechaDesde, fechaHasta, cn);

      
            var contextoPersonal = new ContextoLecturaPersonalBandeja();
            var momentoBandeja = DateTime.Now;
            foreach (var programa in vm.ProgramasDisponibles)
            {
                if (programa.ProgramaProduccionID <= 0)
                    continue;

                var personalProgramado =
                    await ObtenerPersonalProgramadoProduccionAsync(
                        programa.ProgramaProduccionID,
                        momentoBandeja,
                        programa.FechaInicioProgramada,
                        cn,
                        null,
                        contextoPersonal);

                if (personalProgramado?.OperadorID is int operadorProgramadoId &&
                    operadorProgramadoId > 0)
                {
                    programa.OperadorSugeridoID = operadorProgramadoId;
                    programa.OperadorSugeridoNombre =
                        string.IsNullOrWhiteSpace(personalProgramado.OperadorNombre)
                            ? programa.OperadorSugeridoNombre
                            : personalProgramado.OperadorNombre.Trim();

                    programa.TurnoSugeridoNombre =
                        string.IsNullOrWhiteSpace(personalProgramado.TurnoNombre)
                            ? programa.TurnoSugeridoNombre
                            : personalProgramado.TurnoNombre.Trim();

                }
            }
      

            var ahora = DateTime.Now;
            var limiteProximos = ahora.AddMinutes(15);
            var maquinasOcupadas = await ObtenerMaquinasOcupadasAsync(cn);
            ViewBag.MaquinasOcupadas = maquinasOcupadas;

            vm.ProximosAIniciar = vm.ProgramasDisponibles
                .Where(x => x.PuedeIniciar &&
                            x.MaquinaID.HasValue &&
                            x.FechaInicioProgramada.HasValue &&
                            x.FechaInicioProgramada.Value <= limiteProximos)
                .OrderBy(x => x.FechaInicioProgramada)
                .ThenBy(x => x.MaquinaCodigo)
                .ThenBy(x => x.ProgramaProduccionID)
                .ToList();

            await EnriquecerProximosLhRhAsync(vm.ProximosAIniciar, cn);

            try
            {
                vm.AlertasReprogramacion = await ObtenerAlertasReprogramacionProduccionAsync(maquinaId, cn);
            }
            catch (Exception ex)
            {
                vm.AlertasReprogramacion = new List<ProduccionAlertaReprogramacionVm>();
                ViewBag.ErrorAlertasReprogramacion = "No fue posible consultar los movimientos recientes: " + ex.Message;
            }

            vm.Ejecuciones = await ObtenerEjecucionesPanelAsync(estatusId, maquinaId, busqueda, fechaDesde, fechaHasta, cn);

            return View(vm);
        }

        private async Task<List<ProduccionProgramaDisponibleVm>> ObtenerProgramasDisponiblesAsync(
     string? busqueda,
     int? maquinaId,
     DateTime? fechaDesde,
     DateTime? fechaHasta,
     SqlConnection cn)
        {
            var lista = new List<ProduccionProgramaDisponibleVm>();
            const string sql = @"
SELECT
    pp.ProgramaProduccionID,
    pp.SolicitudProduccionID,
    pp.SolicitudProduccionDetalleID,
    pp.ReleaseDetalleID,
    rd.ReleaseID,
    s.FolioSolicitud,
    s.NumeroOFRecibida,
    pp.MaquinaID,
    COALESCE(NULLIF(pp.MaquinaCodigo,N''),maq.Codigo) AS MaquinaCodigo,
    COALESCE(NULLIF(pp.MaquinaNombre,N''),maq.Nombre) AS MaquinaNombre,
    pp.ParteID,
    pp.NumeroParte,
    pp.ReferenciaSAP,
    pp.DesignacionDescripcionSAP AS DescripcionParte,
    pp.MoldeID,
    pp.MoldeCodigo,
    CONVERT(INT,ISNULL(pp.CantidadProgramada,0)) AS CantidadProgramada,
    pp.FechaInicioProgramada,
    pp.FechaFinProgramada,
    ISNULL(pp.SecuenciaMaquina,999999) AS SecuenciaMaquina,
    ISNULL(pp.EstatusID,1) AS EstatusID,
    escala.OperadorSugeridoID,
    escala.OperadorSugeridoNombre,
    escala.TurnoSugeridoNombre,
    escala.TurnoSugeridoColor,
    escala.EscalaAsignacionID
FROM dbo.Planeacion_ProgramaProduccion pp
INNER JOIN dbo.SolicitudesProduccion s
    ON s.SolicitudProduccionID=pp.SolicitudProduccionID
   AND s.Activo=1
LEFT JOIN dbo.Planeacion_ReleaseDetalle rd
    ON rd.ReleaseDetalleID=pp.ReleaseDetalleID
LEFT JOIN dbo.ERP_Maquinas maq
    ON maq.MaquinaID=pp.MaquinaID
OUTER APPLY
(
    SELECT TOP (1)
        a.AsignacionID AS EscalaAsignacionID,
        a.PersonalID AS OperadorSugeridoID,
        LTRIM(RTRIM(
            ISNULL(p.Nombre,N'')+N' '+
            ISNULL(p.ApellidoPaterno,N'')+N' '+
            ISNULL(p.ApellidoMaterno,N'')
        )) AS OperadorSugeridoNombre,
        et.Nombre AS TurnoSugeridoNombre,
        et.Color AS TurnoSugeridoColor
    FROM dbo.RRHH_EscalaAsignaciones a
    INNER JOIN dbo.RRHH_EscalasPersonal esc
        ON esc.EscalaID=a.EscalaID
       AND esc.Activo=1
       AND esc.Estado=N'Publicada'
    INNER JOIN dbo.Persona p
        ON p.PersonaID=a.PersonalID
       AND ISNULL(p.EsColaboradorActivo,1)=1
    INNER JOIN dbo.RRHH_EscalaTurnos et
        ON et.EscalaID=a.EscalaID
       AND et.EscalaTurnoID=a.EscalaTurnoID
    WHERE pp.MaquinaID IS NOT NULL
      AND pp.FechaInicioProgramada IS NOT NULL
      AND a.Activo=1
      AND a.MaquinaID=pp.MaquinaID
      AND CAST(pp.FechaInicioProgramada AS date)>=CAST(a.FechaInicio AS date)
      AND CAST(pp.FechaInicioProgramada AS date)<=CAST(a.FechaFin AS date)
      AND
      (
            ISNULL(et.EsFlexible,0)=1
         OR et.HoraInicio IS NULL
         OR et.HoraFin IS NULL
         OR
         (
                ISNULL(et.CruzaDiaSiguiente,0)=0
            AND CAST(pp.FechaInicioProgramada AS time)>=et.HoraInicio
            AND CAST(pp.FechaInicioProgramada AS time)<et.HoraFin
         )
         OR
         (
                ISNULL(et.CruzaDiaSiguiente,0)=1
            AND
            (
                   CAST(pp.FechaInicioProgramada AS time)>=et.HoraInicio
                OR CAST(pp.FechaInicioProgramada AS time)<et.HoraFin
            )
         )
      )
      AND NOT EXISTS
      (
          SELECT 1
          FROM dbo.RRHH_NovedadesPersonal n
          WHERE n.EscalaID=a.EscalaID
            AND n.PersonalID=a.PersonalID
            AND n.Activo=1
            AND n.TipoNovedad IN(N'Baja',N'Incapacidad',N'Vacaciones')
            AND CAST(pp.FechaInicioProgramada AS date)>=CAST(n.FechaInicio AS date)
            AND CAST(pp.FechaInicioProgramada AS date)<=CAST(ISNULL(n.FechaFin,n.FechaInicio) AS date)
      )
    ORDER BY et.Orden,a.AsignacionID DESC
) escala
WHERE pp.Activo=1
  AND pp.SolicitudProduccionID IS NOT NULL
  AND pp.SolicitudProduccionID>0
  AND pp.SolicitudProduccionDetalleID IS NOT NULL
  AND pp.SolicitudProduccionDetalleID>0
  AND ISNULL(pp.EstatusID,1) NOT IN(3,4,5,9,99)
  AND NOT EXISTS
  (
      SELECT 1
      FROM dbo.Produccion_Ejecucion e
      WHERE e.ProgramaProduccionID=pp.ProgramaProduccionID
        AND e.Activo=1
        AND e.EstatusID NOT IN(9,99)
  )
  AND (@MaquinaID IS NULL OR pp.MaquinaID=@MaquinaID)
  AND (@FechaDesde IS NULL OR CONVERT(date,pp.FechaInicioProgramada)>=@FechaDesde)
  AND (@FechaHasta IS NULL OR CONVERT(date,pp.FechaInicioProgramada)<=@FechaHasta)
  AND
  (
        @Busqueda IS NULL
     OR CONVERT(NVARCHAR(30),pp.ProgramaProduccionID) LIKE N'%'+@Busqueda+N'%'
     OR s.FolioSolicitud LIKE N'%'+@Busqueda+N'%'
     OR s.NumeroOFRecibida LIKE N'%'+@Busqueda+N'%'
     OR pp.NumeroParte LIKE N'%'+@Busqueda+N'%'
     OR pp.ReferenciaSAP LIKE N'%'+@Busqueda+N'%'
     OR pp.DesignacionDescripcionSAP LIKE N'%'+@Busqueda+N'%'
     OR pp.MaquinaCodigo LIKE N'%'+@Busqueda+N'%'
     OR pp.MaquinaNombre LIKE N'%'+@Busqueda+N'%'
     OR pp.MoldeCodigo LIKE N'%'+@Busqueda+N'%'
     OR escala.OperadorSugeridoNombre LIKE N'%'+@Busqueda+N'%'
  )
ORDER BY
    COALESCE(NULLIF(pp.MaquinaCodigo,N''),maq.Codigo),
    pp.FechaInicioProgramada,
    ISNULL(pp.SecuenciaMaquina,999999),
    pp.ProgramaProduccionID;";
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.Add("@MaquinaID", SqlDbType.Int).Value = (object?)maquinaId ?? DBNull.Value;
            cmd.Parameters.Add("@FechaDesde", SqlDbType.Date).Value = (object?)fechaDesde?.Date ?? DBNull.Value;
            cmd.Parameters.Add("@FechaHasta", SqlDbType.Date).Value = (object?)fechaHasta?.Date ?? DBNull.Value;
            cmd.Parameters.Add("@Busqueda", SqlDbType.NVarChar, 200).Value = string.IsNullOrWhiteSpace(busqueda) ? DBNull.Value : busqueda.Trim();
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync())
            {
                lista.Add(new ProduccionProgramaDisponibleVm
                {
                    ProgramaProduccionID = Entero(rd, "ProgramaProduccionID"),
                    SolicitudProduccionID = NullableEntero(rd, "SolicitudProduccionID"),
                    SolicitudProduccionDetalleID = NullableEntero(rd, "SolicitudProduccionDetalleID"),
                    ReleaseID = NullableEntero(rd, "ReleaseID"),
                    ReleaseDetalleID = NullableEntero(rd, "ReleaseDetalleID"),
                    FolioSolicitud = TextoNullable(rd, "FolioSolicitud"),
                    NumeroOFRecibida = TextoNullable(rd, "NumeroOFRecibida"),
                    MaquinaID = NullableEntero(rd, "MaquinaID"),
                    MaquinaCodigo = TextoNullable(rd, "MaquinaCodigo"),
                    MaquinaNombre = TextoNullable(rd, "MaquinaNombre"),
                    ParteID = NullableEntero(rd, "ParteID"),
                    NumeroParte = TextoNullable(rd, "NumeroParte"),
                    ReferenciaSAP = TextoNullable(rd, "ReferenciaSAP"),
                    DescripcionParte = TextoNullable(rd, "DescripcionParte"),
                    MoldeID = NullableEntero(rd, "MoldeID"),
                    MoldeCodigo = TextoNullable(rd, "MoldeCodigo"),
                    CantidadProgramada = NullableEntero(rd, "CantidadProgramada"),
                    FechaInicioProgramada = NullableFecha(rd, "FechaInicioProgramada"),
                    FechaFinProgramada = NullableFecha(rd, "FechaFinProgramada"),
                    EstatusID = Entero(rd, "EstatusID"),
                    OperadorSugeridoID = NullableEntero(rd, "OperadorSugeridoID"),
                    OperadorSugeridoNombre = TextoNullable(rd, "OperadorSugeridoNombre"),
                    TurnoSugeridoNombre = TextoNullable(rd, "TurnoSugeridoNombre"),
                    TurnoSugeridoColor = TextoNullable(rd, "TurnoSugeridoColor"),
                    EscalaAsignacionID = NullableEntero(rd, "EscalaAsignacionID")
                });
            }
            return lista;
        }

        [HttpGet]
        public async Task<IActionResult> PanelCola(
    int? maquinaId = null,
    string? busqueda = null,
    DateTime? fechaDesde = null,
    DateTime? fechaHasta = null)
        {
            if (!UsuarioEnSesion())
            {
                return Unauthorized();
            }

     

            var vm =
                new ProduccionBandejaVm
                {
                    Busqueda =
                        string.IsNullOrWhiteSpace(busqueda)
                            ? null
                            : busqueda.Trim(),

                    MaquinaID =
                        maquinaId,

                    FechaDesde =
                        fechaDesde,

                    FechaHasta =
                        fechaHasta
                };

            await using var cn =
                new SqlConnection(
                    ConnectionString);

            await cn.OpenAsync();

        
            vm.Maquinas =
                await CargarMaquinasAsync(
                    cn);

     
            vm.ProgramasDisponibles =
                await ObtenerProgramasDisponiblesAsync(
                    busqueda,
                    null,
                    fechaDesde,
                    fechaHasta,
                    cn);

           
            vm.MaquinaID =
                maquinaId;

            ViewBag.OperadoresProduccion =
                await CargarOperadoresProduccionAsync(
                    cn);

            return PartialView(
                "_Cola",
                vm);
        }

        [HttpGet]
        public async Task<IActionResult> PanelEjecuciones(int? estatusId = null, int? maquinaId = null, string? busqueda = null, DateTime? fechaDesde = null, DateTime? fechaHasta = null)
        {
            if (!UsuarioEnSesion())
                return Unauthorized();

            var vm = new ProduccionBandejaVm
            {
                Busqueda = string.IsNullOrWhiteSpace(busqueda) ? null : busqueda.Trim(),
                MaquinaID = maquinaId,
                EstatusID = estatusId,
                FechaDesde = fechaDesde,
                FechaHasta = fechaHasta
            };

            await using var cn = new SqlConnection(ConnectionString);
            await cn.OpenAsync();

            vm.Maquinas = await CargarMaquinasAsync(cn);
            vm.Estatus = await CargarEstatusProduccionAsync(cn);
            vm.Ejecuciones = await ObtenerEjecucionesPanelAsync(estatusId, maquinaId, busqueda, fechaDesde, fechaHasta, cn);

            return PartialView("_Ejecuciones", vm);
        }

        private async Task<List<ProduccionEjecucionVm>> ObtenerEjecucionesPanelAsync(int? estatusId, int? maquinaId, string? busqueda, DateTime? fechaDesde, DateTime? fechaHasta, SqlConnection cn)
        {
            var lista = new List<ProduccionEjecucionVm>();
            const string sql = @"
SELECT
    e.EjecucionProduccionID,
    e.ProgramaProduccionID,
    e.SolicitudProduccionID,
    e.SolicitudProduccionDetalleID,
    e.ReleaseID,
    e.ReleaseDetalleID,
    s.FolioSolicitud,
    s.NumeroOFRecibida,
    e.MaquinaID,
    e.MaquinaCodigo,
    e.MaquinaNombre,
    e.ParteID,
    e.NumeroParte,
    e.ReferenciaSAP,
    e.DescripcionParte,
    e.MoldeID,
    e.MoldeCodigo,
    ISNULL(e.EsCambioMolde,0) AS EsCambioMolde,
    e.OperadorID,
    e.OperadorNombre,
    e.OperadorAuxiliarID,
    e.OperadorAuxiliarNombre,
    ISNULL(e.OperadoresModificadosManual,0) AS OperadoresModificadosManual,
    e.MotivoCambioOperadores,
    e.FechaInicioReal,
    e.FechaFinReal,
    e.FechaLiberacionMaquina,
    e.UsuarioLiberacionMaquinaID,
    e.ObservacionesLiberacionMaquina,
    e.CantidadPlaneada,
    ISNULL(e.CantidadOKTotal,0) AS CantidadOKTotal,
    ISNULL(e.CantidadSospechosaTotal,0) AS CantidadSospechosaTotal,
    ISNULL(e.CantidadScrapTotal,0) AS CantidadScrapTotal,
    e.EstatusID,
    e.Observaciones,
    e.UsuarioCreacionID,
    e.FechaCreacion,
    e.UsuarioModificacionID,
    e.FechaModificacion,
    e.Activo,
    ci.InspeccionID AS InspeccionCalidadID,
    ci.Estado AS EstadoCalidad,
    ci.ResultadoCalidad,
    ci.Etiqueta AS EtiquetaCalidad,
    CAST(ISNULL(ci.Liberado,0) AS BIT) AS CalidadLiberado,
    CAST(ISNULL(ci.RequiereReliberacion,0) AS BIT) AS RequiereReliberacion,
    CAST(ISNULL(ci.ConfiguracionInvalidada,0) AS BIT) AS ConfiguracionCalidadInvalidada,
    ci.FechaNotificacionCalidad,
    histArranque.FechaMovimiento AS FechaAutorizacionPrearranque,
    histLiberacion.FechaMovimiento AS FechaLiberacionProduccion,
    CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(rel.Resultado,N''))))=N'AUTORIZADA' AND confirmacionReinicio.FechaMovimiento IS NOT NULL THEN NULL ELSE rel.ReliberacionID END AS ReliberacionID,
    CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(rel.Resultado,N''))))=N'AUTORIZADA' AND confirmacionReinicio.FechaMovimiento IS NOT NULL THEN NULL ELSE rel.NumeroReliberacion END AS NumeroReliberacion,
    CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(rel.Resultado,N''))))=N'AUTORIZADA' AND confirmacionReinicio.FechaMovimiento IS NOT NULL THEN NULL ELSE rel.Resultado END AS ResultadoReliberacion,
    CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(rel.Resultado,N''))))=N'AUTORIZADA' AND confirmacionReinicio.FechaMovimiento IS NOT NULL THEN NULL ELSE rel.FechaSolicitud END AS FechaSolicitudReliberacion,
    CASE WHEN UPPER(LTRIM(RTRIM(ISNULL(rel.Resultado,N''))))=N'AUTORIZADA' AND confirmacionReinicio.FechaMovimiento IS NOT NULL THEN NULL ELSE rel.FechaValidacion END AS FechaValidacionReliberacion,
    CAST(CASE WHEN paro.ParoID IS NULL THEN 0 ELSE 1 END AS BIT) AS TieneParoAbierto,
    paro.ParoID AS ParoAbiertoID,
    paro.FechaInicioParo AS FechaInicioParoAbierto,
    CAST(CASE WHEN paro.ParoID IS NULL THEN 0 WHEN ISNULL(paro.EsMayorA15Minutos,0)=1 THEN 1 WHEN DATEDIFF(MINUTE,paro.FechaInicioParo,GETDATE())>15 THEN 1 ELSE 0 END AS BIT) AS ParoAbiertoMayorA15Minutos
FROM dbo.Produccion_Ejecucion e
LEFT JOIN dbo.SolicitudesProduccion s ON s.SolicitudProduccionID=e.SolicitudProduccionID AND s.Activo=1
OUTER APPLY
(
    SELECT TOP(1) ci0.InspeccionID,ci0.Estado,ci0.ResultadoCalidad,ci0.Etiqueta,ci0.Liberado,ci0.RequiereReliberacion,ci0.ConfiguracionInvalidada,ci0.FechaNotificacionCalidad
    FROM dbo.Calidad_Inspecciones ci0
    WHERE ci0.EjecucionProduccionID=e.EjecucionProduccionID
      AND ISNULL(ci0.Estado,N'')<>N'CERRADA'
    ORDER BY ci0.InspeccionID DESC
) ci
OUTER APPLY
(
    SELECT TOP(1) r.ReliberacionID,r.NumeroReliberacion,r.Resultado,r.FechaSolicitud,r.FechaValidacion
    FROM dbo.Calidad_Reliberaciones r
    WHERE r.EjecucionProduccionID=e.EjecucionProduccionID
      AND r.InspeccionID=ci.InspeccionID
      AND r.Activo=1
    ORDER BY r.NumeroReliberacion DESC,r.ReliberacionID DESC
) rel
OUTER APPLY
(
    SELECT TOP(1) h.FechaMovimiento
    FROM dbo.Calidad_InspeccionHistorial h
    WHERE h.InspeccionID=ci.InspeccionID
      AND h.Movimiento=N'CONFIRMACION_INICIO_SERIE_PRODUCCION'
      AND rel.ReliberacionID IS NOT NULL
      AND h.FechaMovimiento>=COALESCE(rel.FechaValidacion,rel.FechaSolicitud)
    ORDER BY h.FechaMovimiento DESC
) confirmacionReinicio
OUTER APPLY
(
    SELECT TOP(1) h.FechaMovimiento
    FROM dbo.Calidad_InspeccionHistorial h
    WHERE h.InspeccionID=ci.InspeccionID
      AND h.EstadoNuevo=N'ARRANQUE_AUTORIZADO'
    ORDER BY h.FechaMovimiento DESC
) histArranque
OUTER APPLY
(
    SELECT TOP(1) h.FechaMovimiento
    FROM dbo.Calidad_InspeccionHistorial h
    WHERE h.InspeccionID=ci.InspeccionID
      AND h.EstadoNuevo=N'PRODUCCION_LIBERADA'
    ORDER BY h.FechaMovimiento DESC
) histLiberacion
OUTER APPLY
(
    SELECT TOP(1) p.ParoID,p.FechaInicioParo,p.EsMayorA15Minutos
    FROM dbo.Produccion_Paros p
    WHERE p.EjecucionProduccionID=e.EjecucionProduccionID
      AND p.Activo=1
      AND p.FechaFinParo IS NULL
    ORDER BY p.FechaInicioParo DESC,p.ParoID DESC
) paro
WHERE e.Activo=1
  AND NOT EXISTS
      (
          SELECT 1
          FROM dbo.SolicitudesProduccion sCancel
          WHERE sCancel.SolicitudProduccionID=e.SolicitudProduccionID
            AND ISNULL(sCancel.EstatusID,0)=99
      )
  AND NOT EXISTS
      (
          SELECT 1
          FROM dbo.Planeacion_ProgramaProduccion pCancel
          WHERE pCancel.ProgramaProduccionID=e.ProgramaProduccionID
            AND ISNULL(pCancel.EstatusID,0)=99
      )
  AND e.EstatusID IN(@Pendiente,@EnPreparacion,@EnProduccion,@Pausado)
  AND (@MaquinaID IS NULL OR e.MaquinaID=@MaquinaID)
  AND (@EstatusID IS NULL OR e.EstatusID=@EstatusID)
  AND (@FechaDesde IS NULL OR CONVERT(DATE,e.FechaCreacion)>=@FechaDesde)
  AND (@FechaHasta IS NULL OR CONVERT(DATE,e.FechaCreacion)<=@FechaHasta)
  AND
  (
      @Busqueda IS NULL
      OR s.NumeroOFRecibida LIKE N'%'+@Busqueda+N'%'
      OR s.FolioSolicitud LIKE N'%'+@Busqueda+N'%'
      OR e.MaquinaCodigo LIKE N'%'+@Busqueda+N'%'
      OR e.MaquinaNombre LIKE N'%'+@Busqueda+N'%'
      OR e.NumeroParte LIKE N'%'+@Busqueda+N'%'
      OR e.ReferenciaSAP LIKE N'%'+@Busqueda+N'%'
      OR e.DescripcionParte LIKE N'%'+@Busqueda+N'%'
      OR e.MoldeCodigo LIKE N'%'+@Busqueda+N'%'
      OR e.OperadorNombre LIKE N'%'+@Busqueda+N'%'
      OR e.OperadorAuxiliarNombre LIKE N'%'+@Busqueda+N'%'
      OR ci.Estado LIKE N'%'+@Busqueda+N'%'
      OR rel.Resultado LIKE N'%'+@Busqueda+N'%'
      OR CONVERT(NVARCHAR(30),e.ProgramaProduccionID) LIKE N'%'+@Busqueda+N'%'
      OR CONVERT(NVARCHAR(30),e.SolicitudProduccionID) LIKE N'%'+@Busqueda+N'%'
  )
ORDER BY e.FechaCreacion DESC,e.EjecucionProduccionID DESC;";
            await using var cmd = new SqlCommand(sql, cn);
            cmd.Parameters.Add("@Pendiente", SqlDbType.Int).Value = ProduccionEstatus.Pendiente;
            cmd.Parameters.Add("@EnPreparacion", SqlDbType.Int).Value = ProduccionEstatus.EnPreparacion;
            cmd.Parameters.Add("@EnProduccion", SqlDbType.Int).Value = ProduccionEstatus.EnProduccion;
            cmd.Parameters.Add("@Pausado", SqlDbType.Int).Value = ProduccionEstatus.Pausado;
            cmd.Parameters.Add("@MaquinaID", SqlDbType.Int).Value = maquinaId.HasValue && maquinaId.Value > 0 ? maquinaId.Value : DBNull.Value;
            cmd.Parameters.Add("@EstatusID", SqlDbType.Int).Value = estatusId.HasValue && estatusId.Value > 0 ? estatusId.Value : DBNull.Value;
            cmd.Parameters.Add("@FechaDesde", SqlDbType.Date).Value = fechaDesde.HasValue ? fechaDesde.Value.Date : DBNull.Value;
            cmd.Parameters.Add("@FechaHasta", SqlDbType.Date).Value = fechaHasta.HasValue ? fechaHasta.Value.Date : DBNull.Value;
            cmd.Parameters.Add("@Busqueda", SqlDbType.NVarChar, 200).Value = string.IsNullOrWhiteSpace(busqueda) ? DBNull.Value : busqueda.Trim();
            await using var rd = await cmd.ExecuteReaderAsync();
            while (await rd.ReadAsync()) lista.Add(MapearEjecucion(rd));
            return lista.OrderBy(x => x.EstadoOperativoPrioridad).ThenBy(x => x.MaquinaCodigo).ThenBy(x => x.TextoOF).ThenByDescending(x => x.FechaCreacion).ThenByDescending(x => x.EjecucionProduccionID).ToList();
        }
        [HttpGet]
        public async Task<IActionResult> PanelProximos(
       int? maquinaId = null,
       string? busqueda = null,
       DateTime? fechaDesde = null,
       DateTime? fechaHasta = null)
        {
            if (!UsuarioEnSesion())
            {
                return Unauthorized();
            }

            var vm =
                new ProduccionBandejaVm
                {
                    Busqueda =
                        string.IsNullOrWhiteSpace(busqueda)
                            ? null
                            : busqueda.Trim(),

                    MaquinaID = maquinaId,
                    FechaDesde = fechaDesde,
                    FechaHasta = fechaHasta
                };

            await using var cn =
                new SqlConnection(ConnectionString);

            await cn.OpenAsync();

            vm.Maquinas =
                await CargarMaquinasAsync(cn);

            ViewBag.OperadoresProduccion =
                await CargarOperadoresProduccionAsync(cn);

            vm.ProgramasDisponibles =
                await ObtenerProgramasDisponiblesAsync(
                    busqueda,
                    maquinaId,
                    fechaDesde,
                    fechaHasta,
                    cn);

            var ahora =
                DateTime.Now;

            var limiteProximos =
                ahora.AddMinutes(15);

            var maquinasOcupadas =
                await ObtenerMaquinasOcupadasAsync(cn);

            ViewBag.MaquinasOcupadas =
                maquinasOcupadas;

            vm.ProximosAIniciar =
                vm.ProgramasDisponibles
                    .Where(x =>
                        x.PuedeIniciar &&
                        x.MaquinaID.HasValue &&
                        x.FechaInicioProgramada.HasValue &&
                        x.FechaInicioProgramada.Value <= limiteProximos)
                    .OrderBy(x =>
                        x.FechaInicioProgramada)
                    .ThenBy(x =>
                        x.MaquinaCodigo)
                    .ThenBy(x =>
                        x.ProgramaProduccionID)
                    .ToList();

            // NSQ_LHRH_INICIO_UNICO_V1
            await EnriquecerProximosLhRhAsync(vm.ProximosAIniciar, cn);

            // NSQ_PREPARACION_MOLDE_PANEL_V1
            ViewBag.EstadosCambioMolde =
                await ObtenerEstadosCambioMoldeBandejaAsync(cn);

            return PartialView(
                "_Proximos",
                vm);
        }
    }
}
