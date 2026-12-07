using Microsoft.Data.SqlClient;
using System.Data;

namespace ERP.NSQuell.Servicios;

// NSQ_ALERTAS_STOCK_MP_V2_0. Un correo por episodio/material u OF, no por cada revisión.
public sealed class AlmacenStockAlertaService
{
    private readonly IConfiguration _config;
    private readonly ICorreoErpBackgroundQueue _queue;
    private readonly ILogger<AlmacenStockAlertaService> _logger;
    public AlmacenStockAlertaService(IConfiguration config,ICorreoErpBackgroundQueue queue,ILogger<AlmacenStockAlertaService> logger)
    {_config=config;_queue=queue;_logger=logger;}
    public async Task RevisarAsync(CancellationToken ct=default)
    {
        try
        {
            await using var cn=new SqlConnection(_config.GetConnectionString("DefaultConnection"));await cn.OpenAsync(ct);
            await using(var cmd=new SqlCommand("dbo.usp_NSQ_AlmacenStockAlertasV1",cn){CommandType=CommandType.StoredProcedure,CommandTimeout=20})
                await cmd.ExecuteNonQueryAsync(ct);
            // Cancelar correos pendientes de una escasez ya resuelta. Conservar el historial de enviados.
            await using(var cmd=new SqlCommand("""
UPDATE q SET Estado=N'CANCELADO',UltimoResultado=N'Faltante resuelto antes de enviar.'
FROM dbo.NSQ_CorreoSalida q INNER JOIN dbo.NSQ_StockAlertasMP a
 ON q.Referencia=CONCAT(N'STOCK:',a.AlertaID)
WHERE a.Activa=0 AND q.Estado IN(N'PENDIENTE',N'REINTENTO',N'BLOQUEADO') AND q.CodigoEvento=N'MP_STOCK_ALERTA_V2';
""",cn))await cmd.ExecuteNonQueryAsync(ct);
            var avisos=new List<(int ID,string Titulo,string Mensaje,string Url)>();
            await using(var cmd=new SqlCommand("SELECT a.AlertaID,a.Titulo,a.Mensaje,a.UrlDestino FROM dbo.NSQ_StockAlertasMP a WHERE a.Activa=1 AND a.MaterialID IS NOT NULL AND a.CorreoEncolado IS NULL AND EXISTS(SELECT 1 FROM dbo.Notificaciones n WHERE n.CodigoEvento=N'MP_STOCK_ALERTA_V1' AND n.IdOrigen=a.AlertaID AND n.FechaCreacion>DATEADD(DAY,-7,SYSDATETIME()) AND n.FechaEliminacion IS NULL) ORDER BY a.AlertaID;",cn))
            {await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))avisos.Add((Convert.ToInt32(rd[0]),Convert.ToString(rd[1])??"",Convert.ToString(rd[2])??"",Convert.ToString(rd[3])??""));}
            foreach(var a in avisos)
            {
                var ids=new List<int>();
                // Los destinatarios son exactamente los usuarios de Almacén de la notificación interna.
                await using(var cmd=new SqlCommand("SELECT DISTINCT n.UsuarioId FROM dbo.Notificaciones n INNER JOIN dbo.Usuarios u ON u.UsuarioID=n.UsuarioId AND u.Activo=1 INNER JOIN dbo.Departamentos d ON d.DepartamentoID=u.DepartamentoID AND d.Activo=1 WHERE d.NombreDepartamento COLLATE Latin1_General_100_CI_AI=N'Almacén' AND n.CodigoEvento=N'MP_STOCK_ALERTA_V1' AND n.IdOrigen=@ID;",cn))
                {cmd.Parameters.Add("@ID",SqlDbType.Int).Value=a.ID;await using var rd=await cmd.ExecuteReaderAsync(ct);while(await rd.ReadAsync(ct))ids.Add(Convert.ToInt32(rd[0]));}
                if(ids.Count==0){_logger.LogWarning("Alerta MP #{ID}: no hay usuarios activos de Almacén para avisar.",a.ID);continue;}
                if(await _queue.EnqueueAsync(new CorreoErpTrabajo(ids,a.Titulo,a.Mensaje,a.Url,"MP_STOCK_ALERTA_V2","Almacén",true,"Revisar faltante",$"STOCK:{a.ID}"),ct))
                {await using var cmd=new SqlCommand("UPDATE dbo.NSQ_StockAlertasMP SET CorreoEncolado=SYSDATETIME() WHERE AlertaID=@ID AND Activa=1 AND CorreoEncolado IS NULL;",cn);cmd.Parameters.Add("@ID",SqlDbType.Int).Value=a.ID;await cmd.ExecuteNonQueryAsync(ct);}
            }
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){}
        catch(Exception ex){_logger.LogError(ex,"No se pudo revisar o avisar stock MP; la operación confirmada se conserva y el monitor reintentará.");}
    }
}

