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
        private async Task<List<ProduccionRegistroHoraVm>> ObtenerRegistrosHoraAsync(int ejecucionProduccionId, SqlConnection cn)
        {
            var lista = new List<ProduccionRegistroHoraVm>();
            const string sql = @"
SELECT
    RegistroHoraID,
    EjecucionProduccionID,
    ProgramaProduccionID,
    SolicitudProduccionID,
    MaquinaID,
    OperadorID,
    FechaProduccion,
    HoraInicio,
    HoraFin,
    ISNULL(CantidadOK,0) AS CantidadOK,
    ISNULL(CantidadSospechosa,0) AS CantidadSospechosa,
    ISNULL(CantidadScrap,0) AS CantidadScrap,
    ObjetivoHora,
    ObjetivoBloque,
    CumplioObjetivo,
    DiferenciaObjetivo,
    PorcentajeCumplimiento,
    PiezasCalculadasContador,
    MinutosProductivos,
    ISNULL(EsTiempoExtra,0) AS EsTiempoExtra,
    TipoBloque,
    TiempoExtraID,
    NumeroCorteTiempoExtra,
    ISNULL(TieneCambioConfiguracion,0) AS TieneCambioConfiguracion,
    ISNULL(TieneReinicioContador,0) AS TieneReinicioContador,
    Observaciones,
    UsuarioCreacionID,
    FechaCreacion,
    UsuarioModificacionID,
    FechaModificacion,
    Activo
FROM dbo.Produccion_RegistroHora
WHERE EjecucionProduccionID=@EjecucionProduccionID
  AND Activo=1
ORDER BY FechaProduccion DESC,HoraInicio DESC,RegistroHoraID DESC;";
            await using (var cmd = new SqlCommand(sql, cn))
            {
                cmd.Parameters.Add("@EjecucionProduccionID", SqlDbType.Int).Value = ejecucionProduccionId;
                await using var rd = await cmd.ExecuteReaderAsync();
                while (await rd.ReadAsync())
                {
                    lista.Add(new ProduccionRegistroHoraVm
                    {
                        RegistroHoraID = Entero(rd, "RegistroHoraID"),
                        EjecucionProduccionID = Entero(rd, "EjecucionProduccionID"),
                        ProgramaProduccionID = Entero(rd, "ProgramaProduccionID"),
                        SolicitudProduccionID = NullableEntero(rd, "SolicitudProduccionID"),
                        MaquinaID = NullableEntero(rd, "MaquinaID"),
                        OperadorID = NullableEntero(rd, "OperadorID"),
                        FechaProduccion = Fecha(rd, "FechaProduccion"),
                        HoraInicio = Tiempo(rd, "HoraInicio"),
                        HoraFin = Tiempo(rd, "HoraFin"),
                        CantidadOK = Entero(rd, "CantidadOK"),
                        CantidadSospechosa = Entero(rd, "CantidadSospechosa"),
                        CantidadScrap = Entero(rd, "CantidadScrap"),
                        ObjetivoHora = NullableEntero(rd, "ObjetivoHora"),
                        ObjetivoBloque = NullableEntero(rd, "ObjetivoBloque"),
                        CumplioObjetivo = rd["CumplioObjetivo"] == DBNull.Value ? null : Convert.ToBoolean(rd["CumplioObjetivo"]),
                        DiferenciaObjetivo = NullableEntero(rd, "DiferenciaObjetivo"),
                        PorcentajeCumplimiento = rd["PorcentajeCumplimiento"] == DBNull.Value ? null : Convert.ToDecimal(rd["PorcentajeCumplimiento"]),
                        PiezasCalculadasContador = rd["PiezasCalculadasContador"] == DBNull.Value ? null : Convert.ToInt32(rd["PiezasCalculadasContador"]),
                        MinutosProductivos = rd["MinutosProductivos"] == DBNull.Value ? null : Convert.ToDecimal(rd["MinutosProductivos"]),
                        EsTiempoExtra = rd["EsTiempoExtra"] != DBNull.Value && Convert.ToBoolean(rd["EsTiempoExtra"]),
                        TipoBloque = TextoNullable(rd, "TipoBloque"),
                        TiempoExtraID = NullableEntero(rd, "TiempoExtraID"),
                        NumeroCorteTiempoExtra = NullableEntero(rd, "NumeroCorteTiempoExtra"),
                        TieneCambioConfiguracion = rd["TieneCambioConfiguracion"] != DBNull.Value && Convert.ToBoolean(rd["TieneCambioConfiguracion"]),
                        TieneReinicioContador = rd["TieneReinicioContador"] != DBNull.Value && Convert.ToBoolean(rd["TieneReinicioContador"]),
                        Observaciones = TextoNullable(rd, "Observaciones"),
                        UsuarioCreacionID = NullableEntero(rd, "UsuarioCreacionID"),
                        FechaCreacion = Fecha(rd, "FechaCreacion"),
                        UsuarioModificacionID = NullableEntero(rd, "UsuarioModificacionID"),
                        FechaModificacion = NullableFecha(rd, "FechaModificacion"),
                        Activo = Booleano(rd, "Activo")
                    });
                }
            }
            if (lista.Count == 0) return lista;

            // Conservar exactamente los IDs seleccionados en la consulta principal.
            // No filtrar por una segunda copia de EjecucionProduccionID en las tablas hijas.
            var ids = lista.Select(r => r.RegistroHoraID).ToArray();
            var segmentos = (await ObtenerSegmentosRegistrosHoraAsync(ids, cn))
                .ToLookup(x => x.RegistroHoraID);
            var ajustes = (await ObtenerAjustesProduccionRegistrosHoraAsync(ids, cn))
                .ToLookup(x => x.RegistroHoraID);

            foreach (var registro in lista)
            {
                registro.Segmentos = segmentos[registro.RegistroHoraID].ToList();
                registro.AjustesProduccion = ajustes[registro.RegistroHoraID].ToList();
                registro.AjustadoPorProduccion = registro.AjustesProduccion.Count > 0;
            }
            return lista;
        }
        private Task<List<ProduccionRegistroHoraSegmentoVm>> ObtenerSegmentosRegistroHoraAsync(int registroHoraId, SqlConnection cn)
            => ObtenerSegmentosRegistrosHoraAsync(new[] { registroHoraId }, cn);

        private static async Task<List<ProduccionRegistroHoraSegmentoVm>> ObtenerSegmentosRegistrosHoraAsync(
            IEnumerable<int> registroHoraIds, SqlConnection cn)
        {
            const string sql = @"
SELECT
    RegistroHoraSegmentoID,
    RegistroHoraID,
    EjecucionProduccionID,
    ConfiguracionCorridaID,
    NumeroSegmento,
    FechaHoraInicio,
    FechaHoraFin,
    ISNULL(MinutosProductivos,0) AS MinutosProductivos,
    ContadorInicial,
    ContadorFinal,
    CavidadesUsadas,
    TiempoCicloSegundos,
    ObjetivoHoraCalculado,
    ObjetivoSegmentoCalculado,
    Observaciones,
    UsuarioCreacionID,
    FechaCreacion,
    Activo
FROM dbo.Produccion_RegistroHoraSegmentos
WHERE RegistroHoraID IN (/*NSQ_IDS*/)
  AND Activo=1
ORDER BY RegistroHoraID,NumeroSegmento,RegistroHoraSegmentoID;";

            return await ERP.NSQuell.Helpers.SqlLecturaPorIds.LeerAsync(
                cn, null, registroHoraIds.Where(id => id > 0), sql, rd =>
            {
                var contadorInicial = rd["ContadorInicial"] == DBNull.Value ? 0L : Convert.ToInt64(rd["ContadorInicial"]);
                var contadorFinal = rd["ContadorFinal"] == DBNull.Value ? 0L : Convert.ToInt64(rd["ContadorFinal"]);
                var cavidades = rd["CavidadesUsadas"] == DBNull.Value ? 0 : Convert.ToInt32(rd["CavidadesUsadas"]);
                var ciclos = contadorFinal >= contadorInicial ? contadorFinal - contadorInicial : 0L;
                var piezasCalculadas = checked(ciclos * (long)cavidades);

                return new ProduccionRegistroHoraSegmentoVm
                {
                    RegistroHoraSegmentoID = Convert.ToInt64(rd["RegistroHoraSegmentoID"]),
                    RegistroHoraID = Convert.ToInt32(rd["RegistroHoraID"]),
                    EjecucionProduccionID = Convert.ToInt32(rd["EjecucionProduccionID"]),
                    ConfiguracionCorridaID = Convert.ToInt32(rd["ConfiguracionCorridaID"]),
                    NumeroSegmento = Convert.ToInt32(rd["NumeroSegmento"]),
                    FechaHoraInicio = Convert.ToDateTime(rd["FechaHoraInicio"]),
                    FechaHoraFin = Convert.ToDateTime(rd["FechaHoraFin"]),
                    MinutosProductivos = rd["MinutosProductivos"] == DBNull.Value ? 0m : Convert.ToDecimal(rd["MinutosProductivos"]),
                    ContadorInicial = contadorInicial,
                    ContadorFinal = contadorFinal,
                    CiclosPeriodo = ciclos,
                    CavidadesUsadas = cavidades,
                    TiempoCicloSegundos = rd["TiempoCicloSegundos"] == DBNull.Value ? 0m : Convert.ToDecimal(rd["TiempoCicloSegundos"]),
                    PiezasCalculadas = piezasCalculadas,
                    ObjetivoHoraCalculado = rd["ObjetivoHoraCalculado"] == DBNull.Value ? 0m : Convert.ToDecimal(rd["ObjetivoHoraCalculado"]),
                    ObjetivoSegmentoCalculado = rd["ObjetivoSegmentoCalculado"] == DBNull.Value ? null : Convert.ToDecimal(rd["ObjetivoSegmentoCalculado"]),
                    Observaciones = rd["Observaciones"] == DBNull.Value ? null : rd["Observaciones"]?.ToString()?.Trim(),
                    UsuarioCreacionID = rd["UsuarioCreacionID"] == DBNull.Value ? null : Convert.ToInt32(rd["UsuarioCreacionID"]),
                    FechaCreacion = Convert.ToDateTime(rd["FechaCreacion"]),
                    Activo = rd["Activo"] != DBNull.Value && Convert.ToBoolean(rd["Activo"])
                };
            });
        }
    }
}
