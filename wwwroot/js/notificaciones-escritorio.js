/* NSQ: avisos del sistema operativo a partir de la campana ERP.
   No es todavía Web Push remoto: requiere una página autenticada abierta.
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
        return supported && sessionValid && Notification.permission === 'granted' && read().enabled;
    }

    function render(message) {
        if (message !== undefined) lastMessage = message;
        if (!supported) {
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
        enable.textContent = blocked ? 'Recuperar permiso' : 'Activar notificaciones';
        onboardingEnable.textContent = enable.textContent;
        onboardingEnable.disabled = busy || !sessionValid;
        onboardingLater.disabled = busy;
        if (active || !sessionValid) onboarding.hidden = true;

        const texto = !sessionValid
            ? 'La sesión terminó. Vuelve a iniciar sesión.'
            : blocked
                ? 'Permiso bloqueado por el navegador. ' + recovery
                : active
                    ? 'Notificaciones activas en este dispositivo mientras el ERP esté abierto.'
                    : 'Activa las notificaciones para recibir tus nuevos avisos y pendientes.';
        status.textContent = lastMessage || texto;
        onboardingMessage.textContent = lastMessage || texto;
    }

    function recordarSolicitud() {
        try { localStorage.setItem(promptKey, ingreso); } catch { }
    }

    function solicitarAlIngreso() {
        if (!supported || !sessionValid || isActive()) return;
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

    async function show(count) {
        if (!sessionValid || Notification.permission !== 'granted')
            throw new Error('Avisos no autorizados');
        const reg = await worker();
        const body = count === 1
            ? 'Tienes una nueva notificación en el ERP.'
            : 'Tienes ' + count + ' nuevas notificaciones en el ERP.';
        await reg.showNotification('NS Quell ERP', {
            body: body,
            icon: new URL(panel.dataset.icon, location.href).href,
            tag: 'nsq-erp-nuevas',
            renotify: true,
            lang: 'es-MX',
            data: { type: 'nsq-erp' }
        });
    }

    async function poll() {
        if (!supported || busy || !sessionValid ||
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
                if (data.nuevas > 0) await show(data.nuevas);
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
        if (!supported || busy || !sessionValid || isActive()) return;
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
            // El diálogo nativo solo se solicita tras un gesto explícito.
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
        poll();
    });
    function comprobarPermiso() {
        if (busy) return;
        render('');
        poll();
    }
    window.addEventListener('focus', comprobarPermiso);
    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible') comprobarPermiso();
    });
    // Al regresar de Ajustes, reflejar tanto una concesión como una revocación.
    // No generar prompts nativos ni activar una cuenta nueva sin su gesto.
    if (supported && navigator.permissions?.query) {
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
    solicitarAlIngreso();
    poll();
})();
