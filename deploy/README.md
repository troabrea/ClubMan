# Entrega de ClubMan

Esta entrega reúne WebApi, AppApi y el portal Web. El usuario genera los builds,
aplica las dos migraciones y despliega los tres componentes. El agente no genera
binarios ni ejecuta SQL.

## Cambios incluidos

- Acceso con validación de socio, carnet, bloqueo administrativo y tres facturas
  distintas con saldo positivo, de cualquier tipo y sin filtro de vencimiento.
- Para admitir un invitado, entrada previa del titular anfitrión en el mismo día
  de America/Santo_Domingo. Sin ella devuelve 403 `HOST_ENTRY_REQUIRED` sin consumir
  invitación o cupo. A medianoche local la condición comienza de nuevo.
- Máximo de dos entradas mensuales por invitado entre todos los anfitriones,
  con registro de la persona real y reintentos por clave de operación.
- CXC con `FechaGeneracion` y `FechaVencimiento` derivadas de `Balances.Fecha`.
  El portal muestra ambos títulos; se conserva `FechaFactura` en el contrato.
- Reporte CSV del portal con entradas individuales, visitante y titular por
  separado, fecha/hora del club, carnet de referencia y portero. Descarga las
  páginas del mes; no reconstruye personas desde los contadores históricos.
- Dos avisos independientes por reserva, persistidos y recuperables mediante
  el job `notificar-solicitudes-evento`.
- Integrador GP reconciliado, con el job `gp-integrar-cobros` y sus tablas
  externas existentes.

La regla del anfitrión no requiere salidas ni cambios en la app. Se retiraron
rutas, modelos, pruebas y esquema de salidas/correcciones de presencia.
La migración 03 y su script se eliminaron de esta entrega. Solo se aplican 01 y 02.

## Build a cargo del usuario

`global.json` selecciona SDK `6.0.416`; los tres componentes usan `net6.0`.
Shared se incorpora como dependencia.

Comandos propuestos, no ejecutados por el agente:

```sh
dotnet publish ClubMan.WebApi/ClubMan.WebApi.csproj -c Release -o artifacts/release/WebApi
dotnet publish ClubMan.AppApi/ClubMan.AppApi.csproj -c Release -o artifacts/release/AppApi
dotnet publish ClubMan.Web/ClubMan.Web.csproj -c Release -o artifacts/release/Web
```

## Orden de despliegue

1. Conservar respaldo de base, binarios y configuración actuales.
2. Detener WebApi y sus jobs para aplicar el esquema. Preparar la actualización
   conjunta de AppApi y Web.
3. Conectarse a la base de ClubMan prevista y ejecutar `00-preflight.sql`.
   Solo consulta esquema e historial. Si falla, revisar el esquema y detenerse;
   no insertar registros ficticios en `__EFMigrationsHistory`.
4. Ejecutar `01-registro-accesos.sql` y luego `02-notificaciones-evento.sql`.
   Cada script es transaccional e idempotente según el historial EF.
   Continuar únicamente si el anterior terminó correctamente.
5. Comprobar ambas filas de historial y las tablas/índices correspondientes.
6. Publicar WebApi, AppApi y Web, conservando la configuración privada del destino.
7. Iniciar servicios y comprobar los dos jobs de Hangfire. Mantener una sola
   instancia activa de GP, cuyo bloqueo es por proceso.

Con `sqlcmd` y autenticación integrada, ejecutar individualmente:

```sh
sqlcmd -S "<servidor>" -d "<base-ClubMan>" -E -b -i deploy/migrations/00-preflight.sql
sqlcmd -S "<servidor>" -d "<base-ClubMan>" -E -b -i deploy/migrations/01-registro-accesos.sql
sqlcmd -S "<servidor>" -d "<base-ClubMan>" -E -b -i deploy/migrations/02-notificaciones-evento.sql
```

Sustituir servidor/base por el destino real y detenerse ante cualquier error.
Para otros mecanismos de autenticación, usar la configuración privada habitual.
Una aplicación parcial se recupera revisando el error y repitiendo en orden;
el historial evita repetir una migración completada.

| Script | Migración | Cambio |
| --- | --- | --- |
| 01 | `20261103122806_RegistroIndividualAccesos` | Tabla `RegistroAcceso`, FK e índices |
| 02 | `20261103132313_NotificacionesEventoPersistidas` | Tabla `NotificacionEvento` e índices |

Aplicar ambas antes de arrancar los binarios nuevos. Los scripts parten de
`20230616105652_TablaDeCortesias`; no modifican `Balances`, `CobroParaERP` o
`CobroAplicacionParaERP`. No ejecutar una actualización EF automática desde cero:
hay diferencias antiguas de modelo ajenas a estas dos migraciones.

## Configuración

Conservar cadenas SQL, claves, SMTP y configuración de los tres componentes.
Revisar la configuración efectiva antes de reemplazar archivos `appsettings`.

- `GpCollections` conserva la URL/configuración ya validada por el usuario.
  La copia de desarrollo tiene el job habilitado. Las tablas GP conservan
  `DocXML` y `ErrorText`, usados para diagnóstico de cada intento.
- `EmailSettings` conserva el proveedor validado. `EventsRecipient` tiene como
  valor predeterminado `coordinadoradeeventos@clubnautico.com.do`.
- Web conserva `ApiConfig:ApiUrl` y, cuando corresponda, `ApiConfig:ApiKey`.
- No hay configuración `Presencia`. `ExigirAnfitrion`, `DesdeUtc` y
  `VigenciaMinutos` ya no se leen. La entrada previa del titular se exige siempre.
- Se conserva la compatibilidad de Porteros. La sesión individual sigue como
  contrato para su equipo; esta entrega no exige un token nuevo.

Servidor, carpetas y mecanismo de publicación los gestiona el usuario con su
procedimiento habitual. Si el host es IIS, conservar los ajustes del sitio y
usar su procedimiento de parada/inicio.

## Comprobación tras publicar

- Invitado sin entrada previa del titular ese día: rechazo sin consumir invitación.
- Titular con entrada previa hoy: el invitado continúa las demás validaciones.
  Una entrada de ayer, futura, de dependiente u otro socio no lo sustituye.
- Socio bloqueado o con tres facturas con saldo: acceso rechazado.
- Tercera entrada mensual del invitado: rechazo; reintentar la misma operación
  confirmada con su clave no consume otra entrada.
- Portal: CXC muestra generación/vencimiento y el CSV identifica al visitante
  real, separando al titular.
- Reservas y GP conservan los jobs y la configuración ya validados por el usuario.

El detalle individual corresponde a las entradas registradas por esta versión;
los agregados antiguos no permiten recuperar quién entró ni su hora exacta.

## Reversión y evidencia

Conservar las tablas nuevas y sus datos al revertir binarios. No ejecutar `Down`
después de capturar entradas o notificaciones pendientes.

Antes de la orden de no compilar, las suites anteriores registraron 163 aprobadas
y siete SQL Server omitidas. El usuario aceptó SQLite. Esos resultados pertenecen
al código anterior a la corrección diaria, la retirada de salidas y los ajustes
del portal; no acreditan esta versión final. Se actualizaron los casos aplicables,
pero no se compilaron ni ejecutaron. La revisión de esta entrega es estática;
no se hicieron build, publish, arranque de servicios, SQL remoto ni despliegue.
