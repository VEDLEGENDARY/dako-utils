using System;
using System.Collections.Generic;
using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace Dako;

internal sealed record IslandAgentActivity(string Name, bool Running, DateTime? LastSessionUpdate);
internal sealed record IslandAgentTurn(DateTime StartedUtc, DateTime LastActivityUtc, string Provider = "Codex");

internal static class IslandAgents
{
    private enum Harness { Codex, Copilot, Claude }
    internal static readonly TimeSpan LiveIdle = TimeSpan.FromMinutes(10);
    private const int MaximumTailBytes = 256 * 1024;
    private const int MaximumLiveFiles = 16;
    private static readonly object TailGate = new();
    private static readonly LruCache<(string Path, Harness Harness), Tail> Tails = new(96);
    private sealed class Tail
    {
        internal DateTime Created;
        internal DateTime Written;
        internal long Length;
        internal long Offset;
        internal IslandAgentTurn? Active;
        internal string? ActiveId;
        internal bool FinalReply;
    }
    private static readonly (string Label, string[] Names)[] Providers =
    [
        ("Claude", ["claude"]),
        ("Codex", ["codex", "codex-app"]),
        ("OpenCode", ["opencode", "opencode-cli"]),
        ("GitHub Copilot", ["copilot", "github-copilot"])
    ];

    internal static Task<IReadOnlyList<IslandAgentActivity>> ReadAsync(bool showCodexActivity, bool showClaudeActivity,
        bool showCopilotActivity, bool showOpenCodeActivity) => Task.Run<IReadOnlyList<IslandAgentActivity>>(() =>
    {
        var names = ProcessNames();
        var now = DateTime.Now;
        var lastCodexUpdate = showCodexActivity ? LatestCodexSession(AgentHome("CODEX_HOME", ".codex"), now) : null;
        var lastClaudeUpdate = showClaudeActivity ? LatestClaudeSession(AgentHome("CLAUDE_CONFIG_DIR", ".claude"), now) : null;
        var lastCopilotUpdate = showCopilotActivity ? LatestCopilotSession(AgentHome("COPILOT_HOME", ".copilot"), now) : null;
        var lastOpenCodeUpdate = showOpenCodeActivity ? LatestOpenCodeSession(OpenCodeDatabase(), now) : null;
        return Providers.Select(provider => new IslandAgentActivity(provider.Label, provider.Names.Any(names.Contains),
                provider.Label switch
                {
                    "Codex" => lastCodexUpdate, "Claude" => lastClaudeUpdate,
                    "GitHub Copilot" => lastCopilotUpdate, "OpenCode" => lastOpenCodeUpdate, _ => null
                }))
            .Where(agent => agent.Running || agent.LastSessionUpdate is not null).ToArray();
    });

