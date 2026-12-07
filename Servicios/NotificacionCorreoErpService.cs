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

        var asuntoTitulo = (titulo ?? string.Empty).Replace('\r',' ').Replace('\n',' ').Trim();
        var asunto = urgente
            ? $"{prefijoEntorno}[Acción requerida][NS QUELL] {asuntoTitulo}"
            : $"{prefijoEntorno}[NS QUELL] {asuntoTitulo}";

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
            destino=absoluta.PathAndQuery+absoluta.Fragment;
        }
        if(!destino.StartsWith('/') || destino.StartsWith("//",StringComparison.Ordinal) ||
           destino.Contains('\\') || destino.Any(char.IsControl)) return null;
        // Los destinos conocidos conservan parámetros y anclas incluso
        // cuando el usuario debe autenticarse. Los demás conservan su URL local.
        return baseUrl+(CorreoDestinoOperativo.Permitido(destino)
            ? CorreoDestinoOperativo.Envolver(destino) : destino);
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

    private static string NombreEvento(string? codigoEvento, string titulo)
    {
        return (codigoEvento ?? "").Trim().ToUpperInvariant() switch
        {
            "BLOQUEO_CALIDAD_PREARRANQUE" => "Validación del checklist de prearranque",
            "BLOQUEO_CALIDAD_PRIMERAS_PIEZAS" => "Liberación de primeras piezas",
            "BLOQUEO_CALIDAD_RELIBERACION" => "Reliberación de producción",
            "BLOQUEO_PRODUCCION_PREARRANQUE_DEVUELTO" => "Corrección de prearranque",
            "BLOQUEO_PRODUCCION_AJUSTES" => "Ajustes solicitados por Calidad",
            "BLOQUEO_PRODUCCION_RELIBERACION" => "Preparación de nuevas primeras piezas",
            "PROD_RECEPCION_MP" => "Recepción de materia prima",
            "PROD_RECEPCION_PURGA" => "Recepción de purga",
            "MP_STOCK_ALERTA_V2" => "Revisión de faltante de materia prima",
            "PLANEACION_REPROGRAMACION" => "Cambio de programación",
            "OF_CREADA" => "Nueva orden de fabricación",
            _ => titulo ?? "Actividad del ERP"
        };
    }

    private static string ConstruirHtml(
        string titulo, string mensaje, string? departamento, string? codigoEvento,
        string? urlAbsoluta, string textoBoton, bool urgente, string entorno)
    {
        string H(string? valor)=>WebUtility.HtmlEncode(valor ?? "");
        var tituloHtml=H(titulo);
        var departamentoHtml=H(string.IsNullOrWhiteSpace(departamento)?"Destinatarios asignados":departamento.Trim());
        var eventoHtml=H(NombreEvento(codigoEvento,titulo));
        var entornoHtml=H(entorno=="PRODUCCION"?"Producción":entorno);
        var fechaHtml=H(DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
        var etiqueta=urgente?"ACCIÓN REQUERIDA":"AVISO OPERATIVO";
        var mensajeHtml=H(mensaje).Replace("\r\n","<br>").Replace("\n","<br>");
        var urlHtml=H(urlAbsoluta);
        var botonHtml=H(textoBoton);
        var llamada=string.IsNullOrWhiteSpace(urlAbsoluta)
            ? "<p style=\"font-size:13px;color:#475569\">Consulta el registro desde el ERP. Este aviso no tiene un enlace directo disponible.</p>"
            : $"""
<table role="presentation" cellspacing="0" cellpadding="0" border="0" style="margin:0 0 10px">
<tr><td bgcolor="#0b5096" style="background:#0b5096;border:1px solid #08447f;border-radius:8px;mso-padding-alt:13px 22px;">
<a href="{urlHtml}" style="display:inline-block;padding:13px 22px;font:700 15px Arial,sans-serif;line-height:20px;color:#ffffff!important;text-decoration:none;mso-padding-alt:0">{botonHtml} &#8594;</a>
</td></tr></table>
<p style="font-size:12px;line-height:1.5;color:#64748b;margin:8px 0 0">El enlace abre el registro correspondiente. Si tu sesión expiró, inicia sesión para continuar. No ejecuta ninguna autorización automáticamente.</p>
""";

        return $$"""
<!doctype html>
<html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><meta name="color-scheme" content="light dark"><meta name="supported-color-schemes" content="light dark">
<style>
:root { color-scheme:light dark;supported-color-schemes:light dark; }
@media (prefers-color-scheme:dark) {
  .mail-bg {background-color:#111827!important;}
  .mail-card {background-color:#182537!important;color:#e6edf7!important;}
  .mail-text {color:#e6edf7!important;}
  .mail-muted {color:#b9c8da!important;}
  .mail-meta {background-color:#233247!important;border-color:#40536c!important;}
}
</style></head>
<body class="mail-bg" bgcolor="#eef2f7" style="margin:0;padding:0;background:#eef2f7;font-family:Segoe UI,Arial,sans-serif;">
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" class="mail-bg" bgcolor="#eef2f7"><tr><td align="center" style="padding:20px 10px;">
<!--[if mso]><table role="presentation" width="640" cellpadding="0" cellspacing="0" border="0"><tr><td><![endif]-->
<table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" bgcolor="#ffffff" class="mail-card" style="max-width:640px;width:100%;background:#ffffff;border:1px solid #d6e0eb;">
<tr><td bgcolor="#0b2341" style="padding:19px 22px;background:#0b2341;border-bottom:4px solid #f47b20;">
<table role="presentation" cellpadding="0" cellspacing="0" border="0"><tr>
<td bgcolor="#ffffff" style="background:#ffffff;padding:6px;border-radius:6px;"><img src="cid:nsq-erp-logo@nsquell.com.mx" width="68" alt="NS Quell" style="display:block;width:68px;max-width:68px;height:auto;border:0;"></td>
<td style="padding-left:14px;color:#ffffff;font-size:16px;font-weight:700;">NS QUELL ERP<br><span style="font-size:11px;color:#ffce9d;font-weight:700;letter-spacing:.5px;">{{etiqueta}}</span></td>
</tr></table>
</td></tr>
<tr><td style="padding:24px 22px 13px;">
<div class="mail-muted" style="color:#64748b;font-size:12px;font-weight:700;margin-bottom:8px;">{{departamentoHtml}} · {{eventoHtml}}</div>
<h1 class="mail-text" style="font-size:23px;line-height:1.3;margin:0;color:#13243d;font-weight:800;word-wrap:break-word;">{{tituloHtml}}</h1>
</td></tr>
<tr><td class="mail-text" style="padding:0 22px 20px;color:#334155;font-size:15px;line-height:1.65;word-wrap:break-word;">
<div style="font-weight:800;margin-bottom:7px;">¿Qué se requiere?</div>
{{mensajeHtml}}
</td></tr>
<tr><td style="padding:0 22px 20px;">{{llamada}}</td></tr>
<tr><td style="padding:0 22px 22px;">
<table role="presentation" width="100%" border="0" cellspacing="0" cellpadding="0" bgcolor="#f4f7fb" class="mail-meta" style="background:#f4f7fb;border:1px solid #dce5ef;">
<tr><td style="padding:14px 16px;">
<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" class="mail-text" style="font-size:13px;line-height:1.5;color:#334155;">
<tr><td style="padding:4px 8px 4px 0;font-weight:700;width:38%;">Responsable</td><td style="padding:4px 0;">{{departamentoHtml}}</td></tr>
<tr><td style="padding:4px 8px 4px 0;font-weight:700;">Actividad</td><td style="padding:4px 0;">{{eventoHtml}}</td></tr>
<tr><td style="padding:4px 8px 4px 0;font-weight:700;">Entorno</td><td style="padding:4px 0;">{{entornoHtml}}</td></tr>
<tr><td style="padding:4px 8px 4px 0;font-weight:700;">Fecha del aviso</td><td style="padding:4px 0;">{{fechaHtml}}</td></tr>
</table></td></tr></table>
</td></tr>
<tr><td class="mail-muted" style="border-top:1px solid #dce5ef;padding:14px 22px;color:#64748b;font-size:11px;line-height:1.6;">Mensaje automático de NS Quell ERP. Atiende el pendiente en el sistema; no es necesario responder este correo.</td></tr>
</table>
<!--[if mso]></td></tr></table><![endif]-->
</td></tr></table></body></html>
""";
    }
}
