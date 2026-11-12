SET NOCOUNT ON;

IF DB_NAME() IN (N'master', N'model', N'msdb', N'tempdb')
    THROW 51000, N'Seleccione la base de ClubMan, no una base del sistema.', 1;

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
    THROW 51000, N'No existe el historial EF. Revisar el baseline antes de aplicar las migraciones.', 1;

IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory
    WHERE MigrationId = N'20230616105652_TablaDeCortesias')
    THROW 51000, N'No consta el baseline 20230616105652_TablaDeCortesias. Revisar el historial; no insertar registros ficticios.', 1;

DECLARE @Required TABLE (TableName nvarchar(128), ColumnName nvarchar(128));
INSERT INTO @Required VALUES
    (N'dbo.Socio', N'Id'),
    (N'dbo.Socio', N'NumeroCarnet'),
    (N'dbo.Socio', N'EstatusMembresia'),
    (N'dbo.Carnet', N'CarnetId'),
    (N'dbo.Carnet', N'SocioId'),
    (N'dbo.UsuariosApp', N'Id'),
    (N'dbo.UsuariosApp', N'Rol'),
    (N'dbo.UsuariosApp', N'Activo'),
    (N'dbo.Balances', N'IdInterno'),
    (N'dbo.Balances', N'Cliente'),
    (N'dbo.Balances', N'Fecha'),
    (N'dbo.Balances', N'Balance'),
    (N'dbo.CobroParaERP', N'Id'),
    (N'dbo.CobroParaERP', N'ErpStatus'),
    (N'dbo.CobroParaERP', N'DocXML'),
    (N'dbo.CobroParaERP', N'ErrorText'),
    (N'dbo.CobroAplicacionParaERP', N'CobroParaERPId');

IF EXISTS (SELECT 1 FROM @Required WHERE COL_LENGTH(TableName, ColumnName) IS NULL)
BEGIN
    SELECT TableName, ColumnName AS MissingColumn
    FROM @Required WHERE COL_LENGTH(TableName, ColumnName) IS NULL;
    THROW 51000, N'Faltan objetos o columnas esperados. Revisar el esquema antes de continuar.', 1;
END;

IF OBJECT_ID(N'dbo.RegistroAcceso', N'U') IS NOT NULL AND NOT EXISTS
    (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261103122806_RegistroIndividualAccesos')
    THROW 51000, N'RegistroAcceso existe sin su migración registrada. Revisar antes de continuar.', 1;

IF OBJECT_ID(N'dbo.NotificacionEvento', N'U') IS NOT NULL AND NOT EXISTS
    (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261103132313_NotificacionesEventoPersistidas')
    THROW 51000, N'NotificacionEvento existe sin su migración registrada. Revisar antes de continuar.', 1;

IF EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261103122806_RegistroIndividualAccesos')
    AND OBJECT_ID(N'dbo.RegistroAcceso', N'U') IS NULL
    THROW 51000, N'El historial declara RegistroAcceso pero falta su tabla.', 1;

IF EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261103132313_NotificacionesEventoPersistidas')
    AND OBJECT_ID(N'dbo.NotificacionEvento', N'U') IS NULL
    THROW 51000, N'El historial declara NotificacionEvento pero falta su tabla.', 1;

IF EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261103160000_SalidasYPresencia')
    AND (COL_LENGTH(N'dbo.RegistroAcceso', N'Movimiento') IS NULL
        OR COL_LENGTH(N'dbo.RegistroAcceso', N'EntradaId') IS NULL
        OR COL_LENGTH(N'dbo.RegistroAcceso', N'Motivo') IS NULL)
    THROW 51000, N'El historial declara presencia pero faltan columnas de RegistroAcceso.', 1;

SELECT DB_NAME() AS TargetDatabase, N'Preflight correcto. No se modificaron datos ni esquema.' AS Result;
SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;
