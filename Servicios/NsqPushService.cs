using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ERP.NSQuell.Servicios;

// Web Push aislado por ambiente. PROD requiere autorizacion explicita en
// configuracion y coincidencia de host, instancia SQL y base reales.
public sealed class NsqPushService
{
    public const string HostTest = "erpnsqt.nsgroup.com.mx";
    public const string HostProd = "erp.quell.nsgroup.com.mx";
    private readonly string _ambiente;
    private readonly IHostEnvironment _hostEnvironment;
    internal string Ambiente => _ambiente;
    internal string HostErp => _ambiente=="PROD"?HostProd:HostTest;
    internal bool TodosUsuariosActivos => _ambiente=="PROD" &&
        _config.GetValue<bool>("Push:TodosUsuariosActivos");
    private readonly IConfiguration _config;
    private readonly IDataProtector _protector;
    private readonly ILogger<NsqPushService> _logger;

    public NsqPushService(IConfiguration config, IDataProtectionProvider protection,
        ILogger<NsqPushService> logger, IHostEnvironment hostEnvironment)
    {
        _config = config;
        _ambiente = (_config["Push:Ambiente"] ?? "TEST").Trim().ToUpperInvariant();
        _hostEnvironment = hostEnvironment;
        _protector = protection.CreateProtector("NSQuell.Push."+_ambiente+".v1");
        _logger = logger;
    }

    internal string PublicKey => _config["Push:PublicKey"] ?? "";
    internal string PrivateKey => _config["Push:PrivateKey"] ?? "";
    internal string Usuarios => _config["Push:UsuariosPiloto"] ?? "";
    internal bool Configurado => _config.GetValue<bool>("Push:Enabled") &&
        (_ambiente=="TEST" || (_ambiente=="PROD" && _hostEnvironment.IsProduction())) &&
        string.Equals((_config["Push:Ambiente"] ?? "TEST").Trim(),_ambiente,StringComparison.OrdinalIgnoreCase) &&
        (TodosUsuariosActivos || !string.IsNullOrWhiteSpace(Usuarios)) && Usuarios.Length <= 1000 &&
        Base64Valida(PublicKey,65,true) && Base64Valida(PrivateKey,32);

    internal static bool HostPermitido(string host)
    {
        host=host.ToLowerInvariant();
        return host=="fcm.googleapis.com" || host=="updates.push.services.mozilla.com" ||
               host=="push.services.mozilla.com" ||
               host=="web.push.apple.com" || host.EndsWith(".web.push.apple.com",StringComparison.Ordinal) ||
               host=="notify.windows.com" || host.EndsWith(".notify.windows.com",StringComparison.Ordinal);
    }

    internal static bool EndpointValido(string? endpoint)
    {
        return endpoint is {Length: > 0 and <= 2048} &&
            Uri.TryCreate(endpoint,UriKind.Absolute,out var uri) && uri.IsWellFormedOriginalString() &&
            uri.Scheme==Uri.UriSchemeHttps && uri.Port==443 && uri.UserInfo.Length==0 &&
            uri.Fragment.Length==0 && uri.HostNameType==UriHostNameType.Dns &&
            HostPermitido(uri.IdnHost) && uri.AbsolutePath.Length>1;
    }

