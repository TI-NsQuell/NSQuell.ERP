/* Registro dedicado a avisos del ERP.
   No intercepta fetch, no cachea páginas o credenciales y no suscribe a Push.
   Alcance explícito /Notificaciones/; no controla el portal de proveedores. */
'use strict';
self.addEventListener('install', event => event.waitUntil(self.skipWaiting()));
self.addEventListener('activate', event => event.waitUntil(self.clients.claim()));

self.addEventListener('notificationclick', event => {
    event.notification.close();
    if (event.notification.data?.type !== 'nsq-erp') return;
    event.waitUntil((async function () {
        // Destino fijo del mismo origen. La sesión y permisos se validan en ERP.
        const url = new URL('../Menu/Index?notificaciones=1', self.registration.scope);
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
