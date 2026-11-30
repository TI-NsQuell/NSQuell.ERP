/*
 NSQ - Retirar exclusivamente las restricciones de 05_Protecciones_Integridad_TEST.sql.
 Solo ERP_TEST, modo simulacion por defecto. No modifica registros.
 Verifica definicion antes de retirar cada restriccion propia.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET LOCK_TIMEOUT 10000;

DECLARE @Aplicar bit = 0;
DECLARE @ServidorEsperado nvarchar(128) = N'';
DECLARE @ServidorReal nvarchar(128) = CONVERT(nvarchar(128), SERVERPROPERTY('ServerName'));

IF DB_NAME() <> N'ERP_QUELL'
    THROW 51000, 'Seleccione ERP_QUELL.', 1;

SELECT @ServidorReal AS Servidor, DB_NAME() AS BaseDatos, @Aplicar AS Aplicar;

IF @Aplicar = 0
BEGIN
    SELECT N'Simulacion: no se modificaron restricciones.' AS Resultado;
    RETURN;
END;

-- Este paquete autoriza exclusivamente la instancia ERP_TEST.
-- La comparacion del nombre completo evita aplicar en otra instancia.
IF @ServidorEsperado = N'' OR @ServidorEsperado <> @ServidorReal
   OR RIGHT(UPPER(@ServidorReal), LEN(N'\ERP_TEST')) <> N'\ERP_TEST'
   OR UPPER(@ServidorReal) LIKE N'%PROD%'
    THROW 51001, 'Bloqueado: se requiere la instancia ERP_TEST autorizada.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    IF EXISTS (SELECT 1 FROM sys.objects WHERE schema_id=SCHEMA_ID(N'dbo') AND name=N'FK_NSQ_Inspeccion_Ejecucion')
       AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.name=N'FK_NSQ_Inspeccion_Ejecucion' AND fk.parent_object_id = OBJECT_ID(N'dbo.Calidad_Inspecciones')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId'))
         AND fk.delete_referential_action=0 AND fk.update_referential_action=0)
        THROW 51002, 'Existe una restriccion homonima distinta. No se modifico.', 1;
    IF EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.name=N'FK_NSQ_Inspeccion_Ejecucion' AND fk.parent_object_id = OBJECT_ID(N'dbo.Calidad_Inspecciones')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId')))
        ALTER TABLE dbo.[Calidad_Inspecciones] DROP CONSTRAINT [FK_NSQ_Inspeccion_Ejecucion];

    IF EXISTS (SELECT 1 FROM sys.objects WHERE schema_id=SCHEMA_ID(N'dbo') AND name=N'FK_NSQ_CajaProduccion_Ejecucion')
       AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.name=N'FK_NSQ_CajaProduccion_Ejecucion' AND fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Cajas')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId'))
         AND fk.delete_referential_action=0 AND fk.update_referential_action=0)
        THROW 51002, 'Existe una restriccion homonima distinta. No se modifico.', 1;
    IF EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.name=N'FK_NSQ_CajaProduccion_Ejecucion' AND fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Cajas')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId')))
        ALTER TABLE dbo.[Produccion_Cajas] DROP CONSTRAINT [FK_NSQ_CajaProduccion_Ejecucion];

    IF EXISTS (SELECT 1 FROM sys.objects WHERE schema_id=SCHEMA_ID(N'dbo') AND name=N'FK_NSQ_Ejecucion_Programa')
       AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.name=N'FK_NSQ_Ejecucion_Programa' AND fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Planeacion_ProgramaProduccion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'ProgramaProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'ProgramaProduccionID','ColumnId'))
         AND fk.delete_referential_action=0 AND fk.update_referential_action=0)
        THROW 51002, 'Existe una restriccion homonima distinta. No se modifico.', 1;
    IF EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.name=N'FK_NSQ_Ejecucion_Programa' AND fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Planeacion_ProgramaProduccion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'ProgramaProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'ProgramaProduccionID','ColumnId')))
        ALTER TABLE dbo.[Produccion_Ejecucion] DROP CONSTRAINT [FK_NSQ_Ejecucion_Programa];
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
SELECT N'Rollback de protecciones TEST finalizado.' AS Resultado;