public sealed class AlmacenStockAlertaWorker : BackgroundService
{
    private const int IntervaloOriginalSegundos = 30;
    private const int IntervaloTestPredeterminadoSegundos = 120;
    private readonly IServiceScopeFactory _scopes;
    private readonly IConfiguration _config;
    private readonly ILogger<AlmacenStockAlertaWorker> _logger;

    public AlmacenStockAlertaWorker(
        IServiceScopeFactory scopes,
        IConfiguration config,
        ILogger<AlmacenStockAlertaWorker> logger)
    {
        _scopes = scopes;
        _config = config;
        _logger = logger;
    }

    // Solo la instancia ERP_TEST puede utilizar la nueva frecuencia.
    // No se confia en ASPNETCORE_ENVIRONMENT ni en el nombre del host de IIS.
    private async Task<int> ResolverIntervaloAsync(string? cadena, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cadena))
            return IntervaloOriginalSegundos;

        try
        {
            await using var cn = new SqlConnection(cadena);
            await cn.OpenAsync(ct);
            const string sql = """
                SELECT CONVERT(bit, CASE
                    WHEN DB_NAME() = N'ERP_QUELL'
                     AND UPPER(CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName'))) = N'ERP_TEST'
                    THEN 1 ELSE 0 END);
                """;
            await using var cmd = new SqlCommand(sql, cn) { CommandTimeout = 5 };
            if (!Convert.ToBoolean(await cmd.ExecuteScalarAsync(ct) ?? false))
                return IntervaloOriginalSegundos;

            var valor = _config["Rendimiento:AlertasStockTestIntervaloSegundos"];
            var segundos = IntervaloTestPredeterminadoSegundos;
            if (!string.IsNullOrWhiteSpace(valor) &&
                (!int.TryParse(valor, out segundos) || segundos < 30 || segundos > 300))
            {
                _logger.LogWarning("Intervalo de alertas de stock TEST invalido (30 a 300 segundos). Se conserva el intervalo original.");
                return IntervaloOriginalSegundos;
            }

            _logger.LogInformation("Monitor de stock ERP_TEST: intervalo de {Segundos} segundos.", segundos);
            return segundos;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // No registrar cadenas de conexion ni datos sensibles.
            _logger.LogWarning("No se pudo verificar la instancia del monitor de stock ({Tipo}). Se conserva la frecuencia original.", ex.GetType().Name);
            return IntervaloOriginalSegundos;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var cadenaVerificada = _config.GetConnectionString("DefaultConnection");
            var intervalo = await ResolverIntervaloAsync(cadenaVerificada, stoppingToken);

            // Revision inmediata al iniciar. No se acumulan ejecuciones durante
            // una revision larga; cada ciclo espera despues de terminar.
            while (!stoppingToken.IsCancellationRequested)
            {
                var cadenaActual = _config.GetConnectionString("DefaultConnection");
                if (!string.Equals(cadenaActual, cadenaVerificada, StringComparison.Ordinal))
                {
                    cadenaVerificada = cadenaActual;
                    intervalo = await ResolverIntervaloAsync(cadenaVerificada, stoppingToken);
                }

                using (var scope = _scopes.CreateScope())
                {
                    await scope.ServiceProvider
                        .GetRequiredService<AlmacenStockAlertaService>()
                        .RevisarAsync(stoppingToken);
                }

                await Task.Delay(TimeSpan.FromSeconds(intervalo), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
