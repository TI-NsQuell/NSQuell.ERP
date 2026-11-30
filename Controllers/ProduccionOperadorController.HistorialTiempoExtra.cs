using ERP.NSQuell.Models;
using ERP.NSQuell.Servicios.Almacen;
using ERP.NSQuell.Servicios.Planeacion;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Data.SqlClient;
using System.Data;
using static ERP.NSQuell.Models.ProduccionChecklistArranqueVm;
using static ERP.NSQuell.Models.ProduccionOperadorCajasVm;
using static ERP.NSQuell.Models.ProduccionOperadorCajaVm;

namespace ERP.NSQuell.Controllers
{
    public sealed partial class ProduccionOperadorController
    {
        private async Task<List<ProduccionTiempoExtraVm>> ObtenerHistorialTiempoExtraAsync(int ejecucionProduccionId, SqlConnection cn)
        {
            var lista = new List<ProduccionTiempoExtraVm>();
            if (ejecucionProduccionId <= 0) return lista;

            const string sql = @"
SELECT TOP(20)
    te.TiempoExtraID,
    te.EjecucionProduccionID,
    te.OperadorInicioID,
    LTRIM(RTRIM(CONCAT(ISNULL(pi.Nombre,N''),N' ',ISNULL(pi.ApellidoPaterno,N''),N' ',ISNULL(pi.ApellidoMaterno,N'')))) AS OperadorInicioNombre,
    te.OperadorFinID,
    LTRIM(RTRIM(CONCAT(ISNULL(pf.Nombre,N''),N' ',ISNULL(pf.ApellidoPaterno,N''),N' ',ISNULL(pf.ApellidoMaterno,N'')))) AS OperadorFinNombre,
    te.ConfiguracionCorridaInicioID,
    te.FechaHoraInicio,
    te.FechaHoraUltimoCorte,
    te.FechaHoraFin,
    te.ContadorInicio,
    te.ContadorUltimoCorte,
    te.ContadorFin,
    te.Estado,
    te.Motivo,
    te.Observaciones,
    te.UsuarioCreacionID,
    te.FechaCreacion,
    te.UsuarioModificacionID,
    te.FechaModificacion,
    te.UsuarioCancelacionID,
    te.FechaCancelacion,
    te.MotivoCancelacion,
    te.Activo
FROM dbo.Produccion_TiempoExtra te
LEFT JOIN dbo.Persona pi ON pi.PersonaID=te.OperadorInicioID
LEFT JOIN dbo.Persona pf ON pf.PersonaID=te.OperadorFinID
WHERE te.EjecucionProduccionID=@EjecucionProduccionID
  AND te.Activo=1
ORDER BY te.TiempoExtraID DESC;";

            await using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.Add("@EjecucionProduccionID", SqlDbType.Int).Value = ejecucionProduccionId;
                await using var rd = await cmd.ExecuteReaderAsync();

                while (await rd.ReadAsync()) lista.Add(MapearTiempoExtra(rd));
            }

            var cortes = (await ObtenerCortesTiemposExtraAsync(lista.Select(x => x.TiempoExtraID), cn))
                .ToLookup(x => x.TiempoExtraID);
            foreach (var item in lista)
                item.Cortes = cortes[item.TiempoExtraID].ToList();

            return lista;
        }

        private Task<List<ProduccionTiempoExtraCorteVm>> ObtenerCortesTiempoExtraAsync(int tiempoExtraId, SqlConnection cn, SqlTransaction? tx = null)
            => ObtenerCortesTiemposExtraAsync(new[] { tiempoExtraId }, cn, tx);

