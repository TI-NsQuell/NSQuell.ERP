using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ERP.NSQuell.Helpers;

/// <summary>
/// Lecturas por lotes de claves enteras, sin interpolar datos en SQL ni usar
/// un comando por fila. El SQL y su marcador provienen de codigo interno.
/// </summary>
internal static class SqlLecturaPorIds
{
    internal const int TamanoLote = 500;
    private const string Marcador = "/*NSQ_IDS*/";

    internal static async Task<List<T>> LeerAsync<T>(
        SqlConnection connection,
        SqlTransaction? transaction,
        IEnumerable<int> ids,
        string sql,
        Func<SqlDataReader, T> mapear,
        CancellationToken cancellationToken = default)
    {
        if (sql.IndexOf(Marcador, StringComparison.Ordinal) < 0)
            throw new ArgumentException("Falta el marcador de claves SQL.", nameof(sql));

        var resultado = new List<T>();

        // Sin IDs no hay consultas. Distinct evita repetir filas entre lotes.
        // 500 parametros dejan margen frente al limite de 2100 de SQL Server.
        foreach (var lote in ids.Distinct().Chunk(TamanoLote))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var nombres = new string[lote.Length];
            for (var i = 0; i < lote.Length; i++)
                nombres[i] = "@nsqId" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);

            var consulta = sql.Replace(Marcador, string.Join(",", nombres), StringComparison.Ordinal);
            await using var cmd = new SqlCommand(consulta, connection, transaction);
            for (var i = 0; i < lote.Length; i++)
                cmd.Parameters.Add(nombres[i], SqlDbType.Int).Value = lote[i];

            await using var rd = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await rd.ReadAsync(cancellationToken))
                resultado.Add(mapear(rd));
        }

        return resultado;
    }
}
