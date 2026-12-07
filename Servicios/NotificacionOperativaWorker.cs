using Dapper;
using ERP.NSQuell.Controllers;
using ERP.NSQuell.Models;
using ERP.NSQuell.Servicios.Produccion;
using Microsoft.Data.SqlClient;

namespace ERP.NSQuell.Servicios;

// Avisos accionables: se derivan de estados y capturas confirmados, nunca de un POST
// de previsualización. La cola de push existente conserva su aislamiento y sus reintentos.
public sealed class NotificacionOperativaWorker : BackgroundService
{
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<NotificacionOperativaWorker> _logger;

    public NotificacionOperativaWorker(IConfiguration config, IHostEnvironment env,
        IServiceScopeFactory scopes, ILogger<NotificacionOperativaWorker> logger)
    { _config=config; _env=env; _scopes=scopes; _logger=logger; }

    private sealed record Aviso(string Clave,int Origen,string Tabla,string Area,string Titulo,
        string Mensaje,string Url,int? Programa=null,bool EsEvento=false);
    private sealed class Destinatario
    {
        public int UsuarioID {get;set;}
        public int PersonaID {get;set;}
        public int RolID {get;set;}
        public string Username {get;set;}="";
        public string Departamento {get;set;}="";
        public string Puesto {get;set;}="";
    }
    private sealed class Inspeccion
    {
        public int InspeccionID {get;set;}
        public int ProgramaProduccionID {get;set;}
        public int EjecucionProduccionID {get;set;}
        public string Estado {get;set;}="";
        public bool ReliberacionConPiezas {get;set;}
        public DateTime? FechaOrigen {get;set;}
    }
    private sealed class Captura
    {
        public int RegistroHoraID {get;set;}
        public int InspeccionID {get;set;}
        public int MonitoreoID {get;set;}
        public int ProgramaProduccionID {get;set;}
        public string Orden {get;set;}="";
        public string Maquina {get;set;}="";
        public DateTime FechaProduccion {get;set;}
        public TimeSpan HoraInicio {get;set;}
        public TimeSpan HoraFin {get;set;}
    }
    private sealed class Recepcion
    {
        public int Origen {get;set;}
        public int Programa {get;set;}
        public string Tipo {get;set;}="";
        public string Orden {get;set;}="";
        public string Maquina {get;set;}="";
        public decimal Cantidad {get;set;}
    }
    private sealed class CajaPendiente
    {
        public int CajaID {get;set;}
        public int InspeccionID {get;set;}
        public int Programa {get;set;}
        public int Ejecucion {get;set;}
        public int EstadoCajaID {get;set;}
        public string EstatusCalidad {get;set;}="";
        public string Orden {get;set;}="";
        public string Maquina {get;set;}="";
        public string Folio {get;set;}="";
    }
    private sealed class Asignacion
    {
        public int ProgramaProduccionID {get;set;}
        public int PersonaID {get;set;}
    }
    private sealed class Pendiente
    {
        public int Id {get;set;}
        public int IdOrigen {get;set;}
        public int UsuarioId {get;set;}
        public string CodigoEvento {get;set;}="";
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer=new PeriodicTimer(TimeSpan.FromSeconds(45));
        try
        {
            do
            {
                try { await RevisarAsync(ct); }
                catch(OperationCanceledException) when(ct.IsCancellationRequested) { break; }
                catch(Exception ex) { _logger.LogError(ex,"No se pudo sincronizar los avisos operativos; se reintentará."); }
            } while(await timer.WaitForNextTickAsync(ct));
        }
        catch(OperationCanceledException) when(ct.IsCancellationRequested) {}
    }

