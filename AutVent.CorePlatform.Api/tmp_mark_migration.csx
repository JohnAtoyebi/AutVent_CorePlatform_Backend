using var conn = new Npgsql.NpgsqlConnection("Host=localhost;Port=5432;Database=autvent_coreplatform_new_1;Username=postgres;Password=0000;SSL Mode=Disable");
await conn.OpenAsync();
await using var cmd = conn.CreateCommand();
cmd.CommandText = @"INSERT INTO ""__EFMigrationsHistory"" (""MigrationId"", ""ProductVersion"")
SELECT '20261203210308_AddBusinessModulesAndAccessForce', '9.0.8'
WHERE NOT EXISTS (
  SELECT 1 FROM ""__EFMigrationsHistory"" WHERE ""MigrationId"" = '20261203210308_AddBusinessModulesAndAccessForce'
);";
var n = await cmd.ExecuteNonQueryAsync();
Console.WriteLine($"rows={n}");
