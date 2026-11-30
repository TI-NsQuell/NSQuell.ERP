/* Solo lectura. Sin direcciones de endpoints, claves ni tokens. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'ERP_QUELL'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))),N'')<>N'WIN-FJ96BA1UR50\ERP_TEST'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'')<>N'ERP_TEST'
 THROW 51000,'Este script solo se admite en ERP_QUELL de WIN-FJ96BA1UR50\ERP_TEST.',1;

IF OBJECT_ID(N'dbo.NSQ_PushDispositivos',N'U') IS NULL
 OR OBJECT_ID(N'dbo.NSQ_PushEntregas',N'U') IS NULL
 THROW 51001,'Instale primero las tablas del piloto Web Push.',1;
SELECT u.Username,COUNT_BIG(*) Dispositivos,
 SUM(CASE WHEN d.RevocadoUtc IS NULL AND d.VenceUtc>SYSUTCDATETIME() THEN 1 ELSE 0 END) Vigentes,
 MAX(d.UltimoRegistroUtc) UltimoRegistroUtc
FROM dbo.NSQ_PushDispositivos d JOIN dbo.Usuarios u ON u.UsuarioID=d.UsuarioID GROUP BY u.Username;
SELECT CASE Estado WHEN 0 THEN 'PENDIENTE' WHEN 1 THEN 'PROCESANDO'
 WHEN 2 THEN 'ACEPTADA_PROVEEDOR' WHEN 3 THEN 'DESCARTADA' ELSE 'FALLIDA' END Estado,
 UltimoCodigo,COUNT_BIG(*) Total,MAX(AceptadoUtc) UltimoAceptadoUtc
FROM dbo.NSQ_PushEntregas GROUP BY Estado,UltimoCodigo ORDER BY Estado,UltimoCodigo;
