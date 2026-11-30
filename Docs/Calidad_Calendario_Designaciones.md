# Designaciones de piezas en Calidad y calendario operativo

- Calidad/Index y Detalle resuelven el nombre por ParteID contra ERP_Partes (Designacion, luego Descripcion). La busqueda tambien acepta ambos campos. No se inventa un nombre cuando no hay datos.
- La cabecera LH/RH muestra ambas designaciones, y conserva los IDs, autorizacion conjunta y evidencias independientes. Se utiliza el nombre del catalogo y se recurre a la descripcion del programa si falta.
- El calendario operativo incluye designacion en las tarjetas, tooltip y datos de detalle. Se amplian los carriles para conservar operador, cliente y estado.
- Solo vistas y lecturas: no modifica datos ni reglas de liberacion, ni requiere SQL de instalacion.
- Validar en TEST con dos contrapartes, listado por nombre de pieza, calendario mensual/diario y OF angostas. Compilacion y verificacion visual pendientes.
