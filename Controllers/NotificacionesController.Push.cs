using ERP.NSQuell.Servicios;
using Microsoft.AspNetCore.Mvc;

namespace ERP.NSQuell.Controllers;

public partial class NotificacionesController
{
    private bool OrigenPush(NsqPushService push) => Request.IsHttps &&
        (Request.Host.Port is null or 443) &&
        Request.Host.Host.Equals(push.HostErp,StringComparison.OrdinalIgnoreCase);

    private bool IdentidadPush(int? esperado,out int uid,out Guid sesion)
    {
        uid=GetIds().usuarioId ?? 0;
        sesion=Guid.Empty;
        return uid>0 && (esperado==null||esperado==uid) &&
            (HttpContext.Session.GetInt32("UsuarioID")??HttpContext.Session.GetInt32("UsuarioId"))==uid &&
            Guid.TryParseExact(HttpContext.Session.GetString("NSQ_AvisosIngreso"),"N",out sesion);
    }

    [HttpGet("PushConfig")]
    [ResponseCache(NoStore=true,Location=ResponseCacheLocation.None)]
    public async Task<IActionResult> PushConfig([FromServices] NsqPushService push,CancellationToken ct)
    {
        if(!OrigenPush(push)||!push.Configurado)return Json(new {disponible=false,habilitado=false});
        if(!IdentidadPush(null,out var uid,out _))return Unauthorized();
        await using var cn=await push.AbrirEntornoAsync(ct);
        if(cn==null)return Json(new {disponible=false,habilitado=false});
        var permitido=await push.PermitidoAsync(cn,uid,ct);
        return Json(new {disponible=true,habilitado=permitido,publicKey=permitido?push.PublicKey:null,usuarioId=uid});
    }

    [HttpPost("PushEstado")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(4096)]
    public async Task<IActionResult> PushEstado([FromBody] NsqPushService.Estado r,
        [FromServices] NsqPushService push,CancellationToken ct)
    {
        if(!OrigenPush(push))return NotFound();
        if(r==null||!ModelState.IsValid||!NsqPushService.TokenValido(r.Token))return BadRequest();
        if(!IdentidadPush(r.UsuarioEsperado,out var uid,out var sesion))return Unauthorized();
        await using var cn=await push.AbrirEntornoAsync(ct);
        if(cn==null)return StatusCode(503);
        var estado=await push.EstadoAsync(cn,uid,sesion,r,ct);
        return Json(new {activo=estado.Activo&&await push.PermitidoAsync(cn,uid,ct),renovar=estado.Renovar});
    }

    [HttpPost("PushRegistrar")]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(8192)]
    public async Task<IActionResult> PushRegistrar([FromBody] NsqPushService.Registro r,
        [FromServices] NsqPushService push,CancellationToken ct)
    {
        if(!OrigenPush(push))return NotFound();
        if(r==null||!ModelState.IsValid||!NsqPushService.TokenValido(r.Token)||
            !NsqPushService.EndpointValido(r.Endpoint)||
            !NsqPushService.Base64Valida(r.P256dh,65,true)||!NsqPushService.Base64Valida(r.Auth,16))
            return BadRequest();
        if(!IdentidadPush(r.UsuarioEsperado,out var uid,out var sesion))return Unauthorized();
        await using var cn=await push.AbrirEntornoAsync(ct);
        if(cn==null)return StatusCode(503);
        if(!await push.PermitidoAsync(cn,uid,ct))return Forbid();
        if(!await push.RegistrarAsync(cn,uid,sesion,r,ct))
            return Conflict(new {mensaje="No se pudo vincular este navegador; revisa el registro de dispositivos con TI."});
        return Json(new {activo=true});
    }
}
