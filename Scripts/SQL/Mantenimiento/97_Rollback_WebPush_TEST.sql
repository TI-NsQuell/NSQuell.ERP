/* Deshabilitar Push:Enabled y detener/reiniciar solo ERP_TEST antes de ejecutar.
   Elimina exclusivamente registros de dispositivos/entregas del piloto. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'ERP_QUELL'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('ServerName'))),N'')<>N'WIN-FJ96BA1UR50\ERP_TEST'
 OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'')<>N'ERP_TEST'
 THROW 51000,'Este script solo se admite en ERP_QUELL de WIN-FJ96BA1UR50\ERP_TEST.',1;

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
