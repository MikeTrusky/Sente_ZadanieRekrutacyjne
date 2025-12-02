using System;
using System.IO;
using FirebirdSql.Data.FirebirdClient;
using System.Text.Json;

namespace DbMetaTool
{
    public static class Program
    {
        // Przykładowe wywołania:
        // DbMetaTool build-db --db-dir "C:\db\fb5" --scripts-dir "C:\scripts"
        // DbMetaTool export-scripts --connection-string "..." --output-dir "C:\out"
        // DbMetaTool update-db --connection-string "..." --scripts-dir "C:\scripts"
        public static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Console.WriteLine("Użycie:");                
                Console.WriteLine("  build-db --db-dir <ścieżka> --scripts-dir <ścieżka>");
                Console.WriteLine("  export-scripts --connection-string <connStr> --output-dir <ścieżka>");
                Console.WriteLine("  update-db --connection-string <connStr> --scripts-dir <ścieżka>");
                return 1;
            }

            try
            {
                var command = args[0].ToLowerInvariant();

                switch (command)
                {
                    case "build-db":
                        {
                            string dbDir = GetArgValue(args, "--db-dir");
                            string scriptsDir = GetArgValue(args, "--scripts-dir");

                            BuildDatabase(dbDir, scriptsDir);
                            Console.WriteLine("Baza danych została zbudowana pomyślnie.");
                            return 0;
                        }

                    case "export-scripts":
                        {
                            string connStr = GetArgValue(args, "--connection-string");
                            string outputDir = GetArgValue(args, "--output-dir");

                            ExportScripts(connStr, outputDir);
                            Console.WriteLine("Skrypty zostały wyeksportowane pomyślnie.");
                            return 0;
                        }

                    case "update-db":
                        {
                            string connStr = GetArgValue(args, "--connection-string");
                            string scriptsDir = GetArgValue(args, "--scripts-dir");

                            UpdateDatabase(connStr, scriptsDir);
                            Console.WriteLine("Baza danych została zaktualizowana pomyślnie.");
                            return 0;
                        }

                    default:
                        Console.WriteLine($"Nieznane polecenie: {command}");
                        return 1;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Błąd: " + ex.Message);
                return -1;
            }
        }

        private static string GetArgValue(string[] args, string name)
        {
            int idx = Array.IndexOf(args, name);
            if (idx == -1 || idx + 1 >= args.Length)
                throw new ArgumentException($"Brak wymaganego parametru {name}");
            return args[idx + 1];
        }

        /// <summary>
        /// Buduje nową bazę danych Firebird 5.0 na podstawie skryptów.
        /// </summary>
        public static void BuildDatabase(string databaseDirectory, string scriptsDirectory)
        {
            string? folder = Path.GetDirectoryName(databaseDirectory);
            if (folder == null)
            {
                Console.WriteLine("Coś nie tak ze ścieżką bazy");
                throw new Exception("Wrong databaseDirectory value");
            }

            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }

            if (!databaseDirectory.EndsWith(".fdb", StringComparison.OrdinalIgnoreCase))
            {
                databaseDirectory += ".fdb";
            }

            var builder = new FbConnectionStringBuilder
            {
                Database = databaseDirectory,
                UserID = "SYSDBA",
                Password = "masterkey",
                ServerType = FbServerType.Default,
                DataSource = "localhost"
            }.ToString();

            try
            {
                if (File.Exists(databaseDirectory))
                {
                    Console.WriteLine("Usunięcie starej wersji bazy");
                    FbConnection.ClearAllPools();
                    File.Delete(databaseDirectory);
                }

                FbConnection.CreateDatabase(builder);
                Console.WriteLine("Pusta baza została utworzona!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Błąd w trakcie tworzenia bazy: {ex.Message}");
                throw;
            }
            
            var errorLog = new List<string>();
            int successCount = 0;

            try
            {
                using var conn = new FbConnection(builder);
                conn.Open();

                Console.WriteLine("Rozpoczęcie wczytywania");

                ImportDomains(conn, scriptsDirectory, ref successCount, errorLog);
                ImportTables(conn, scriptsDirectory, ref successCount, errorLog);
                ImportProcedures(conn, scriptsDirectory, ref successCount, errorLog);

                Console.WriteLine("Budowanie bazy zakończone sukcesem!");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Błąd podczas strukturyzacji bazy: {ex.Message}");
                throw;
            }

