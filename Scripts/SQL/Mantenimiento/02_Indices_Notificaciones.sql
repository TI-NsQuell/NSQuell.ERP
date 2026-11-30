/*
 NSQ - Indices candidatos, no ejecutar en PROD sin validar el plan en TEST.
 Por defecto no ejecuta DDL. Activar @Aplicar y definir @ServidorEsperado.
 No cambia registros. Verificar que no haya indices equivalentes antes de aplicar.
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
    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.NotificacionEmpresas')
          AND name = N'IX_NSQ_NotificacionEmpresas_Notificacion_Empresa')
        CREATE NONCLUSTERED INDEX IX_NSQ_NotificacionEmpresas_Notificacion_Empresa
        ON dbo.NotificacionEmpresas (NotificacionId, EmpresaId);

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Notificaciones')
          AND name = N'IX_NSQ_Notificaciones_Activas_Expiracion')
        CREATE NONCLUSTERED INDEX IX_NSQ_Notificaciones_Activas_Expiracion
        ON dbo.Notificaciones (FechaExpiracion)
        INCLUDE (UsuarioId, EmpresaId, FechaCreacion, FechaEliminacion)
        WHERE FechaEliminacion IS NULL;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
SELECT N'Indices candidatos disponibles.' AS Resultado;
