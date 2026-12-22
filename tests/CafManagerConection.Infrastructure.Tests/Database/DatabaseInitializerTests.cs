using CafManagerConection.Infrastructure.Configuration;
using CafManagerConection.Infrastructure.Database;
using CafManagerConection.Infrastructure.Database.Migrations;
using CafManagerConection.UseCases.Abstractions;
using Microsoft.Data.Sqlite;

namespace CafManagerConection.Infrastructure.Tests.Database;

/// <summary>
/// Base temporal por prueba, creada y destruida por ella. Nunca se toca una base real:
/// lo exige la regla de no operar sobre datos del usuario.
/// </summary>
public sealed class TempDatabase : IDisposable
{
    public TempDatabase()
    {
        Root = Path.Combine(Path.GetTempPath(), "cmc-tests", Guid.NewGuid().ToString("N"));
        Paths = new AppPaths(Root);
        Paths.EnsureCreated();
        Factory = new SqliteConnectionFactory(Paths.DatabasePath);
    }

    public string Root { get; }

    public AppPaths Paths { get; }

    public SqliteConnectionFactory Factory { get; }

    public DatabaseInitializer CreateInitializer(TimeProvider? time = null) =>
        new(Factory, Paths, logger: null, time);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}

public class DatabaseInitializerTests
{
    [Fact]
    public async Task Una_base_nueva_queda_en_la_ultima_version()
    {
        using var db = new TempDatabase();

        var result = await db.CreateInitializer().InitializeAsync();

        Assert.True(result.Migrated);
        Assert.Equal(0, result.FromVersion);
        Assert.Equal(DatabaseInitializer.LatestVersion, result.ToVersion);
        Assert.Null(result.RecoveredFromCorruptionPath);
    }

    [Fact]
    public async Task Una_base_ya_migrada_no_se_vuelve_a_migrar()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        var segunda = await db.CreateInitializer().InitializeAsync();