            Console.WriteLine();
            Console.WriteLine("==========================================");
            Console.WriteLine("RAPORT KOŃCOWY BUDOWANIA BAZY");
            Console.WriteLine("==========================================");
            Console.WriteLine($"Status: {(errorLog.Count == 0 ? "SUKCES" : "OSTRZEŻENIA")}");
            Console.WriteLine($"Pomyślnie utworzono obiektów: {successCount}");
            Console.WriteLine($"Liczba błędów: {errorLog.Count}");
            Console.WriteLine("------------------------------------------");

            if (errorLog.Count > 0)
            {
                Console.WriteLine("Szczegóły błędów:");
                foreach (var err in errorLog)
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($" - {err}");
                    Console.ResetColor();
                }
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("Baza danych została zbudowana bezbłędnie.");
                Console.ResetColor();
            }
            Console.WriteLine("==========================================");
        }

        private static void ImportDomains(FbConnection conn, string dir, ref int successCount, List<string> errors)
        {
            string path = Path.Combine(dir, "domains.json");
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            var domains = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json);
            if (domains == null) return;

            foreach (var d in domains)
            {
                string name = d["Name"].ToString()?.Trim() ?? "";
                int typeCode = int.TryParse(d["Type"]?.ToString(), out int type_val) ? type_val : 0;
                int length = int.TryParse(d["Length"].ToString(), out int lenght_val) ? lenght_val : 0;
                int charLength = int.TryParse(d["CharLength"].ToString(), out int char_length_val) ? char_length_val : 0;
                int scale = int.TryParse(d["Scale"].ToString(), out int scale_val) ? scale_val : 0;
                int subType = int.TryParse(d["SubType"].ToString(), out int sub_val) ? sub_val : 0;

                string sqlType = DbHelpers.ConvertFbTypeToSql(typeCode, length, charLength, scale, subType);

                string sql = $"CREATE DOMAIN {name} AS {sqlType};";
                if (DbHelpers.ExecuteSql(conn, sql, out string errorMsg))
                {
                    successCount++;
                }
                else
                {
                    errors.Add($"DOMENA '{name}': {errorMsg}");
                }
            }
            Console.WriteLine($"Zaimportowano domen: {domains?.Count ?? 0}");
        }

        private static void ImportTables(FbConnection conn, string dir, ref int successCount, List<string> errors)
        {
            string path = Path.Combine(dir, "tables.json");
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);

            foreach (var tableElement in doc.RootElement.EnumerateArray())
            {
                string tableName = tableElement.GetProperty("TableName").GetString() ?? "UNKNOWN_TABLE";
                var columns = tableElement.GetProperty("Columns");

                var colDefinitions = new List<string>();

                foreach (var col in columns.EnumerateArray())
                {
                    string colName = col.GetProperty("Name").GetString() ?? "UNKOWN_COL";
                    bool nullable = col.GetProperty("Nullable").GetBoolean();

                    string dataTypeSql;

                    if (col.TryGetProperty("DomainName", out var domainProp) && domainProp.ValueKind == JsonValueKind.String)
                    {
                        dataTypeSql = domainProp.GetString()!;
                    }
                    else
                    {
                        int typeCode = col.GetProperty("Type").GetInt32();
                        int length = col.GetProperty("Length").GetInt32();

                        int charLength = 0;
                        if (col.TryGetProperty("CharLength", out var clProp)) charLength = clProp.GetInt32();

                        int scale = 0;
                        if (col.TryGetProperty("Scale", out var sProp)) scale = sProp.GetInt32();

                        int subType = 0;
                        if (col.TryGetProperty("SubType", out var stProp)) subType = stProp.GetInt32();

                        dataTypeSql = DbHelpers.ConvertFbTypeToSql(typeCode, length, charLength, scale, subType);
                    }

                    string nullDef = nullable ? "" : "NOT NULL";
                    colDefinitions.Add($"{colName} {dataTypeSql} {nullDef}");
                }

                string sql = $"CREATE TABLE {tableName} (\n  {string.Join(",\n  ", colDefinitions)}\n);";
                if (DbHelpers.ExecuteSql(conn, sql, out string errorMsg))
                {
                    successCount++;
                }
                else
                {
                    errors.Add($"TABELA '{tableName}': {errorMsg}");
                }
            }
            Console.WriteLine("Zaimportowano tabele.");
        }

        private static void ImportProcedures(FbConnection conn, string dir, ref int successCount, List<string> errors)
        {
            string path = Path.Combine(dir, "procedures.json");
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);

            foreach (var procElement in doc.RootElement.EnumerateArray())
            {
                string name = procElement.GetProperty("Name").GetString() ?? "";
                string body = procElement.GetProperty("Source").GetString() ?? "";

                var inputs = new List<string>();
                var outputs = new List<string>();

                if (procElement.TryGetProperty("Parameters", out var paramsElement))
                {
                    foreach (var p in paramsElement.EnumerateArray())
                    {
                        string pName = p.GetProperty("Name").GetString() ?? "";
                        int pType = p.GetProperty("ParamType").GetInt32();

                        int typeCode = p.GetProperty("DataType").GetInt32();
                        int length = p.GetProperty("Length").GetInt32();
                        int charLength = p.GetProperty("CharLength").GetInt32();
                        int scale = p.GetProperty("Scale").GetInt32();
                        int subType = p.GetProperty("SubType").GetInt32();

                        string sqlDataType = DbHelpers.ConvertFbTypeToSql(typeCode, length, charLength, scale, subType);
                        string paramDef = $"{pName} {sqlDataType}";

                        if (pType == 0) inputs.Add(paramDef);
                        else outputs.Add(paramDef);
                    }
                }

                string sqlInputs = inputs.Count > 0 ? $"({string.Join(", ", inputs)})" : "";
                string sqlOutputs = outputs.Count > 0 ? $"RETURNS ({string.Join(", ", outputs)})" : "";

                string sql = $"CREATE PROCEDURE {name} {sqlInputs} \n{sqlOutputs} \nAS\n{body}";

                if (DbHelpers.ExecuteSql(conn, sql, out string errorMsg))
                {
                    successCount++;
                }
                else
                {
                    errors.Add($"PROCEDURA '{name}': {errorMsg}");
                }
            }
        }

        /// <summary>
        /// Generuje skrypty metadanych z istniejącej bazy danych Firebird 5.0.
        /// </summary>
        public static void ExportScripts(string connectionString, string outputDirectory)
        {
            if (!Directory.Exists(outputDirectory))
                Directory.CreateDirectory(outputDirectory);

            var builder = new FbConnectionStringBuilder(connectionString);
            if (string.IsNullOrEmpty(builder.DataSource)) builder.DataSource = "localhost";
            builder.ServerType = FbServerType.Default;

            using var conn = new FbConnection(builder.ToString());
            conn.Open();

            ExportDomains(conn, outputDirectory);
            ExportTables(conn, outputDirectory);
            ExportProcedures(conn, outputDirectory);

            Console.WriteLine($"Eksport zakończony. Pliki w: {outputDirectory}");
        }

        /// <summary>
        /// Aktualizuje istniejącą bazę danych Firebird 5.0 na podstawie skryptów.
        /// </summary>
        public static void UpdateDatabase(string connectionString, string scriptsDirectory)
        {
            var builder = new FbConnectionStringBuilder(connectionString);
            if (string.IsNullOrEmpty(builder.DataSource)) builder.DataSource = "localhost";
            if (builder.ServerType == FbServerType.Default && builder.Port == 0) builder.Port = 3050;
            if (string.IsNullOrEmpty(builder.Charset)) builder.Charset = "UTF8";

            var errorLog = new List<string>();
            int successCount = 0;
            int skipCount = 0;

            Console.WriteLine("Rozpoczynam aktualizację bazy danych...");

            try
            {
                using var conn = new FbConnection(builder.ToString());
                conn.Open();

                var existingDomains = GetExistingDomains(conn);
                var existingTables = GetExistingTablesWithColumns(conn);

                UpdateDomains(conn, scriptsDirectory, existingDomains, ref successCount, ref skipCount, errorLog);
                UpdateTables(conn, scriptsDirectory, existingTables, ref successCount, ref skipCount, errorLog);
                UpdateProcedures(conn, scriptsDirectory, ref successCount, errorLog);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"KRYTYCZNY BŁĄD POŁĄCZENIA: {ex.Message}");
                throw;
            }

            Console.WriteLine();
            Console.WriteLine("==========================================");
            Console.WriteLine("RAPORT KOŃCOWY AKTUALIZACJI");
            Console.WriteLine("==========================================");
            Console.WriteLine($"Status: {(errorLog.Count == 0 ? "SUKCES" : "OSTRZEŻENIA")}");
            Console.WriteLine($"Wykonanych zmian (Create/Alter): {successCount}");
            Console.WriteLine($"Pominiętych obiektów (bez zmian): {skipCount}");
            Console.WriteLine($"Liczba błędów: {errorLog.Count}");
            Console.WriteLine("------------------------------------------");

            if (errorLog.Count > 0)
            {
                foreach (var err in errorLog) Console.WriteLine($"[!] {err}");
            }
            else
            {
                Console.WriteLine("Aktualizacja zakończona pomyślnie.");
            }
            Console.WriteLine("==========================================");
        }

        private static void ExportDomains(FbConnection conn, string outputDir)
        {
            var domains = new List<Dictionary<string, object>>();

            using var cmd = new FbCommand(@"
                SELECT RDB$FIELD_NAME, RDB$FIELD_TYPE, RDB$FIELD_LENGTH, RDB$CHARACTER_LENGTH, RDB$FIELD_SCALE, RDB$FIELD_SUB_TYPE
                FROM RDB$FIELDS
                WHERE RDB$SYSTEM_FLAG=0 AND RDB$FIELD_NAME NOT LIKE 'RDB$%'
                ORDER BY RDB$FIELD_NAME", conn);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var dom = new Dictionary<string, object>
                {
                    ["Name"] = (reader["RDB$FIELD_NAME"] as string ?? "").Trim(),
                    ["Type"] = reader["RDB$FIELD_TYPE"],
                    ["Length"] = reader["RDB$FIELD_LENGTH"],
                    ["CharLength"] = reader["RDB$CHARACTER_LENGTH"] != DBNull.Value ? reader["RDB$CHARACTER_LENGTH"] : 0,
                    ["Scale"] = reader["RDB$FIELD_SCALE"],
                    ["SubType"] = reader["RDB$FIELD_SUB_TYPE"]
                };
                domains.Add(dom);
            }

            var json = JsonSerializer.Serialize(domains, JsonOptions);
            File.WriteAllText(Path.Combine(outputDir, "domains.json"), json);
        }

        private static void ExportTables(FbConnection conn, string outputDir)
        {
            var tables = new List<Dictionary<string, object>>();

            using var cmdTables = new FbCommand(@"
                SELECT RDB$RELATION_NAME
                FROM RDB$RELATIONS
                WHERE RDB$SYSTEM_FLAG = 0 AND RDB$VIEW_BLR IS NULL
                ORDER BY RDB$RELATION_NAME", conn);

            using var readerTables = cmdTables.ExecuteReader();
            while (readerTables.Read())
            {
                string tableName = (readerTables["RDB$RELATION_NAME"] as string ?? "").Trim();

                var columns = new List<Dictionary<string, object>>();
                using var cmdCols = new FbCommand(@"
                    SELECT rf.RDB$FIELD_NAME, rf.RDB$FIELD_SOURCE, rf.RDB$NULL_FLAG, f.RDB$FIELD_TYPE, f.RDB$FIELD_LENGTH, 
                        f.RDB$CHARACTER_LENGTH, f.RDB$FIELD_SCALE, f.RDB$FIELD_SUB_TYPE
                    FROM RDB$RELATION_FIELDS rf
                    JOIN RDB$FIELDS f ON rf.RDB$FIELD_SOURCE = f.RDB$FIELD_NAME
                    WHERE rf.RDB$RELATION_NAME = @TableName
                    ORDER BY rf.RDB$FIELD_POSITION", conn);

                cmdCols.Parameters.AddWithValue("@TableName", tableName);

                using var readerCols = cmdCols.ExecuteReader();
                while (readerCols.Read())
                {
                    string sourceDomain = (readerCols["RDB$FIELD_SOURCE"] as string ?? "").Trim();
                    bool isUserDomain = !sourceDomain.StartsWith("RDB$");

                    var colDef = new Dictionary<string, object>
                    {
                        ["Name"] = (readerCols["RDB$FIELD_NAME"] as string ?? "").Trim(),
                        ["Nullable"] = readerCols["RDB$NULL_FLAG"] != DBNull.Value
                    };

                    if (isUserDomain)
                    {
                        colDef["DomainName"] = sourceDomain;
                    }
                    else
                    {
                        colDef["Type"] = readerCols["RDB$FIELD_TYPE"];
                        colDef["Length"] = readerCols["RDB$FIELD_LENGTH"];
                        colDef["CharLength"] = readerCols["RDB$CHARACTER_LENGTH"] != DBNull.Value ? readerCols["RDB$CHARACTER_LENGTH"] : 0;
                        colDef["Scale"] = readerCols["RDB$FIELD_SCALE"] != DBNull.Value ? readerCols["RDB$FIELD_SCALE"] : 0;
                        colDef["SubType"] = readerCols["RDB$FIELD_SUB_TYPE"] != DBNull.Value ? readerCols["RDB$FIELD_SUB_TYPE"] : 0;
                    }
                    columns.Add(colDef);
                }

                tables.Add(new Dictionary<string, object>
                {
                    ["TableName"] = tableName,
                    ["Columns"] = columns
                });
            }

            var jsonTables = JsonSerializer.Serialize(tables, JsonOptions);
            File.WriteAllText(Path.Combine(outputDir, "tables.json"), jsonTables);
        }

        private static void ExportProcedures(FbConnection conn, string outputDir)
        {
            var procedures = new List<Dictionary<string, object>>();

            using var cmd = new FbCommand(@"
                SELECT RDB$PROCEDURE_NAME, RDB$PROCEDURE_SOURCE
                FROM RDB$PROCEDURES
                WHERE RDB$SYSTEM_FLAG = 0
                ORDER BY RDB$PROCEDURE_NAME", conn);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string procName = (reader["RDB$PROCEDURE_NAME"] as string ?? "").Trim();
                string source = (reader["RDB$PROCEDURE_SOURCE"] as string ?? "").Trim();

                var parameters = new List<Dictionary<string, object>>();

                using var cmdParams = new FbCommand(@"
                    SELECT P.RDB$PARAMETER_NAME, P.RDB$PARAMETER_TYPE, 
                    F.RDB$FIELD_TYPE, F.RDB$FIELD_LENGTH, F.RDB$CHARACTER_LENGTH, F.RDB$FIELD_SCALE, F.RDB$FIELD_SUB_TYPE
                    FROM RDB$PROCEDURE_PARAMETERS P
                    JOIN RDB$FIELDS F ON P.RDB$FIELD_SOURCE = F.RDB$FIELD_NAME
                    WHERE P.RDB$PROCEDURE_NAME = @ProcName
                    ORDER BY P.RDB$PARAMETER_TYPE, P.RDB$PARAMETER_NUMBER", conn);

                cmdParams.Parameters.AddWithValue("@ProcName", procName);

                using var readerParams = cmdParams.ExecuteReader();
                while (readerParams.Read())
                {
                    parameters.Add(new Dictionary<string, object>
                    {
                        ["Name"] = (readerParams["RDB$PARAMETER_NAME"] as string ?? "").Trim(),
                        ["ParamType"] = readerParams["RDB$PARAMETER_TYPE"],
                        ["DataType"] = readerParams["RDB$FIELD_TYPE"],
                        ["Length"] = readerParams["RDB$FIELD_LENGTH"],
                        ["CharLength"] = readerParams["RDB$CHARACTER_LENGTH"] != DBNull.Value ? readerParams["RDB$CHARACTER_LENGTH"] : 0,
                        ["Scale"] = readerParams["RDB$FIELD_SCALE"],
                        ["SubType"] = readerParams["RDB$FIELD_SUB_TYPE"]
                    });
                }

                procedures.Add(new Dictionary<string, object>
                {
                    ["Name"] = procName,
                    ["Source"] = source,
                    ["Parameters"] = parameters
                });
            }

            var json = JsonSerializer.Serialize(procedures, JsonOptions);
            File.WriteAllText(Path.Combine(outputDir, "procedures.json"), json);
        }

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true
        };

        private static HashSet<string> GetExistingDomains(FbConnection conn)
        {
            var set = new HashSet<string>();
            using var cmd = new FbCommand("SELECT RDB$FIELD_NAME FROM RDB$FIELDS WHERE RDB$SYSTEM_FLAG = 0", conn);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                set.Add(reader.GetString(0).Trim());
            }
            return set;
        }

        private static Dictionary<string, HashSet<string>> GetExistingTablesWithColumns(FbConnection conn)
        {
            var result = new Dictionary<string, HashSet<string>>();

            using var cmdTables = new FbCommand("SELECT RDB$RELATION_NAME FROM RDB$RELATIONS WHERE RDB$SYSTEM_FLAG = 0 AND RDB$VIEW_BLR IS NULL", conn);
            using var reader = cmdTables.ExecuteReader();
            while (reader.Read())
            {
                result[reader.GetString(0).Trim()] = [];
            }

            using var cmdCols = new FbCommand("SELECT RDB$RELATION_NAME, RDB$FIELD_NAME FROM RDB$RELATION_FIELDS WHERE RDB$SYSTEM_FLAG = 0", conn);
            using var readerCols = cmdCols.ExecuteReader();
            while (readerCols.Read())
            {
                string tbl = readerCols.GetString(0).Trim();
                string col = readerCols.GetString(1).Trim();
                if (result.TryGetValue(tbl, out HashSet<string>? value))
                {
                    value.Add(col);
                }
            }
            return result;
        }

        private static void UpdateDomains(FbConnection conn, string dir, HashSet<string> existingDomains,
            ref int success, ref int skipped, List<string> errors)
        {
            string path = Path.Combine(dir, "domains.json");
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            var domains = JsonSerializer.Deserialize<List<Dictionary<string, object>>>(json);
            if (domains == null) return;

            foreach (var d in domains)
            {
                string name = d["Name"].ToString()?.Trim() ?? "";
                if (string.IsNullOrEmpty(name)) continue;

                if (existingDomains.Contains(name))
                {
                    skipped++;
                    continue;
                }

                int typeCode = int.Parse(d["Type"].ToString()!);
                int length = int.Parse(d["Length"].ToString()!);
                int charLength = int.Parse(d["CharLength"].ToString()!);
                int scale = int.Parse(d["Scale"].ToString()!);
                int subType = int.Parse(d["SubType"].ToString()!);

                string sqlType = DbHelpers.ConvertFbTypeToSql(typeCode, length, charLength, scale, subType);
                string sql = $"CREATE DOMAIN {name} AS {sqlType};";

                if (DbHelpers.ExecuteSql(conn, sql, out string err)) success++;
                else errors.Add($"DOMENA ADD '{name}': {err}");
            }
        }

        private static void UpdateTables(FbConnection conn, string dir, Dictionary<string, HashSet<string>> existingTables,
            ref int success, ref int skipped, List<string> errors)
        {
            string path = Path.Combine(dir, "tables.json");
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);

            foreach (var tableElement in doc.RootElement.EnumerateArray())
            {
                string tableName = tableElement.GetProperty("TableName").GetString() ?? "UNKNOWN";
                var columnsJson = tableElement.GetProperty("Columns");

                bool tableExists = existingTables.ContainsKey(tableName);

                if (!tableExists)
                {
                    var colDefs = new List<string>();
                    foreach (var col in columnsJson.EnumerateArray())
                    {
                        colDefs.Add(BuildColumnDef(col));
                    }
                    string sql = $"CREATE TABLE {tableName} (\n  {string.Join(",\n  ", colDefs)}\n);";

                    if (DbHelpers.ExecuteSql(conn, sql, out string err)) success++;
                    else errors.Add($"TABELA CREATE '{tableName}': {err}");
                }
                else
                {
                    var existingCols = existingTables[tableName];
                    bool anyChange = false;

                    foreach (var col in columnsJson.EnumerateArray())
                    {
                        string colName = col.GetProperty("Name").GetString() ?? "UNK";

                        if (existingCols.Contains(colName)) continue;

                        string colDef = BuildColumnDef(col);
                        string sql = $"ALTER TABLE {tableName} ADD {colDef}";

                        if (DbHelpers.ExecuteSql(conn, sql, out string err))
                        {
                            success++;
                            anyChange = true;
                            Console.WriteLine($"  -> Dodano kolumnę {colName} do tabeli {tableName}");
                        }
                        else
                        {
                            errors.Add($"TABELA ALTER '{tableName}' (kolumna {colName}): {err}");
                        }
                    }
                    if (!anyChange) skipped++;
                }
            }
        }

        private static string BuildColumnDef(JsonElement col)
        {
            string colName = col.GetProperty("Name").GetString() ?? "UNK";
            bool nullable = false;
            if (col.TryGetProperty("Nullable", out var nullProp))
                nullable = nullProp.ValueKind == JsonValueKind.True;

            string dataTypeSql;
            if (col.TryGetProperty("DomainName", out var domainProp) && domainProp.ValueKind == JsonValueKind.String)
            {
                dataTypeSql = domainProp.GetString()!;
            }
            else
            {
                int typeCode = col.GetProperty("Type").GetInt32();
                int length = col.GetProperty("Length").GetInt32();
                int charLength = 0;
                if (col.TryGetProperty("CharLength", out var clProp) && clProp.ValueKind == JsonValueKind.Number)
                    charLength = clProp.GetInt32();
                int scale = 0;
                if (col.TryGetProperty("Scale", out var sProp) && sProp.ValueKind == JsonValueKind.Number)
                    scale = sProp.GetInt32();

                int subType = 0;
                if (col.TryGetProperty("SubType", out var stProp) && stProp.ValueKind == JsonValueKind.Number)
                    subType = stProp.GetInt32();

                dataTypeSql = DbHelpers.ConvertFbTypeToSql(typeCode, length, charLength, scale, subType);
            }

            string nullDef = nullable ? "" : "NOT NULL";
            return $"{colName} {dataTypeSql} {nullDef}";
        }

        private static void UpdateProcedures(FbConnection conn, string dir, ref int success, List<string> errors)
        {
            string path = Path.Combine(dir, "procedures.json");
            if (!File.Exists(path)) return;

            var json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);

            foreach (var procElement in doc.RootElement.EnumerateArray())
            {
                string name = procElement.GetProperty("Name").GetString() ?? "";
                string body = procElement.GetProperty("Source").GetString() ?? "";

                var inputs = new List<string>();
                var outputs = new List<string>();

                if (procElement.TryGetProperty("Parameters", out var paramsElement))
                {
                    foreach (var p in paramsElement.EnumerateArray())
                    {
                        string pName = p.GetProperty("Name").GetString() ?? "";
                        int pType = p.GetProperty("ParamType").GetInt32();

                        int typeCode = p.GetProperty("DataType").GetInt32();
                        int length = p.GetProperty("Length").GetInt32();
                        int charLength = p.GetProperty("CharLength").GetInt32();
                        int scale = p.GetProperty("Scale").GetInt32();
                        int subType = p.GetProperty("SubType").GetInt32();

                        string sqlDataType = DbHelpers.ConvertFbTypeToSql(typeCode, length, charLength, scale, subType);
                        string paramDef = $"{pName} {sqlDataType}";

                        if (pType == 0) inputs.Add(paramDef);
                        else outputs.Add(paramDef);
                    }
                }

                string sqlInputs = inputs.Count > 0 ? $"({string.Join(", ", inputs)})" : "";
                string sqlOutputs = outputs.Count > 0 ? $"RETURNS ({string.Join(", ", outputs)})" : "";

                string sql = $"CREATE OR ALTER PROCEDURE {name} {sqlInputs} \n{sqlOutputs} \nAS\n{body}";

                if (DbHelpers.ExecuteSql(conn, sql, out string err)) success++;
                else errors.Add($"PROCEDURA UPDATE '{name}': {err}");
            }
        }
    }
}
