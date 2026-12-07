using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Hosting;

namespace ERP.NSQuell.Servicios;

// No confiar en el nombre del sitio IIS, el asunto ni la lista blanca.
internal enum ModoCorreoErp { Bloqueado, Test, Produccion }

internal static class PoliticaCorreoEntorno
{
    internal const string DestinoTest = "sistemas.gq@nsquell.com.mx";
    internal const string BaseTest = "https://erpnsqt.nsgroup.com.mx";
    internal const string BaseProd = "https://erp.quell.nsgroup.com.mx";

    internal static async Task<ModoCorreoErp> LeerAsync(SqlConnection cn,
        IHostEnvironment ambiente, CancellationToken ct = default)
    {
        const string sql = """
SELECT CASE WHEN UPPER(DB_NAME())=N'ERP_QUELL'
  AND UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')))=N'ERP_TEST' THEN 1
WHEN UPPER(DB_NAME())=N'ERP_QUELL'
  AND UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')))=N'ERP_PROD' THEN 2
ELSE 0 END;
""";
        await using var cmd=new SqlCommand(sql,cn){CommandTimeout=5};
        var valor=Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        // TEST no envia SMTP, tampoco al buzón de Sistemas. El entorno
        // se identifica por la base real, no por el nombre del sitio ni JSON.
        return valor==2 && ambiente.IsProduction()
            ? ModoCorreoErp.Produccion : ModoCorreoErp.Bloqueado;
    }

    internal static string AsuntoTest(string asunto) =>
        asunto.StartsWith("[TEST]",StringComparison.OrdinalIgnoreCase)
            ? asunto : "[TEST] "+asunto;
}
