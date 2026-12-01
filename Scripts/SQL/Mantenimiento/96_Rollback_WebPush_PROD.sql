/* SOLO PROD: primero deshabilitar Push:Enabled y reciclar el pool.
   Por defecto solo comprueba identidad. No afecta avisos originales.
   Cambiar @EliminarRegistrosPush a 1 solo para retirar el modulo
   y perder sus registros de dispositivos/entregas. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'ERP_QUELL'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))),N'')<>N'WIN-FJ96BA1UR50\ERP_PROD'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'')<>N'ERP_PROD'
 THROW 51000,'Este script solo se admite en ERP_QUELL de WIN-FJ96BA1UR50\ERP_PROD.',1;

DECLARE @EliminarRegistrosPush bit=0;
IF @EliminarRegistrosPush=0
BEGIN
 SELECT N'Simulacion. No se eliminaron tablas.' Resultado;
 RETURN;
END;
BEGIN TRY
 BEGIN TRAN;
 IF OBJECT_ID(N'dbo.NSQ_PushEntregas',N'U') IS NOT NULL DROP TABLE dbo.NSQ_PushEntregas;
 IF OBJECT_ID(N'dbo.NSQ_PushDispositivos',N'U') IS NOT NULL DROP TABLE dbo.NSQ_PushDispositivos;
 COMMIT;
END TRY
BEGIN CATCH
 IF XACT_STATE()<>0 ROLLBACK;
 THROW;
END CATCH;