    private static string AgentHome(string variable, string fallback)
    {
        var configured = Environment.GetEnvironmentVariable(variable);
        return !string.IsNullOrWhiteSpace(configured) && Path.IsPathFullyQualified(configured) ? configured
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), fallback);
    }

    internal static IEnumerable<string> WatchPaths(bool codex, bool copilot, bool claude, bool openCode)
    {
        if (codex) yield return Path.Combine(AgentHome("CODEX_HOME", ".codex"), "sessions");
        if (copilot) yield return Path.Combine(AgentHome("COPILOT_HOME", ".copilot"), "session-state");
        if (claude) yield return Path.Combine(AgentHome("CLAUDE_CONFIG_DIR", ".claude"), "projects");
        if (openCode && OpenCodeDatabase() is { } file && Path.GetDirectoryName(file) is { } folder)
            yield return folder;
    }

    private static string? OpenCodeDatabase()
    {
        var configured = Environment.GetEnvironmentVariable("OPENCODE_DB");
        if (!string.IsNullOrWhiteSpace(configured))
            return Path.IsPathFullyQualified(configured) ? configured : null;
        return Path.Combine(AgentHome("XDG_DATA_HOME", Path.Combine(".local", "share")), "opencode", "opencode.db");
    }

    internal static DateTime? LatestOpenCodeSession(string? path, DateTime localNow)
    {
        if (path is null || !File.Exists(path))
            return null;
        const int readOnly = 1;
        const int row = 100;
        var now = new DateTimeOffset(localNow);
        var opened = sqlite3_open_v2(path, out var database, readOnly, IntPtr.Zero);
        try
        {
            if (opened != 0)
                return null;
            const string query = "SELECT MAX(time_updated) FROM session WHERE time_updated BETWEEN ?1 AND ?2";
            if (sqlite3_prepare_v2(database, query, -1, out var statement, IntPtr.Zero) != 0)
                return null;
            try
            {
                if (sqlite3_bind_int64(statement, 1, now.AddHours(-24).ToUnixTimeMilliseconds()) != 0 ||
                    sqlite3_bind_int64(statement, 2, now.ToUnixTimeMilliseconds()) != 0 || sqlite3_step(statement) != row)
                    return null;
                var timestamp = sqlite3_column_int64(statement, 0);
                return timestamp == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(timestamp).UtcDateTime;
            }
            finally { sqlite3_finalize(statement); }
        }
        finally { if (database != IntPtr.Zero) sqlite3_close(database); }
    }

    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string filename, out IntPtr database, int flags, IntPtr vfs);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int sqlite3_prepare_v2(IntPtr database, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern long sqlite3_column_int64(IntPtr statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int sqlite3_finalize(IntPtr statement);
    [DllImport("winsqlite3.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int sqlite3_close(IntPtr database);

    internal static DateTime? LatestClaudeSession(string root, DateTime localNow) =>
        LatestSessionInSubfolders(Path.Combine(root, "projects"), "*.jsonl", requireGuid: true, localNow);

    internal static DateTime? LatestCopilotSession(string root, DateTime localNow) =>
        LatestSessionInSubfolders(Path.Combine(root, "session-state"), "events.jsonl", requireGuid: false, localNow);

    private static DateTime? LatestSessionInSubfolders(string root, string pattern, bool requireGuid, DateTime localNow)
    {
        var now = localNow.ToUniversalTime();
        var cutoff = now.AddHours(-24);
        var projects = new DirectoryInfo(root);
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        DateTime? latest = null;
        try
        {
            if (!projects.Exists || (projects.Attributes & FileAttributes.ReparsePoint) != 0)
                return null;
            foreach (var project in projects.EnumerateDirectories("*", options))
            {
                try
                {
                    foreach (var file in project.EnumerateFiles(pattern, options))
                    {
                        if (requireGuid && !Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "D", out _))
                            continue;
                        var updated = file.LastWriteTimeUtc;
                        if (updated >= cutoff && updated <= now && (latest is null || updated > latest))
                            latest = updated;
                    }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return latest;
    }

    internal static DateTime? LatestCodexSession(string root, DateTime localNow)
    {
        var now = localNow.ToUniversalTime();
        return CodexFiles(root, localNow).Select(file => file.LastWriteTimeUtc)
            .Where(time => time >= now.AddHours(-24) && time <= now).Select(time => (DateTime?)time).Max();
    }

    internal static Task<IReadOnlyList<IslandAgentTurn>> ReadLiveAsync(bool codex, bool copilot, bool claude, bool openCode) => Task.Run<IReadOnlyList<IslandAgentTurn>>(() =>
    {
        var running = ProcessNames();
        var now = DateTime.Now;
        var codexTurns = codex && (running.Contains("codex") || running.Contains("codex-app"))
            ? LiveCodexTurns(AgentHome("CODEX_HOME", ".codex"), now) : [];
        var copilotTurns = copilot && (running.Contains("copilot") || running.Contains("github-copilot"))
            ? LiveCopilotTurns(AgentHome("COPILOT_HOME", ".copilot"), now) : [];
        var claudeTurns = claude && running.Contains("claude")
            ? LiveClaudeTurns(AgentHome("CLAUDE_CONFIG_DIR", ".claude"), now) : [];
        var openCodeTurns = openCode && (running.Contains("opencode") || running.Contains("opencode-cli"))
            ? LiveOpenCodeTurns(OpenCodeDatabase(), now) : [];
        return codexTurns.Concat(copilotTurns).Concat(claudeTurns).Concat(openCodeTurns).OrderBy(turn => turn.StartedUtc).ToArray();
    });

    internal static IReadOnlyList<IslandAgentTurn> LiveOpenCodeTurns(string? path, DateTime localNow)
    {
        if (path is null || !File.Exists(path))
            return [];
        var now = new DateTimeOffset(localNow);
        var opened = sqlite3_open_v2(path, out var database, 1, IntPtr.Zero);
        try
        {
            if (opened != 0)
                return [];
            bool versionTwo = HasRow("SELECT 1 FROM sqlite_master WHERE type='table' AND name='session_v2'");
            string session = versionTwo ? "session_v2" : "session";
            string messages = versionTwo ? "session_message" : "message";
            string role = versionTwo ? "m.type" : "NULL";
            string root = HasRow($"SELECT 1 FROM pragma_table_info('{session}') WHERE name='parent_id'")
                ? "AND (s.parent_id IS NULL OR s.parent_id = '')" : "";
            var sql = $"""
                SELECT m.session_id, m.id, m.time_created, m.time_updated, {role},
                    CASE WHEN length(m.data) <= 262144 THEN m.data END
                FROM (SELECT rowid AS row_position, * FROM {messages} ORDER BY rowid DESC LIMIT 1024) m
                JOIN {session} s ON s.id = m.session_id
                WHERE m.time_created <= ?2 AND m.time_updated BETWEEN ?1 AND ?2 {root}
                ORDER BY m.time_created, m.row_position
                """;
            if (sqlite3_prepare_v2(database, sql, -1, out var statement, IntPtr.Zero) != 0)
                return [];
            try
            {
                if (sqlite3_bind_int64(statement, 1, now.Subtract(LiveIdle).ToUnixTimeMilliseconds()) != 0 ||
                    sqlite3_bind_int64(statement, 2, now.ToUnixTimeMilliseconds()) != 0)
                    return [];
                var active = new Dictionary<string, (string? Prompt, IslandAgentTurn Turn)>(StringComparer.Ordinal);
                int step;
                while ((step = sqlite3_step(statement)) == 100)
                {
                    if (Column(statement, 0) is not { } sessionId)
                        continue;
                    if (Column(statement, 5) is not { } metadata)
                    {
                        active.Remove(sessionId);
                        continue;
                    }
                    try
                    {
                        using var document = JsonDocument.Parse(metadata);
                        var row = document.RootElement;
                        if (row.ValueKind != JsonValueKind.Object)
                            continue;
                        string? kind = versionTwo ? Column(statement, 4) : String(row, "role");
                        var created = DateTimeOffset.FromUnixTimeMilliseconds(sqlite3_column_int64(statement, 2)).UtcDateTime;
                        var changed = DateTimeOffset.FromUnixTimeMilliseconds(sqlite3_column_int64(statement, 3)).UtcDateTime;
                        if (kind == "user")
                        {
                            active[sessionId] = (Column(statement, 1), new IslandAgentTurn(created, changed, "OpenCode"));
                            continue;
                        }
                        if (!active.TryGetValue(sessionId, out var current))
                            continue;
                        if (kind == "idle")
                        {
                            active.Remove(sessionId);
                            continue;
                        }
                        if (kind == "assistant" && (String(row, "parentID") is not { Length: > 0 } parent || parent == current.Prompt))
                        {
                            string? finish = String(row, "finish");
                            bool completed = row.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.Object &&
                                time.TryGetProperty("completed", out var end) && end.ValueKind == JsonValueKind.Number;
                            bool waitingForTool = finish is "tool-calls" or "unknown" || (versionTwo && LocalTool(row));
                            if ((row.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null) ||
                                (!waitingForTool && (finish is not null || completed)))
                            {
                                active.Remove(sessionId);
                                continue;
                            }
                        }
                        if ((kind is "assistant" or "compaction") && changed > current.Turn.LastActivityUtc)
                            active[sessionId] = (current.Prompt, current.Turn with { LastActivityUtc = changed });
                    }
                    catch (Exception error) when (error is JsonException or ArgumentOutOfRangeException) { }
                }
                return step == 101 ? active.Values.Select(current => current.Turn)
                    .Where(turn => now.UtcDateTime - turn.LastActivityUtc < LiveIdle).OrderBy(turn => turn.StartedUtc).ToArray() : [];
            }
            finally { sqlite3_finalize(statement); }
        }
        finally { if (database != IntPtr.Zero) sqlite3_close(database); }

        bool HasRow(string query)
        {
            if (sqlite3_prepare_v2(database, query, -1, out var statement, IntPtr.Zero) != 0)
                return false;
            try { return sqlite3_step(statement) == 100; }
            finally { sqlite3_finalize(statement); }
        }

        static bool LocalTool(JsonElement row) => row.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array &&
            content.EnumerateArray().Any(part => part.ValueKind == JsonValueKind.Object && String(part, "type") == "tool" &&
                (!part.TryGetProperty("executed", out var executed) || executed.ValueKind != JsonValueKind.True));
    }

    private static string? Column(IntPtr statement, int column) => Marshal.PtrToStringUTF8(sqlite3_column_text(statement, column));

    private static HashSet<string> ProcessNames()
    {
        using var current = Process.GetCurrentProcess();
        var session = current.SessionId;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.SessionId == session)
                        names.Add(process.ProcessName);
                }
                catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }

        return names;
    }

    internal static IReadOnlyList<IslandAgentTurn> LiveCodexTurns(string root, DateTime localNow) =>
        ReadLiveFiles(CodexFiles(root, localNow), localNow, Harness.Codex);

    internal static IReadOnlyList<IslandAgentTurn> LiveCopilotTurns(string root, DateTime localNow) =>
        ReadLiveFiles(SessionFiles(Path.Combine(root, "session-state"), "events.jsonl", requireGuid: false), localNow, Harness.Copilot);

    internal static IReadOnlyList<IslandAgentTurn> LiveClaudeTurns(string root, DateTime localNow) =>
        ReadLiveFiles(SessionFiles(Path.Combine(root, "projects"), "*.jsonl", requireGuid: true), localNow, Harness.Claude);

    private static IEnumerable<FileInfo> SessionFiles(string root, string pattern, bool requireGuid)
    {
        var files = new List<FileInfo>();
        var folder = new DirectoryInfo(root);
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        try
        {
            if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) == 0)
                foreach (var session in folder.EnumerateDirectories("*", options))
                {
                    try
                    {
                        foreach (var log in session.EnumerateFiles(pattern, options))
                            if (!requireGuid || Guid.TryParseExact(Path.GetFileNameWithoutExtension(log.Name), "D", out _))
                                files.Add(log);
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return files;
    }

    private static IReadOnlyList<IslandAgentTurn> ReadLiveFiles(IEnumerable<FileInfo> files, DateTime localNow, Harness harness)
    {
        var now = localNow.ToUniversalTime();
        return files.Where(file => now - file.LastWriteTimeUtc < LiveIdle && file.LastWriteTimeUtc <= now)
            .OrderByDescending(file => file.LastWriteTimeUtc).Take(MaximumLiveFiles)
            .Select(file => ReadTurn(file.FullName, now, harness)).OfType<IslandAgentTurn>()
            .OrderBy(turn => turn.StartedUtc).ToArray();
    }

    private static IEnumerable<FileInfo> CodexFiles(string root, DateTime localNow)
    {
        var files = new List<FileInfo>();
        var options = new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        for (var offset = 0; offset < 3; offset++)
        {
            var day = localNow.AddDays(-offset).ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var folder = Path.Combine(root, "sessions", day);
            try
            {
                var directory = new DirectoryInfo(folder);
                if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) == 0)
                    files.AddRange(directory.EnumerateFiles("rollout-*.jsonl", options));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return files;
    }

    private static IslandAgentTurn? ReadTurn(string path, DateTime now, Harness harness)
    {
        lock (TailGate)
        {
            var cache = Tails.GetOrAdd((path, harness), _ => new Tail());
            try
            {
                ReadTail(path, now, harness, cache);
                return cache.Active is { } active && now - active.LastActivityUtc < LiveIdle ? active : null;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    private static void ReadTail(string path, DateTime now, Harness harness, Tail cache)
    {
        var info = new FileInfo(path);
        var written = info.LastWriteTimeUtc;
        var created = info.CreationTimeUtc;
        if (cache.Created == created && cache.Written == written && cache.Length == info.Length)
            return;
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long size = file.Length;
        bool append = created == cache.Created && size > cache.Length &&
            size - cache.Offset <= MaximumTailBytes;
        long offset = append ? cache.Offset : Math.Max(0, size - MaximumTailBytes);
        int count = (int)(size - offset);
        file.Position = offset;
        var bytes = ArrayPool<byte>.Shared.Rent(count);
        try
        {
            int length = file.ReadAtLeast(bytes, count, false);
            int start = append || offset == 0 ? 0 : Array.IndexOf(bytes, (byte)'\n', 0, length) + 1;
            if (!append && offset > 0 && start == 0)
            {
                cache.Created = created;
                cache.Written = written;
                cache.Length = size;
                cache.Offset = size;
                cache.Active = null;
                cache.ActiveId = null;
                cache.FinalReply = false;
                return;
            }
            IslandAgentTurn? active = append ? cache.Active : null;
            string? activeId = append ? cache.ActiveId : null;
            bool finalReply = append && cache.FinalReply;
            while (start < length)
            {
                int end = Array.IndexOf(bytes, (byte)'\n', start, length - start);
                if (end < 0)
                    break;
                var line = bytes.AsMemory(start, end - start);
                start = end + 1;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    var envelope = document.RootElement;
                    if (envelope.ValueKind != JsonValueKind.Object || String(envelope, "timestamp") is not { } timestamp ||
                        !DateTimeOffset.TryParse(timestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) || date.UtcDateTime > now)
                        continue;
                    var moment = date.UtcDateTime;
                    if (harness == Harness.Copilot)
                    {
                        ReadCopilot(envelope, moment, ref active, ref activeId, ref finalReply);
                        continue;
                    }
                    if (harness == Harness.Claude)
                    {
                        ReadClaude(envelope, moment, ref active);
                        continue;
                    }
                    if (String(envelope, "type") == "event_msg" && envelope.TryGetProperty("payload", out var payload) &&
                        payload.ValueKind == JsonValueKind.Object)
                    {
                        string? type = String(payload, "type");
                        string? id = String(payload, "turn_id");
                        if (type == "task_started")
                        {
                            DateTime began = moment;
                            if (payload.TryGetProperty("started_at", out var unix) && unix.ValueKind == JsonValueKind.Number &&
                                unix.TryGetInt64(out long seconds) && seconds is >= 0 and <= 253402300799)
                            {
                                var reported = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
                                if (reported <= moment)
                                    began = reported;
                            }
                            active = new(began, moment);
                            activeId = id;
                            continue;
                        }
                        if ((type is "task_complete" or "turn_aborted") && (activeId is null || id is null || id == activeId))
                        {
                            active = null;
                            activeId = null;
                            continue;
                        }
                    }
                    if (active is not null && moment > active.LastActivityUtc)
                        active = active with { LastActivityUtc = moment };
                }
                catch (JsonException) { }
            }
            cache.Created = created;
            cache.Written = written;
            cache.Length = size;
            cache.Offset = offset + start;
            cache.Active = active;
            cache.ActiveId = activeId;
            cache.FinalReply = finalReply;
        }
        finally { ArrayPool<byte>.Shared.Return(bytes, clearArray: true); }
    }

    private static void ReadCopilot(JsonElement envelope, DateTime moment, ref IslandAgentTurn? active, ref string? activeId, ref bool finalReply)
    {
        if (!envelope.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            return;
        string? type = String(envelope, "type");
        bool root = string.IsNullOrEmpty(String(envelope, "agentId"));
        if (!root && type != "assistant.message")
            return;
        string? id = String(data, "turnId");
        switch (type)
        {
            case "user.message":
            case "assistant.turn_start":
                finalReply = false;
                activeId = type == "assistant.turn_start" ? id : null;
                active ??= new IslandAgentTurn(moment, moment, "GitHub Copilot");
                break;
            case "assistant.message" when active is not null:
                if (root)
                    finalReply = !(data.TryGetProperty("toolRequests", out var tools) && tools.ValueKind == JsonValueKind.Array && tools.GetArrayLength() > 0) &&
                        String(data, "phase") is not ("thinking" or "commentary");
                break;
            case "assistant.turn_end" when activeId is null || activeId == id:
                if (finalReply)
                    active = null;
                break;
            case "abort":
            case "session.shutdown":
                active = null;
                break;
            default:
                return;
        }
        if (active is not null && moment > active.LastActivityUtc)
            active = active with { LastActivityUtc = moment };
    }

    private static string? String(JsonElement item, string key) => item.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static void ReadClaude(JsonElement envelope, DateTime moment, ref IslandAgentTurn? active)
    {
        if (Flag(envelope, "isSidechain") || !envelope.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object)
            return;
        switch (String(envelope, "type"))
        {
            case "assistant":
                if (Flag(envelope, "isApiErrorMessage") || String(message, "stop_reason") is "end_turn" or "stop_sequence" or "max_tokens" or "refusal")
                    active = null;
                else if (String(message, "model") is { Length: > 0 } model && !model.StartsWith('<'))
                    active ??= new IslandAgentTurn(moment, moment, "Claude");
                break;
            case "user" when !Flag(envelope, "isMeta"):
                if (Flag(envelope, "toolEndsTurn"))
                    active = null;
                else if (message.TryGetProperty("content", out var content))
                {
                    var texts = UserTexts(content).ToArray();
                    if (texts.Any(text => text.StartsWith("[Request interrupted by user", StringComparison.Ordinal)) ||
                        (texts.Length == 1 && (texts[0].StartsWith("<local-command-std", StringComparison.Ordinal) ||
                         texts[0].Contains("<command-name>/clear</command-name>", StringComparison.Ordinal))))
                        active = null;
                    else if (texts.Length > 0 && !texts.Any(text => text.Contains("<command-name>", StringComparison.Ordinal)))
                        active ??= new IslandAgentTurn(moment, moment, "Claude");
                }
                break;
            default:
                return;
        }
        if (active is not null && moment > active.LastActivityUtc)
            active = active with { LastActivityUtc = moment };

        static bool Flag(JsonElement item, string key) => item.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;

        static IEnumerable<string> UserTexts(JsonElement content)
        {
            if (content.ValueKind == JsonValueKind.String && content.GetString() is { Length: > 0 } text)
                yield return text;
            if (content.ValueKind != JsonValueKind.Array)
                yield break;
            foreach (var block in content.EnumerateArray())
                if (block.ValueKind == JsonValueKind.Object && String(block, "type") == "text" && String(block, "text") is { Length: > 0 } body)
                    yield return body;
        }
    }
}
