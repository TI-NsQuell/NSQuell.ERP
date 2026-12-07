using Dapper;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Data.SqlClient;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace ERP.NSQuell.Servicios;

public sealed class NsqPushWorker : BackgroundService
{
    private readonly NsqPushService _push;
    private readonly ILogger<NsqPushWorker> _logger;
    public NsqPushWorker(NsqPushService push,ILogger<NsqPushWorker> logger)
    { _push=push; _logger=logger; }

    // Mismas referencias personales/globales de la campana. Los avisos de
    // empresa se excluyen hasta certificar su membresía persistente en SQL.
    private const string Visible=@"n.FechaEliminacion IS NULL AND n.EsArchivada=0
 AND n.FechaExpiracion>SYSUTCDATETIME()
 AND (n.UsuarioId=d.UsuarioID OR (n.UsuarioId IS NULL AND n.EmpresaId IS NULL
 AND NOT EXISTS(SELECT 1 FROM dbo.NotificacionEmpresas ne WHERE ne.NotificacionId=n.Id)))
 AND (
 NOT ((
   UPPER(ISNULL(p.Puesto,N'')) LIKE N'%OPERADOR%'
   OR (u.RolID=4 AND LTRIM(RTRIM(ISNULL(p.Puesto,N'')))=N'')
 ) AND NOT (UPPER(ISNULL(p.Puesto,N'')) LIKE N'%PRODUC%'
 AND (UPPER(ISNULL(p.Puesto,N'')) LIKE N'%AUXILIAR%' OR UPPER(ISNULL(p.Puesto,N'')) LIKE N'%ENCARGAD%')))
 OR (n.UsuarioId=d.UsuarioID AND n.Tipo=N'NSQ_OPERATIVO' AND n.UrlDestino LIKE N'/ProduccionOperador/Captura/%'))
 AND NOT EXISTS(SELECT 1 FROM dbo.NotificacionLecturas l
 WHERE l.NotificacionId=n.Id AND l.UsuarioId=d.UsuarioID)";
    private const string Vigente=@"d.RevocadoUtc IS NULL AND d.VenceUtc>SYSUTCDATETIME()
 AND "+NsqPushService.UsuarioPermitidoSql;

    // Cache por audiencia y par VAPID; Apple desaconseja renovar el JWT
    // en cada envío. El worker procesa secuencialmente.
    private sealed class CacheVapid : IVapidTokenCache
    {
        private readonly Dictionary<string,(DateTimeOffset Vence,string Token)> _tokens=new();
        public string Get(string audience) =>
            _tokens.TryGetValue(audience,out var t) && t.Vence>DateTimeOffset.UtcNow.AddMinutes(1)
                ? t.Token : null!;
        public void Put(string audience,DateTimeOffset expiration,string token) =>
            _tokens[audience]=(expiration,token);
    }

