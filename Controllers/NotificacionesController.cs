using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ERP.NSQuell.Models;
using System.Security.Claims;

namespace ERP.NSQuell.Controllers
{
    [Authorize]
    [Route("[controller]")]
    public partial class NotificacionesController : Controller
    {
        private const int RolAdministradorErp = 1;
        private const int MaxTamanioPagina = 100;
        private readonly ApplicationDbContext _context;

        public NotificacionesController(ApplicationDbContext context)
        {
            _context = context;
        }

        private (int? usuarioId, int? empresaId) GetIds()
        {
            if (User.Identity?.IsAuthenticated != true)
                return (null, null);

            var claim = User.FindFirst("UsuarioID")?.Value
                ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            int? uid = int.TryParse(claim, out var parsedUid) && parsedUid > 0
                ? parsedUid
                : HttpContext.Session.GetInt32("UsuarioID") ?? HttpContext.Session.GetInt32("UsuarioId");
            if (uid is null or <= 0)
                return (null, null);

            var empresaClaim = User.FindFirst("EmpresaID")?.Value
                ?? User.FindFirst("EmpresaId")?.Value;
            int? eid = int.TryParse(empresaClaim, out var parsedEid) && parsedEid > 0
                ? parsedEid
                : HttpContext.Session.GetInt32("EmpresaID") ?? HttpContext.Session.GetInt32("EmpresaId");

            return (uid, eid is > 0 ? eid : null);
        }

        // Los avisos personales son exclusivos de su destinatario.
        // Los avisos sin UsuarioId pueden ser globales o de empresa.
        private bool OperadorPuro()
        {
            var puesto=HttpContext.Session.GetString("NSQ_PuestoProduccionPortal") ?? "";
            var activo=HttpContext.Session.GetString("NSQ_ColaboradorActivoProduccionPortal")=="1";
            var supervisor=activo && puesto.Contains("PRODUC",StringComparison.OrdinalIgnoreCase) &&
                (puesto.Contains("AUXILIAR",StringComparison.OrdinalIgnoreCase) || puesto.Contains("ENCARGAD",StringComparison.OrdinalIgnoreCase));
            var rol=HttpContext.Session.GetInt32("RolID") ??
                (int.TryParse(User.FindFirst("RolID")?.Value,out var r)?r:0);
            return !supervisor && ((activo && puesto.Contains("OPERADOR",StringComparison.OrdinalIgnoreCase)) ||
                (rol==4 && string.IsNullOrWhiteSpace(puesto)));
        }

        private IQueryable<Notificacion> QueryVisiblesPara(int uid, int? empresaId, DateTime ahoraUtc)
        {
            var q = _context.Notificaciones.AsNoTracking()
                .Where(n => n.FechaEliminacion == null && !n.EsArchivada && n.FechaExpiracion > ahoraUtc
                    && n.FechaCreacion > ahoraUtc.AddDays(-7))
                .Where(n => n.UsuarioId == uid
                    || (n.UsuarioId == null &&
                        ((n.EmpresaId == null &&
                            !_context.NotificacionEmpresas.Any(ne => ne.NotificacionId == n.Id))
                        || (empresaId != null &&
                            (n.EmpresaId == empresaId ||
                             _context.NotificacionEmpresas.Any(ne =>
                                 ne.NotificacionId == n.Id && ne.EmpresaId == empresaId))))));
            // El nuevo acceso a campana no abre el resto del ERP al operador puro.
            if (OperadorPuro()) q=q.Where(n=>n.UsuarioId==uid && n.Tipo=="NSQ_OPERATIVO" &&
                n.UrlDestino!=null && n.UrlDestino.StartsWith("/ProduccionOperador/Captura/"));
            return q;
        }

