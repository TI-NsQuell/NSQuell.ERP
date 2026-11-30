/*
 NSQ - 3 protecciones candidatas del nucleo operativo, SOLO ERP_TEST.
 Simulacion por defecto. No cambia datos ni hace correcciones automaticas.
 Ejecutar 04_Diagnostico_Trazabilidad_Operativa.sql antes.
 Configurar @ServidorEsperado con el nombre exacto mostrado y @Aplicar=1
 solo en una ventana de pruebas autorizada. WITH CHECK valida todos los datos.
 Se conservan los NULL permitidos, no hay cascadas ni NOCHECK.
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

SELECT N'Produccion_Ejecucion.ProgramaProduccionID -> Planeacion_ProgramaProduccion.ProgramaProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[ProgramaProduccionID] IS NOT NULL AND p.[ProgramaProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Ejecucion] AS c
LEFT JOIN dbo.[Planeacion_ProgramaProduccion] AS p ON p.[ProgramaProduccionID] = c.[ProgramaProduccionID]
UNION ALL
SELECT N'Produccion_Cajas.EjecucionProduccionID -> Produccion_Ejecucion.EjecucionProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NOT NULL AND p.[EjecucionProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Produccion_Cajas] AS c
LEFT JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID]
UNION ALL
SELECT N'Calidad_Inspecciones.EjecucionProduccionID -> Produccion_Ejecucion.EjecucionProduccionID' AS Relacion,
       COUNT_BIG(*) AS Total,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NULL THEN 1 END) AS SinReferencia,
       COUNT_BIG(CASE WHEN c.[EjecucionProduccionID] IS NOT NULL AND p.[EjecucionProduccionID] IS NULL THEN 1 END) AS Huerfanos
FROM dbo.[Calidad_Inspecciones] AS c
LEFT JOIN dbo.[Produccion_Ejecucion] AS p ON p.[EjecucionProduccionID] = c.[EjecucionProduccionID];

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
    IF EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Planeacion_ProgramaProduccion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'ProgramaProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'ProgramaProduccionID','ColumnId'))
        AND (fk.is_disabled=1 OR fk.is_not_trusted=1 OR fk.delete_referential_action<>0 OR fk.update_referential_action<>0))
        THROW 51003, 'Hay una FK equivalente deshabilitada, no confiable o con cascada. Revisar manualmente.', 1;

    IF EXISTS (SELECT 1 FROM dbo.[Produccion_Ejecucion] c
        WHERE c.[ProgramaProduccionID] IS NOT NULL AND NOT EXISTS
          (SELECT 1 FROM dbo.[Planeacion_ProgramaProduccion] p WHERE p.[ProgramaProduccionID]=c.[ProgramaProduccionID]))
        THROW 51004, 'Existen huerfanos en Produccion_Ejecucion.ProgramaProduccionID. No se modificaron datos.', 1;

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Planeacion_ProgramaProduccion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'ProgramaProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'ProgramaProduccionID','ColumnId')))
    BEGIN
        ALTER TABLE dbo.[Produccion_Ejecucion] WITH CHECK ADD CONSTRAINT [FK_NSQ_Ejecucion_Programa]
            FOREIGN KEY ([ProgramaProduccionID]) REFERENCES dbo.[Planeacion_ProgramaProduccion] ([ProgramaProduccionID])
            ON DELETE NO ACTION ON UPDATE NO ACTION;
    END;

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
    IF EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Cajas')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId'))
        AND (fk.is_disabled=1 OR fk.is_not_trusted=1 OR fk.delete_referential_action<>0 OR fk.update_referential_action<>0))
        THROW 51003, 'Hay una FK equivalente deshabilitada, no confiable o con cascada. Revisar manualmente.', 1;

    IF EXISTS (SELECT 1 FROM dbo.[Produccion_Cajas] c
        WHERE c.[EjecucionProduccionID] IS NOT NULL AND NOT EXISTS
          (SELECT 1 FROM dbo.[Produccion_Ejecucion] p WHERE p.[EjecucionProduccionID]=c.[EjecucionProduccionID]))
        THROW 51004, 'Existen huerfanos en Produccion_Cajas.EjecucionProduccionID. No se modificaron datos.', 1;

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'dbo.Produccion_Cajas')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId')))
    BEGIN
        ALTER TABLE dbo.[Produccion_Cajas] WITH CHECK ADD CONSTRAINT [FK_NSQ_CajaProduccion_Ejecucion]
            FOREIGN KEY ([EjecucionProduccionID]) REFERENCES dbo.[Produccion_Ejecucion] ([EjecucionProduccionID])
            ON DELETE NO ACTION ON UPDATE NO ACTION;
    END;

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
    IF EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'dbo.Calidad_Inspecciones')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId'))
        AND (fk.is_disabled=1 OR fk.is_not_trusted=1 OR fk.delete_referential_action<>0 OR fk.update_referential_action<>0))
        THROW 51003, 'Hay una FK equivalente deshabilitada, no confiable o con cascada. Revisar manualmente.', 1;

    IF EXISTS (SELECT 1 FROM dbo.[Calidad_Inspecciones] c
        WHERE c.[EjecucionProduccionID] IS NOT NULL AND NOT EXISTS
          (SELECT 1 FROM dbo.[Produccion_Ejecucion] p WHERE p.[EjecucionProduccionID]=c.[EjecucionProduccionID]))
        THROW 51004, 'Existen huerfanos en Calidad_Inspecciones.EjecucionProduccionID. No se modificaron datos.', 1;

    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys fk WHERE fk.parent_object_id = OBJECT_ID(N'dbo.Calidad_Inspecciones')
      AND fk.referenced_object_id = OBJECT_ID(N'dbo.Produccion_Ejecucion')
      AND (SELECT COUNT(*) FROM sys.foreign_key_columns c0 WHERE c0.constraint_object_id=fk.object_id)=1
      AND EXISTS (SELECT 1 FROM sys.foreign_key_columns c1
          WHERE c1.constraint_object_id=fk.object_id
          AND c1.parent_column_id=COLUMNPROPERTY(fk.parent_object_id,N'EjecucionProduccionID','ColumnId')
          AND c1.referenced_column_id=COLUMNPROPERTY(fk.referenced_object_id,N'EjecucionProduccionID','ColumnId')))
    BEGIN
        ALTER TABLE dbo.[Calidad_Inspecciones] WITH CHECK ADD CONSTRAINT [FK_NSQ_Inspeccion_Ejecucion]
            FOREIGN KEY ([EjecucionProduccionID]) REFERENCES dbo.[Produccion_Ejecucion] ([EjecucionProduccionID])
            ON DELETE NO ACTION ON UPDATE NO ACTION;
    END;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
SELECT name AS Restriccion, is_disabled, is_not_trusted,
       delete_referential_action_desc, update_referential_action_desc
FROM sys.foreign_keys
WHERE name IN (N'FK_NSQ_Ejecucion_Programa', N'FK_NSQ_CajaProduccion_Ejecucion', N'FK_NSQ_Inspeccion_Ejecucion')
ORDER BY name;
