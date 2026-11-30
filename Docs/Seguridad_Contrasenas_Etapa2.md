# Seguridad de contraseñas - etapa 2

## Alcance

La columna dbo.Usuarios.Contrasena de la exportacion PROD es nvarchar(250).
El formato NSQ$PBKDF2-SHA256 utiliza PBKDF2-HMAC-SHA256, 600000 iteraciones,
sal aleatoria de 16 bytes y resultado de 32 bytes. Cabe en la columna actual.
No requiere ALTER TABLE ni modifica roles, menus, caducidad o permisos.

El codigo admite lectura tanto de contraseñas anteriores como de hashes.
Las escrituras y la migracion automatica se habilitan solo con
Seguridad:ActivarHashContrasenas = true. Por defecto false para no bloquear
el ERP publicado mientras una version vieja comparte la misma BDD.

## Despliegue en dos fases

1. Actualizar y compilar todos los procesos ERP que usan la misma BDD TEST.
   Validar primero el acceso actual. Revisar si hay otros escritores/lectores
   externos de dbo.Usuarios.Contrasena. Si existen, adaptarlos antes de activar.
2. Ejecutar Scripts/SQL/Mantenimiento/03_Diagnostico_Contrasenas.sql en TEST.
   La exportacion PROD analizada no contiene CREATE TABLE de PasswordRecoveryCodes;
   verificar si la tabla realmente existe en TEST/PROD antes de probar recuperacion.
   No se crea ni elimina dicha tabla en este cambio.
3. En appsettings.json local y de las aplicaciones TEST (o su configuracion de
   entorno), agregar:
   ```json
   "Seguridad": {
     "ActivarHashContrasenas": true
   }
   ```
   No copiar ni versionar el archivo local. Reciclar/iniciar todas las instancias
   TEST con el mismo valor. No habilitar en PROD hasta terminar pruebas.
4. Iniciar sesion con una cuenta de prueba existente. La conversion se realiza
   despues de una verificacion correcta y conserva la fecha de ultimo cambio.
   La actualizacion condicional no sobrescribe un reset concurrente.
5. Repetir el diagnostico: debe aumentar FormatoHashV1. Cerrar sesion y volver
   a entrar. Contraseña incorrecta y hash como contraseña deben rechazarse.
6. Probar cambio obligatorio, alta, reset administrativo, alta y reset de
   operadores RRHH, importacion Polivalencia y recuperacion si esta disponible.
   Probar con destinatarios de TEST; no enviar correos de prueba a usuarios reales.
7. Solo despues, coordinar la misma secuencia en PROD. No desactivar la opcion
   ni regresar a una version que solo lee texto plano una vez activada.
   Para revertir otros cambios conservar los lectores/escritores compatibles;
   no es posible ni recomendable recuperar contraseñas a partir de sus hashes.

## Cambios funcionales

- Los avisos "Enviar accesos" reenvian el nombre de usuario y las instrucciones,
  sin recuperar la contraseña ni obligar a cambiarla.
- Las altas y resets mantienen el flujo de contraseña temporal. Si el
  administrador solicita enviarla por correo, el cambio inicial es obligatorio.
- Las cuentas RRHH y Polivalencia conservan el mecanismo actual de entrega
  de temporales. Su generacion predecible y el reemplazo por invitaciones
  de un solo uso requieren una mejora separada coordinada con Produccion/RH.
- El flujo de recuperacion conserva su codigo; el consumo transaccional
  comprueba que no este bloqueado, usado ni vencido.
- No se ejecuta una migracion masiva. Las cuentas inactivas o no utilizadas
  pueden seguir con formato anterior hasta un reset o autenticacion correcta.
  Una vez estabilizado, planificar vencimiento de pendientes y proteccion
  de respaldos SQL, asi como rotacion de credenciales previamente expuestas.

## Comprobaciones

- dotnet restore; dotnet build -c Release.
- Con la opcion false: acceso existente, sin conversion automatica.
- Con la opcion true (solo TEST actualizado): contraseña anterior y hash,
  clave incorrecta, Unicode, igualdad exacta, dos inicios simultaneos.
- Hashes distintos al guardar dos veces la misma contraseña.
- Recordatorio por correo sin contraseña y sin cambio de estado.
- No mostrar, registrar ni copiar hashes/contraseñas desde la base.
