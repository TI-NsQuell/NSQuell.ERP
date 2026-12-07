/* NSQ: Web Push para los dos dominios HTTPS autorizados; fallback local en otros orígenes.
   Sin información de clientes, partes, OF ni mensajes en localStorage/toasts. */
(function () {
    'use strict';
    const panel = document.getElementById('nsqDesktopNotifications');
    if (!panel || panel.dataset.initialized === '1') return;
    panel.dataset.initialized = '1';
    const status = document.getElementById('nsqDesktopStatus');
    const enable = document.getElementById('nsqDesktopEnable');
    const onboarding = document.getElementById('nsqNotifOnboarding');
    const onboardingMessage = document.getElementById('nsqNotifOnboardingMessage');
    const onboardingEnable = document.getElementById('nsqNotifOnboardingEnable');
    const onboardingLater = document.getElementById('nsqNotifOnboardingLater');
    if (!status || !enable || !onboarding || !onboardingMessage ||
        !onboardingEnable || !onboardingLater) return;

    const uid = Number(panel.dataset.usuario);
    const empresa = Number(panel.dataset.empresa);
    const key = 'nsq.desktop.v1.' + uid + '.' + empresa;
    const lockName = 'nsq-desktop-notificaciones-' + uid + '-' + empresa;
    const promptKey = key + '.solicitudIngreso';
    const ingreso = panel.dataset.ingreso || 'sesion-actual';
    const recovery = 'Abre los permisos del sitio desde el icono situado a la izquierda de la dirección del navegador, permite Notificaciones y vuelve al ERP. En el celular, revisa también los permisos de la aplicación o del navegador en Ajustes.';
    let lastMessage = '';
    const hostTest = location.protocol === 'https:' && location.hostname === 'erpnsqt.nsgroup.com.mx';
    const hostProd = location.protocol === 'https:' && location.hostname === 'erp.quell.nsgroup.com.mx';
    const hostErp = hostTest || hostProd;
    const ios = /iPad|iPhone|iPod/.test(navigator.userAgent) ||
        (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
    const instalado = window.matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;
    const pushNamespace = hostProd ? 'nsq.push.prod' : 'nsq.push.test';
    const deviceKey = pushNamespace + '.device.v1';
    const ownerKey = pushNamespace + '.owner.v1';
    let pushMode = false, pushReady = false, config = null;
    let pushReg = null, pushSub = null, renovar = false;
    let permisoAnterior = null;
    let loading = hostErp;
    let lastSync = 0;
    const supportsPush = window.isSecureContext && 'Notification' in window &&
        'serviceWorker' in navigator && 'PushManager' in window;
    let busy = false;
    let sessionValid = true;
    let workerPromise;
    let storageOk = false;
    try {
        const probe = key + '.probe';
        localStorage.setItem(probe, '1');
        localStorage.removeItem(probe);
        storageOk = true;
    } catch { }

    const supported = window.isSecureContext &&
        'Notification' in window &&
        'serviceWorker' in navigator &&
        !!navigator.locks &&
        storageOk &&
        Number.isSafeInteger(uid) && uid > 0 &&
        Number.isSafeInteger(empresa) && empresa >= 0;

    function read() {
        try {
            const state = JSON.parse(localStorage.getItem(key) || 'null');
            if (state && typeof state.enabled === 'boolean' &&
                Number.isSafeInteger(state.cursor) && state.cursor >= 0)
                return state;
        } catch { }
        return { enabled: false, cursor: 0, lastCheck: 0 };
    }

    function write(state) {
        localStorage.setItem(key, JSON.stringify(state));
    }

    function isActive() {
        if (pushMode) return supportsPush && sessionValid && Notification.permission === 'granted' && pushReady;
        return supported && sessionValid && Notification.permission === 'granted' && read().enabled;
    }

    function deviceToken(create) {
        let token = localStorage.getItem(deviceKey);
        if (!token && create) {
            token = Array.from(crypto.getRandomValues(new Uint8Array(32)), b => b.toString(16).padStart(2,'0')).join('');
            localStorage.setItem(deviceKey, token);
        }
        return token;
    }

    async function pushRequest(url, body) {
        const path = new URL(url, location.href);
        if (path.origin !== location.origin) throw new Error('Origen inválido');
        const opts = { credentials:'same-origin', cache:'no-store', headers:{'Accept':'application/json'} };
        if (body !== undefined) {
            const csrf = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
            if (!csrf) throw new Error('Falta token de seguridad');
            opts.method='POST';
            opts.headers['Content-Type']='application/json';
            opts.headers['RequestVerificationToken']=csrf;
            opts.body=JSON.stringify(body);
        }
        const abort=new AbortController();
        const plazo=setTimeout(()=>abort.abort(),15000);
        try {
            const response=await fetch(path,{...opts,signal:abort.signal});
            if (response.redirected || response.status === 401) {
                sessionValid=false;
                throw new Error('La sesión terminó');
            }
            if(!response.ok)throw new Error('Web Push no disponible ('+response.status+')');
            return await response.json();
        } finally {clearTimeout(plazo);}
    }

    function keyBytes(value) {
        const padded=value.replace(/-/g,'+').replace(/_/g,'/')+'='.repeat((4-value.length%4)%4);
        return Uint8Array.from(atob(padded),c=>c.charCodeAt(0));
    }

    async function registerPush(sub) {
        const data=sub.toJSON();
        if(!data.endpoint||!data.keys?.p256dh||!data.keys?.auth)throw new Error('Suscripción incompleta');
        const result=await pushRequest(panel.dataset.pushRegistro,{token:deviceToken(true),
            usuarioEsperado:uid,endpoint:data.endpoint,p256dh:data.keys.p256dh,auth:data.keys.auth});
        if(!result.activo)throw new Error('Registro no confirmado');
        localStorage.setItem(ownerKey,String(uid));
        pushReady=true;
        lastSync=Date.now();
    }

    async function syncPush(force) {
        if(!hostErp||!config?.disponible||!storageOk||!sessionValid)return;
        if(!force && Date.now()-lastSync<300000)return;
        const token=deviceToken(false);
        if(!token)return;
        const permitido=supportsPush&&Notification.permission==='granted';
        permisoAnterior=permitido;
        const result=await pushRequest(panel.dataset.pushEstado,{token,usuarioEsperado:uid,permiso:permitido});
        pushReady=!!result.activo;
        renovar=!!result.renovar;
        lastSync=Date.now();
        if(!config.habilitado||!permitido){pushReady=false;return;}
        // Renovar el vínculo de la MISMA cuenta ya autorizada. Una nueva
        // cuenta requiere consentimiento desde la interfaz.
        if(localStorage.getItem(ownerKey)===String(uid)) {
            pushReg=await worker();
            pushSub=await pushReg.pushManager.getSubscription();
            if(pushSub && !renovar) await registerPush(pushSub);
            else pushReady=false;
        }
    }

    async function initPush() {
        if(!hostErp){loading=false;return;}
        try {
            config=await pushRequest(panel.dataset.pushConfig);
            pushMode=!!config.habilitado;
            if(config.disponible&&config.usuarioId!==uid)throw new Error('Identidad no válida');
            if(config.disponible&&storageOk) await syncPush(true);
            if(pushMode&&supportsPush&&storageOk) {
                pushReg=await worker();
                pushSub=await pushReg.pushManager.getSubscription();
            }
        } catch {
            // No crear un aviso duplicado local cuando el estado del piloto
            // remoto no se pudo determinar.
            pushMode=true;
            lastMessage='No se pudo comprobar Web Push. Revisa la sesión y vuelve a entrar.';
        } finally { loading=false; }
    }

    function render(message) {
        if (message !== undefined) lastMessage = message;
        if (loading) {
            status.textContent='Comprobando disponibilidad de notificaciones…';
            enable.disabled=true;
            return;
        }
        if (pushMode && ios && !instalado) {
            status.textContent='En iPhone: abre Compartir, selecciona Añadir a pantalla de inicio y vuelve a entrar desde el icono de NS Quell.';
            enable.hidden=true;
            onboarding.hidden=true;
            return;
        }
        if (pushMode ? (!supportsPush || !storageOk) : !supported) {
            status.textContent = 'Avisos del sistema no disponibles en este navegador o contexto. La campana sigue funcionando.';
            enable.hidden = true;
            onboarding.hidden = true;
            return;
        }
        const active = isActive();
        const blocked = Notification.permission === 'denied';
        // Una vez activo no hay botones de prueba ni de desactivación.
        enable.hidden = active || !sessionValid;
        enable.disabled = busy || !sessionValid;
        enable.textContent = blocked ? 'Recuperar permiso' : pushMode && renovar && pushSub ? 'Renovar notificaciones' : 'Activar notificaciones';
        onboardingEnable.textContent = enable.textContent;
        onboardingEnable.disabled = busy || !sessionValid;
        onboardingLater.disabled = busy;
        if (active || !sessionValid) onboarding.hidden = true;

        const texto = !sessionValid
            ? 'La sesión terminó. Vuelve a iniciar sesión.'
            : blocked
                ? 'Permiso bloqueado por el navegador. ' + recovery
                : active
                    ? (pushMode
                        ? 'Notificaciones en segundo plano activas. Puedes cerrar el ERP o bloquear la pantalla; conserva el permiso del dispositivo.'
                        : 'Notificaciones activas en este dispositivo mientras el ERP esté abierto.')
                    : 'Activa las notificaciones para recibir tus nuevos avisos y pendientes.';
        status.textContent = lastMessage || texto;
        onboardingMessage.textContent = lastMessage || texto;
    }

    function recordarSolicitud() {
        try { localStorage.setItem(promptKey, ingreso); } catch { }
    }

    function solicitarAlIngreso() {
        if (loading || (pushMode ? (!supportsPush || !storageOk || !config?.habilitado || (ios && !instalado)) : !supported) || !sessionValid || isActive()) return;
        try {
            if (localStorage.getItem(promptKey) === ingreso) return;
            recordarSolicitud();
        } catch { }
        onboarding.hidden = false;
        render('');
    }

    async function feed(cursor) {
        const url = new URL(panel.dataset.api, location.href);
        if (url.origin !== location.origin) throw new Error('Origen inválido');
        url.searchParams.set('usuarioEsperado', String(uid));
        url.searchParams.set('empresaEsperada', String(empresa));
        if (cursor !== null) url.searchParams.set('despuesDe', String(cursor));
        const abort = new AbortController();
        const timeout = setTimeout(() => abort.abort(), 12000);
        try {
            const response = await fetch(url, {
                credentials: 'same-origin', cache: 'no-store',
                headers: { 'Accept': 'application/json' }, signal: abort.signal
            });
            if (response.redirected || response.status === 401 || response.status === 403) {
                sessionValid = false;
                throw new Error('Sesión no válida');
            }
            if (!response.ok) throw new Error('No se pudo comprobar el ERP');
            const data = await response.json();
            if (data.usuarioId !== uid || data.empresaId !== empresa) {
                sessionValid = false;
                throw new Error('La identidad cambió');
            }
            if (!Number.isSafeInteger(data.cursor) || data.cursor < 0 ||
                !Number.isSafeInteger(data.nuevas) || data.nuevas < 0)
                throw new Error('Respuesta inválida');
            return data;
        } finally {
            clearTimeout(timeout);
        }
    }

    async function worker() {
        if (!workerPromise) {
            workerPromise = (async function () {
                const reg = await navigator.serviceWorker.register(panel.dataset.worker, {
                    scope: panel.dataset.scope,
                    updateViaCache: 'none'
                });
                // La página está fuera del scope dedicado; serviceWorker.ready
                // no es una forma válida de esperar a este registro.
                for (let i = 0; i < 50; i++) {
                    if (reg.active && reg.active.state === 'activated') return reg;
                    await new Promise(resolve => setTimeout(resolve, 160));
                }
                throw new Error('Service worker no activo');
            })().catch(error => { workerPromise = null; throw error; });
        }
        return workerPromise;
    }

    async function show(data) {
        if (!sessionValid || Notification.permission !== 'granted')
            throw new Error('Avisos no autorizados');
        const reg = await worker();
        const avisos = Array.isArray(data.avisos) ? data.avisos : [];
        for (const aviso of avisos) {
            if (!Number.isSafeInteger(aviso.id) || aviso.id <= 0) continue;
            await reg.showNotification(String(aviso.titulo || 'NS Quell ERP').slice(0,160), {
                body: String(aviso.mensaje || 'Tienes una notificación pendiente.').slice(0,240),
                icon: new URL(panel.dataset.icon, location.href).href,
                tag: 'nsq-erp-' + aviso.id, renotify: false, lang: 'es-MX',
                data: { type: 'nsq-erp', id: aviso.id }
            });
        }
    }

    async function poll() {
        if (loading || pushMode || !supported || busy || !sessionValid ||
            Notification.permission !== 'granted' || !read().enabled) return;
        busy = true;
        try {
            // Un único sondeo por cuenta/origen aunque haya varias pestañas.
            await navigator.locks.request(lockName, { ifAvailable: true }, async lock => {
                if (!lock || !sessionValid || Notification.permission !== 'granted') return;
                const state = read();
                if (!state.enabled || (Date.now() - (state.lastCheck || 0)) < 25000) return;
                state.lastCheck = Date.now();
                write(state);
                const data = await feed(state.cursor);
                // Releer la preferencia antes de mostrar el aviso.
                if (!sessionValid || !read().enabled || Notification.permission !== 'granted') return;
                if (data.nuevas > 0) await show(data);
                // No retroceder por caducidad de registros. Una restauración de
                // TEST con IDs inferiores requiere restablecer el cursor local por TI.
                state.cursor = Math.max(state.cursor, data.cursor);
                write(state);
            });
            lastMessage = '';
        } catch {
            lastMessage = sessionValid ? 'No se pudo comprobar o mostrar el aviso. Se reintentará con la siguiente consulta de la campana.' : '';
        } finally {
            busy = false;
            render();
        }
    }

    async function activar() {
        if (loading || (pushMode ? (!supportsPush || !storageOk || !config?.habilitado) : !supported) || busy || !sessionValid || isActive()) return;
        recordarSolicitud();
        if (Notification.permission === 'denied') {
            // La API no permite volver a solicitar un permiso bloqueado.
            // No intentar evadirlo: mostrar las instrucciones de recuperación.
            onboarding.hidden = false;
            render(recovery);
            return;
        }

        busy = true;
        render('Solicitando permiso…');
        let message = '';
        try {
            if(pushMode) {
                if(!pushReg) {
                    pushReg=await worker();
                    pushSub=await pushReg.pushManager.getSubscription();
                    message='Servicio preparado. Pulsa Activar notificaciones nuevamente.';
                    return;
                }
                const esperado=keyBytes(config.publicKey);
                const actual=pushSub?.options.applicationServerKey;
                if(pushSub && (renovar || (actual &&
                    (new Uint8Array(actual).length!==esperado.length ||
                     new Uint8Array(actual).some((b,i)=>b!==esperado[i]))))) {
                    // Descartar una suscripción caducada o de claves antiguas
                    // solo tras el gesto explícito. La siguiente pulsación
                    // llama subscribe directamente y conserva el permiso.
                    if(!await pushSub.unsubscribe())throw new Error('No se pudo renovar la suscripción');
                    pushSub=null;
                    renovar=false;
                    pushReady=false;
                    message='Suscripción anterior retirada. Pulsa Activar notificaciones nuevamente.';
                    return;
                }
                // En Safari iOS el gesto debe llegar directamente a subscribe.
                // La preparación del registro ocurre antes, al cargar el ERP.
                if(!pushSub) pushSub=await pushReg.pushManager.subscribe({
                    userVisibleOnly:true,applicationServerKey:esperado});
                await registerPush(pushSub);
                renovar=false;
            } else {
                const permission = Notification.permission === 'granted'
                    ? 'granted' : await Notification.requestPermission();
                if (permission !== 'granted') {
                    onboarding.hidden = true;
                    return;
                }
                await navigator.locks.request(lockName, async () => {
                if (!sessionValid || Notification.permission !== 'granted') return;
                if (!read().enabled) {
                    const data = await feed(null);
                    await worker();
                    // Mantener el cursor si otra pestaña ya completó el alta.
                    if (!read().enabled)
                        write({ enabled: true, cursor: data.cursor, lastCheck: Date.now() });
                } else {
                    await worker();
                }
                });
            }
            if (isActive()) onboarding.hidden = true;
        } catch {
            message = sessionValid ? 'No se pudo activar. Comprueba el permiso y la conexión al ERP; puedes intentarlo otra vez desde la campana.' : '';
        } finally {
            busy = false;
            render(message);
        }
    }

    enable.addEventListener('click', activar);
    onboardingEnable.addEventListener('click', activar);
    onboardingLater.addEventListener('click', () => {
        recordarSolicitud();
        onboarding.hidden = true;
    });

    window.addEventListener('storage', event => {
        if (event.key === key) render('');
        if (event.key === promptKey && event.newValue === ingreso)
            onboarding.hidden = true;
    });
    document.addEventListener('nsq:notificaciones:poll', () => {
        if (!busy) render('');
        if(config?.disponible) comprobarPermiso();
        if(!pushMode) poll();
    });
    async function comprobarPermiso() {
        if (busy || loading) return;
        if(config?.disponible && storageOk) {
            busy=true;
            const permisoActual=supportsPush && Notification.permission==='granted';
            try { await syncPush(permisoActual!==permisoAnterior); lastMessage=''; }
            catch { pushReady=false; lastMessage='No se pudo comprobar el vínculo Web Push.'; }
            finally {busy=false;}
        }
        render();
        poll();
    }
    window.addEventListener('focus', comprobarPermiso);
    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible') comprobarPermiso();
    });
    // Al regresar de Ajustes, reflejar tanto una concesión como una revocación.
    // No generar prompts nativos ni activar una cuenta nueva sin su gesto.
    if ((supported || supportsPush) && navigator.permissions?.query) {
        navigator.permissions.query({ name: 'notifications' })
            .then(permission => permission.addEventListener('change', comprobarPermiso))
            .catch(() => {});
    }
    // Un clic en el aviso abre la campana sin marcar masivamente como leído.
    const current = new URL(location.href);
    if (current.searchParams.get('notificaciones') === '1') {
        current.searchParams.delete('notificaciones');
        history.replaceState(history.state, '', current.pathname + current.search + current.hash);
        if (window.Notificaciones && typeof window.Notificaciones.abrir === 'function')
            window.Notificaciones.abrir(false);
    }
    render();
    initPush().then(() => {
        render();
        solicitarAlIngreso();
        poll();
    });
})();
