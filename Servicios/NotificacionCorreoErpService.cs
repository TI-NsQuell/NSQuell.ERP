using System.Net;
using ERP.NSQuell.Models.Opciones;
using Microsoft.Extensions.Options;

namespace ERP.NSQuell.Servicios;

/// <summary>
/// Adaptador único entre las notificaciones internas del ERP y el servicio SMTP existente.
/// Reutiliza ServicioNotificaciones, por lo que conserva Habilitado/SoloPruebas/ListaBlanca.
/// </summary>
public sealed class NotificacionCorreoErpService
{
    private readonly ServicioNotificaciones _correo;
    private readonly CorreoOpciones _opciones;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<NotificacionCorreoErpService> _logger;

    public NotificacionCorreoErpService(
        ServicioNotificaciones correo,
        IOptions<CorreoOpciones> opciones,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<NotificacionCorreoErpService> logger)
    {
        _correo = correo;
        _opciones = opciones.Value;
        _configuration = configuration;
        _environment = environment;
        _logger = logger;
    }

    internal async Task<bool> CorreoHabilitadoAsync() =>
        _opciones.Habilitado && await _correo.ResolverModoCorreoAsync() == ModoCorreoErp.Produccion;

    public async Task<ServicioNotificaciones.ResultadoEnvio> EnviarAUsuariosAsync(
        IEnumerable<int> usuarioIds,
        string titulo,
        string mensaje,
        string? urlDestino,
        string? codigoEvento = null,
        string? departamento = null,
        bool urgente = false,
        string? textoBoton = null)
    {
        var ids = (usuarioIds ?? Enumerable.Empty<int>())
            .Where(x => x > 0)
            .Distinct()
            .OrderBy(x => x)
            .ToList();

        if (ids.Count == 0)
            return new ServicioNotificaciones.ResultadoEnvio();

        // Configuración incompleta es un bloqueo visible y reintentable, no un envío exitoso.
        var motivoBloqueo = !_opciones.Habilitado ? "Correo deshabilitado globalmente."
            : string.IsNullOrWhiteSpace(_opciones.SmtpHost) ? "Falta CorreoNotificaciones:SmtpHost."
            : string.IsNullOrWhiteSpace(_opciones.Remitente) ? "Falta CorreoNotificaciones:Remitente."
            : !string.IsNullOrWhiteSpace(_opciones.Usuario) && string.IsNullOrWhiteSpace(_opciones.Contrasena)
                ? "Falta contraseña SMTP. Configura NSQ_SMTP_PASSWORD en el proceso ERP o CorreoNotificaciones:Contrasena."
                : null;
        if (motivoBloqueo != null)
        {
            _logger.LogWarning("Correo ERP bloqueado: {Motivo}", motivoBloqueo);
            return new ServicioNotificaciones.ResultadoEnvio { Encontrados=ids.Count, FiltradosPorCandados=ids.Count, Mensajes=new List<string>{motivoBloqueo} };
        }

        var modo=await _correo.ResolverModoCorreoAsync();
        if(modo==ModoCorreoErp.Bloqueado)
            return new ServicioNotificaciones.ResultadoEnvio{Encontrados=ids.Count,
                FiltradosPorCandados=ids.Count,Mensajes=new List<string>{"Ambiente SQL no autorizado."}};
        var entorno=modo==ModoCorreoErp.Test?"TEST":"PRODUCCION";
        var prefijoEntorno = entorno == "TEST" ? "[TEST]" : string.Empty;

        var asunto = urgente
            ? $"{prefijoEntorno}[URGENTE][NS QUELL] {titulo}"
            : $"{prefijoEntorno}[NS QUELL] {titulo}";

        var urlAbsoluta = ConstruirUrlAbsoluta(urlDestino,modo);
        var boton = string.IsNullOrWhiteSpace(textoBoton)
            ? ResolverTextoBoton(codigoEvento)
            : textoBoton.Trim();

        var html = ConstruirHtml(
            titulo,
            mensaje,
            departamento,
            codigoEvento,
            urlAbsoluta,
            boton,
            urgente,
            entorno);

        try
        {
            // El transporte impone el destino único en TEST aunque SoloPruebas=false.
            // PROD conserva los candados y utiliza únicamente destinatarios del evento.
            // Producción real: UsuarioID -> PersonaID -> Persona.Correo, BCC por lote.
            return await _correo.EnviarCursosAUsuariosAsync(
                ids,
                asunto,
                html,
                batchSize: 40);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Fallo enviando correo ERP para {CodigoEvento} a {Usuarios} usuario(s).",
                codigoEvento ?? "SIN_CODIGO",
                ids.Count);

            return new ServicioNotificaciones.ResultadoEnvio
            {
                Encontrados = ids.Count,
                Errores = 1,
                Mensajes = new List<string> { ex.Message }
            };
        }
    }

    public async Task<List<int>> ObtenerUsuariosDepartamentoAsync(string departamento)
    {
        departamento = (departamento ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(departamento))
            return new List<int>();

        var cs = _configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Falta ConnectionStrings:DefaultConnection.");

        const string sql = """
SELECT DISTINCT
    u.UsuarioID
FROM dbo.Usuarios u
LEFT JOIN dbo.Departamentos d
    ON d.DepartamentoID=u.DepartamentoID
INNER JOIN dbo.Persona p
    ON p.PersonaID=u.PersonaID
WHERE ISNULL(u.Activo,1)=1
  AND p.Correo IS NOT NULL
  AND LTRIM(RTRIM(p.Correo))<>N''
  AND ISNULL(p.EsColaboradorActivo,0)=1
  AND ISNULL(d.Activo,0)=1
  AND d.NombreDepartamento COLLATE Latin1_General_100_CI_AI
      = @Departamento COLLATE Latin1_General_100_CI_AI
ORDER BY u.UsuarioID;
""";

        var salida = new List<int>();

        await using var cn = new Microsoft.Data.SqlClient.SqlConnection(cs);
        await cn.OpenAsync();

        await using var cmd = new Microsoft.Data.SqlClient.SqlCommand(sql, cn);
        cmd.Parameters.Add("@Departamento", System.Data.SqlDbType.NVarChar, 150).Value = departamento;

        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
            salida.Add(Convert.ToInt32(rd["UsuarioID"]));

        return salida;
    }

    private static string? ConstruirUrlAbsoluta(string? urlDestino, ModoCorreoErp modo)
    {
        if(string.IsNullOrWhiteSpace(urlDestino)) return null;
        var destino=urlDestino.Trim();
        var baseUrl=modo==ModoCorreoErp.Test?PoliticaCorreoEntorno.BaseTest:PoliticaCorreoEntorno.BaseProd;
        if(Uri.TryCreate(destino,UriKind.Absolute,out var absoluta) &&
           (absoluta.Scheme==Uri.UriSchemeHttp || absoluta.Scheme==Uri.UriSchemeHttps))
        {
            if(!absoluta.IsLoopback &&
               !absoluta.Host.Equals("erpnsqt.nsgroup.com.mx",StringComparison.OrdinalIgnoreCase) &&
               !absoluta.Host.Equals("erp.quell.nsgroup.com.mx",StringComparison.OrdinalIgnoreCase))
                return null;
            return baseUrl+absoluta.PathAndQuery+absoluta.Fragment;
        }
        return destino.StartsWith('/') && !destino.StartsWith("//",StringComparison.Ordinal) &&
               !destino.Contains('\\') ? baseUrl+destino : null;
    }

    private static string ResolverTextoBoton(string? codigoEvento)
    {
        var codigo = (codigoEvento ?? string.Empty).Trim().ToUpperInvariant();

        if (codigo == "OF_CREADA") return "Consultar OF";
        if (codigo.StartsWith("ALMACEN_MP_")) return "Ver movimiento MP";
        if (codigo.StartsWith("ALMACEN_EMBALAJE_")) return "Ver movimiento de embalaje";
        if (codigo == "PLANEACION_REPROGRAMACION") return "Ver reprogramación";
        if (codigo.Contains("CALIDAD")) return "Atender en Calidad";
        if (codigo.Contains("GP12")) return "Abrir GP12";
        if (codigo.Contains("LOGISTICA") || codigo.Contains("EMBARQUE")) return "Ver embarque";

        return "Abrir en ERP";
    }

    private static string ConstruirHtml(
        string titulo,
        string mensaje,
        string? departamento,
        string? codigoEvento,
        string? urlAbsoluta,
        string textoBoton,
        bool urgente,
        string entorno)
    {
        var tituloHtml = WebUtility.HtmlEncode(titulo ?? string.Empty);
        var mensajeHtml = WebUtility.HtmlEncode(mensaje ?? string.Empty)
            .Replace("\r\n", "<br>")
            .Replace("\n", "<br>");

        var departamentoHtml =
            WebUtility.HtmlEncode(
                string.IsNullOrWhiteSpace(departamento)
                    ? "No especificado"
                    : departamento.Trim());

        var codigoHtml =
            WebUtility.HtmlEncode(
                string.IsNullOrWhiteSpace(codigoEvento)
                    ? "SIN_CODIGO"
                    : codigoEvento.Trim());

        var entornoHtml = WebUtility.HtmlEncode(entorno);
        var fechaHtml = WebUtility.HtmlEncode(
            DateTime.Now.ToString("dd/MM/yyyy HH:mm"));

        var botonHtml = WebUtility.HtmlEncode(textoBoton);
        var urlHtml = WebUtility.HtmlEncode(urlAbsoluta ?? string.Empty);

        var etiqueta = urgente
            ? "<span style=\"display:inline-block;padding:6px 10px;border-radius:999px;background:#fee2e2;color:#991b1b;font-size:11px;font-weight:800;letter-spacing:.5px\">ATENCION REQUERIDA</span>"
            : "<span style=\"display:inline-block;padding:6px 10px;border-radius:999px;background:#dbeafe;color:#1e40af;font-size:11px;font-weight:800;letter-spacing:.5px\">NOTIFICACION ERP</span>";

        var alerta = urgente
            ? """
              <tr>
                <td style="padding:0 28px 18px 28px">
                  <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"
                         style="background:#fff7ed;border-left:4px solid #f97316;border-radius:8px">
                    <tr>
                      <td style="padding:13px 15px;color:#9a3412;font-size:14px;line-height:1.45;font-weight:700">
                        La operacion requiere atencion del departamento responsable.
                      </td>
                    </tr>
                  </table>
                </td>
              </tr>
              """
            : string.Empty;

        var cta = string.IsNullOrWhiteSpace(urlAbsoluta)
            ? """
              <tr>
                <td style="padding:4px 28px 22px 28px;color:#64748b;font-size:12px">
                  Este evento no tiene un acceso directo seguro. Ingresa al ERP desde tu menu habitual.
                </td>
              </tr>
              """
            : $"""
              <tr>
                <td style="padding:4px 28px 24px 28px">
                  <a href="{urlHtml}"
                     style="display:inline-block;background:#f47b20;color:#ffffff;text-decoration:none;font-size:14px;font-weight:800;padding:12px 18px;border-radius:8px">
                    {botonHtml}
                  </a>
                </td>
              </tr>
              """;

        return $"""
<!doctype html>
<html>
<head>
  <meta charset="utf-8">
  <meta name="color-scheme" content="light">
  <meta name="supported-color-schemes" content="light">
</head>
<body style="margin:0;padding:0;background:#eef2f7;font-family:Segoe UI,Arial,sans-serif;color:#172033">
  <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"
         style="width:100%;background:#eef2f7;margin:0;padding:0">
    <tr>
      <td align="center" style="padding:28px 12px">
        <table role="presentation" width="680" cellspacing="0" cellpadding="0" border="0"
               style="width:100%;max-width:680px;background:#ffffff;border:1px solid #dbe2ea;border-radius:14px;overflow:hidden">

          <tr>
            <td style="background:#0b2341;padding:20px 28px;border-bottom:4px solid #f47b20">
              <div style="font-size:12px;font-weight:800;letter-spacing:1px;color:#fdba74">
                NS QUELL ERP
              </div>
              <div style="margin-top:10px">{etiqueta}</div>
              <div style="margin-top:10px;font-size:22px;line-height:1.25;font-weight:800;color:#ffffff">
                {tituloHtml}
              </div>
            </td>
          </tr>

          <tr>
            <td style="padding:24px 28px 18px 28px">
              <div style="font-size:15px;line-height:1.65;color:#334155">
                {mensajeHtml}
              </div>
            </td>
          </tr>

          {alerta}
          {cta}

          <tr>
            <td style="padding:0 28px 24px 28px">
              <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"
                     style="background:#f8fafc;border:1px solid #e2e8f0;border-radius:10px">
                <tr>
                  <td style="padding:15px 16px">
                    <div style="font-size:13px;font-weight:800;color:#0f172a;margin-bottom:10px">
                      Detalles
                    </div>

                    <table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0"
                           style="font-size:12px;color:#64748b">
                      <tr>
                        <td style="padding:3px 0;width:180px;font-weight:700;color:#475569">
                          Departamento responsable
                        </td>
                        <td style="padding:3px 0">{departamentoHtml}</td>
                      </tr>
                      <tr>
                        <td style="padding:3px 0;font-weight:700;color:#475569">
                          Evento
                        </td>
                        <td style="padding:3px 0">{codigoHtml}</td>
                      </tr>
                      <tr>
                        <td style="padding:3px 0;font-weight:700;color:#475569">
                          Entorno
                        </td>
                        <td style="padding:3px 0">{entornoHtml}</td>
                      </tr>
                      <tr>
                        <td style="padding:3px 0;font-weight:700;color:#475569">
                          Fecha
                        </td>
                        <td style="padding:3px 0">{fechaHtml}</td>
                      </tr>
                    </table>
                  </td>
                </tr>
              </table>
            </td>
          </tr>

          <tr>
            <td style="padding:14px 28px;background:#f8fafc;border-top:1px solid #e2e8f0;color:#94a3b8;font-size:11px">
              Notificacion automatica de NS Quell ERP. No es necesario responder a este correo.
            </td>
          </tr>

        </table>
      </td>
    </tr>
  </table>
</body>
</html>
""";
    }
}