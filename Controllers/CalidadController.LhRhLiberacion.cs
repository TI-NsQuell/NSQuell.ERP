using ERP.NSQuell.Models;
using ERP.NSQuell.Models.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Data;
using System.Text.RegularExpressions;

namespace ERP.NSQuell.Controllers;

public partial class CalidadController
{
    // La liberacion de maquina es una decision conjunta. Las validaciones
    // de producto, monitoreos, fotos, disposiciones, cajas y GP12 son individuales.
    private const string MotivoSoloFinLhRh =
        "La configuración autorizada ya no coincide con Planeación. Cambió: la fecha u hora de término. Debe generarse una nueva revisión de Calidad.";

    private sealed class LhRhProgramaCalidad
    {
        public int ProgramaID { get; init; }
        public int? OF { get; init; }
        public int? DetalleOF { get; init; }
        public int? Parte { get; init; }
        public int? Material { get; init; }
        public int? Maquina { get; init; }
        public int? Molde { get; init; }
        public string CodigoMaquina { get; init; } = "";
        public string CodigoMolde { get; init; } = "";
        public string NumeroParte { get; init; } = "";
        public string Referencia { get; init; } = "";
        public string Descripcion { get; init; } = "";
        public DateTime? Inicio { get; init; }
        public DateTime? Fin { get; init; }
        public int EstatusPrograma { get; init; }
        public int? EjecucionID { get; init; }
        public int? EstatusEjecucion { get; init; }
        public int? MaquinaEjecucion { get; init; }
        public int? MoldeEjecucion { get; init; }
        public int? InspeccionID { get; init; }
        public int EjecucionesVigentes { get; init; }
        public bool ConfiguracionTecnica { get; init; }
        public bool MaquinaYaLiberada { get; init; }
        public bool ParoAbierto { get; init; }
    }

    private static bool SoloHorarioInvalidadoLhRh(CalidadInspeccion i) =>
        i.ConfiguracionInvalidada &&
        i.Estado == CalidadEstados.DevueltoPrearranque &&
        string.Equals(i.MotivoInvalidacion?.Trim(), MotivoSoloFinLhRh, StringComparison.Ordinal);

    // null = no es LH/RH. 0 = marcador invalido: no se permite liberacion parcial.
    private static async Task<int?> LeerGrupoLhRhCalidadAsync(
        int programaId, SqlConnection cn, SqlTransaction? tx = null)
    {
        const string sql = @"SELECT Observaciones FROM dbo.Planeacion_ProgramaProduccion
WHERE ProgramaProduccionID=@ID;";
        await using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.Add("@ID", SqlDbType.Int).Value = programaId;
        var valor = await cmd.ExecuteScalarAsync();
        var texto = valor == null || valor == DBNull.Value ? "" : valor.ToString() ?? "";
        if (texto.IndexOf("NSQ_LHRH_PAIR:", StringComparison.OrdinalIgnoreCase) < 0)
            return null;
        var matches = Regex.Matches(texto, @"NSQ_LHRH_PAIR:(\d+);", RegexOptions.IgnoreCase);
        if (matches.Count != 1 || !int.TryParse(matches[0].Groups[1].Value, out var grupo) || grupo <= 0)
            return 0;
        return grupo;
    }