    private async Task RevisarAsync(CancellationToken ct)
    {
        if (!_config.GetValue("NotificacionesOperativas:Enabled",true)) return;
        var ambiente=(_config["Push:Ambiente"] ?? "").Trim().ToUpperInvariant();
        if (ambiente!="TEST" && (ambiente!="PROD" || !_env.IsProduction())) return;
        var pilotos=(_config["Push:UsuariosPiloto"] ?? "").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (ambiente=="TEST" && pilotos.Count==0) return;
        var cs=_config.GetConnectionString("DefaultConnection");
        if(string.IsNullOrWhiteSpace(cs)) return;
        await using var cn=new SqlConnection(cs);
        await cn.OpenAsync(ct);
        var entorno=await cn.ExecuteScalarAsync<int>(new CommandDefinition(@"
SELECT CASE WHEN DB_NAME()=N'ERP_QUELL'
 AND UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('ServerName')))=@Servidor
 AND UPPER(CONVERT(nvarchar(128),SERVERPROPERTY('InstanceName')))=@Instancia
 AND OBJECT_ID(N'dbo.Notificaciones',N'U') IS NOT NULL THEN 1 ELSE 0 END;",
            new {Servidor=@"WIN-FJ96BA1UR50\ERP_"+ambiente,Instancia="ERP_"+ambiente},commandTimeout:5,cancellationToken:ct));
        if(entorno!=1) return;
        var candado=await cn.ExecuteScalarAsync<int>(new CommandDefinition(@"
DECLARE @r int;
EXEC @r=sys.sp_getapplock @Resource=N'NSQ_NOTIFICACIONES_OPERATIVAS_V1',
 @LockMode=N'Exclusive',@LockOwner=N'Session',@LockTimeout=0;
SELECT @r;",commandTimeout:5,cancellationToken:ct));
        if(candado<0) return;
        try
        {
            using var scope=_scopes.CreateScope();
            var agendaService=scope.ServiceProvider.GetRequiredService<AgendaOperativaService>();
            var ahora=DateTime.Now;
            var agenda=await agendaService.ObtenerAgendaAsync(new AgendaOperativaFiltroVm
            {
                IncluirProduciendo=true,VentanaHoras=8
            },0,ahora.AddHours(-48),ahora.AddHours(8));
            ct.ThrowIfCancellationRequested();

            // El identificador UsuarioID de algunos responsables de la agenda
            // realmente es PersonaID; resolver asignaciones desde la tabla canónica.
            var personas=(await cn.QueryAsync<Asignacion>(new CommandDefinition(@"
SELECT po.ProgramaProduccionID,po.PersonaID
FROM dbo.Planeacion_ProgramaOperadores po
JOIN dbo.Planeacion_ProgramaProduccion pp ON pp.ProgramaProduccionID=po.ProgramaProduccionID
WHERE po.Activo=1 AND pp.Activo=1 AND pp.EstatusID IN(1,2,3,4,5)
 AND UPPER(LTRIM(RTRIM(ISNULL(po.RolOperador,N'')))) IN(N'PRINCIPAL',N'AUXILIAR');",
                commandTimeout:15,cancellationToken:ct))).ToLookup(x=>x.ProgramaProduccionID,x=>x.PersonaID);

            var usuarios=(await cn.QueryAsync<Destinatario>(new CommandDefinition(@"
SELECT u.UsuarioID,u.PersonaID,ISNULL(u.RolID,0) RolID,ISNULL(u.Username,N'') Username,
 ISNULL(d.NombreDepartamento,N'') Departamento,ISNULL(p.Puesto,N'') Puesto
FROM dbo.Usuarios u
JOIN dbo.Persona p ON p.PersonaID=u.PersonaID AND ISNULL(p.EsColaboradorActivo,0)=1
LEFT JOIN dbo.Departamentos d ON d.DepartamentoID=u.DepartamentoID AND ISNULL(d.Activo,1)=1
WHERE u.Activo=1;",commandTimeout:10,cancellationToken:ct))).ToList();
            if(ambiente=="TEST") usuarios=usuarios.Where(u=>pilotos.Contains(u.Username)).ToList();
            if(usuarios.Count==0) return;

            // Última inspección vigente por ejecución. Reliberación solo pasa a
            // Calidad después de que Producción presenta nuevas primeras piezas.
            var inspecciones=(await cn.QueryAsync<Inspeccion>(new CommandDefinition(@"
SELECT ci.InspeccionID,e.ProgramaProduccionID,e.EjecucionProduccionID,
 UPPER(LTRIM(RTRIM(ISNULL(ci.Estado,N'')))) Estado,
 origen.FechaOrigen,
 CONVERT(bit,CASE WHEN rel.FechaSolicitud IS NOT NULL AND EXISTS(
 SELECT 1 FROM dbo.Calidad_PrimerasPiezasIntentos i
 WHERE i.InspeccionID=ci.InspeccionID AND ISNULL(i.Activo,1)=1
 AND i.FechaCreacion>=rel.FechaSolicitud) THEN 1 ELSE 0 END) ReliberacionConPiezas
FROM dbo.Produccion_Ejecucion e
CROSS APPLY(SELECT TOP(1) c.* FROM dbo.Calidad_Inspecciones c
 WHERE c.EjecucionProduccionID=e.EjecucionProduccionID
 ORDER BY c.InspeccionID DESC) ci
CROSS APPLY(SELECT MIN(f.Fecha) FechaOrigen
 FROM (VALUES(e.FechaInicioReal),(ci.FechaNotificacionCalidad),(ci.FechaCreacion)) f(Fecha)) origen
OUTER APPLY(SELECT TOP(1) r.FechaSolicitud FROM dbo.Calidad_Reliberaciones r
 WHERE r.InspeccionID=ci.InspeccionID AND ISNULL(r.Activo,1)=1
 ORDER BY r.NumeroReliberacion DESC,r.ReliberacionID DESC) rel
WHERE e.Activo=1 AND e.EstatusID IN(2,3,4,5)
 AND ISNULL(ci.ConfiguracionInvalidada,0)=0;",
                commandTimeout:15,cancellationToken:ct))).ToDictionary(x=>x.EjecucionProduccionID);
            var avisos=new List<Aviso>();
            foreach(var item in agenda.Items)
            {
                ct.ThrowIfCancellationRequested();
                if(item.EstatusProgramaID is 6 or 9 or 99) continue;
                // Excluir programaciones abandonadas antiguas sin ejecución.
                if(!item.EjecucionProduccionID.HasValue &&
                   (!item.FechaInicioProgramada.HasValue || item.FechaInicioProgramada.Value<ahora.AddHours(-48))) continue;
                var contexto=$"{item.OFTexto} · Máquina {item.MaquinaCodigo ?? item.MaquinaTexto}";
                var centro=$"/Produccion/CalendarioOperativo?programaProduccionId={item.ProgramaProduccionID}";
                Inspeccion? ci=null;
                if(item.EjecucionProduccionID is int eid) inspecciones.TryGetValue(eid,out ci);

                // Estos estados son el contrato real entre Producción y Calidad.
                // No inferir liberaciones por la mera captura de un checklist.
                var (clave,area,titulo,detalle)=(ci?.Estado ?? "") switch
                {
                    "PENDIENTE_PREARRANQUE" => ("PREARRANQUE","CALIDAD","Validar prearranque","Producción terminó el prearranque. Calidad debe revisar y autorizar la preparación."),
                    "DEVUELTO_PREARRANQUE" => ("PREARRANQUE_DEVUELTO","TECNICO_PRODUCCION","Corregir prearranque","Calidad devolvió el prearranque. Consulta el motivo y corrige el checklist."),
                    "ARRANQUE_AUTORIZADO" => ("ARRANQUE_AUTORIZADO","TECNICO_PRODUCCION","Prearranque autorizado","Calidad autorizó el prearranque. Continúa con la configuración y primeras piezas."),
                    "PENDIENTE_PRIMERAS_PIEZAS" => ("PRIMERAS_PIEZAS","CALIDAD","Liberar primeras piezas","Producción presentó las primeras piezas. Revisa la validación antes de liberar la corrida."),
                    "AJUSTES_SOLICITADOS" => ("AJUSTES","TECNICO_PRODUCCION","Ajustes solicitados","Calidad solicita correcciones. Atiende la corrida y presenta nuevas piezas."),
                    "PRODUCCION_LIBERADA" => ("SERIE","PRODUCCION","Producción liberada","Calidad liberó la corrida. Confirma el inicio o reinicio de serie cuando corresponda."),
                    "PENDIENTE_RELIBERACION" when ci!.ReliberacionConPiezas => ("RELIBERACION","CALIDAD","Reliberación pendiente","Producción presentó nuevas piezas. Calidad debe resolver la reliberación."),
                    "PENDIENTE_RELIBERACION" => ("PIEZAS_RELIBERACION","TECNICO_PRODUCCION","Preparar reliberación","Producción debe presentar nuevas primeras piezas antes de la reliberación."),
                    _ => ("","","","")
                };
                var origenPendiente=ci?.FechaOrigen ?? item.FechaInicioReal ?? item.FechaInicioProgramada;
                var vigentePendiente=origenPendiente.HasValue && origenPendiente.Value>ahora.AddDays(-7);
                if(vigentePendiente && ci!=null && clave.Length>0)
                {
                    var pasoClave=clave switch {
                        "PREARRANQUE_DEVUELTO"=>"CHECKLIST_ARRANQUE",
                        "ARRANQUE_AUTORIZADO"=>"CONFIGURACION_CORRIDA",
                        "SERIE"=>"INICIO_SERIE",
                        _=>null
                    };
                    var url=area=="CALIDAD" ? $"/Calidad/Detalle/{ci.InspeccionID}#liberacion" :
                        centro+(pasoClave==null?"":"&accionClave="+pasoClave);
                    avisos.Add(new("NSQ_PEND_"+clave,ci.InspeccionID,"Calidad_Inspecciones",area,
                        $"{titulo} · {contexto}",detalle,url,item.ProgramaProduccionID));
                }

                // La agenda ya calcula prerrequisitos, prioridades y dependencias.
                // Excluir esperas sin acción y etapas de serie (sus horas se calculan abajo).
                var a=item.AccionActual;
                if(vigentePendiente && a!=null && a.EsEjecutable && a.Clave is not ("PRODUCCION" or "CAPTURAS")
                    && (a.FechaDisponibleDesde ?? item.FechaInicioProgramada ?? ahora)<=ahora.AddMinutes(30)
                    && (ci==null || clave.Length==0 || a.AreaResponsable!=area)
                    && !(a.AreaResponsable=="CALIDAD" && (ci==null || clave.Length>0)))
                {
                    var paso=item.Pasos.FirstOrDefault(p=>p.Clave==a.Clave);
                    // "Esperando" puede tener una ruta de consulta pero no ser ejecutable.
                    if(paso!=null && paso.Estado!=AgendaOperativaEstadoPaso.Esperando)
                    {
                        var url=a.AreaResponsable=="CALIDAD" && ci!=null
                            ? $"/Calidad/Detalle/{ci.InspeccionID}#cierre" : centro+"&accionClave="+Uri.EscapeDataString(a.Clave);
                        avisos.Add(new("NSQ_PEND_AG_"+a.Clave,item.ProgramaProduccionID,"Planeacion_ProgramaProduccion",
                            a.AreaResponsable,$"{a.Titulo} · {contexto}",
                            $"Actividad pendiente de {a.AreaResponsableTexto}. Parte: {item.ParteTexto}. Revisa el paso operativo.",url,item.ProgramaProduccionID));
                    }
                }
                // Un bloque vencido y habilitado por el mismo generador que usa
                // RegistrarHora. Respeta paros, relevos, medianoche y LH/RH.
                if(!item.EstaProduciendo || item.TieneParoAbierto ||
                   item.EstatusEjecucionID!=3 || item.EjecucionProduccionID is not int ejec ||
                   ci?.Estado!="MONITOREO_ACTIVO") continue;
                if(item.EsLhRh && item.ProduccionLhRh is {ParejaConsistente:true} par &&
                   par.ProgramaParejaID>0 && par.ProgramaParejaID<item.ProgramaProduccionID) continue;
                var filas=await ProduccionOperadorController.ObtenerFilasCapturaHoraAsync(ejec,item.ProgramaProduccionID,cn);
                var fila=filas.FirstOrDefault(f=>f.Disponible && f.Vencida && !f.Capturada);
                if(fila==null) continue;
                var inicio=fila.FechaProduccion.Date.Add(fila.HoraInicio);
                var fin=fila.FechaProduccion.Date.Add(fila.HoraFin);
                if(fin<=inicio) fin=fin.AddDays(1);
                if(fin<=ahora.AddDays(-7)) continue;
                var parejaTexto=item.EsLhRh && !string.IsNullOrWhiteSpace(item.ProduccionLhRh?.OFPareja)
                    ? $" / {item.ProduccionLhRh.OFPareja}" : "";
                avisos.Add(new($"NSQ_PEND_HORA_{inicio:yyyyMMddHHmm}_{fin:yyyyMMddHHmm}",ejec,"Produccion_Ejecucion","OPERADOR",
                    $"Captura horaria pendiente · {contexto}{parejaTexto}",
                    $"Registra el bloque {inicio:dd/MM HH:mm}–{fin:HH:mm} en el Kiosko del Operador.",
                    $"/ProduccionOperador/Captura/{ejec}",item.ProgramaProduccionID));
            }

            // Almacén -> Producción. Usar las entregas reales, no el POST de la
            // pantalla de almacén, ni confundir cantidad entregada con recibida.
            var recepciones=await cn.QueryAsync<Recepcion>(new CommandDefinition(@"
SELECT TRY_CONVERT(int,r.MovimientoAlmacenID) Origen,pp.ProgramaProduccionID Programa,
 UPPER(r.TipoOrigen) Tipo,COALESCE(NULLIF(s.NumeroOFRecibida,N''),s.FolioSolicitud) Orden,
 ISNULL(pp.MaquinaCodigo,N'') Maquina,MAX(ISNULL(r.CantidadEntregadaAlmacen,0)) Cantidad
FROM dbo.Produccion_RecepcionMateriales r
JOIN dbo.SolicitudesProduccion s ON s.SolicitudProduccionID=r.SolicitudProduccionID AND s.Activo=1 AND s.EstatusID<>99
CROSS APPLY(SELECT TOP(1) p.ProgramaProduccionID,p.MaquinaCodigo
 FROM dbo.Planeacion_ProgramaProduccion p
 WHERE p.SolicitudProduccionID=s.SolicitudProduccionID AND p.Activo=1 AND p.EstatusID IN(1,2,3,4)
 AND NOT EXISTS(SELECT 1 FROM dbo.Produccion_Ejecucion e WHERE e.ProgramaProduccionID=p.ProgramaProduccionID AND e.Activo=1 AND e.FechaFinReal IS NOT NULL)
 ORDER BY p.FechaInicioProgramada,p.ProgramaProduccionID) pp
WHERE r.Activo=1 AND r.EstadoRecepcion=N'PENDIENTE' AND r.TipoOrigen IN(N'MP',N'EMBALAJE')
 AND r.FechaEntregaAlmacen>DATEADD(DAY,-7,SYSDATETIME())
 AND TRY_CONVERT(int,r.MovimientoAlmacenID)>0
GROUP BY r.MovimientoAlmacenID,pp.ProgramaProduccionID,r.TipoOrigen,s.NumeroOFRecibida,s.FolioSolicitud,pp.MaquinaCodigo
UNION ALL
SELECT TRY_CONVERT(int,p.PurgaID),pp.ProgramaProduccionID,N'PURGA',
 COALESCE(NULLIF(s.NumeroOFRecibida,N''),s.FolioSolicitud),ISNULL(pp.MaquinaCodigo,N''),p.CantidadKg
FROM dbo.NSQ_AlmacenMP_Purgas p
JOIN dbo.AlmacenMP_Movimientos mm ON mm.MovimientoID=p.MovimientoID AND mm.Activo=1
JOIN dbo.SolicitudesProduccion s ON s.SolicitudProduccionID=p.SolicitudProduccionID AND s.Activo=1 AND s.EstatusID<>99
CROSS APPLY(SELECT TOP(1) p0.ProgramaProduccionID,p0.MaquinaCodigo
 FROM dbo.Planeacion_ProgramaProduccion p0 WHERE p0.SolicitudProduccionID=s.SolicitudProduccionID
 AND p0.Activo=1 AND p0.EstatusID IN(1,2,3,4)
 AND NOT EXISTS(SELECT 1 FROM dbo.Produccion_Ejecucion e WHERE e.ProgramaProduccionID=p0.ProgramaProduccionID AND e.Activo=1 AND e.FechaFinReal IS NOT NULL)
 ORDER BY p0.FechaInicioProgramada,p0.ProgramaProduccionID) pp
WHERE p.Activo=1 AND p.FechaRecepcionProduccion IS NULL AND TRY_CONVERT(int,p.PurgaID)>0
 AND p.FechaEntrega>DATEADD(DAY,-7,SYSDATETIME());",
                commandTimeout:15,cancellationToken:ct));
            foreach(var r in recepciones)
            {
                var tipo=r.Tipo=="MP"?"materia prima":r.Tipo=="PURGA"?"purga":"embalaje";
                var unidad=r.Tipo=="EMBALAJE"?"unidades":"kg";
                var destino=r.Tipo=="EMBALAJE"?"EMBALAJE":"MATERIAL";
                avisos.Add(new("NSQ_PEND_RECEPCION_"+r.Tipo,r.Origen,
                    r.Tipo=="PURGA"?"NSQ_AlmacenMP_Purgas":"Produccion_RecepcionMateriales","PRODUCCION",
                    $"Recepción de {tipo} pendiente · {r.Orden} · Máquina {r.Maquina}",
                    $"Almacén registró una entrega de {r.Cantidad:0.###} {unidad}. Confirma físicamente la recepción.",
                    $"/Produccion/CalendarioOperativo?programaProduccionId={r.Programa}&accionClave={destino}",r.Programa));
            }

            // Cajas reales: Calidad recibe solo las que requieren su decisión.
            // Después de liberar o devolver, Producción recibe la siguiente tarea.
            var cajas=await cn.QueryAsync<CajaPendiente>(new CommandDefinition(@"
SELECT TRY_CONVERT(int,pc.CajaProduccionID) CajaID,ci.InspeccionID,
 ISNULL(pc.ProgramaProduccionID,ISNULL(ci.ProgramaProduccionID,0)) Programa,
 pc.EjecucionProduccionID Ejecucion,ISNULL(pc.EstadoCajaID,1) EstadoCajaID,
 UPPER(ISNULL(pc.EstatusCalidad,N'')) EstatusCalidad,
 COALESCE(NULLIF(ci.OrdenTrabajo,N''),CONCAT(N'Programa ',ci.ProgramaProduccionID)) Orden,
 ISNULL(ci.Maquina,N'') Maquina,
 COALESCE(NULLIF(pc.FolioCaja,N''),CONVERT(nvarchar(100),pc.CajaProduccionID)) Folio
FROM dbo.Produccion_Cajas pc
CROSS APPLY(SELECT TOP(1) i.InspeccionID,i.ProgramaProduccionID,i.OrdenTrabajo,i.Maquina,i.Estado
 FROM dbo.Calidad_Inspecciones i WHERE i.EjecucionProduccionID=pc.EjecucionProduccionID
 AND ISNULL(i.ConfiguracionInvalidada,0)=0 ORDER BY i.InspeccionID DESC) ci
WHERE pc.Activo=1 AND TRY_CONVERT(int,pc.CajaProduccionID)>0
 AND COALESCE(pc.FechaSolicitudCalidad,pc.FechaFormacion,pc.FechaCreacion)>DATEADD(DAY,-7,SYSDATETIME())
 AND ((pc.EstadoCajaID=2 AND ci.Estado<>N'CERRADA')
 OR pc.EstadoCajaID=3 OR (pc.EstadoCajaID=1 AND UPPER(ISNULL(pc.EstatusCalidad,N''))=N'DEVUELTA'));",
                commandTimeout:15,cancellationToken:ct));
            foreach(var c in cajas)
            {
                var contexto=$"{c.Orden} · Máquina {c.Maquina}";
                if(c.EstadoCajaID==2)
                    avisos.Add(new("NSQ_PEND_CAJA_CALIDAD",c.CajaID,"Produccion_Cajas","CALIDAD",
                        $"Caja pendiente de Calidad · {contexto}",$"Valida la caja {c.Folio}: liberar, devolver o enviar a GP12 según corresponda.",
                        $"/Calidad/Detalle/{c.InspeccionID}?cajaId={c.CajaID}#cajas",c.Programa));
                else
                    avisos.Add(new(c.EstadoCajaID==3?"NSQ_PEND_CAJA_LIBERADA":"NSQ_PEND_CAJA_DEVUELTA",c.CajaID,"Produccion_Cajas","OPERADOR",
                        $"{(c.EstadoCajaID==3?"Caja liberada por Calidad":"Caja devuelta por Calidad")} · {contexto}",
                        $"Caja {c.Folio}. {(c.EstadoCajaID==3?"Continúa el movimiento autorizado de la caja.":"Consulta el motivo y registra la corrección correspondiente.")}",
                        $"/ProduccionOperador/Captura/{c.Ejecucion}",c.Programa));
            }

            // La captura ya tiene un RegistroHoraID y vínculo real con Calidad,
            // incluso en cortes de tiempo extra. No avisar por formularios fallidos.
            var capturas=await cn.QueryAsync<Captura>(new CommandDefinition(@"
SELECT r.RegistroHoraID,r.ProgramaProduccionID,ci.InspeccionID,m.MonitoreoID,
 COALESCE(NULLIF(ci.OrdenTrabajo,N''),CONCAT(N'Programa ',r.ProgramaProduccionID)) Orden,
 COALESCE(NULLIF(ci.Maquina,N''),pp.MaquinaCodigo,N'') Maquina,
 r.FechaProduccion,r.HoraInicio,r.HoraFin
FROM dbo.Produccion_RegistroHora r
JOIN dbo.Planeacion_ProgramaProduccion pp ON pp.ProgramaProduccionID=r.ProgramaProduccionID
CROSS APPLY(SELECT TOP(1) mo.InspeccionID,mo.MonitoreoID FROM dbo.Calidad_MonitoreosProceso mo
 WHERE mo.RegistroHoraID=r.RegistroHoraID AND mo.EjecucionProduccionID=r.EjecucionProduccionID
 AND mo.Activo=1 ORDER BY mo.MonitoreoID DESC) m
JOIN dbo.Calidad_Inspecciones ci ON ci.InspeccionID=m.InspeccionID
WHERE r.Activo=1 AND ISNULL(ci.ConfiguracionInvalidada,0)=0
 AND r.FechaCreacion>=DATEADD(hour,-2,SYSDATETIME());",
                commandTimeout:15,cancellationToken:ct));
            foreach(var c in capturas)
            {
                var inicio=c.FechaProduccion.Date.Add(c.HoraInicio);
                var fin=c.FechaProduccion.Date.Add(c.HoraFin);
                if(fin<=inicio) fin=fin.AddDays(1);
                avisos.Add(new("NSQ_EVT_HORA_REGISTRADA",c.RegistroHoraID,"Produccion_RegistroHora","CALIDAD",
                    $"Hora registrada · {c.Orden} · Máquina {c.Maquina}",
                    $"Producción capturó {inicio:dd/MM HH:mm}–{fin:HH:mm}. Consulta y atiende el monitoreo de este bloque.",
                    $"/Calidad/Detalle/{c.InspeccionID}?monitoreoId={c.MonitoreoID}#monitoreo",c.ProgramaProduccionID,true));
            }

            // Notificaciones existentes constituyen el registro durable. La
            // generación se serializa por instancia; cada captura tiene su propio ID.
            var vigentes=(await cn.QueryAsync<Pendiente>(new CommandDefinition(@"
SELECT Id,IdOrigen,UsuarioId,CodigoEvento FROM dbo.Notificaciones
WHERE Tipo=N'NSQ_OPERATIVO' AND CodigoEvento LIKE N'NSQ[_]PEND[_]%'
 AND UsuarioId IS NOT NULL AND EsArchivada=0 AND FechaEliminacion IS NULL;",
                commandTimeout:15,cancellationToken:ct))).ToList();
            var existentes=vigentes.Select(n=>(Clave:n.CodigoEvento.Split('|')[0],n.IdOrigen,n.UsuarioId)).ToHashSet();
            var actuales=new HashSet<(string Clave,int IdOrigen,int UsuarioId)>();
            var generacion=DateTime.UtcNow.Ticks;
            await using var tx=(SqlTransaction)await cn.BeginTransactionAsync(ct);
            try
            {
                foreach(var aviso in avisos)
                {
                    foreach(var u in usuarios.Where(u=>ambiente=="TEST" || Destino(u,aviso,personas)))
                    {
                        ct.ThrowIfCancellationRequested();
                        var llave=(aviso.Clave,aviso.Origen,u.UsuarioID);
                        if(!aviso.EsEvento)
                        {
                            if(!actuales.Add(llave) || existentes.Contains(llave)) continue;
                        }
                        var codigo=aviso.EsEvento ? aviso.Clave : $"{aviso.Clave}|{generacion}";
                        // Sin SMTP adicional; la bandeja y el push comparten este registro.
                        await cn.ExecuteAsync(new CommandDefinition(@"
IF NOT EXISTS(SELECT 1 FROM dbo.Notificaciones WITH(UPDLOCK,HOLDLOCK)
 WHERE CodigoEvento=@Codigo AND IdOrigen=@Origen AND UsuarioId=@Usuario AND FechaEliminacion IS NULL)
INSERT dbo.Notificaciones(Tipo,Titulo,Mensaje,IdOrigen,TablaOrigen,UsuarioId,EmpresaId,
 FechaCreacion,FechaExpiracion,EsLeida,FechaEliminacion,EsArchivada,CodigoEvento,UrlDestino)
VALUES(N'NSQ_OPERATIVO',@Titulo,@Mensaje,@Origen,@Tabla,@Usuario,NULL,
 SYSUTCDATETIME(),DATEADD(day,7,SYSUTCDATETIME()),0,NULL,0,@Codigo,@Url);",
                            new {Codigo=codigo,aviso.Origen,Usuario=u.UsuarioID,Titulo=Limitar(aviso.Titulo,200),
                                Mensaje=Limitar(aviso.Mensaje,500),aviso.Tabla,aviso.Url},tx,commandTimeout:10,cancellationToken:ct));
                    }
                }
                // Conservar historial en SQL; retirar de la campana las tareas ya
                // atendidas o que dejaron de corresponder al usuario asignado.
                var retirar=vigentes.Where(n=>!actuales.Contains((n.CodigoEvento.Split('|')[0],n.IdOrigen,n.UsuarioId))).Select(n=>n.Id).ToArray();
                foreach(var ids in retirar.Chunk(250))
                    await cn.ExecuteAsync(new CommandDefinition("UPDATE dbo.Notificaciones SET EsArchivada=1 WHERE Id IN @Ids AND Tipo=N'NSQ_OPERATIVO';",new {Ids=ids},tx,commandTimeout:10,cancellationToken:ct));
                await tx.CommitAsync(ct);
            }
            catch { try { await tx.RollbackAsync(); } catch {} throw; }
        }
        finally
        {
            try { await cn.ExecuteAsync("EXEC sys.sp_releaseapplock @Resource=N'NSQ_NOTIFICACIONES_OPERATIVAS_V1',@LockOwner=N'Session';",commandTimeout:5); } catch {}
        }
    }

    private static string Limitar(string s,int max)=>s.Length<=max?s:s[..max];
    private static string Normalizar(string s)=>new string(s.Normalize(System.Text.NormalizationForm.FormD)
        .Where(c=>System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c)!=System.Globalization.UnicodeCategory.NonSpacingMark)
        .ToArray()).ToUpperInvariant().Trim();

    private static bool Destino(Destinatario u,Aviso a,ILookup<int,int> personas)
    {
        if(u.RolID==1) return true;
        var puesto=Normalizar(u.Puesto);
        var dept=Normalizar(u.Departamento);
        var prod=dept=="PRODUCCION";
        var supervisor=puesto.Contains("PRODUC") && (puesto.Contains("AUXILIAR") || puesto.Contains("ENCARGAD"));
        var operador=puesto.Contains("OPERADOR");
        if(a.Area=="OPERADOR") return supervisor ||
            (operador && a.Programa is int p && personas[p].Contains(u.PersonaID));
        if(operador && !supervisor) return false; // no sacar al operador de su kiosko
        return a.Area switch
        {
            "CALIDAD"=>dept=="CALIDAD" || dept.StartsWith("CALIDAD ",StringComparison.Ordinal),
            "PRODUCCION"=>prod,
            "TECNICO_PRODUCCION"=>dept=="TECNICO DE PRODUCCION" || (prod && (supervisor || puesto.Contains("TECNIC"))),
            "SMED"=>dept=="SMED" || (prod && (supervisor || puesto.Contains("SMED"))),
            "SECADO"=>dept=="SECADO" || (prod && (supervisor || puesto.Contains("SECADO"))),
            "ALMACEN" or "MATERIALES" or "EMBALAJE"=>dept=="ALMACEN" || dept=="ALMACEN MP" || dept=="EMBALAJE" || (prod && supervisor),
            "PLANEACION"=>dept=="PLANEACION",
            "MANTENIMIENTO"=>dept=="MANTENIMIENTO",
            _=>false
        };
    }
}
