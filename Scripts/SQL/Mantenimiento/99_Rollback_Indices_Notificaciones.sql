/*
 NSQ - Rollback exclusivo de los dos indices de 02_Indices_Notificaciones.sql.
 No elimina datos ni toca indices preexistentes con otros nombres.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 10000;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET QUOTED_IDENTIFIER ON;
SET NUMERIC_ROUNDABORT OFF;

DECLARE @Aplicar bit = 0;
DECLARE @ServidorEsperado nvarchar(128) = N'';
IF DB_NAME() <> N'ERP_QUELL'
    THROW 51000, 'Seleccione ERP_QUELL.', 1;
IF @Aplicar = 0
BEGIN
    SELECT N'Simulacion: no se modificaron indices.' AS Resultado,
           CONVERT(nvarchar(128), SERVERPROPERTY('ServerName')) AS Servidor;
    RETURN;
END;
IF @ServidorEsperado = N'' OR @ServidorEsperado <> CONVERT(nvarchar(128), SERVERPROPERTY('ServerName'))
    THROW 51001, 'Servidor no coincide con el ambiente autorizado.', 1;

BEGIN TRY
    BEGIN TRANSACTION;
    DROP INDEX IF EXISTS IX_NSQ_NotificacionEmpresas_Notificacion_Empresa ON dbo.NotificacionEmpresas;
    DROP INDEX IF EXISTS IX_NSQ_Notificaciones_Activas_Expiracion ON dbo.Notificaciones;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
SELECT N'Rollback aplicado.' AS Resultado;
