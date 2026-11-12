# Entrega de ClubMan

El usuario realiza el build y el despliegue. Esta carpeta contiene los scripts
SQL y el orden de entrega del código reconciliado. No contiene binarios.

## Código incluido

- Integrador GP y su job `gp-integrar-cobros`, con las tablas externas existentes.
- Validación de acceso, visitante real, dos entradas mensuales de invitado,
  reintentos por clave y reporte detallado de entradas.
- Restricción por tres facturas distintas con saldo positivo. `Balances` es la
  fuente confirmada por el usuario. El pago que deja menos de tres elimina solo
  esa restricción en el siguiente intento.
- Fecha de generación y vencimiento derivadas de `Balances.Fecha`, conservando
  `FechaFactura` para los consumidores actuales.
- Dos notificaciones independientes por reserva, pendientes persistidos y job
  `notificar-solicitudes-evento` recuperable tras reinicio.
- Para admitir un invitado se exige una entrada previa del socio titular
  anfitrión en el mismo día de America/Santo_Domingo. La validación siempre se
  aplica, sin registrar salidas ni configurar plazos de permanencia.

## Build a cargo del usuario

`global.json` selecciona el SDK `6.0.416`. WebApi y AppApi usan `net6.0`.
Shared se incorpora como dependencia. No se cambiaron interfaces del portal
ni de las apps móviles.

Comandos para quien prepara los binarios:

```sh
dotnet publish ClubMan.WebApi/ClubMan.WebApi.csproj -c Release -o artifacts/release/WebApi
dotnet publish ClubMan.AppApi/ClubMan.AppApi.csproj -c Release -o artifacts/release/AppApi
```

No ejecutar los binarios nuevos contra una base que todavía no tenga las tres
migraciones de esta entrega. El mapeo EF necesita las columnas de presencia
para distinguir las entradas de los demás movimientos.

## Orden de aplicación

1. Conservar un respaldo de la base y de los binarios/configuración actuales.
2. Detener WebApi y sus jobs durante el cambio de esquema. Preparar también la
   actualización de AppApi para conservar respuestas y claves de operación.
3. Conectarse a la base de ClubMan prevista y ejecutar `00-preflight.sql`.
   Solo consulta esquema e historial. Si falla, detenerse y revisar el esquema;
   no insertar filas ficticias en `__EFMigrationsHistory`.
4. Ejecutar `01-registro-accesos.sql`, `02-notificaciones-evento.sql` y
   `03-salidas-presencia.sql`, en ese orden. Cada script es transaccional e
   idempotente según el historial EF. Detenerse ante cualquier error.
5. Comprobar las tres filas de historial y las tablas/columnas indicadas abajo.
6. Publicar WebApi y AppApi, conservando la configuración privada del destino.
7. Iniciar servicios y comprobar los dos jobs registrados en Hangfire. Mantener
   una sola instancia activa del integrador GP, cuyo bloqueo es por proceso.

Con `sqlcmd` y autenticación integrada, cada ejecución individual tiene esta
forma. Sustituir servidor y base por el destino real y usar `-b` para devolver
error si SQL falla. Para otros mecanismos de autenticación usar la configuración
privada habitual, sin guardar credenciales en este repositorio.

```sh
sqlcmd -S "<servidor>" -d "<base-ClubMan>" -E -b -i deploy/migrations/00-preflight.sql
sqlcmd -S "<servidor>" -d "<base-ClubMan>" -E -b -i deploy/migrations/01-registro-accesos.sql
sqlcmd -S "<servidor>" -d "<base-ClubMan>" -E -b -i deploy/migrations/02-notificaciones-evento.sql
sqlcmd -S "<servidor>" -d "<base-ClubMan>" -E -b -i deploy/migrations/03-salidas-presencia.sql
```

Ejecutar el siguiente comando solo si el anterior terminó correctamente. Una
aplicación parcial se recupera revisando el error y repitiendo los scripts en
orden; el historial evita aplicar de nuevo las migraciones completadas.

| Script | Migración | Cambio |
| --- | --- | --- |
| 01 | `20261103122806_RegistroIndividualAccesos` | Tabla `RegistroAcceso`, FK e índices |
| 02 | `20261103132313_NotificacionesEventoPersistidas` | Tabla `NotificacionEvento` e índices |
| 03 | `20261103160000_SalidasYPresencia` | Columnas `Movimiento`, `EntradaId`, `Motivo`, FK e índice filtrado |

Los scripts parten del baseline `20230616105652_TablaDeCortesias`.
No crean ni modifican `Balances`, `CobroParaERP` o `CobroAplicacionParaERP`.
Las tablas GP deben conservar `DocXML` y `ErrorText`, que el código usa para el
diagnóstico de cada intento. No ejecutar una actualización EF automática desde
cero: hay diferencias antiguas de modelo ajenas a estas tres migraciones.

## Configuración del destino

Conservar cadenas SQL, claves, SMTP y configuración de ambos hosts. Revisar la
configuración efectiva antes de reemplazar archivos `appsettings` del servidor.

- `GpCollections` conserva la URL/configuración ya validada por el usuario.
  La copia de desarrollo recuperada tiene el job habilitado; no arrancar esa
  copia contra un destino distinto sin seleccionar su configuración.
- `EmailSettings` conserva el proveedor configurado. `EventsRecipient` tiene
  como valor predeterminado `coordinadoradeeventos@clubnautico.com.do`.
- No se requiere configuración `Presencia`. Se retiraron `ExigirAnfitrion`,
  `DesdeUtc` y `VigenciaMinutos`. Si existen en el destino, ya no se leen.
  La entrada previa del anfitrión se comprueba en el registro individual;
  contadores mensuales, dependientes y otros socios no sustituyen esa entrada.
  A medianoche local empieza un día nuevo. Una salida o corrección no invalida
  una entrada previa de ese día.
- La sesión individual de Porteros sigue siendo un contrato futuro. No exigir
  un token nuevo que la app actual no envía.

Si el host es IIS, usar su procedimiento habitual para detener/iniciar la app y
conservar los ajustes del sitio. El servidor, las carpetas y los mecanismos de
publicación concretos no están codificados en esta entrega.

## Reversión y validación registrada

Conservar las tablas nuevas y sus datos al revertir binarios. No ejecutar `Down`
después de capturar movimientos o pendientes: se perdería la trazabilidad y las
salidas podrían reinterpretarse como entradas al perder su tipo de movimiento.

Antes de la instrucción del usuario de no compilar se ejecutaron ambas suites
integradas: Access.Tests, 141 aprobadas y 7 omitidas; WebApi.Tests, 22 aprobadas.
Las siete omitidas son específicas de SQL Server y el usuario acepta SQLite como
validación de cierre. Después de esa instrucción solo se realiza revisión
estática y preparación de código/documentación, sin build, publish o SQL remoto.

## Corrección de la regla del anfitrión

El usuario confirmó que solo se registrarán entradas. Esta versión exige
siempre una entrada previa del anfitrión en el día del club. Sin ella devuelve
403 `HOST_ENTRY_REQUIRED`, sin consumir invitación o cupo. No requiere cambios
en la app ni otra migración. Los endpoints de salida/corrección ya preparados
se conservan, pero no intervienen en esta regla y no constituyen trabajo
pendiente para Porteros.

Se actualizaron los casos de prueba de día local, medianoche, registros futuros,
identidad del titular y reintentos. No se compilaron ni ejecutaron por la orden
del usuario de no hacer builds. El resultado anterior de 163 aprobadas y siete
omitidas corresponde al código anterior a esta corrección.