    private sealed class Trabajo
    {
        public long EntregaID {get;set;}
        public long DispositivoID {get;set;}
        public int NotificacionID {get;set;}
        public Guid Version {get;set;}
        public Guid Lease {get;set;}
        public int Intentos {get;set;}
    }
    private sealed class DatosVigentes
    {
        public string Datos {get;set;}="";
        public int TTL {get;set;}
        public string? Titulo {get;set;}
        public string? Mensaje {get;set;}
        public string? Tipo {get;set;}
        public int? UsuarioId {get;set;}
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Sin configuración explícita no se realizan conexiones SQL ni HTTP.
        using var http=new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect=false,UseProxy=false,UseCookies=false,
            ConnectTimeout=TimeSpan.FromSeconds(8),
            PooledConnectionLifetime=TimeSpan.FromMinutes(5),
            ConnectCallback=ConectarProveedorAsync
        }){Timeout=TimeSpan.FromSeconds(12)};
        var cliente=new PushServiceClient(http)
        {
            DefaultAuthenticationScheme=VapidAuthenticationScheme.Vapid,
            AutoRetryAfter=false
        };

        CacheVapid cache=new();
        string publicKey="",privateKey="";
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if(_push.Configurado)
                {
                    await using var cn=await _push.AbrirEntornoAsync(stoppingToken);
                    if(cn!=null)
                    {
                        if(publicKey!=_push.PublicKey||privateKey!=_push.PrivateKey)
                        {
                            publicKey=_push.PublicKey;privateKey=_push.PrivateKey;
                            cache=new CacheVapid();
                        }
                        using var auth=new VapidAuthentication(publicKey,privateKey)
                        {Subject="mailto:sistemas.gq@nsquell.com.mx",Expiration=43200,TokenCache=cache};
                        await EncolarAsync(cn,stoppingToken);
                        for(var i=0;i<10&&!stoppingToken.IsCancellationRequested;i++)
                        {
                            var trabajo=await TomarAsync(cn,stoppingToken);
                            if(trabajo==null)break;
                            await DespacharAsync(cn,cliente,auth,trabajo,stoppingToken);
                        }
                    }
                }
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception ex)
            {
                _logger.LogWarning("Ciclo Push {Ambiente} incompleto ({Tipo}).",_push.Ambiente,ex.GetType().Name);
            }
            try{await Task.Delay(TimeSpan.FromSeconds(20),stoppingToken);}
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
        }
    }

    private async Task EncolarAsync(SqlConnection cn,CancellationToken ct)
    {
        // Exclusión por transacción entre IIS/reciclados. Nunca bloquear tablas
        // de negocio durante una llamada a un proveedor externo.
        const string sql=@"
SET XACT_ABORT ON;
BEGIN TRY
 BEGIN TRAN;
 DECLARE @Lock int;
 EXEC @Lock=sys.sp_getapplock @Resource=N'NSQ_PUSH_ENCOLAR',@LockMode=N'Exclusive',
 @LockOwner=N'Transaction',@LockTimeout=1000;
 IF @Lock<0 BEGIN ROLLBACK; RETURN; END;
 UPDATE dbo.NSQ_PushEntregas SET Estado=3,UltimoCodigo=N'VENCIDA'
 WHERE Estado IN(0,1) AND VenceUtc<=SYSUTCDATETIME();
 UPDATE dbo.NSQ_PushEntregas SET Estado=4,UltimoCodigo=N'INTENTOS_AGOTADOS'
 WHERE Estado=1 AND Intentos>=5 AND LeaseHastaUtc<=SYSUTCDATETIME();
 INSERT dbo.NSQ_PushEntregas(DispositivoID,Version,NotificacionID,VenceUtc)
 SELECT TOP(100) d.DispositivoID,d.Version,n.Id,
 CASE WHEN n.FechaExpiracion<DATEADD(hour,2,SYSUTCDATETIME())
 THEN n.FechaExpiracion ELSE DATEADD(hour,2,SYSUTCDATETIME()) END
 FROM dbo.NSQ_PushDispositivos d
 JOIN dbo.Usuarios u ON u.UsuarioID=d.UsuarioID
 JOIN dbo.Persona p ON p.PersonaID=u.PersonaID
 JOIN dbo.Notificaciones n ON n.Id>d.CursorAlta
 WHERE "+Vigente+@" AND "+Visible+@"
 AND n.FechaCreacion>=DATEADD(day,-2,SYSUTCDATETIME())
 AND NOT EXISTS(SELECT 1 FROM dbo.NSQ_PushEntregas q
 WHERE q.DispositivoID=d.DispositivoID AND q.Version=d.Version AND q.NotificacionID=n.Id)
 ORDER BY n.Id,d.DispositivoID;
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;";
        await cn.ExecuteAsync(new CommandDefinition(sql,new {_push.Usuarios,_push.TodosUsuariosActivos},commandTimeout:15,cancellationToken:ct));
    }

    private async Task<Trabajo?> TomarAsync(SqlConnection cn,CancellationToken ct)
    {
        const string sql=@"
;WITH siguiente AS (
 SELECT TOP(1) q.* FROM dbo.NSQ_PushEntregas q WITH(UPDLOCK,ROWLOCK)
 WHERE q.VenceUtc>SYSUTCDATETIME() AND q.Intentos<5
 AND ((q.Estado=0 AND q.ProximoUtc<=SYSUTCDATETIME())
 OR(q.Estado=1 AND q.LeaseHastaUtc<=SYSUTCDATETIME()))
 ORDER BY q.ProximoUtc,q.EntregaID
)
UPDATE siguiente SET Estado=1,Intentos=Intentos+1,Lease=NEWID(),
 LeaseHastaUtc=DATEADD(second,60,SYSUTCDATETIME())
OUTPUT inserted.EntregaID,inserted.DispositivoID,inserted.Version,
 inserted.NotificacionID,inserted.Lease,inserted.Intentos;";
        return await cn.QuerySingleOrDefaultAsync<Trabajo>(new CommandDefinition(sql,commandTimeout:10,cancellationToken:ct));
    }

    private async Task DespacharAsync(SqlConnection cn,PushServiceClient cliente,VapidAuthentication auth,
        Trabajo t,CancellationToken ct)
    {
        var datos=await cn.QuerySingleOrDefaultAsync<DatosVigentes>(new CommandDefinition(@"
SELECT d.Datos,n.Titulo,n.Mensaje,n.Tipo,n.UsuarioId,CONVERT(int,DATEDIFF(second,SYSUTCDATETIME(),
 CASE WHEN n.FechaExpiracion<q.VenceUtc THEN n.FechaExpiracion ELSE q.VenceUtc END)) TTL
 FROM dbo.NSQ_PushEntregas q
 JOIN dbo.NSQ_PushDispositivos d ON d.DispositivoID=q.DispositivoID AND d.Version=q.Version
 JOIN dbo.Usuarios u ON u.UsuarioID=d.UsuarioID
 JOIN dbo.Persona p ON p.PersonaID=u.PersonaID
 JOIN dbo.Notificaciones n ON n.Id=q.NotificacionID
 WHERE q.EntregaID=@EntregaID AND q.Lease=@Lease AND q.Estado=1
 AND q.VenceUtc>SYSUTCDATETIME() AND "+Vigente+" AND "+Visible+";",
            new {t.EntregaID,t.Lease,_push.Usuarios,_push.TodosUsuariosActivos},commandTimeout:10,cancellationToken:ct));
        if(datos==null||datos.TTL<=0)
        {await FinalizarAsync(cn,t,3,"NO_VIGENTE",0,false,ct);return;}

        NsqPushService.Suscripcion s;
        try{s=_push.LeerDatos(datos.Datos);}
        catch
        {
            // Puede faltar el anillo de claves de IIS; no borrar suscripciones por ello.
            await FinalizarAsync(cn,t,4,"DATOS_NO_DISPONIBLES",0,false,ct);
            _logger.LogWarning("Push {Ambiente}: no se pudo abrir una suscripción protegida. Revisar claves de Data Protection.",_push.Ambiente);
            return;
        }
        var sub=new PushSubscription{Endpoint=s.Endpoint,Keys=new Dictionary<string,string>()};
        sub.SetKey(PushEncryptionKeyName.P256DH,s.P256dh);
        sub.SetKey(PushEncryptionKeyName.Auth,s.Auth);
        // Solo texto estructurado de los avisos operativos personales. El destino
        // y la autorización permanecen en el servidor. Los avisos ajenos al flujo
        // conservan su contenido privado dentro del ERP.
        var detalle = datos.UsuarioId.HasValue && datos.Tipo == "NSQ_OPERATIVO";
        var titulo = detalle ? Limitar(datos.Titulo,160) : null;
        var cuerpo = detalle ? Limitar(datos.Mensaje,240) : null;
        var msg=new PushMessage(JsonSerializer.Serialize(new {id=t.NotificacionID,titulo,cuerpo}))
        {
            TimeToLive=Math.Min(datos.TTL,900),
            Topic="nsq-"+t.NotificacionID
        };
        try
        {
            await cliente.RequestPushMessageDeliveryAsync(sub,msg,auth,VapidAuthenticationScheme.Vapid,ct);
            await FinalizarAsync(cn,t,2,"ACEPTADA",0,false,ct);
        }
        catch(PushServiceClientException ex)
        {
            var codigo=(int)ex.StatusCode;
            var revocar=codigo is 404 or 410;
            var reintento=codigo==429||codigo>=500||codigo is 401 or 403;
            var estado=revocar?3:reintento&&t.Intentos<5?0:4;
            var espera=Math.Min(900,30*(1<<Math.Min(t.Intentos,5)));
            if(ex.Headers?.RetryAfter?.Delta is TimeSpan delta)
                espera=(int)Math.Clamp(delta.TotalSeconds,espera,7200);
            await FinalizarAsync(cn,t,estado,"HTTP_"+codigo,espera,revocar,ct);
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception)
        {
            await FinalizarAsync(cn,t,t.Intentos<5?0:4,"RED",Math.Min(900,30*(1<<t.Intentos)),false,ct);
        }
    }

    private static string? Limitar(string? s,int max) => string.IsNullOrWhiteSpace(s) ? null : s.Length <= max ? s : s[..max];

    private static async Task FinalizarAsync(SqlConnection cn,Trabajo t,int estado,string codigo,int espera,
        bool revocar,CancellationToken ct)
    {
        await cn.ExecuteAsync(new CommandDefinition(@"
UPDATE dbo.NSQ_PushEntregas SET Estado=@Estado,UltimoCodigo=@Codigo,
 ProximoUtc=DATEADD(second,@Espera,SYSUTCDATETIME()),Lease=NULL,LeaseHastaUtc=NULL,
 AceptadoUtc=CASE WHEN @Estado=2 THEN SYSUTCDATETIME() ELSE AceptadoUtc END
 WHERE EntregaID=@EntregaID AND Lease=@Lease AND Estado=1;
IF @@ROWCOUNT=1 AND @Revocar=1
 UPDATE dbo.NSQ_PushDispositivos SET RevocadoUtc=SYSUTCDATETIME()
 WHERE DispositivoID=@DispositivoID AND Version=@Version AND RevocadoUtc IS NULL;",
            new {Estado=estado,Codigo=codigo,Espera=espera,Revocar=revocar,
                t.EntregaID,t.Lease,t.DispositivoID,t.Version},commandTimeout:10,cancellationToken:ct));
    }

    // Solo destinos DNS del proveedor y conexiones IPv4 públicas, sin proxy
    // ni redirecciones. Se valida la IP realmente usada por el socket.
    private static async ValueTask<Stream> ConectarProveedorAsync(SocketsHttpConnectionContext context,CancellationToken ct)
    {
        var host=context.DnsEndPoint.Host;
        if(context.DnsEndPoint.Port!=443||!NsqPushService.HostPermitido(host))
            throw new HttpRequestException("Proveedor no autorizado.");
        foreach(var ip in await Dns.GetHostAddressesAsync(host,ct))
        {
            if(ip.AddressFamily!=AddressFamily.InterNetwork||!Publica(ip))continue;
            var socket=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(ip,443),ct);
                return new NetworkStream(socket,ownsSocket:true);
            }
            catch{socket.Dispose();ct.ThrowIfCancellationRequested();}
        }
        throw new HttpRequestException("Sin dirección pública autorizada.");
    }
    private static bool Publica(IPAddress ip)
    {
        var b=ip.GetAddressBytes();
        return b[0]!=0&&b[0]!=10&&b[0]!=127&&b[0]<224&&
            !(b[0]==100&&b[1]>=64&&b[1]<=127)&&
            !(b[0]==169&&b[1]==254)&&!(b[0]==172&&b[1]>=16&&b[1]<=31)&&
            !(b[0]==192&&(b[1]==168||(b[1]==0&&(b[2]==0||b[2]==2))||(b[1]==88&&b[2]==99)))&&
            !(b[0]==198&&(b[1]==18||b[1]==19||(b[1]==51&&b[2]==100)))&&
            !(b[0]==203&&b[1]==0&&b[2]==113);
    }
}
