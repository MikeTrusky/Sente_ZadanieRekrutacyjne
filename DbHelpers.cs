using FirebirdSql.Data.FirebirdClient;

namespace DbMetaTool
{
    public static class DbHelpers
    {
        public static string ConvertFbTypeToSql(int type, int byteLength, int charLength, int scale, int subType)
        {
            return type switch
            {
                7 => "SMALLINT",
                8 => "INTEGER",
                10 => "FLOAT",
                12 => "DATE",
                13 => "TIME",
                14 => $"CHAR({(charLength > 0 ? charLength : byteLength)})",
                16 => (subType == 1 || subType == 2) ? $"DECIMAL(18, {-scale})" : "BIGINT",
                27 => "DOUBLE PRECISION",
                35 => "TIMESTAMP",
                37 => $"VARCHAR({(charLength > 0 ? charLength : byteLength)})",
                261 => "BLOB SUB_TYPE TEXT",
                _ => "INTEGER"
            };
        }

        public static bool ExecuteSql(FbConnection conn, string sql, out string errorMsg)
        {
            using var cmd = new FbCommand(sql, conn);
            try
            {
                cmd.ExecuteNonQuery();
                errorMsg = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BŁĄD] {ex.Message}");

                errorMsg = ex.Message;
                return false;
            }
        }
    }
}