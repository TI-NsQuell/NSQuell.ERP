/* NSQ - SOLO LECTURA: identidad, schema minimo Web Push, cobertura RH y FK. */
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

SELECT CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')) Servidor,DB_NAME() BaseDatos,
 OBJECT_ID(N'dbo.NSQ_PushDispositivos',N'U') TablaDispositivos,
 OBJECT_ID(N'dbo.NSQ_PushEntregas',N'U') TablaEntregas;
SELECT COUNT_BIG(*) UsuariosActivos,
 COUNT_BIG(CASE WHEN ISNULL(p.EsColaboradorActivo,0)=1 THEN 1 END) ColaboradoresElegibles,
 COUNT_BIG(CASE WHEN ISNULL(p.EsColaboradorActivo,0)<>1 THEN 1 END) NoElegiblesPorPersona
FROM dbo.Usuarios u LEFT JOIN dbo.Persona p ON p.PersonaID=u.PersonaID WHERE u.Activo=1;
SELECT u.UsuarioID,u.Username,u.Activo,p.EsColaboradorActivo
FROM dbo.Usuarios u LEFT JOIN dbo.Persona p ON p.PersonaID=u.PersonaID
WHERE UPPER(u.Username)=N'ADRIAN';
SELECT name,is_disabled,is_not_trusted,delete_referential_action_desc,update_referential_action_desc
FROM sys.foreign_keys WHERE name IN
 (N'FK_NSQ_Ejecucion_Programa',N'FK_NSQ_CajaProduccion_Ejecucion',N'FK_NSQ_Inspeccion_Ejecucion');
SELECT N'Prevalidacion Web Push correcta. No se modifico SQL.' Resultado;