    internal static bool Base64Valida(string? valor,int bytes,bool punto=false)
    {
        if(string.IsNullOrWhiteSpace(valor) || valor.Length>100 ||
           valor.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c=='-'||c=='_'))) return false;
        try
        {
            var s=valor.Replace('-','+').Replace('_','/');
            var b=Convert.FromBase64String(s.PadRight((s.Length+3)/4*4,'='));
            return b.Length==bytes && (!punto||b[0]==4);
        }
        catch(FormatException){return false;}
    }
    internal static bool TokenValido(string? token) =>
        token is {Length:64} && token.All(c=>char.IsAsciiHexDigit(c));
    private static byte[] Hash(string valor) => SHA256.HashData(Encoding.UTF8.GetBytes(valor));

    internal async Task<SqlConnection?> AbrirEntornoAsync(CancellationToken ct)
    {
        if(!Configurado)return null;
        var cn=new SqlConnection(_config.GetConnectionString("DefaultConnection"));
        try
        {
            await cn.OpenAsync(ct);
            var ok=await cn.ExecuteScalarAsync<int>(new CommandDefinition(@"
SELECT CASE WHEN DB_NAME()=N'ERP_QUELL'
 AND UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')))=@Servidor
 AND UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')))=@Instancia
 AND OBJECT_ID(N'dbo.NSQ_PushDispositivos',N'U') IS NOT NULL
 AND OBJECT_ID(N'dbo.NSQ_PushEntregas',N'U') IS NOT NULL
 THEN 1 ELSE 0 END;",
                new {Servidor=@"WIN-FJ96BA1UR50\ERP_"+_ambiente,Instancia="ERP_"+_ambiente},
                commandTimeout:5,cancellationToken:ct));
            if(ok==1)return cn;
            await cn.DisposeAsync();
            return null;
        }
        catch {await cn.DisposeAsync();throw;}
    }

    // La lista piloto y la relación laboral se reevalúan en cada registro/despacho.
    internal const string UsuarioPermitidoSql=@"u.Activo=1 AND ISNULL(p.EsColaboradorActivo,0)=1
 AND (@TodosUsuariosActivos=1 OR EXISTS(SELECT 1 FROM STRING_SPLIT(@Usuarios,',') a
 WHERE UPPER(LTRIM(RTRIM(a.value)))=UPPER(LTRIM(RTRIM(u.Username)))))";
    internal async Task<bool> PermitidoAsync(SqlConnection cn,int uid,CancellationToken ct,SqlTransaction? tx=null)
    {
        return await cn.ExecuteScalarAsync<int>(new CommandDefinition(
            @"SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.Usuarios u
 JOIN dbo.Persona p ON p.PersonaID=u.PersonaID WHERE u.UsuarioID=@Uid AND "+
 UsuarioPermitidoSql+") THEN 1 ELSE 0 END;",new {Uid=uid,Usuarios,TodosUsuariosActivos},tx,5,cancellationToken:ct))==1;
    }

    public sealed class Registro
    {
        public string? Token {get;set;}
        public string? Endpoint {get;set;}
        public string? P256dh {get;set;}
        public string? Auth {get;set;}
        public int UsuarioEsperado {get;set;}
    }
    public sealed class Estado
    {
        public string? Token {get;set;}
        public int UsuarioEsperado {get;set;}
        public bool Permiso {get;set;}
    }
    internal sealed class Suscripcion
    {
        public string Endpoint {get;set;}="";
        public string P256dh {get;set;}="";
        public string Auth {get;set;}="";
    }

    internal async Task<(bool Activo,bool Renovar)> EstadoAsync(SqlConnection cn,int uid,Guid sesion,Estado estado,CancellationToken ct)
    {
        // El token aleatorio identifica el navegador; no permite leer ninguna
        // suscripción ni identidad ajena. Al cambiar cuenta se revoca el vínculo.
        var token=Hash(estado.Token!);
        await cn.ExecuteAsync(new CommandDefinition(@"
UPDATE dbo.NSQ_PushDispositivos SET RevocadoUtc=SYSUTCDATETIME()
WHERE TokenHash=@Token AND RevocadoUtc IS NULL
 AND (UsuarioID<>@Uid OR Sesion<>@Sesion OR @Permiso=0);",
            new {Token=token,Uid=uid,Sesion=sesion,estado.Permiso},commandTimeout:5,cancellationToken:ct));
        var estadoActual=await cn.ExecuteScalarAsync<int>(new CommandDefinition(@"
SELECT CASE WHEN EXISTS(SELECT 1 FROM dbo.NSQ_PushDispositivos
 WHERE TokenHash=@Token AND UsuarioID=@Uid AND Sesion=@Sesion
 AND RevocadoUtc IS NULL AND VenceUtc>SYSUTCDATETIME()) THEN 1
 WHEN EXISTS(SELECT 1 FROM dbo.NSQ_PushDispositivos d
 JOIN dbo.NSQ_PushEntregas q ON q.DispositivoID=d.DispositivoID AND q.Version=d.Version
 WHERE d.TokenHash=@Token AND d.UsuarioID=@Uid AND d.RevocadoUtc IS NOT NULL
 AND q.UltimoCodigo IN(N'HTTP_404',N'HTTP_410')) THEN 2
 ELSE 0 END;",new {Token=token,Uid=uid,Sesion=sesion},commandTimeout:5,cancellationToken:ct));
        return (estadoActual==1,estadoActual==2);
    }

    internal async Task<bool> RegistrarAsync(SqlConnection cn,int uid,Guid sesion,Registro r,CancellationToken ct)
    {
        var token=Hash(r.Token!);
        var endpoint=Hash(r.Endpoint!);
        var datos=_protector.Protect(JsonSerializer.Serialize(new Suscripcion
            {Endpoint=r.Endpoint!,P256dh=r.P256dh!,Auth=r.Auth!}));
        await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        if(!await PermitidoAsync(cn,uid,ct,tx))return false;
        // No apropiarse de endpoints registrados por otro token.
        var resultado=await cn.ExecuteScalarAsync<int>(new CommandDefinition(@"
SET NOCOUNT ON;
DECLARE @Ahora datetime2(3)=SYSUTCDATETIME();
DECLARE @Id bigint;
SELECT @Id=DispositivoID FROM dbo.NSQ_PushDispositivos WITH(UPDLOCK,HOLDLOCK)
 WHERE TokenHash=@Token;
IF EXISTS(SELECT 1 FROM dbo.NSQ_PushDispositivos WITH(UPDLOCK,HOLDLOCK)
 WHERE EndpointHash=@Endpoint AND (@Id IS NULL OR DispositivoID<>@Id))
BEGIN SELECT 0; RETURN; END;
IF EXISTS(SELECT 1 FROM dbo.NSQ_PushDispositivos
 WHERE DispositivoID=@Id AND UsuarioID=@Uid AND Sesion=@Sesion
 AND EndpointHash=@Endpoint AND RevocadoUtc IS NULL AND VenceUtc>@Ahora)
BEGIN
 UPDATE dbo.NSQ_PushDispositivos SET Datos=@Datos,VenceUtc=DATEADD(day,30,@Ahora),
 UltimoRegistroUtc=@Ahora WHERE DispositivoID=@Id;
 SELECT 1; RETURN;
END;
IF (SELECT COUNT(*) FROM dbo.NSQ_PushDispositivos WITH(UPDLOCK,HOLDLOCK)
 WHERE UsuarioID=@Uid AND RevocadoUtc IS NULL AND VenceUtc>@Ahora
 AND (@Id IS NULL OR DispositivoID<>@Id))>=8
BEGIN SELECT 0; RETURN; END;
IF (SELECT COUNT(*) FROM dbo.NSQ_PushDispositivos WHERE UsuarioID=@Uid
 AND CreadoUtc>DATEADD(hour,-1,@Ahora))>=24
BEGIN SELECT 0; RETURN; END;
DECLARE @Cursor int=ISNULL((SELECT MAX(Id) FROM dbo.Notificaciones),0);
IF @Id IS NULL
 INSERT dbo.NSQ_PushDispositivos(TokenHash,EndpointHash,UsuarioID,Sesion,Version,Datos,CursorAlta,
 CreadoUtc,UltimoRegistroUtc,VenceUtc)
 VALUES(@Token,@Endpoint,@Uid,@Sesion,NEWID(),@Datos,@Cursor,@Ahora,@Ahora,DATEADD(day,30,@Ahora));
ELSE
 UPDATE dbo.NSQ_PushDispositivos SET EndpointHash=@Endpoint,UsuarioID=@Uid,Sesion=@Sesion,
 Version=NEWID(),Datos=@Datos,CursorAlta=@Cursor,UltimoRegistroUtc=@Ahora,
 VenceUtc=DATEADD(day,30,@Ahora),RevocadoUtc=NULL WHERE DispositivoID=@Id;
SELECT 1;",
            new {Token=token,Endpoint=endpoint,Uid=uid,Sesion=sesion,Datos=datos},tx,10,cancellationToken:ct));
        if(resultado==1)await tx.CommitAsync(ct);
        return resultado==1;
    }

    internal Suscripcion LeerDatos(string datos)
    {
        var s=JsonSerializer.Deserialize<Suscripcion>(_protector.Unprotect(datos))
            ?? throw new InvalidOperationException("Suscripción inválida.");
        if(!EndpointValido(s.Endpoint)||!Base64Valida(s.P256dh,65,true)||!Base64Valida(s.Auth,16))
            throw new InvalidOperationException("Suscripción inválida.");
        return s;
    }

    public async Task RevocarSesionAsync(string? marcador)
    {
        if(!Configurado||!Guid.TryParseExact(marcador,"N",out var sesion))return;
        try
        {
            using var plazo=new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await using var cn=await AbrirEntornoAsync(plazo.Token);
            if(cn==null)return;
            await cn.ExecuteAsync(new CommandDefinition(@"
UPDATE dbo.NSQ_PushDispositivos SET RevocadoUtc=SYSUTCDATETIME()
 WHERE Sesion=@Sesion AND RevocadoUtc IS NULL;",
                new {Sesion=sesion},commandTimeout:5,cancellationToken:plazo.Token));
        }
        catch(Exception ex)
        {
            // No bloquear el login/logout ni revelar endpoints o datos de conexión.
            _logger.LogWarning("Push: no se pudo revocar el vínculo de sesión ({Tipo}).",ex.GetType().Name);
        }
    }
}
