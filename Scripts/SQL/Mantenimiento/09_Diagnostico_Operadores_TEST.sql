/* Solo lectura. No crea cuentas, no modifica personas ni horarios. */
SET NOCOUNT ON;
IF DB_NAME()<>N'ERP_QUELL' OR ISNULL(UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName'))),N'')<>N'ERP_TEST'
 THROW 51000,'Conectese a ERP_QUELL de ERP_TEST.',1;
SELECT p.PersonaID,p.NumeroControl,CONCAT_WS(N' ',p.Nombre,p.ApellidoPaterno,p.ApellidoMaterno) AS Operador,
 p.Puesto,p.EsColaboradorActivo,p.FechaBaja,
 (SELECT COUNT(*) FROM dbo.Usuarios u WHERE u.PersonaID=p.PersonaID) AS CuentasTotales,
 (SELECT COUNT(*) FROM dbo.Usuarios u JOIN dbo.Roles r ON r.RolID=u.RolID
  WHERE u.PersonaID=p.PersonaID AND u.Activo=1 AND r.Activo=1
  AND UPPER(LTRIM(RTRIM(r.NombreRol))) COLLATE Modern_Spanish_CI_AI=N'OPERADOR / CAPTURISTA') AS CuentasOperadorActivas,
 (SELECT COUNT(DISTINCT c.ParteID) FROM dbo.RRHH_PolivalenciaCompetencias c
  WHERE c.PersonalID=p.PersonaID AND c.Activo=1 AND c.Nivel BETWEEN 1 AND 4
    AND UPPER(LTRIM(RTRIM(ISNULL(c.PuestoMatriz,N''))))=N'OPERADOR') AS PartesPolivalencia,
 (SELECT COUNT(*) FROM dbo.RRHH_EscalaAsignaciones a
  WHERE a.PersonalID=p.PersonaID AND a.Activo=1 AND a.FechaFin>=CONVERT(date,GETDATE())) AS HorariosActualesFuturos
FROM dbo.Persona p
WHERE UPPER(LTRIM(RTRIM(ISNULL(p.Puesto,N'')))) COLLATE Modern_Spanish_CI_AI LIKE N'%OPERADOR%'
 OR EXISTS(SELECT 1 FROM dbo.RRHH_PolivalenciaCompetencias c WHERE c.PersonalID=p.PersonaID AND c.Activo=1
 AND UPPER(LTRIM(RTRIM(ISNULL(c.PuestoMatriz,N''))))=N'OPERADOR')
 OR EXISTS(SELECT 1 FROM dbo.Usuarios u JOIN dbo.Roles r ON r.RolID=u.RolID WHERE u.PersonaID=p.PersonaID
 AND UPPER(LTRIM(RTRIM(r.NombreRol))) COLLATE Modern_Spanish_CI_AI=N'OPERADOR / CAPTURISTA')
ORDER BY p.EsColaboradorActivo DESC,p.ApellidoPaterno,p.Nombre;
