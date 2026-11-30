/* Solo lectura. No incluye direcciones, contrasenas ni contenidos de mensajes. */
SET NOCOUNT ON;
IF DB_NAME()<>N'ERP_QUELL' OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'')<>N'ERP_TEST'
 THROW 51000,'Conectese a ERP_QUELL de ERP_TEST.',1;
SELECT SERVERPROPERTY('ServerName') AS Servidor,DB_NAME() AS BaseDatos;
SELECT d.NombreDepartamento,
 COUNT(DISTINCT u.UsuarioID) AS UsuariosActivos,
 COUNT(DISTINCT CASE WHEN ISNULL(p.EsColaboradorActivo,0)=1
 AND NULLIF(LTRIM(RTRIM(p.Correo)),N'') IS NOT NULL THEN u.UsuarioID END) AS UsuariosConCorreo
FROM dbo.Departamentos d LEFT JOIN dbo.Usuarios u ON u.DepartamentoID=d.DepartamentoID AND u.Activo=1
LEFT JOIN dbo.Persona p ON p.PersonaID=u.PersonaID
WHERE d.Activo=1 GROUP BY d.NombreDepartamento ORDER BY d.NombreDepartamento;
IF OBJECT_ID(N'dbo.NSQ_CorreoSalida',N'U') IS NOT NULL
 SELECT CodigoEvento,Departamento,Estado,COUNT_BIG(*) AS Total,
 MAX(Creado) AS UltimoRegistro,MAX(Enviado) AS UltimoAceptadoSMTP
 FROM dbo.NSQ_CorreoSalida GROUP BY CodigoEvento,Departamento,Estado
 ORDER BY CodigoEvento,Departamento,Estado;
IF OBJECT_ID(N'dbo.NotificacionCorreoBloqueos',N'U') IS NOT NULL
 SELECT CodigoEvento,Departamento,Activo,COUNT_BIG(*) AS Total,
 MAX(FechaUltimoEnvio) AS UltimoEnvio
 FROM dbo.NotificacionCorreoBloqueos GROUP BY CodigoEvento,Departamento,Activo;
IF OBJECT_ID(N'aa.AvisosRespuesta',N'U') IS NOT NULL
 SELECT Estado,CASE WHEN Destinatario=N'sistemas.gq@nsquell.com.mx' THEN 'TI TEST' ELSE 'Legado (no procesar en TEST)' END AS GrupoDestino,
 COUNT_BIG(*) AS Total FROM aa.AvisosRespuesta
 GROUP BY Estado,CASE WHEN Destinatario=N'sistemas.gq@nsquell.com.mx' THEN 'TI TEST' ELSE 'Legado (no procesar en TEST)' END;
