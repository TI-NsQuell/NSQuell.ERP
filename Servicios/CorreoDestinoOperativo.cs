using System.Text.RegularExpressions;

namespace ERP.NSQuell.Servicios;

// Los correos son enlaces de lectura/navegación, no conceden permisos.
// La pantalla de destino sigue validando la sesión y sus permisos originales.
internal static class CorreoDestinoOperativo
{
    private const string Prefijo="/Notificaciones/AbrirCorreo?destino=";
    private static readonly Regex Rutas=new(
        @"\A(?:/Calidad/Detalle/[1-9][0-9]*(?:\?(?:monitoreoId|cajaId)=[1-9][0-9]*)?(?:#(?:liberacion|monitoreo|cajas|cierre))?|/Produccion/CalendarioOperativo\?programaProduccionId=[1-9][0-9]*(?:&accionClave=[A-Z_]{1,48})?|/Produccion/(?:Detalle|ChecklistFormato)/[1-9][0-9]*|/ProduccionOperador/Captura/[1-9][0-9]*|/SolicitudesProduccion/Detalle/[1-9][0-9]*(?:\?soloLectura=1)?|/PlaneacionCalendarioMaquinas/Index\?vista=dia&fecha=[0-9]{4}-[0-9]{2}-[0-9]{2}&focusPrograma=[1-9][0-9]*|/AutoAuditoria/Detalle/[1-9][0-9]*)\z",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));

    internal static bool Permitido(string? destino) =>
        !string.IsNullOrEmpty(destino) && destino.Length<=500 && Rutas.IsMatch(destino);

    internal static string Envolver(string destino) => Prefijo+Uri.EscapeDataString(destino);

    internal static string? NormalizarRetorno(string? ruta)
    {
        if(string.IsNullOrEmpty(ruta) || ruta.Length>1800 ||
           !ruta.StartsWith(Prefijo,StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var destino=Uri.UnescapeDataString(ruta[Prefijo.Length..]);
            return Permitido(destino)?Envolver(destino):null;
        }
        catch(UriFormatException){return null;}
    }
}