    private static async Task<List<LhRhProgramaCalidad>> LeerProgramasLhRhCalidadAsync(
        int grupo, SqlConnection cn, SqlTransaction? tx = null)
    {
        const string sql = @"
SELECT pp.ProgramaProduccionID,pp.SolicitudProduccionID,pp.SolicitudProduccionDetalleID,
       pp.ParteID,COALESCE(pp.MaterialID,dt.MaterialID) MaterialID,
       pp.MaquinaID,pp.MoldeID,pp.MaquinaCodigo,pp.MoldeCodigo,
       pp.NumeroParte,pp.ReferenciaSAP,
       COALESCE(NULLIF(LTRIM(RTRIM(cat.Designacion)),N''),NULLIF(LTRIM(RTRIM(cat.Descripcion)),N''),
                NULLIF(LTRIM(RTRIM(pp.DesignacionDescripcionSAP)),N''),N'') AS DesignacionDescripcionSAP,
       pp.FechaInicioProgramada,pp.FechaFinProgramada,ISNULL(pp.EstatusID,1) EstatusPrograma,
       e.EjecucionProduccionID,e.EstatusID EstatusEjecucion,e.MaquinaID MaquinaEjecucion,
       e.MoldeID MoldeEjecucion,ci.InspeccionID,
       ec.Total EjecucionesVigentes,
       CONVERT(bit,CASE WHEN e.FechaLiberacionMaquina IS NOT NULL THEN 1 ELSE 0 END) MaquinaYaLiberada,
       CONVERT(bit,CASE WHEN EXISTS (
           SELECT 1 FROM dbo.Produccion_Paros p WHERE p.EjecucionProduccionID=e.EjecucionProduccionID
             AND p.Activo=1 AND p.FechaFinParo IS NULL
       ) THEN 1 ELSE 0 END) ParoAbierto,
       CONVERT(bit,CASE WHEN EXISTS (
           SELECT 1 FROM dbo.Produccion_ConfiguracionCorrida cfg
           WHERE cfg.EjecucionProduccionID=e.EjecucionProduccionID AND cfg.Activo=1
             AND cfg.FechaFinVigencia IS NULL AND cfg.CavidadesUsadas>0
             AND cfg.TiempoCicloSegundos>0 AND cfg.ContadorInicioVigencia IS NOT NULL
       ) THEN 1 ELSE 0 END) ConfiguracionTecnica
FROM dbo.Planeacion_ProgramaProduccion pp
LEFT JOIN dbo.ERP_Partes cat ON cat.ParteID=pp.ParteID
OUTER APPLY (
    SELECT TOP(1) t.MaterialID FROM dbo.ERP_ParteDatosTecnicos t
    WHERE t.ParteID=pp.ParteID AND t.Activo=1 ORDER BY t.ParteDatoTecnicoID DESC
) dt
OUTER APPLY (
    SELECT COUNT(1) Total FROM dbo.Produccion_Ejecucion x
    WHERE x.ProgramaProduccionID=pp.ProgramaProduccionID AND x.Activo=1
      AND x.EstatusID NOT IN(9,99)
) ec
OUTER APPLY (
    SELECT TOP(1) x.EjecucionProduccionID,x.EstatusID,x.MaquinaID,x.MoldeID,x.FechaLiberacionMaquina
    FROM dbo.Produccion_Ejecucion x
    WHERE x.ProgramaProduccionID=pp.ProgramaProduccionID AND x.Activo=1
      AND x.EstatusID NOT IN(9,99)
    ORDER BY x.EjecucionProduccionID DESC
) e
OUTER APPLY (
    SELECT TOP(1) x.InspeccionID FROM dbo.Calidad_Inspecciones x
    WHERE x.ProgramaProduccionID=pp.ProgramaProduccionID
      AND x.EjecucionProduccionID=e.EjecucionProduccionID
    ORDER BY x.InspeccionID DESC
) ci
WHERE pp.Activo=1
  AND pp.Observaciones LIKE N'%NSQ_LHRH_PAIR:'+CONVERT(nvarchar(20),@Grupo)+N';%'
ORDER BY pp.ProgramaProduccionID;";
        var lista = new List<LhRhProgramaCalidad>();
        await using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.Add("@Grupo", SqlDbType.Int).Value = grupo;
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
        {
            int? I(string nombre) => rd[nombre] == DBNull.Value ? null : Convert.ToInt32(rd[nombre]);
            string S(string nombre) => rd[nombre] == DBNull.Value ? "" : rd[nombre]?.ToString()?.Trim() ?? "";
            DateTime? F(string nombre) => rd[nombre] == DBNull.Value ? null : Convert.ToDateTime(rd[nombre]);
            lista.Add(new LhRhProgramaCalidad
            {
                ProgramaID = I("ProgramaProduccionID")!.Value,
                OF = I("SolicitudProduccionID"), DetalleOF = I("SolicitudProduccionDetalleID"),
                Parte = I("ParteID"), Material = I("MaterialID"),
                Maquina = I("MaquinaID"), Molde = I("MoldeID"),
                CodigoMaquina = S("MaquinaCodigo"), CodigoMolde = S("MoldeCodigo"),
                NumeroParte = S("NumeroParte"), Referencia = S("ReferenciaSAP"),
                Descripcion = S("DesignacionDescripcionSAP"),
                Inicio = F("FechaInicioProgramada"), Fin = F("FechaFinProgramada"),
                EstatusPrograma = I("EstatusPrograma") ?? 99,
                EjecucionID = I("EjecucionProduccionID"), EstatusEjecucion = I("EstatusEjecucion"),
                MaquinaEjecucion = I("MaquinaEjecucion"), MoldeEjecucion = I("MoldeEjecucion"),
                InspeccionID = I("InspeccionID"), EjecucionesVigentes = I("EjecucionesVigentes") ?? 0,
                ConfiguracionTecnica = Convert.ToBoolean(rd["ConfiguracionTecnica"]),
                MaquinaYaLiberada = Convert.ToBoolean(rd["MaquinaYaLiberada"]),
                ParoAbierto = Convert.ToBoolean(rd["ParoAbierto"])
            });
        }
        return lista;
    }