        [HttpGet("Contar")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Contar(CancellationToken cancellationToken)
        {
            var (usuarioId, empresaId) = GetIds();
            if (usuarioId is not int uid) return Unauthorized();

            var total = await QueryVisiblesPara(uid, empresaId, DateTime.UtcNow)
                .Where(n => !_context.NotificacionLecturas
                    .Any(l => l.NotificacionId == n.Id && l.UsuarioId == uid))
                .CountAsync(cancellationToken);
            return Json(new { total });
        }

        // Avisos nativos: misma visibilidad que la campana, sin exponer texto,
        // URL ni datos operativos a la pantalla bloqueada de Windows.
        // El cursor se establece al activar; los avisos históricos no se disparan.
        [HttpGet("Escritorio")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Escritorio(int usuarioEsperado, int empresaEsperada,
            int? despuesDe = null, CancellationToken cancellationToken = default)
        {
            var (usuarioId, empresaId) = GetIds();
            var sesionId = HttpContext.Session.GetInt32("UsuarioID")
                ?? HttpContext.Session.GetInt32("UsuarioId");
            if (usuarioId is not int uid || sesionId != uid ||
                usuarioEsperado != uid || empresaEsperada != (empresaId ?? 0))
                return Unauthorized();
            if (despuesDe is < 0) return BadRequest();
            if (!await _context.Usuarios.AsNoTracking()
                .AnyAsync(u => u.UsuarioID == uid && u.Activo, cancellationToken))
                return Forbid();

            var visible = QueryVisiblesPara(uid, empresaId, DateTime.UtcNow);
            var ultimo = await visible.Select(n => (int?)n.Id)
                .MaxAsync(cancellationToken) ?? 0;
            var nuevas = 0;
            var avisos = new List<NotificacionEscritorioVm>();
            if (despuesDe is int cursor && ultimo > cursor)
            {
                var pendientes = visible.Where(n => n.Id > cursor && n.Id <= ultimo)
                    .Where(n => !_context.NotificacionLecturas.Any(l =>
                        l.NotificacionId == n.Id && l.UsuarioId == uid));
                avisos = await pendientes.OrderBy(n => n.Id).Take(20)
                    .Select(n => new NotificacionEscritorioVm
                    {
                        Id = n.Id,
                        Titulo = n.Tipo == "NSQ_OPERATIVO" && n.UsuarioId == uid ? n.Titulo : null,
                        Mensaje = n.Tipo == "NSQ_OPERATIVO" && n.UsuarioId == uid ? n.Mensaje : null
                    }).ToListAsync(cancellationToken);
                nuevas = avisos.Count;
                if (nuevas == 20) ultimo = avisos[^1].Id;
            }

            return Json(new { usuarioId = uid, empresaId = empresaId ?? 0,
                cursor = ultimo, nuevas, avisos });
        }

        private sealed class NotificacionEscritorioVm
        {
            public int Id { get; set; }
            public string? Titulo { get; set; }
            public string? Mensaje { get; set; }
        }

        // La URL se resuelve en el servidor para el destinatario autenticado.
        [HttpGet("Abrir")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Abrir(int id, CancellationToken cancellationToken)
        {
            var (usuarioId, empresaId) = GetIds();
            if (usuarioId is not int uid) return Unauthorized();
            if (!await _context.Usuarios.AsNoTracking().AnyAsync(u => u.UsuarioID == uid && u.Activo, cancellationToken)) return Forbid();
            if (HttpContext.Session.GetInt32("UsuarioID") is not > 0 &&
                HttpContext.Session.GetInt32("UsuarioId") is not > 0)
                return RedirectToAction("Login","Login",new {returnUrl="/Notificaciones/Abrir?id="+id});
            var aviso = await QueryVisiblesPara(uid, empresaId, DateTime.UtcNow)
                .Where(n => n.Id == id).Select(n => new { n.UrlDestino }).SingleOrDefaultAsync(cancellationToken);
            if (aviso == null) return NotFound("El aviso ya no está disponible.");
            if (string.IsNullOrWhiteSpace(aviso.UrlDestino) || !Url.IsLocalUrl(aviso.UrlDestino))
                return LocalRedirect("/Menu/Index?notificaciones=1");
            return LocalRedirect(aviso.UrlDestino);
        }

        // Enlace de correo: conserva sección/fragmento después de autenticar.
        [HttpGet("AbrirCorreo")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> AbrirCorreo(string? destino, CancellationToken cancellationToken)
        {
            if (!ERP.NSQuell.Servicios.CorreoDestinoOperativo.Permitido(destino) || !Url.IsLocalUrl(destino))
                return BadRequest("El destino del correo no es válido.");
            var (uid, _) = GetIds();
            if (uid is not int usuario) return Unauthorized();
            if (!await _context.Usuarios.AsNoTracking().AnyAsync(u=>u.UsuarioID==usuario && u.Activo,cancellationToken))
                return Forbid();
            if (OperadorPuro() && !destino!.StartsWith("/ProduccionOperador/Captura/",StringComparison.OrdinalIgnoreCase))
                return Forbid();
            if (HttpContext.Session.GetInt32("UsuarioID") is not > 0 &&
                HttpContext.Session.GetInt32("UsuarioId") is not > 0)
                return RedirectToAction("Login","Login",new {returnUrl=ERP.NSQuell.Servicios.CorreoDestinoOperativo.Envolver(destino!)});
            return LocalRedirect(destino!);
        }

        [HttpGet("Listar")]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Listar(int pagina = 1, int tamanio = 12,
            bool soloNoLeidas = false, CancellationToken cancellationToken = default)
        {
            var (usuarioId, empresaId) = GetIds();
            if (usuarioId is not int uid) return Unauthorized();

            pagina = Math.Max(1, pagina);
            tamanio = Math.Clamp(tamanio, 1, MaxTamanioPagina);
            var q = QueryVisiblesPara(uid, empresaId, DateTime.UtcNow);
            if (soloNoLeidas)
                q = q.Where(n => !_context.NotificacionLecturas
                    .Any(l => l.NotificacionId == n.Id && l.UsuarioId == uid));

            var total = await q.CountAsync(cancellationToken);
            var offset = ((long)pagina - 1) * tamanio;
            if (offset >= total)
                return Json(new { total, pagina, tamanio, items = Array.Empty<object>() });

            var items = await q.OrderByDescending(n => n.FechaCreacion)
                .ThenByDescending(n => n.Id)
                .Skip((int)offset).Take(tamanio)
                .Select(n => new
                {
                    n.Id,
                    n.Titulo,
                    n.Mensaje,
                    n.Tipo,
                    n.CodigoEvento,
                    n.IdOrigen,
                    n.TablaOrigen,
                    n.UrlDestino,
                    EsLeida = _context.NotificacionLecturas
                        .Any(l => l.NotificacionId == n.Id && l.UsuarioId == uid),
                    n.FechaCreacion
                })
                .ToListAsync(cancellationToken);
            return Json(new { total, pagina, tamanio, items });
        }

        [HttpPost("MarcarLeida/{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarcarLeida(int id, CancellationToken cancellationToken)
        {
            var (usuarioId, empresaId) = GetIds();
            if (usuarioId is not int uid) return Unauthorized();
            if (id <= 0) return NotFound();

            var ahoraUtc = DateTime.UtcNow;
            if (!await QueryVisiblesPara(uid, empresaId, ahoraUtc)
                .AnyAsync(n => n.Id == id, cancellationToken))
                return NotFound();

            var updated = await InsertarLecturasAsync(uid, empresaId, id, ahoraUtc, cancellationToken);
            return Json(new { ok = true, updated });
        }

        [HttpPost("MarcarTodasLeidas")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarcarTodasLeidas(CancellationToken cancellationToken)
        {
            var (usuarioId, empresaId) = GetIds();
            if (usuarioId is not int uid) return Unauthorized();

            var updated = await InsertarLecturasAsync(uid, empresaId, null, DateTime.UtcNow, cancellationToken);
            return Json(new { ok = true, updated });
        }

        // Una sola operacion parametrizada; no descarga los IDs al proceso.
        // UPDLOCK/HOLDLOCK protege el NOT EXISTS concurrente y se conserva el indice unico.
        // La condicion de visibilidad debe coincidir con QueryVisiblesPara.
        private async Task<int> InsertarLecturasAsync(int usuarioId, int? empresaId,
            int? notificacionId, DateTime ahoraUtc, CancellationToken cancellationToken)
        {
            var eid = empresaId.GetValueOrDefault();
            var nid = notificacionId.GetValueOrDefault();
            var updated = await _context.Database.ExecuteSqlInterpolatedAsync($@"
DECLARE @uid int = {usuarioId};
DECLARE @eid int = {eid};
DECLARE @nid int = {nid};
DECLARE @ahora datetime = {ahoraUtc};
DECLARE @operador bit = {OperadorPuro()};

INSERT INTO dbo.NotificacionLecturas (NotificacionId, UsuarioId, FechaLeida)
SELECT n.Id, @uid, {ahoraUtc}
FROM dbo.Notificaciones AS n
WHERE (@nid = 0 OR n.Id = @nid)
  AND n.FechaEliminacion IS NULL AND n.EsArchivada=0 AND n.FechaExpiracion > @ahora
  AND n.FechaCreacion > DATEADD(DAY,-7,@ahora)
  AND (@operador=0 OR (n.UsuarioId=@uid AND n.Tipo=N'NSQ_OPERATIVO' AND n.UrlDestino LIKE N'/ProduccionOperador/Captura/%'))
  AND (n.UsuarioId = @uid
       OR (n.UsuarioId IS NULL AND (
            (n.EmpresaId IS NULL AND NOT EXISTS (
                SELECT 1 FROM dbo.NotificacionEmpresas AS ne WHERE ne.NotificacionId = n.Id))
            OR (@eid > 0 AND (
                n.EmpresaId = @eid OR EXISTS (
                    SELECT 1 FROM dbo.NotificacionEmpresas AS ne
                    WHERE ne.NotificacionId = n.Id AND ne.EmpresaId = @eid))))))
  AND NOT EXISTS (
      SELECT 1 FROM dbo.NotificacionLecturas AS l WITH (UPDLOCK, HOLDLOCK)
      WHERE l.NotificacionId = n.Id AND l.UsuarioId = @uid);", cancellationToken);
            return Math.Max(0, updated);
        }

        // Los servicios de negocio siguen generando avisos directamente.
        [HttpPost("Crear")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Crear(
            [FromForm] string tipo,
            [FromForm] string titulo,
            [FromForm] string? mensaje,
            [FromForm] int idOrigen,
            [FromForm] string tablaOrigen,
            [FromForm] int? usuarioId,
            [FromForm] int? empresaId,
            CancellationToken cancellationToken)
        {
            var (actorId, _) = GetIds();
            if (actorId is not int uid) return Unauthorized();
            if (!await _context.Usuarios.AsNoTracking()
                .AnyAsync(u => u.UsuarioID == uid && u.Activo && u.RolID == RolAdministradorErp,
                    cancellationToken))
                return Forbid();

            if (!ModelState.IsValid || string.IsNullOrWhiteSpace(tipo) || tipo.Length > 30
                || string.IsNullOrWhiteSpace(titulo) || titulo.Length > 200
                || string.IsNullOrWhiteSpace(tablaOrigen) || tablaOrigen.Length > 40
                || (mensaje?.Length ?? 0) > 500 || usuarioId is <= 0 || empresaId is <= 0)
                return BadRequest(new { ok = false, error = "Datos de notificacion invalidos." });

            var ahoraUtc = DateTime.UtcNow;
            var notif = new Notificacion
            {
                Tipo = tipo.Trim(),
                Titulo = titulo.Trim(),
                Mensaje = mensaje,
                IdOrigen = idOrigen,
                TablaOrigen = tablaOrigen.Trim(),
                UsuarioId = usuarioId,
                EmpresaId = empresaId,
                FechaCreacion = ahoraUtc,
                FechaExpiracion = ahoraUtc.AddDays(7)
            };
            _context.Notificaciones.Add(notif);
            await _context.SaveChangesAsync(cancellationToken);
            return Json(new { ok = true, id = notif.Id });
        }
    }
}
