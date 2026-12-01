/* NSQ - Web Push PROD: nuevas tablas independientes. No modifica tablas de negocio. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'ERP_QUELL'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))),N'')<>N'WIN-FJ96BA1UR50\ERP_PROD'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'')<>N'ERP_PROD'
 THROW 51000,'Este script solo se admite en ERP_QUELL de WIN-FJ96BA1UR50\ERP_PROD.',1;

DECLARE @Requeridas TABLE (Tabla sysname, Columna sysname);
INSERT @Requeridas VALUES
 (N'Usuarios',N'UsuarioID'),(N'Usuarios',N'PersonaID'),(N'Usuarios',N'Activo'),(N'Usuarios',N'Username'),
 (N'Persona',N'PersonaID'),(N'Persona',N'EsColaboradorActivo'),
 (N'Notificaciones',N'Id'),(N'Notificaciones',N'UsuarioId'),(N'Notificaciones',N'EmpresaId'),
 (N'Notificaciones',N'FechaCreacion'),(N'Notificaciones',N'FechaExpiracion'),
 (N'Notificaciones',N'FechaEliminacion'),(N'Notificaciones',N'EsArchivada'),
 (N'NotificacionLecturas',N'NotificacionId'),(N'NotificacionLecturas',N'UsuarioId'),
 (N'NotificacionEmpresas',N'NotificacionId'),(N'NotificacionEmpresas',N'EmpresaId');
IF EXISTS(SELECT 1 FROM @Requeridas WHERE COL_LENGTH(N'dbo.'+Tabla,Columna) IS NULL)
BEGIN
 SELECT Tabla,Columna FROM @Requeridas WHERE COL_LENGTH(N'dbo.'+Tabla,Columna) IS NULL;
 THROW 51001,'Faltan columnas requeridas. No instalar hasta revisar esquema PROD.',1;
END;
BEGIN TRY
 BEGIN TRAN;
 IF OBJECT_ID(N'dbo.NSQ_PushDispositivos',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.NSQ_PushDispositivos(
  DispositivoID bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_NSQ_PushDispositivos PRIMARY KEY,
  TokenHash binary(32) NOT NULL CONSTRAINT UQ_NSQ_PushDispositivo_Token UNIQUE,
  EndpointHash binary(32) NOT NULL CONSTRAINT UQ_NSQ_PushDispositivo_Endpoint UNIQUE,
  UsuarioID int NOT NULL,
  Sesion uniqueidentifier NOT NULL,
  Version uniqueidentifier NOT NULL,
  Datos nvarchar(max) NOT NULL,
  CursorAlta int NOT NULL,
  CreadoUtc datetime2(3) NOT NULL,
  UltimoRegistroUtc datetime2(3) NOT NULL,
  VenceUtc datetime2(3) NOT NULL,
  RevocadoUtc datetime2(3) NULL
 );
 CREATE INDEX IX_NSQ_PushDispositivos_Usuario ON dbo.NSQ_PushDispositivos(UsuarioID,RevocadoUtc,VenceUtc);
 CREATE INDEX IX_NSQ_PushDispositivos_Sesion ON dbo.NSQ_PushDispositivos(Sesion);
 END;
 IF OBJECT_ID(N'dbo.NSQ_PushEntregas',N'U') IS NULL
 BEGIN
 CREATE TABLE dbo.NSQ_PushEntregas(
  EntregaID bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_NSQ_PushEntregas PRIMARY KEY,
  DispositivoID bigint NOT NULL CONSTRAINT FK_NSQ_PushEntregas_Dispositivo REFERENCES dbo.NSQ_PushDispositivos(DispositivoID),
  Version uniqueidentifier NOT NULL,
  NotificacionID int NOT NULL,
  Estado tinyint NOT NULL CONSTRAINT DF_NSQ_PushEntregas_Estado DEFAULT(0),
  Intentos int NOT NULL CONSTRAINT DF_NSQ_PushEntregas_Intentos DEFAULT(0),
  ProximoUtc datetime2(3) NOT NULL CONSTRAINT DF_NSQ_PushEntregas_Proximo DEFAULT SYSUTCDATETIME(),
  VenceUtc datetime2(3) NOT NULL,
  Lease uniqueidentifier NULL,
  LeaseHastaUtc datetime2(3) NULL,
  AceptadoUtc datetime2(3) NULL,
  UltimoCodigo nvarchar(40) NULL,
  CONSTRAINT UQ_NSQ_PushEntregas_Version UNIQUE(DispositivoID,Version,NotificacionID),
  CONSTRAINT CK_NSQ_PushEntregas_Estado CHECK(Estado BETWEEN 0 AND 4)
 );
 CREATE INDEX IX_NSQ_PushEntregas_Cola ON dbo.NSQ_PushEntregas(Estado,ProximoUtc,LeaseHastaUtc,EntregaID);
 END;
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
SELECT N'Web Push PROD instalado. Falta configurar y publicar IIS.' Resultado;