    private static string? BloqueoFisicoLhRhCalidad(IReadOnlyList<LhRhProgramaCalidad> filas)
    {
        if (filas.Count != 2)
            return "El grupo LH/RH debe contener exactamente dos programas activos.";
        var a = filas[0];
        var b = filas[1];
        if (a.EstatusPrograma == 99 || b.EstatusPrograma == 99)
            return "Una contraparte fue cancelada en Planeación.";
        if (!a.Maquina.HasValue || a.Maquina <= 0 || a.Maquina != b.Maquina)
            return "Las contrapartes no tienen la misma máquina.";
        var mismoMolde = a.Molde.HasValue && b.Molde.HasValue
            ? a.Molde == b.Molde
            : !string.IsNullOrWhiteSpace(a.CodigoMolde) &&
              string.Equals(a.CodigoMolde, b.CodigoMolde, StringComparison.OrdinalIgnoreCase);
        if (!mismoMolde || !a.Inicio.HasValue || a.Inicio != b.Inicio || a.Fin != b.Fin)
            return "Las contrapartes no conservan el mismo molde y ventana programada.";
        if (filas.Any(x => x.EjecucionesVigentes != 1 || !x.EjecucionID.HasValue ||
                           !x.InspeccionID.HasValue || x.MaquinaEjecucion != x.Maquina ||
                           x.MoldeEjecucion != x.Molde))
            return "Las dos ejecuciones vigentes y sus inspecciones deben corresponder a la misma corrida.";
        if (a.EstatusEjecucion != b.EstatusEjecucion ||
            (a.EstatusEjecucion != ProduccionEstatus.EnPreparacion && a.EstatusEjecucion != ProduccionEstatus.EnProduccion) ||
            filas.Any(x => x.MaquinaYaLiberada || x.ParoAbierto))
            return "Las dos ejecuciones deben estar en la misma fase de preparación o serie, sin paro abierto ni cierre de máquina.";
        return null;
    }

    private static bool CoincideConfiguracionLhRh(CalidadInspeccion i, LhRhProgramaCalidad p) =>
        i.ProgramaProduccionID == p.ProgramaID && i.EjecucionProduccionID == p.EjecucionID &&
        i.SolicitudProduccionID == p.OF && i.SolicitudProduccionDetalleID == p.DetalleOF &&
        i.ParteID == p.Parte && i.MaquinaID == p.Maquina && i.MoldeID == p.Molde &&
        i.MaterialID == p.Material && !FechasDiferentes(i.FechaInicioProgramada, p.Inicio);

    private async Task<bool> EsCambioFinCompatibleLhRhAsync(CalidadInspeccion inspeccion)
    {
        if (inspeccion.ProgramaProduccionID is not int programaId) return false;
        await using var cn = new SqlConnection(ConnectionString);
        await cn.OpenAsync();
        var grupo = await LeerGrupoLhRhCalidadAsync(programaId, cn);
        if (grupo is not int g || g <= 0) return false;
        var filas = await LeerProgramasLhRhCalidadAsync(g, cn);
        if (BloqueoFisicoLhRhCalidad(filas) != null) return false;
        var actual = filas.SingleOrDefault(x => x.ProgramaID == programaId);
        return actual != null && actual.InspeccionID == inspeccion.InspeccionID &&
               CoincideConfiguracionLhRh(inspeccion, actual);
    }

