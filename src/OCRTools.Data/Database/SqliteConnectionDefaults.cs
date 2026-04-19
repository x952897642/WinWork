using System.Data;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;

namespace OCRTools.Data.Database;

/// <summary>打开 SQLite 连接后的统一设置（外键、sqlite-vec）。</summary>
internal static class SqliteConnectionDefaults
{
    internal static void Apply(SqliteConnection connection)
    {
        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException("Connection must be open.");
        }

        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys=ON;";
        cmd.ExecuteNonQuery();

        TryLoadSqliteVec(connection);
    }

    internal static async Task ApplyAsync(SqliteConnection connection, CancellationToken cancellationToken = default)
    {
        if (connection.State != ConnectionState.Open)
        {
            throw new InvalidOperationException("Connection must be open.");
        }

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA foreign_keys=ON;";
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);

        TryLoadSqliteVec(connection);
    }

    /// <summary>仅加载 sqlite-vec（用于尚未执行外键 PRAGMA 的路径，如迁移入口）。</summary>
    internal static void TryLoadSqliteVec(SqliteConnection connection)
    {
        if (connection.State != ConnectionState.Open)
        {
            return;
        }

        var path = ResolveVec0LibraryPath();
        if (path is null)
        {
            return;
        }

        try
        {
            connection.LoadExtension(path);
        }
        catch
        {
            // 与嵌入 e_sqlite3 版本不匹配、或平台无预编译 vec0 时允许继续（当前业务 SQL 不依赖向量）。
        }
    }

    private static string? ResolveVec0LibraryPath()
    {
        var baseDir = AppContext.BaseDirectory;
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            return null;
        }

        baseDir = Path.TrimEndingDirectorySeparator(baseDir);

        var ridRelative = RidRelativeVec0Path();
        if (ridRelative is not null)
        {
            var p = Path.Combine(baseDir, ridRelative);
            if (File.Exists(p))
            {
                return p;
            }
        }

        if (OperatingSystem.IsWindows())
        {
            var flat = Path.Combine(baseDir, "vec0.dll");
            if (File.Exists(flat))
            {
                return flat;
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            var flat = Path.Combine(baseDir, "vec0.dylib");
            if (File.Exists(flat))
            {
                return flat;
            }
        }
        else if (OperatingSystem.IsLinux())
        {
            var flat = Path.Combine(baseDir, "vec0.so");
            if (File.Exists(flat))
            {
                return flat;
            }
        }

        return null;
    }

    private static string? RidRelativeVec0Path()
    {
        if (OperatingSystem.IsWindows())
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => Path.Combine("runtimes", "win-x64", "native", "vec0.dll"),
                Architecture.X86 => Path.Combine("runtimes", "win-x86", "native", "vec0.dll"),
                _ => null,
            };
        }

        if (OperatingSystem.IsMacOS())
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => Path.Combine("runtimes", "osx-arm64", "native", "vec0.dylib"),
                Architecture.X64 => Path.Combine("runtimes", "osx-x64", "native", "vec0.dylib"),
                _ => null,
            };
        }

        if (OperatingSystem.IsLinux())
        {
            return RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.Arm64 => Path.Combine("runtimes", "linux-arm64", "native", "vec0.so"),
                Architecture.X64 => Path.Combine("runtimes", "linux-x64", "native", "vec0.so"),
                _ => null,
            };
        }

        return null;
    }
}
