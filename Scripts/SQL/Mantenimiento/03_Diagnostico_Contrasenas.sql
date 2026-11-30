/*
 NSQ - Diagnostico de adopcion de hash. SOLO LECTURA.
 No selecciona usuarios individuales, contrasenas ni hashes.
*/
SET NOCOUNT ON;
IF DB_NAME() <> N'ERP_QUELL'
    THROW 51000, 'Seleccione ERP_QUELL.', 1;

SELECT CONVERT(nvarchar(128), SERVERPROPERTY('ServerName')) AS Servidor,
       DB_NAME() AS BaseDatos,
       COL_LENGTH(N'dbo.Usuarios', N'Contrasena') AS CapacidadBytes,
       CASE WHEN OBJECT_ID(N'dbo.PasswordRecoveryCodes', N'U') IS NULL
            THEN 0 ELSE 1 END AS ExisteTablaRecuperacion;

SELECT COUNT_BIG(*) AS TotalUsuarios,
       COUNT_BIG(CASE WHEN Activo = 1 THEN 1 END) AS Activos,
       COUNT_BIG(CASE WHEN Contrasena LIKE N'NSQ$PBKDF2-SHA256$600000$%' THEN 1 END) AS FormatoHashV1,
       COUNT_BIG(CASE WHEN Contrasena NOT LIKE N'NSQ$PBKDF2-%' THEN 1 END) AS FormatoAnterior,
       COUNT_BIG(CASE WHEN Activo = 1 AND Contrasena NOT LIKE N'NSQ$PBKDF2-%'
                      THEN 1 END) AS ActivosPendientesMigrar
FROM dbo.Usuarios;