        private static async Task<List<ProduccionTiempoExtraCorteVm>> ObtenerCortesTiemposExtraAsync(
            IEnumerable<int> tiemposExtraIds, SqlConnection cn, SqlTransaction? tx = null)
        {
            const string sql = @"
SELECT
    rh.RegistroHoraID,
    rh.TiempoExtraID,
    ISNULL(rh.NumeroCorteTiempoExtra,0) AS NumeroCorteTiempoExtra,
    ISNULL(rh.OperadorID,0) AS OperadorID,
    LTRIM(RTRIM(CONCAT(ISNULL(p.Nombre,N''),N' ',ISNULL(p.ApellidoPaterno,N''),N' ',ISNULL(p.ApellidoMaterno,N'')))) AS OperadorNombre,
    rh.FechaProduccion,
    rh.HoraInicio,
    rh.HoraFin,
    si.ContadorInicial,
    sf.ContadorFinal,
    ISNULL(rh.PiezasCalculadasContador,0) AS PiezasCalculadasContador,
    ISNULL(rh.CantidadOK,0) AS CantidadOK,
    ISNULL(rh.CantidadSospechosa,0) AS CantidadSospechosa,
    ISNULL(rh.CantidadScrap,0) AS CantidadScrap,
    ISNULL(rh.MinutosProductivos,0) AS MinutosProductivos,
    rh.ObjetivoBloque,
    rh.Observaciones,
    CASE
        WHEN te.FechaHoraFin IS NOT NULL
         AND rh.NumeroCorteTiempoExtra=
            (
                SELECT MAX(r2.NumeroCorteTiempoExtra)
                FROM dbo.Produccion_RegistroHora r2
                WHERE r2.TiempoExtraID=rh.TiempoExtraID
                  AND r2.Activo=1
            )
        THEN CAST(1 AS BIT)
        ELSE CAST(0 AS BIT)
    END AS EsCorteFinal
FROM dbo.Produccion_RegistroHora rh
INNER JOIN dbo.Produccion_TiempoExtra te ON te.TiempoExtraID=rh.TiempoExtraID
LEFT JOIN dbo.Persona p ON p.PersonaID=rh.OperadorID
OUTER APPLY
(
    SELECT TOP(1) s.ContadorInicial
    FROM dbo.Produccion_RegistroHoraSegmentos s
    WHERE s.RegistroHoraID=rh.RegistroHoraID
      AND s.Activo=1
    ORDER BY s.NumeroSegmento
) si
OUTER APPLY
(
    SELECT TOP(1) s.ContadorFinal
    FROM dbo.Produccion_RegistroHoraSegmentos s
    WHERE s.RegistroHoraID=rh.RegistroHoraID
      AND s.Activo=1
    ORDER BY s.NumeroSegmento DESC
) sf
WHERE rh.TiempoExtraID IN (/*NSQ_IDS*/)
  AND rh.Activo=1
  AND ISNULL(rh.EsTiempoExtra,0)=1
ORDER BY rh.TiempoExtraID,rh.NumeroCorteTiempoExtra,rh.RegistroHoraID;";
            return await ERP.NSQuell.Helpers.SqlLecturaPorIds.LeerAsync(
                cn, tx, tiemposExtraIds.Where(id => id >= 0), sql, rd =>
            {
                var fecha = Convert.ToDateTime(rd["FechaProduccion"]).Date;
                var horaInicio = (TimeSpan)rd["HoraInicio"];
                var horaFin = (TimeSpan)rd["HoraFin"];
                var fechaInicio = fecha.Add(horaInicio);
                var fechaFin = fecha.Add(horaFin);
                if (fechaFin <= fechaInicio) fechaFin = fechaFin.AddDays(1);
                return new ProduccionTiempoExtraCorteVm
                {
                    RegistroHoraID = Convert.ToInt32(rd["RegistroHoraID"]),
                    TiempoExtraID = Convert.ToInt32(rd["TiempoExtraID"]),
                    NumeroCorte = Convert.ToInt32(rd["NumeroCorteTiempoExtra"]),
                    OperadorID = Convert.ToInt32(rd["OperadorID"]),
                    OperadorNombre = rd["OperadorNombre"] == DBNull.Value ? null : rd["OperadorNombre"]?.ToString()?.Trim(),
                    FechaHoraInicio = fechaInicio,
                    FechaHoraFin = fechaFin,
                    ContadorInicial = rd["ContadorInicial"] == DBNull.Value ? null : Convert.ToInt64(rd["ContadorInicial"]),
                    ContadorFinal = rd["ContadorFinal"] == DBNull.Value ? null : Convert.ToInt64(rd["ContadorFinal"]),
                    PiezasCalculadasContador = Convert.ToInt32(rd["PiezasCalculadasContador"]),
                    CantidadOK = Convert.ToInt32(rd["CantidadOK"]),
                    CantidadSospechosa = Convert.ToInt32(rd["CantidadSospechosa"]),
                    CantidadScrap = Convert.ToInt32(rd["CantidadScrap"]),
                    MinutosProductivos = Convert.ToDecimal(rd["MinutosProductivos"]),
                    ObjetivoBloque = rd["ObjetivoBloque"] == DBNull.Value ? null : Convert.ToInt32(rd["ObjetivoBloque"]),
                    EsCorteFinal = Convert.ToBoolean(rd["EsCorteFinal"]),
                    Observaciones = rd["Observaciones"] == DBNull.Value ? null : rd["Observaciones"]?.ToString()?.Trim()
                };
            });
        }
    }
}
