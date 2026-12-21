using System.Text;

namespace MCModMigrator.Core.Mods;

/// <summary>
/// 极简 TOML 读取器，只为 <c>META-INF/mods.toml</c> / <c>META-INF/neoforge.mods.toml</c> 服务。
/// 不引入第三方 TOML 库（依赖原则：除 MVVM Toolkit 和日志抽象外不加包）。
/// 支持：<c>[table]</c>、<c>[[array.table]]</c>、字符串（基本/字面/三引号多行）、布尔、数字、数组（按原文保留）。
/// </summary>
public sealed class TomlLiteDocument
{
    private readonly Dictionary<string, Dictionary<string, string>> _tables = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Path, Dictionary<string, string> Values)> _arrayTables = new();

    /// <summary>顶层键值（<c>modLoader</c>、<c>loaderVersion</c> 等）。</summary>
    public Dictionary<string, string> Root { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static TomlLiteDocument Parse(string text)
    {
        var document = new TomlLiteDocument();
        document.ParseInternal(text);
        return document;
    }

    /// <summary>取某个 <c>[[xxx]]</c> 数组表的所有条目，按出现顺序。</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, string>> GetArrayTables(string path)
    {
        var normalized = NormalizePath(path);
        return _arrayTables
            .Where(t => string.Equals(t.Path, normalized, StringComparison.OrdinalIgnoreCase))
            .Select(t => (IReadOnlyDictionary<string, string>)t.Values)
            .ToList();
    }

    /// <summary>取所有以 <paramref name="prefix"/> 开头的数组表（例如 <c>dependencies.</c>）。</summary>
    public IReadOnlyList<(string Path, IReadOnlyDictionary<string, string> Values)> GetArrayTablesByPrefix(string prefix)
    {
        var normalized = NormalizePath(prefix);
        return _arrayTables
            .Where(t => t.Path.StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
            .Select(t => (t.Path, (IReadOnlyDictionary<string, string>)t.Values))
            .ToList();
    }

    /// <summary>取单个 <c>[table]</c>。</summary>
    public IReadOnlyDictionary<string, string>? GetTable(string path)
        => _tables.TryGetValue(NormalizePath(path), out var values) ? values : null;

    public static string? GetValue(IReadOnlyDictionary<string, string>? values, string key)
        => values is not null && values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    private void ParseInternal(string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        Dictionary<string, string> current = Root;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] == '#')
            {
                continue;
            }

            if (line.StartsWith("[[", StringComparison.Ordinal))
            {
                var end = line.IndexOf("]]", 2, StringComparison.Ordinal);
                var path = end > 0 ? line.Substring(2, end - 2) : line.Trim('[', ']');
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _arrayTables.Add((NormalizePath(path), current));
                continue;
            }

            if (line[0] == '[')
            {
                var end = line.IndexOf(']', 1);
                var path = end > 0 ? line.Substring(1, end - 1) : line.Trim('[', ']');
                var normalized = NormalizePath(path);
                if (!_tables.TryGetValue(normalized, out var table))
                {
                    table = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    _tables[normalized] = table;
                }

                current = table;
                continue;
            }

            var equalsIndex = FindTopLevelEquals(line);
            if (equalsIndex <= 0)
            {
                continue;
            }

            var key = Unquote(line[..equalsIndex].Trim());
            if (key.Length == 0)
            {
                continue;
            }

            var valueText = line[(equalsIndex + 1)..].Trim();
            valueText = ReadValue(valueText, lines, ref i);
            current[key] = valueText;
        }
    }

    /// <summary>处理值，必要时跨行读取三引号多行字符串（mods.toml 的 description 常是这种）。</summary>
    private static string ReadValue(string valueText, string[] lines, ref int index)
    {
        var trimmed = valueText;
        if (trimmed.StartsWith("\"\"\"", StringComparison.Ordinal) || trimmed.StartsWith("'''", StringComparison.Ordinal))
        {
            var delimiter = trimmed[..3];
            var builder = new StringBuilder();
            var rest = trimmed[3..];
            var closeIndex = rest.IndexOf(delimiter, StringComparison.Ordinal);
            if (closeIndex >= 0)
            {
                builder.Append(rest[..closeIndex]);
            }
            else
            {
                builder.Append(rest);
                while (index + 1 < lines.Length)
                {
                    index++;
                    var next = lines[index];
                    var close = next.IndexOf(delimiter, StringComparison.Ordinal);
                    if (close >= 0)
                    {
                        builder.Append('\n').Append(next[..close]);
                        break;
                    }

                    builder.Append('\n').Append(next);
                }
            }

            return builder.ToString().Trim();
        }

        return ParseSingleLineValue(trimmed);
    }

    private static string ParseSingleLineValue(string valueText)
    {
        if (valueText.Length == 0)
        {
            return string.Empty;
        }

        if (valueText[0] == '"' || valueText[0] == '\'')
        {
            var quote = valueText[0];
            var builder = new StringBuilder();
            for (var i = 1; i < valueText.Length; i++)
            {
                var c = valueText[i];
                if (c == '\\' && quote == '"' && i + 1 < valueText.Length)
                {
                    var escaped = valueText[++i];
                    builder.Append(escaped switch
                    {
                        'n' => '\n',
                        't' => '\t',
                        'r' => '\r',
                        _ => escaped,
                    });
                    continue;
                }

                if (c == quote)
                {
                    break;
                }

                builder.Append(c);
            }

            return builder.ToString();
        }

        // 布尔 / 数字 / 数组：去掉行尾注释后按原文返回
        var commentIndex = valueText.IndexOf('#');
        if (commentIndex > 0)
        {
            valueText = valueText[..commentIndex].Trim();
        }

        return valueText;
    }

    private static int FindTopLevelEquals(string line)
    {
        var inQuote = false;
        var quote = '\0';
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuote)
            {
                if (c == '\\' && quote == '"')
                {
                    i++;
                }
                else if (c == quote)
                {
                    inQuote = false;
                }

                continue;
            }

            if (c == '"' || c == '\'')
            {
                inQuote = true;
                quote = c;
                continue;
            }

            if (c == '=')
            {
                return i;
            }
        }

        return -1;
    }

    private static string NormalizePath(string path)
    {
        var parts = path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join('.', parts.Select(Unquote));
    }

    private static string Unquote(string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length >= 2 && (trimmed[0] == '"' || trimmed[0] == '\'') && trimmed[^1] == trimmed[0])
        {
            return trimmed[1..^1];
        }

        return trimmed;
    }
}