    private static bool LiberacionVigenteLhRh(CalidadInspeccion i) =>
        i.Liberado && !i.ConfiguracionInvalidada && !i.RequiereReliberacion &&
        (i.Estado == CalidadEstados.ProduccionLiberada || i.Estado == CalidadEstados.MonitoreoActivo) &&
        string.Equals(i.ResultadoCalidad, "VERDE", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(i.Etiqueta, "VERDE", StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> UsuarioAutorizaLhRhAsync(int usuarioId, SqlConnection cn, SqlTransaction tx)
    {
        const string sql = @"
SELECT CONVERT(bit,CASE WHEN EXISTS (
  SELECT 1 FROM dbo.Usuarios u
  LEFT JOIN dbo.Departamentos d ON d.DepartamentoID=u.DepartamentoID
  LEFT JOIN dbo.Persona p ON p.PersonaID=u.PersonaID
  WHERE u.UsuarioID=@ID AND u.Activo=1
    AND (u.RolID=1 OR (ISNULL(p.EsColaboradorActivo,0)=1 AND
       (UPPER(ISNULL(d.NombreDepartamento,N'')) LIKE N'%CALIDAD%'
        OR UPPER(ISNULL(p.Puesto,N'')) LIKE N'%CALIDAD%')))
) THEN 1 ELSE 0 END);";
        await using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.Add("@ID", SqlDbType.Int).Value = usuarioId;
        return Convert.ToBoolean(await cmd.ExecuteScalarAsync() ?? false);
    }

    private static async Task<bool> ChecklistAutorizadoLhRhAsync(
        CalidadInspeccion i, SqlConnection cn, SqlTransaction tx)
    {
        if (!i.ChecklistValidado || !i.FechaAutorizacionPrearranque.HasValue ||
            !i.ChecklistArranqueID.HasValue || !i.EjecucionProduccionID.HasValue ||
            !i.AyudaVisualColocada || !i.HIPColocada || !i.HCCColocada ||
            !i.AlertaCalidadAplica.HasValue ||
            (i.AlertaCalidadAplica == true && i.AlertaCalidadColocada != true))
            return false;
        const string sql = @"
SELECT CONVERT(bit,CASE WHEN EXISTS (
    SELECT 1 FROM dbo.Produccion_ChecklistArranque c
    WHERE c.ChecklistArranqueID=@ChecklistID AND c.EjecucionProduccionID=@EjecucionID
      AND c.ProgramaProduccionID=@ProgramaID AND c.Activo=1 AND c.EstatusID=@Validado
) AND NOT EXISTS (
    SELECT 1 FROM dbo.Produccion_ChecklistArranqueDetalle d
    JOIN dbo.ERP_ChecklistArranquePreguntas p ON p.PreguntaID=d.PreguntaID AND p.Activo=1
    WHERE d.ChecklistArranqueID=@ChecklistID AND d.Activo=1
      AND UPPER(ISNULL(p.Seccion,N'')) NOT LIKE N'%PARO%'
      AND UPPER(LTRIM(RTRIM(ISNULL(d.Resultado,N'')))) NOT IN(N'OK',N'NA',N'N/A',N'NO_APLICA',N'NO APLICA')
) THEN 1 ELSE 0 END);";
        await using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.Add("@ChecklistID", SqlDbType.Int).Value = i.ChecklistArranqueID.Value;
        cmd.Parameters.Add("@EjecucionID", SqlDbType.Int).Value = i.EjecucionProduccionID.Value;
        cmd.Parameters.Add("@ProgramaID", SqlDbType.Int).Value = i.ProgramaProduccionID!.Value;
        cmd.Parameters.Add("@Validado", SqlDbType.Int).Value = ProduccionChecklistEstatus.ValidadoPorCalidad;
        return Convert.ToBoolean(await cmd.ExecuteScalarAsync() ?? false);
    }

    private static async Task<Guid?> GrupoParoReliberacionLhRhAsync(
        CalidadReliberacion r, SqlConnection cn, SqlTransaction tx)
    {
        const string sql = @"SELECT GrupoParoLhRh FROM dbo.Produccion_Paros
WHERE ParoID=@ID AND EjecucionProduccionID=@EjecucionID AND Activo=1
  AND FechaFinParo IS NOT NULL AND EsParoLhRh=1;";
        await using var cmd = new SqlCommand(sql, cn, tx);
        cmd.Parameters.Add("@ID", SqlDbType.Int).Value = r.ParoID;
        cmd.Parameters.Add("@EjecucionID", SqlDbType.Int).Value = r.EjecucionProduccionID;
        return await cmd.ExecuteScalarAsync() is Guid g && g != Guid.Empty ? g : null;
    }

    private async Task<string?> EstadoAntesDeHorarioLhRhAsync(CalidadInspeccion i)
    {
        if (!SoloHorarioInvalidadoLhRh(i)) return null;
        var historial = await _context.Set<CalidadInspeccionHistorial>().AsNoTracking()
            .Where(h => h.InspeccionID == i.InspeccionID &&
                        h.Movimiento == CalidadMovimientos.ConfiguracionInvalidada)
            .OrderByDescending(h => h.FechaMovimiento).ThenByDescending(h => h.HistorialID)
            .FirstOrDefaultAsync();
        return historial != null && string.Equals(historial.Comentario?.Trim(), MotivoSoloFinLhRh,
            StringComparison.Ordinal) ? historial.EstadoAnterior : null;
    }

    private void ActualizarHorarioCalidadLhRh(CalidadInspeccion i, LhRhProgramaCalidad p,
        int usuarioId, string? estadoRestaurado = null)
    {
        var anterior = i.Estado;
        var finAnterior = i.FechaFinProgramada;
        if (estadoRestaurado != null)
        {
            i.ConfiguracionInvalidada = false;
            i.FechaInvalidacion = null;
            i.UsuarioInvalidacionID = null;
            i.MotivoInvalidacion = null;
            if (string.Equals(i.MotivoDevolucion?.Trim(), MotivoSoloFinLhRh, StringComparison.Ordinal))
                i.MotivoDevolucion = null;
            i.Estado = estadoRestaurado;
        }
        i.FechaFinProgramada = p.Fin;
        if (estadoRestaurado != null || finAnterior != p.Fin)
        {
            MarcarModificacion(i, usuarioId);
            AgregarHistorial(i, "REVISION_HORARIO_LHRH", anterior, i.Estado,
                i.ResultadoCalidad, i.Etiqueta,
                $"Calidad revisó un ajuste de horario sin cambio de OF, parte, máquina, molde, material ni inicio. Fin anterior: {finAnterior:dd/MM/yyyy HH:mm}; fin vigente: {p.Fin:dd/MM/yyyy HH:mm}. Se conservan las evidencias individuales.",
                usuarioId);
        }
    }

    // null: dejar funcionar el flujo individual existente. Para un grupo
    // identificado, cualquier inconsistencia se rechaza sin liberar un solo lado.
    private async Task<IActionResult?> ProcesarLiberacionLhRhAsync(int id, bool soloRevisarHorario = false)
    {
        var origen = await _context.CalidadInspecciones.AsNoTracking()
            .Where(x => x.InspeccionID == id).Select(x => new { x.ProgramaProduccionID })
            .FirstOrDefaultAsync();
        if (origen?.ProgramaProduccionID is not int programaId || programaId <= 0)
            return null;
        int? grupo;
        await using (var lectura = new SqlConnection(ConnectionString))
        {
            await lectura.OpenAsync();
            grupo = await LeerGrupoLhRhCalidadAsync(programaId, lectura);
        }
        if (grupo == null) return null;
        if (User.Identity?.IsAuthenticated != true) return Unauthorized();
        var usuarioId = ObtenerUsuarioIdActual();
        if (!usuarioId.HasValue || usuarioId.Value <= 0) return Unauthorized();
        if (grupo <= 0)
        {
            TempData["Error"] = "El grupo LH/RH no es válido. Corrige Planeación.";
            return RedirectToAction(nameof(Detalle), new { id });
        }

        await using var tx = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        try
        {
            var cn = (SqlConnection)_context.Database.GetDbConnection();
            var sqlTx = (SqlTransaction)tx.GetDbTransaction();
            if (!await UsuarioAutorizaLhRhAsync(usuarioId.Value, cn, sqlTx))
            {
                await tx.RollbackAsync();
                return Forbid();
            }

            // Serializar las decisiones de Calidad del mismo grupo, incluso
            // cuando se accede por lados diferentes o desde procesos distintos.
            await using (var bloqueo = new SqlCommand(@"
DECLARE @resultado int;
EXEC @resultado=sys.sp_getapplock @Resource=@Recurso,@LockMode=N'Exclusive',
     @LockOwner=N'Transaction',@LockTimeout=5000;
SELECT @resultado;", cn, sqlTx))
            {
                bloqueo.Parameters.Add("@Recurso", SqlDbType.NVarChar, 255).Value = $"NSQ_CALIDAD_LHRH_{grupo.Value}";
                if (Convert.ToInt32(await bloqueo.ExecuteScalarAsync()) < 0)
                    throw new InvalidOperationException("Otra revisión LH/RH está en curso. Actualiza e inténtalo nuevamente.");
            }

            if (await LeerGrupoLhRhCalidadAsync(programaId, cn, sqlTx) != grupo)
                throw new InvalidOperationException("Cambió el grupo LH/RH durante la revisión.");
            var programas = await LeerProgramasLhRhCalidadAsync(grupo.Value, cn, sqlTx);
            var error = BloqueoFisicoLhRhCalidad(programas);
            if (error != null) throw new InvalidOperationException(error);
            var ids = programas.Select(x => x.InspeccionID!.Value).ToArray();
            if (!ids.Contains(id))
                throw new InvalidOperationException("La inspección solicitada es histórica. Abre la inspección vigente de la pareja.");

            var inspecciones = await _context.CalidadInspecciones
                .Where(x => ids.Contains(x.InspeccionID)).ToListAsync();
            if (inspecciones.Count != 2)
                throw new InvalidOperationException("No se encontraron las dos inspecciones vigentes.");

            var anterioresHorario = new Dictionary<int, string?>();
            var checklists = new Dictionary<int, bool>();
            foreach (var p in programas)
            {
                var i = inspecciones.Single(x => x.InspeccionID == p.InspeccionID);
                if (!CoincideConfiguracionLhRh(i, p))
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID}: cambió OF, parte, máquina, molde, material o inicio. Se requiere nueva revisión.");
                if (i.EnContencion || i.EsScrap || i.RequiereGP12 || CalidadEstados.EsEstadoFinal(i.Estado))
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID}: existe una condición de Calidad que requiere atención. No se autorizará por herencia.");
                if (!p.ConfiguracionTecnica)
                    throw new InvalidOperationException($"Programa {p.ProgramaID}: falta configuración técnica vigente.");
                var anteriorHorario = i.ConfiguracionInvalidada ? await EstadoAntesDeHorarioLhRhAsync(i) : null;
                if (i.ConfiguracionInvalidada && anteriorHorario == null)
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID}: la invalidación no corresponde exclusivamente a un cambio de hora de término verificable.");
                anterioresHorario[i.InspeccionID] = anteriorHorario;
                checklists[i.InspeccionID] = await ChecklistAutorizadoLhRhAsync(i, cn, sqlTx);
            }

            if (soloRevisarHorario)
            {
                var i = inspecciones.Single(x => x.InspeccionID == id);
                var p = programas.Single(x => x.InspeccionID == id);
                var previo = anterioresHorario[id];
                if (previo == null || p.EstatusEjecucion != ProduccionEstatus.EnPreparacion ||
                    i.RequiereReliberacion || CalidadTipoProceso.EsReliberacion(i.Proceso))
                    throw new InvalidOperationException("Esta recuperación solo reabre una invalidación de horario en prearranque. Para una corrida en serie o reliberación utiliza la decisión conjunta con sus evidencias.");
                if (previo != CalidadEstados.PendientePrearranque && previo != CalidadEstados.DevueltoPrearranque &&
                    previo != CalidadEstados.ArranqueAutorizado && previo != CalidadEstados.PendientePrimerasPiezas &&
                    previo != CalidadEstados.AjustesSolicitados && previo != CalidadEstados.ProduccionLiberada)
                    throw new InvalidOperationException("El estado histórico requiere revisión de Calidad y no se puede recuperar automáticamente.");

                ActualizarHorarioCalidadLhRh(i, p, usuarioId.Value,
                    checklists[id] && previo != CalidadEstados.PendientePrearranque && previo != CalidadEstados.DevueltoPrearranque
                        ? CalidadEstados.PendientePrimerasPiezas : CalidadEstados.PendientePrearranque);
                i.Liberado = false;
                await _context.SaveChangesAsync();
                await tx.CommitAsync();
                TempData["Mensaje"] = "Horario revisado. Se conservaron los registros de Calidad; la inspección quedó disponible para completar la revisión y la liberación conjunta.";
                return RedirectToAction(nameof(Detalle), new { id });
            }

            var reliberaciones = await _context.CalidadReliberaciones
                .Where(x => ids.Contains(x.InspeccionID) && x.Activo).ToListAsync();
            var ultimas = inspecciones.ToDictionary(x => x.InspeccionID,
                x => reliberaciones.Where(r => r.InspeccionID == x.InspeccionID)
                    .OrderByDescending(r => r.NumeroReliberacion).ThenByDescending(r => r.ReliberacionID).FirstOrDefault());
            var esReliberacion = inspecciones.Any(i => i.RequiereReliberacion ||
                i.Estado == CalidadEstados.PendienteReliberacion ||
                ultimas[i.InspeccionID]?.Resultado == CalidadResultadoReliberacion.Pendiente ||
                (CalidadTipoProceso.EsReliberacion(i.Proceso) && ultimas[i.InspeccionID] != null));

            if (esReliberacion)
            {
                var r1 = ultimas[ids[0]];
                var r2 = ultimas[ids[1]];
                if (r1 == null || r2 == null ||
                    r1.EjecucionProduccionID != programas[0].EjecucionID ||
                    r2.EjecucionProduccionID != programas[1].EjecucionID ||
                    (r1.Resultado != CalidadResultadoReliberacion.Pendiente && r1.Resultado != CalidadResultadoReliberacion.Autorizada) ||
                    (r2.Resultado != CalidadResultadoReliberacion.Pendiente && r2.Resultado != CalidadResultadoReliberacion.Autorizada))
                    throw new InvalidOperationException("La reliberación debe corresponder a dos solicitudes vigentes pendientes o autorizadas del mismo paro físico; no se reutilizarán liberaciones anteriores.");
                var g1 = await GrupoParoReliberacionLhRhAsync(r1, cn, sqlTx);
                var g2 = await GrupoParoReliberacionLhRhAsync(r2, cn, sqlTx);
                if (!g1.HasValue || g1 != g2)
                    throw new InvalidOperationException("Las reliberaciones no pertenecen al mismo paro LH/RH.");
            }
            else if (inspecciones.Any(i => CalidadTipoProceso.EsReliberacion(i.Proceso) ||
                       (ultimas[i.InspeccionID] != null &&
                        ultimas[i.InspeccionID]!.Resultado != CalidadResultadoReliberacion.Autorizada)))
            {
                throw new InvalidOperationException("Existe una reliberación no resuelta.");
            }

            var intentos = await _context.CalidadPrimerasPiezasIntentos
                .Where(x => ids.Contains(x.InspeccionID) && x.Activo).ToListAsync();
            var intentosPorInspeccion = new Dictionary<int, CalidadPrimeraPiezaIntento>();
            foreach (var i in inspecciones)
            {
                var previo = anterioresHorario[i.InspeccionID] ?? i.Estado;
                var yaLiberada = LiberacionVigenteLhRh(i) &&
                    (!esReliberacion || ultimas[i.InspeccionID]?.Resultado == CalidadResultadoReliberacion.Autorizada);
                if (!checklists[i.InspeccionID])
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID} ({i.NumeroParte}): falta el prearranque autorizado y su checklist vigente.");
                if (!yaLiberada && previo != CalidadEstados.PendientePrimerasPiezas &&
                    previo != CalidadEstados.AjustesSolicitados && previo != CalidadEstados.ArranqueAutorizado &&
                    previo != CalidadEstados.ProduccionLiberada && previo != CalidadEstados.MonitoreoActivo &&
                    previo != CalidadEstados.PendienteReliberacion)
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID}: el estado anterior no permite liberar la corrida.");

                var intento = intentos.Where(x => x.InspeccionID == i.InspeccionID)
                    .OrderByDescending(x => x.NumeroIntento).ThenByDescending(x => x.FechaInicio).FirstOrDefault();
                if (intento == null || !IntentoPermiteLiberacionLhRh(intento) ||
                    (intento.Resultado != CalidadResultadoIntento.Pendiente && intento.Resultado != CalidadResultadoIntento.Ok) ||
                    intento.AjusteSolicitado)
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID} ({i.NumeroParte}): completa las primeras piezas conformes de este lado. No se copiará el resultado de su contraparte.");

                if (esReliberacion && intento.FechaInicio < ultimas[i.InspeccionID]!.FechaSolicitud)
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID}: las primeras piezas deben corresponder al paro que solicita la reliberación.");
                if (yaLiberada && intento.Resultado != CalidadResultadoIntento.Ok)
                    throw new InvalidOperationException($"Inspección #{i.InspeccionID}: la liberación y el último intento no coinciden. Revisa el historial.");
                intentosPorInspeccion.Add(i.InspeccionID, intento);
            }

            // Validar TODO antes de modificar cualquier lado.
            var ahora = DateTime.Now;
            var cambios = 0;
            foreach (var p in programas)
            {
                var i = inspecciones.Single(x => x.InspeccionID == p.InspeccionID);
                var intento = intentosPorInspeccion[i.InspeccionID];
                var r = ultimas[i.InspeccionID];
                var yaLiberada = LiberacionVigenteLhRh(i) &&
                    (!esReliberacion || r?.Resultado == CalidadResultadoReliberacion.Autorizada);
                var estadoAnterior = i.Estado;
                ActualizarHorarioCalidadLhRh(i, p, usuarioId.Value,
                    i.ConfiguracionInvalidada ? anterioresHorario[i.InspeccionID] : null);

                // Nunca degradar Monitoreo Activo ni sobrescribir la decision previa
                // de una contraparte que ya esta correctamente autorizada.
                if (yaLiberada) continue;

                if (intento.Resultado != CalidadResultadoIntento.Ok)
                {
                    intento.Resultado = CalidadResultadoIntento.Ok;
                    intento.AjusteSolicitado = false;
                    intento.FechaFin = ahora;
                    intento.UsuarioModificacionID = usuarioId.Value;
                    intento.FechaModificacion = ahora;
                }

                i.CincoDisparosSegregados = intento.CincoDisparosSegregados;
                i.CantidadDisparosConformes = intento.CantidadDisparosPresentados;
                i.ValidacionDimensional = intento.ValidacionDimensional;
                i.ValidacionApariencia = intento.ValidacionApariencia;
                i.ValidacionGauge = intento.ValidacionGauge;
                i.ValidacionConductividad = intento.ValidacionConductividad;
                i.ResultadoCalidad = "VERDE";
                i.Etiqueta = "VERDE";
                i.Liberado = true;
                i.RequiereReliberacion = false;
                i.Estado = p.EstatusEjecucion == ProduccionEstatus.EnProduccion
                    ? CalidadEstados.MonitoreoActivo : CalidadEstados.ProduccionLiberada;
                // Conservar la fecha/autor de la validacion registrada por pieza.
                i.FechaValidacionPrimerasPiezas ??= intento.FechaFin ?? ahora;
                i.UsuarioValidacionPrimerasPiezasID ??= intento.UsuarioCalidadID ?? usuarioId.Value;
                if (i.FechaLiberacionProduccion == null || (esReliberacion && r?.Resultado == CalidadResultadoReliberacion.Pendiente))
                {
                    i.FechaLiberacionProduccion = ahora;
                    i.UsuarioLiberacionProduccionID = usuarioId.Value;
                    if (!esReliberacion && i.FechaNotificacionCalidad.HasValue)
                    {
                        var minutos = (int)Math.Max(0, Math.Round((ahora - i.FechaNotificacionCalidad.Value).TotalMinutes));
                        i.MinutosLiberacionInicial = minutos;
                        i.CumplioTiempoObjetivoInicial = minutos >= 10 && minutos <= 20;
                    }
                }
                if (esReliberacion && r != null && r.Resultado == CalidadResultadoReliberacion.Pendiente)
                {
                    r.Resultado = CalidadResultadoReliberacion.Autorizada;
                    r.FechaValidacion = ahora;
                    r.UsuarioCalidadID = usuarioId.Value;
                    r.UsuarioModificacionID = usuarioId.Value;
                    r.FechaModificacion = ahora;
                }
                MarcarModificacion(i, usuarioId.Value);
                AgregarHistorial(i, esReliberacion ? CalidadMovimientos.ReliberacionAutorizada : CalidadMovimientos.ProduccionLiberada,
                    estadoAnterior, i.Estado, i.ResultadoCalidad, i.Etiqueta,
                    $"Decisión conjunta LH/RH grupo {grupo.Value}: inspecciones #{ids[0]} y #{ids[1]}. Se verificó el intento propio #{intento.NumeroIntento}; no se copiaron evidencias ni resultados de monitoreo.",
                    usuarioId.Value);
                cambios++;
            }
            await _context.SaveChangesAsync();
            await tx.CommitAsync();
            TempData["Mensaje"] = cambios == 0
                ? "Ambas contrapartes ya tienen liberación vigente."
                : "Máquina LH/RH liberada en una sola operación para ambas OF. El monitoreo, las evidencias y las cajas permanecen separados por pieza.";
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync();
            TempData["Error"] = "No fue posible completar la decisión conjunta LH/RH: " + ex.Message;
        }
        return RedirectToAction(nameof(Detalle), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RevisarHorarioLhRh(int id)
    {
        if (id <= 0) return NotFound();
        var resultado = await ProcesarLiberacionLhRhAsync(id, soloRevisarHorario: true);
        return resultado ?? BadRequest("La inspección no pertenece a una pareja LH/RH.");
    }
}
