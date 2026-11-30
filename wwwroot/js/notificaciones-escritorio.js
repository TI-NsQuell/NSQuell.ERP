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
    const test = document.getElementById('nsqDesktopTest');
    if (!status || !enable || !test) return;

    const uid = Number(panel.dataset.usuario);
    const empresa = Number(panel.dataset.empresa);
    const key = 'nsq.desktop.v1.' + uid + '.' + empresa;
    const lockName = 'nsq-desktop-notificaciones-' + uid + '-' + empresa;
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

    function render(message) {
        if (!supported) {
            status.textContent = 'No disponible en este contexto. Usa Edge o Chrome, HTTPS o localhost y permite el almacenamiento del sitio.';
            enable.disabled = true;
            test.hidden = true;
            return;
        }
        const active = sessionValid && Notification.permission === 'granted' && read().enabled;
        enable.disabled = busy || !sessionValid || Notification.permission === 'denied';
        enable.textContent = active ? 'Desactivar avisos' : 'Activar avisos';
        enable.setAttribute('aria-pressed', String(active));
        test.hidden = !active;
        test.disabled = busy || !sessionValid;
        status.textContent = message || (!sessionValid
            ? 'La sesión cambió o terminó. Vuelve a entrar al ERP.'
            : Notification.permission === 'denied'
                ? 'Permiso bloqueado. Permite las notificaciones desde la configuración del sitio en el navegador.'
                : active
                    ? 'Activos mientras tengas una sesión ERP abierta. Los avisos nuevos aparecen en el centro de notificaciones.'
                    : 'Activa los avisos para recibir notificaciones del ERP fuera de la pestaña.');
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

    async function show(count, isTest) {
        if (!sessionValid || Notification.permission !== 'granted')
            throw new Error('Avisos no autorizados');
        const reg = await worker();
        const body = isTest
            ? 'Notificaciones de NS Quell ERP activas en este dispositivo.'
            : count === 1
                ? 'Tienes una nueva notificación en el ERP.'
                : 'Tienes ' + count + ' nuevas notificaciones en el ERP.';
        await reg.showNotification('NS Quell ERP', {
            body: body,
            icon: new URL(panel.dataset.icon, location.href).href,
            tag: isTest ? 'nsq-erp-prueba' : 'nsq-erp-nuevas',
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
                if (data.nuevas > 0) await show(data.nuevas, false);
                // No retroceder por caducidad de registros. En TEST una restauración
                // requiere desactivar y activar para establecer un cursor nuevo.
                state.cursor = Math.max(state.cursor, data.cursor);
                write(state);
            });
            render();
        } catch {
            render(sessionValid ? 'No se pudo comprobar o mostrar el aviso. Se reintentará con la siguiente consulta de la campana.' : undefined);
        } finally {
            busy = false;
            enable.disabled = !supported || !sessionValid || Notification.permission === 'denied';
            test.disabled = !sessionValid;
        }
    }

    enable.addEventListener('click', async function () {
        if (!supported || busy || !sessionValid) return;
        if (read().enabled && Notification.permission === 'granted') {
            busy = true;
            try {
                await navigator.locks.request(lockName, async () => {
                    write({ enabled: false, cursor: 0, lastCheck: 0 });
                    try {
                        const reg = await navigator.serviceWorker.getRegistration(panel.dataset.scope);
                        if (reg) for (const item of await reg.getNotifications()) item.close();
                    } catch { }
                });
                render('Avisos desactivados en este navegador para tu cuenta.');
            } catch { render('No se pudo guardar el cambio.'); }
            finally { busy = false; enable.disabled = false; }
            return;
        }
        busy = true;
        render('Solicitando permiso…');
        try {
            // Debe ejecutarse en el gesto del usuario, no desde un sondeo.
            const permission = Notification.permission === 'granted'
                ? 'granted' : await Notification.requestPermission();
            if (permission !== 'granted') return;
            await navigator.locks.request(lockName, async () => {
                const data = await feed(null);
                await worker();
                write({ enabled: true, cursor: data.cursor, lastCheck: Date.now() });
            });
        } catch {
            busy = false;
            render('No se pudo activar. Comprueba el permiso, la sesión y la configuración del navegador.');
            return;
        } finally {
            busy = false;
            render();
        }
    });

    test.addEventListener('click', async function () {
        if (!supported || busy || !read().enabled ||
            !sessionValid || Notification.permission !== 'granted') return;
        busy = true;
        let message = '';
        try {
            await navigator.locks.request(lockName, async () => {
                await feed(null);
                if (read().enabled) await show(0, true);
            });
            message = 'Aviso de prueba solicitado. Revisa el centro de notificaciones de Windows.';
        } catch {
            message = 'No se pudo mostrar el aviso de prueba. Revisa el permiso del navegador y la sesión.';
        } finally {
            busy = false;
            render(message);
        }
    });

    window.addEventListener('storage', event => {
        if (event.key === key) render();
    });
    document.addEventListener('nsq:notificaciones:poll', poll);
    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'visible') poll();
    });
    // Un clic en el aviso abre la campana sin marcar masivamente como leído.
    const current = new URL(location.href);
    if (current.searchParams.get('notificaciones') === '1') {
        current.searchParams.delete('notificaciones');
        history.replaceState(history.state, '', current.pathname + current.search + current.hash);
        if (window.Notificaciones && typeof window.Notificaciones.abrir === 'function')
            window.Notificaciones.abrir(false);
    }
    render();
    poll();
})();
