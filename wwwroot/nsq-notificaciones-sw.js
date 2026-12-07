/* Registro dedicado a avisos del ERP.
   No intercepta fetch ni almacena páginas o credenciales.
   Alcance explícito /Notificaciones/; no controla el portal de proveedores. */
'use strict';
self.addEventListener('install', event => event.waitUntil(self.skipWaiting()));
self.addEventListener('activate', event => event.waitUntil(self.clients.claim()));

self.addEventListener('notificationclick', event => {
    event.notification.close();
    if (event.notification.data?.type !== 'nsq-erp') return;
    event.waitUntil((async function () {
        // Destino fijo del mismo origen. La sesión y permisos se validan en ERP.
        const id = event.notification.data?.id;
        const url = new URL(Number.isSafeInteger(id) && id > 0 ? 'Abrir?id=' + id : '../Menu/Index?notificaciones=1', self.registration.scope);
        if (url.origin !== self.location.origin) return;
        const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
        for (const client of windows) {
            try {
                const actual = new URL(client.url);
                if (actual.origin === url.origin && actual.pathname === url.pathname) {
                    const target = await client.navigate(url.href);
                    if (target) { await target.focus(); return; }
                }
            } catch { }
        }
        await self.clients.openWindow(url.href);
    })());
});

self.addEventListener('push', event => {
    event.waitUntil((async function () {
        let id = null, titulo = '', cuerpo = '';
        try {
            const data = event.data?.json();
            if (Number.isSafeInteger(data?.id) && data.id > 0) id = data.id;
            if (typeof data?.titulo === 'string') titulo = data.titulo.slice(0,160);
            if (typeof data?.cuerpo === 'string') cuerpo = data.cuerpo.slice(0,240);
        } catch { }
        await self.registration.showNotification(titulo || 'NS Quell ERP', {
            body: cuerpo || 'Tienes una nueva notificación pendiente. Abre el ERP para consultarla.',
            icon: new URL('../Imagenes/logo-quell.png', self.registration.scope).href,
            tag: id === null ? 'nsq-erp-push' : 'nsq-erp-' + id,
            renotify: false,
            lang: 'es-MX',
            data: { type: 'nsq-erp', id }
        });
    })());
});