        Assert.False(segunda.Migrated);
        Assert.Equal(DatabaseInitializer.LatestVersion, segunda.FromVersion);
    }

    [Fact]
    public async Task Crea_las_tablas_del_esquema_y_ninguna_mas()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        Assert.Equal(
            [
                "application_settings",
                "connection_folders",
                "connection_history",
                "connections",
                "folder_settings",
                "rdp_settings",
                "ssh_settings",
                "ssh_tunnels",
                "tags",
                "vault",
                "web_settings",
            ],
            Tablas(db));
    }

    [Fact]
    public async Task No_queda_rastro_del_formato_anterior_del_vault()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        Assert.DoesNotContain("vault_007", Tablas(db));
        Assert.DoesNotContain("vault_credenciales", Tablas(db));
        Assert.DoesNotContain("clave_dpapi", Columnas(db, "vault"));
        Assert.DoesNotContain("clave_envuelta", Columnas(db, "vault"));
    }

    [Fact]
    public async Task Las_columnas_que_la_secuencia_anterior_retiraba_no_se_crean()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        Assert.DoesNotContain("environment", Columnas(db, "connections"));
        Assert.DoesNotContain("tags", Columnas(db, "connections"));
        Assert.DoesNotContain("environment", Columnas(db, "folder_settings"));
        Assert.DoesNotContain("tags", Columnas(db, "connection_folders"));
    }

    [Fact]
    public async Task La_clave_logica_de_credencial_se_retiro_de_las_dos_tablas()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        Assert.DoesNotContain("credential_key", Columnas(db, "connections"));
        Assert.Contains("secreto", Columnas(db, "connections"));
        Assert.Contains("secreto_nonce", Columnas(db, "connections"));

        Assert.DoesNotContain("rdp_credential_key", Columnas(db, "folder_settings"));
        Assert.DoesNotContain("ssh_credential_key", Columnas(db, "folder_settings"));
        Assert.DoesNotContain("web_credential_key", Columnas(db, "folder_settings"));
        Assert.Contains("ssh_secreto", Columnas(db, "folder_settings"));
        Assert.Contains("ssh_secreto_nonce", Columnas(db, "folder_settings"));
    }

    [Fact]
    public async Task Las_etiquetas_semilla_llegan_con_su_codigo_y_su_orden_finales()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT code FROM tags ORDER BY sort_order;";
        using var reader = cmd.ExecuteReader();

        var codigos = new List<string>();
        while (reader.Read())
        {
            codigos.Add(reader.GetString(0));
        }

        Assert.Equal(["PRD", "PRE", "QA", "CAPA", "DESA"], codigos);
    }

    [Fact]
    public async Task Un_nonce_sin_secreto_se_rechaza()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO connections (id, name, protocol, host, secreto_nonce, created_at, updated_at)
            VALUES ('n', 'Servidor', 'Ssh', 'h', X'0102', '2026-08-24', '2026-08-24');
            """;

        Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
    }

    [Fact]
    public async Task Una_base_de_otro_esquema_no_se_toca()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using (var connection = db.Factory.Create())
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version = 8;";
            cmd.ExecuteNonQuery();
        }

        SqliteConnection.ClearAllPools();
        var antes = await File.ReadAllBytesAsync(db.Paths.DatabasePath);

        var excepcion = await Assert.ThrowsAsync<InvalidOperationException>(
            () => db.CreateInitializer().InitializeAsync());

        Assert.Contains("esquema 8", excepcion.Message, StringComparison.Ordinal);
        Assert.Contains("versión anterior", excepcion.Message, StringComparison.Ordinal);
        Assert.Contains("más nueva", excepcion.Message, StringComparison.Ordinal);

        SqliteConnection.ClearAllPools();
        Assert.Equal(antes, await File.ReadAllBytesAsync(db.Paths.DatabasePath));
    }

    private static List<string> Tablas(TempDatabase db)
    {
        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText =
            "SELECT name FROM sqlite_master WHERE type='table' "
            + "AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        using var reader = cmd.ExecuteReader();

        var tablas = new List<string>();
        while (reader.Read())
        {
            tablas.Add(reader.GetString(0));
        }

        return tablas;
    }

    private static List<string> Columnas(TempDatabase db, string tabla)
    {
        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({tabla});";
        using var reader = cmd.ExecuteReader();

        var columnas = new List<string>();
        while (reader.Read())
        {
            columnas.Add(reader.GetString(1));
        }

        return columnas;
    }

    [Fact]
    public async Task Las_claves_foraneas_quedan_activadas_en_cada_conexion()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys;";

        Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));
    }

    [Fact]
    public async Task Una_base_corrupta_se_preserva_y_se_crea_una_nueva()
    {
        using var db = new TempDatabase();
        await File.WriteAllTextAsync(db.Paths.DatabasePath, "esto no es una base de datos");

        var result = await db.CreateInitializer().InitializeAsync();

        Assert.NotNull(result.RecoveredFromCorruptionPath);
        Assert.True(File.Exists(result.RecoveredFromCorruptionPath));
        Assert.Equal(DatabaseInitializer.LatestVersion, result.ToVersion);

        var preservado = await File.ReadAllTextAsync(result.RecoveredFromCorruptionPath!);
        Assert.Equal("esto no es una base de datos", preservado);
    }

    /// <remarks>Si tras tres reintentos no se puede mover el archivo, el segundo <c>Migrate()</c> no debe reventar.</remarks>
    [Fact]
    public async Task Si_no_se_puede_apartar_la_base_corrupta_el_arranque_no_revienta()
    {
        using var db = new TempDatabase();
        await File.WriteAllTextAsync(db.Paths.DatabasePath, "esto no es una base de datos");

        var momento = new DateTimeOffset(2026, 9, 18, 12, 0, 0, TimeSpan.Zero);
        await File.WriteAllTextAsync(db.Paths.CorruptedDatabasePath(momento), "ya ocupado");

        DatabaseStartupResult? result = null;
        var exception = await Record.ExceptionAsync(async () =>
        {
            result = await db.CreateInitializer(new RelojFijo(momento)).InitializeAsync();
        });

        Assert.Null(exception);
        Assert.NotNull(result);

        Assert.Null(result!.RecoveredFromCorruptionPath);
    }

    [Fact]
    public async Task Una_base_ilegible_se_aparta_con_su_wal_y_su_shm()
    {
        using var db = new TempDatabase();
        await File.WriteAllTextAsync(db.Paths.DatabasePath, "esto no es una base de datos");
        await File.WriteAllTextAsync(db.Paths.DatabasePath + "-wal", "registro de escritura");
        await File.WriteAllTextAsync(db.Paths.DatabasePath + "-shm", "memoria compartida");

        var inicializador = new DatabaseInitializer(
            new FabricaQueRechazaLaPrimeraApertura(db.Factory), db.Paths);

        var result = await inicializador.InitializeAsync();

        var apartada = result.RecoveredFromCorruptionPath!;
        Assert.Equal("esto no es una base de datos", await File.ReadAllTextAsync(apartada));
        Assert.Equal("registro de escritura", await File.ReadAllTextAsync(apartada + "-wal"));
        Assert.Equal("memoria compartida", await File.ReadAllTextAsync(apartada + "-shm"));
        Assert.Equal(DatabaseInitializer.LatestVersion, result.ToVersion);
        Assert.NotEqual("registro de escritura", LeerSiExiste(db.Paths.DatabasePath + "-wal"));
        Assert.NotEqual("memoria compartida", LeerSiExiste(db.Paths.DatabasePath + "-shm"));
    }

    [Fact]
    public async Task Si_no_se_puede_mover_el_wal_se_registra_y_el_arranque_continua()
    {
        using var db = new TempDatabase();
        await File.WriteAllTextAsync(db.Paths.DatabasePath, "esto no es una base de datos");
        await File.WriteAllTextAsync(db.Paths.DatabasePath + "-wal", "registro de escritura");
        await File.WriteAllTextAsync(db.Paths.DatabasePath + "-shm", "memoria compartida");

        var momento = new DateTimeOffset(2026, 9, 18, 12, 0, 0, TimeSpan.Zero);
        var apartada = db.Paths.CorruptedDatabasePath(momento);
        await File.WriteAllTextAsync(apartada + "-wal", "ya ocupado");

        var registro = new RegistroDeErrores();
        var inicializador = new DatabaseInitializer(
            new FabricaQueRechazaLaPrimeraApertura(db.Factory), db.Paths, registro, new RelojFijo(momento));

        var result = await inicializador.InitializeAsync();

        Assert.Equal(apartada, result.RecoveredFromCorruptionPath);
        Assert.Equal("esto no es una base de datos", await File.ReadAllTextAsync(apartada));
        Assert.Equal("ya ocupado", await File.ReadAllTextAsync(apartada + "-wal"));
        Assert.Equal("memoria compartida", await File.ReadAllTextAsync(apartada + "-shm"));
        Assert.Equal(DatabaseInitializer.LatestVersion, result.ToVersion);
        Assert.Contains(registro.Operaciones, o => o.Contains("cmc.db-wal", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Un_error_que_no_es_corrupcion_deja_la_base_donde_estaba()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();
        SqliteConnection.ClearAllPools();

        using var bloqueo = new FileStream(
            db.Paths.DatabasePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        await Assert.ThrowsAsync<SqliteException>(
            () => db.CreateInitializer().InitializeAsync());

        Assert.True(File.Exists(db.Paths.DatabasePath));
        Assert.Empty(Directory.GetFiles(db.Paths.Root, "*.corrupta-*"));
    }

    [Fact]
    public async Task Una_base_en_la_version_1_conserva_sus_datos_al_migrar()
    {
        using var db = new TempDatabase();
        CrearBaseEnLaVersion(db, Migration001_Esquema.Version, Migration001_Esquema.Sql);
        InsertarCarpetaConUsuarioCompartido(db, "f1", "Producción", "operador");

        var result = await db.CreateInitializer().InitializeAsync();

        Assert.True(result.Migrated);
        Assert.Equal(Migration001_Esquema.Version, result.FromVersion);
        Assert.Equal(DatabaseInitializer.LatestVersion, result.ToVersion);
        Assert.Equal(
            "Producción",
            Escalar(db, "SELECT name FROM connection_folders WHERE id = 'f1';"));
        Assert.Equal(
            "operador",
            Escalar(db, "SELECT ssh_username FROM folder_settings WHERE folder_id = 'f1';"));
        Assert.Contains("custom_fields", Columnas(db, "folder_settings"));
    }

    [Fact]
    public async Task Una_base_en_la_version_2_conserva_sus_datos_al_migrar()
    {
        using var db = new TempDatabase();
        CrearBaseEnLaVersion(
            db,
            Migration002_CamposDeCarpeta.Version,
            Migration001_Esquema.Sql,
            Migration002_CamposDeCarpeta.Sql);
        InsertarCarpetaConUsuarioCompartido(db, "f2", "Desarrollo", "deploy");

        var result = await db.CreateInitializer().InitializeAsync();

        Assert.Equal(Migration002_CamposDeCarpeta.Version, result.FromVersion);
        Assert.Equal(DatabaseInitializer.LatestVersion, result.ToVersion);
        Assert.Equal(
            "deploy",
            Escalar(db, "SELECT ssh_username FROM folder_settings WHERE folder_id = 'f2';"));
        Assert.Equal(
            "deploy",
            Escalar(db, "SELECT web_username FROM folder_settings WHERE folder_id = 'f2';"));
    }

    private static void CrearBaseEnLaVersion(TempDatabase db, int version, params string[] sql)
    {
        using var connection = db.Factory.Create();

        foreach (var sentencia in sql)
        {
            Ejecutar(connection, sentencia);
        }

        Ejecutar(connection, $"PRAGMA user_version = {version};");
    }

    private static void InsertarCarpetaConUsuarioCompartido(
        TempDatabase db,
        string id,
        string nombre,
        string usuario)
    {
        using var connection = db.Factory.Create();

        Ejecutar(connection, $"""
            INSERT INTO connection_folders (id, name, created_at, updated_at)
            VALUES ('{id}', '{nombre}', '2026-08-24T00:00:00.0000000Z', '2026-08-24T00:00:00.0000000Z');

            INSERT INTO folder_settings (folder_id, username) VALUES ('{id}', '{usuario}');
            """);
    }

    private static void Ejecutar(SqliteConnection connection, string sql)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static string? Escalar(TempDatabase db, string sql)
    {
        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        var valor = cmd.ExecuteScalar();

        return valor is null or DBNull ? null : Convert.ToString(valor);
    }

    private sealed class RelojFijo(DateTimeOffset momento) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => momento;
    }

    /// <summary>Lee el texto de un archivo si existe.</summary>
    /// <param name="ruta">Ruta del archivo.</param>
    /// <returns>El contenido, o <c>null</c> si el archivo no existe.</returns>
    private static string? LeerSiExiste(string ruta) =>
        File.Exists(ruta) ? File.ReadAllText(ruta) : null;

    /// <summary>Fábrica que simula un archivo ilegible en la primera apertura y delega en la real desde la segunda.</summary>
    /// <param name="real">Fábrica sobre la base temporal de la prueba.</param>
    private sealed class FabricaQueRechazaLaPrimeraApertura(ISqliteConnectionFactory real)
        : ISqliteConnectionFactory
    {
        private bool _rechazada;

        /// <inheritdoc />
        public string DatabasePath => real.DatabasePath;

        /// <inheritdoc />
        /// <exception cref="SqliteException">En la primera llamada, con el código de «no es una base de datos».</exception>
        public SqliteConnection Create()
        {
            if (_rechazada)
            {
                return real.Create();
            }

            _rechazada = true;
            throw new SqliteException("file is not a database", 26);
        }
    }

    /// <summary>Registro técnico que guarda el nombre de cada operación que falló y no hace nada con el resto.</summary>
    private sealed class RegistroDeErrores : IAppLogger
    {
        /// <summary>Operaciones registradas como error técnico, en orden.</summary>
        public List<string> Operaciones { get; } = [];

        /// <inheritdoc />
        public void TechnicalError(string operation, Exception exception) => Operaciones.Add(operation);

        /// <inheritdoc />
        public void ApplicationStarted(string version)
        {
        }

        /// <inheritdoc />
        public void ApplicationStopping(int activeSessions)
        {
        }

        /// <inheritdoc />
        public void ConnectionOpening(Guid connectionId, string protocol, string host, int port)
        {
        }

        /// <inheritdoc />
        public void ConnectionSucceeded(Guid connectionId, TimeSpan elapsed)
        {
        }

        /// <inheritdoc />
        public void ConnectionFailed(
            Guid connectionId, CafManagerConection.Domain.Sessions.SessionFailureReason reason, string? technicalDetail)
        {
        }

        /// <inheritdoc />
        public void ConnectionClosed(Guid connectionId, TimeSpan duration)
        {
        }

        /// <inheritdoc />
        public void TunnelStarted(Guid tunnelId, int localPort)
        {
        }

        /// <inheritdoc />
        public void TunnelStopped(Guid tunnelId, int localPort)
        {
        }

        /// <inheritdoc />
        public void DatabaseMigrated(int fromVersion, int toVersion)
        {
        }

        /// <inheritdoc />
        public void DatabaseCorruptionRecovered(string preservedPath)
        {
        }

        /// <inheritdoc />
        public void PlatformActionPerformed(Guid connectionId, string action)
        {
        }

        /// <inheritdoc />
        public void WorkCompleted(Guid connectionId, RemoteWork work, TimeSpan elapsed)
        {
        }
    }

    [Fact]
    public async Task Ante_una_base_corrupta_no_lanza_excepcion()
    {
        // No poder abrir la base no debe impedir arrancar la aplicacion.
        using var db = new TempDatabase();
        await File.WriteAllTextAsync(db.Paths.DatabasePath, "basura");

        var exception = await Record.ExceptionAsync(
            () => db.CreateInitializer().InitializeAsync());

        Assert.Null(exception);
    }

    [Fact]
    public async Task El_protocolo_Web_es_un_valor_valido_en_el_esquema()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO connections (id, name, protocol, host, created_at, updated_at)
            VALUES ('x', 'Panel', 'Web', 'https://panel.local', '2026-08-24', '2026-08-24');
            """;

        var filas = cmd.ExecuteNonQuery();

        Assert.Equal(1, filas);
    }

    [Fact]
    public async Task Un_protocolo_desconocido_se_rechaza()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO connections (id, name, protocol, host, created_at, updated_at)
            VALUES ('y', 'X', 'Telnet', 'h', '2026-08-24', '2026-08-24');
            """;

        Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
    }

    [Fact]
    public async Task Un_puerto_nulo_se_acepta_porque_significa_heredar()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO connections (id, name, protocol, host, port, created_at, updated_at)
            VALUES ('z', 'Servidor', 'Ssh', 'h', NULL, '2026-08-24', '2026-08-24');
            """;

        Assert.Equal(1, cmd.ExecuteNonQuery());
    }

    [Fact]
    public async Task Un_puerto_fuera_de_rango_se_rechaza()
    {
        using var db = new TempDatabase();
        await db.CreateInitializer().InitializeAsync();

        using var connection = db.Factory.Create();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO connections (id, name, protocol, host, port, created_at, updated_at)
            VALUES ('w', 'Servidor', 'Ssh', 'h', 70000, '2026-08-24', '2026-08-24');
            """;

        Assert.Throws<SqliteException>(() => cmd.ExecuteNonQuery());
    }
}
