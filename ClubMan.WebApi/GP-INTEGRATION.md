# Integración de cobros con GP

El job `gp-integrar-cobros` utiliza el Hangfire en memoria existente. Se registra
en cada inicio de la API y consulta SQL mediante EF; los pendientes y reintentos
se conservan en `CobroParaERP.ErpStatus` incluso después de un reinicio.

## Activación

La configuración actual está habilitada con `BaseUrl` igual a
`http://localhost/BarolitGPConnector`. El endpoint resultante es
`http://localhost/BarolitGPConnector/api/collections`.

En la sección `GpCollections` de `appsettings.json`, configurar `BaseUrl` con la
URL del servicio interno (incluyendo puerto o ruta base si corresponde) y poner
`Enabled` en `true`. El POST usa la ruta relativa `api/collections` sin
autenticación. No se siguen redirecciones HTTP.

- `Cron`: `*/5 * * * *` por defecto; expresión de cinco campos, zona horaria UTC.
- `BatchSize`: hasta 50 cobros por ejecución, ordenados por ID.
- `TimeoutSeconds`: 60 segundos por petición.
- `MaxRetries`: 3 reintentos adicionales al intento inicial.

Los cambios de configuración del job se aplican al reiniciar la API.
La API debe mantenerse activa. El bloqueo de ejecuciones simultáneas es local
al proceso; esta implementación asume una sola instancia de la API.

## Tablas esperadas

Las tablas se proporcionan externamente y se excluyen de las migraciones EF.
El integrador no crea ni llena las tablas.

- `CobroParaERP`: `Id` (bigint, PK), `CustomerNumber`, `DocumentNumber`,
  `CollectionDate` (date), `Amount` (decimal(18,2)), `BatchId`, `CheckbookId`,
  `ReceiptType` (int), `CheckNumber`, `Description`, `ErpStatus` (int, default 0),
  `DocXML` y `ErrorText` (texto de diagnóstico).
- `CobroAplicacionParaERP`: `Id` (bigint, PK), `CobroParaERPId` (bigint, FK),
  `InvoiceNumber`, `Amount` (decimal(18,2)).

El productor de estas tablas debe insertar solamente cobros confirmados y
publicar cabecera y aplicaciones en una misma transacción.

## Estados y respuesta

Con `MaxRetries = 3`, se seleccionan `0`, `-1`, `-2` y `-3`. Cada fallo resta uno:
`0 → -1 → -2 → -3 → -4`. `-4` queda fuera del proceso hasta revisión; ponerlo
en `0` reinicia el presupuesto. Cambiar `MaxRetries` cambia el límite global,
por lo que aumentarlo puede habilitar registros antes agotados.

Solo un HTTP 2xx con `CollectionResponse.Success = true` marca `ErpStatus = 1`.
Un rechazo de eConnect, fallo HTTP, timeout o respuesta inválida consume un
intento. `Error` se registra en logs y `DocXML` en nivel Debug del logger
`ClubMan.WebApi.Services.CobrosGpIntegrationService`; los valores eConnect se
conservan sin interpretarlos. Los reintentos ocurren en la siguiente ejecución
del CRON, sin reintentos automáticos adicionales de Hangfire.

Cada resultado se guarda antes del siguiente POST. Un fallo al guardar SQL
detiene el lote. La cancelación por apagado no consume un intento.

`DocumentNumber` se mantiene idéntico en todos los intentos. Si el servicio
recibe el cobro y se pierde la respuesta, o falla el guardado local, puede
recibirlo otra vez. Evitar duplicados requiere deduplicación en el servicio
receptor; el integrador no convierte errores de duplicado en éxito.

## Verificación

`dotnet test ClubMan.WebApi.Tests/ClubMan.WebApi.Tests.csproj`

Las pruebas usan SQLite temporal y un handler HTTP simulado; no llaman GP ni
utilizan la conexión SQL configurada en la API.

`global.json` selecciona el SDK `6.0.416`. Las pruebas del integrador y las de
acceso se conservan en proyectos separados dentro de `ClubMan.sln`.

```sh
dotnet test ClubMan.sln
```
