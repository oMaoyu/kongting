using System;
using System.Text;

internal sealed class Match
{
    const StringComparison IgnoreCase = StringComparison.OrdinalIgnoreCase;
    static readonly char[] Han = BuildHanTable();
    readonly string query;
    readonly string[] terms;
    readonly uint[] letters;
    readonly string[] lastFolders;
    readonly bool[] inFolder;

    public Match(string query)
    {
        this.query = query.Trim().ToLowerInvariant();
        terms = this.query.Split(new[] { ' ', '\t', '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        letters = Array.ConvertAll(terms, Letters);
        lastFolders = new string[terms.Length];
        inFolder = new bool[terms.Length];
    }

    public bool Empty { get { return terms.Length == 0; } }

    public int Score(string name, string path, bool app)
    {
        return Score(name, path, app, Initials(name));
    }

    public int Score(string name, string path, bool app, string initials)
    {
        return Score(name, path, app, initials, UInt32.MaxValue);
    }

    // 位图只排除缺少英文字母的名称，拼音缩写和目录命中仍走原有排序。
    internal static uint Letters(string text)
    {
        uint mask = 0;
        for (int i = 0; i < text.Length; i++)
        {
            int index = (text[i] | 32) - 'a';
            if ((uint)index < 26) mask |= 1u << index;
        }
        return mask;
    }

    public int Score(string name, string path, bool app, string initials, uint available)
    {
        if (Empty) return 0;
        int bonus = app ? 120 : 0;
        if (name.Equals(query, IgnoreCase)) return 1500 + bonus;
        if (name.Length > query.Length && name[query.Length] == '.' &&
            name.LastIndexOf('.') == query.Length && name.StartsWith(query, IgnoreCase))
            return 1450 + bonus;
        if (app && Alias(name)) return 1580;

        int sum = 0;
        for (int i = 0; i < terms.Length; i++)
        {
            string term = terms[i];
            int rank = (available & letters[i]) == letters[i] ? NameRank(term, name, initials) : 0;
            if (rank == 0)
            {
                if (terms.Length == 1 && (term.Length == 1 || (term.Length == 2 && term[0] < 128))) return 0;
                if (String.IsNullOrEmpty(path)) return 0;
                // 同一目录中的条目共用路径字符串。每个搜索词只检查一次该路径。
                if (!Object.ReferenceEquals(lastFolders[i], path))
                {
                    lastFolders[i] = path;
                    inFolder[i] = path.IndexOf(term, IgnoreCase) >= 0;
                }
                if (!inFolder[i]) return 0;
                rank = 100;
            }
            sum += rank;
        }
        return sum / terms.Length + bonus;
    }

    static int NameRank(string term, string name, string initials)
    {
        if (term.Length == 1 && term[0] < 128) return name.StartsWith(term, IgnoreCase) ? 1100 : 0;
        int at = name.IndexOf(term, IgnoreCase);
        if (at == 0) return 1100;
        if (term.Length >= 2 && !String.IsNullOrEmpty(initials))
        {
            if (initials == term) return 1200;
            if (initials.StartsWith(term, StringComparison.Ordinal)) return 920;
            if (term.Length >= 3 && initials.Contains(term)) return 650;
        }
        if (at > 0) return (Boundary(name, at) ? 890 : 790) - Math.Min(at, 100);
        if (term.Length < 3 || term[0] > 127 || term.Length >= name.Length) return 0;

        // Abbreviations may skip to a new word, never jump across arbitrary letters.
        int matched = 0, previous = -1;
        for (int i = 0; i < name.Length && i < term.Length + 18; i++)
        {
            if (name[i] == '.' && matched > 0) break;
            char ch = name[i];
            if (ch >= 'A' && ch <= 'Z') ch = (char)(ch + ('a' - 'A'));
            else if (ch >= 128) ch = Char.ToLowerInvariant(ch);
            if (ch != term[matched]) continue;
            if (i != previous + 1 && !Boundary(name, i)) continue;
            previous = i;
            if (++matched == term.Length) return 540 - i;
        }
        return 0;
    }

    bool Alias(string name)
    {
        switch (query)
        {
            case "wx": case "微信": case "weixin": case "wechat":
                return name.StartsWith("微信", IgnoreCase) || name.StartsWith("WeChat", IgnoreCase) || name.StartsWith("Weixin", IgnoreCase);
            case "vscode": case "vs code":
                return name.IndexOf("Visual Studio Code", IgnoreCase) >= 0;
            case "wyy": case "wyyyy": case "网易云":
                return name.StartsWith("网易云音乐", IgnoreCase) || name.StartsWith("CloudMusic", IgnoreCase);
            case "jsb": case "记事本": case "notepad":
                return name == "记事本" || name.Equals("Notepad", IgnoreCase);
            default: return false;
        }
    }

    static bool Boundary(string name, int i)
    {
        char before = name[i - 1];
        return !Char.IsLetterOrDigit(before) || before >= 128 ||
            Char.IsDigit(before) != Char.IsDigit(name[i]) ||
            (Char.IsUpper(name[i]) && (Char.IsLower(before) || (i + 1 < name.Length && Char.IsLower(name[i+1]))));
    }

    public static string Initials(string name)
    {
        int end = name.LastIndexOf('.');
        if (end <= 0) end = name.Length;
        char first = '\0';
        StringBuilder result = null;
        for (int i = 0; i < end; i++)
        {
            char c = name[i];
            if (c >= 0x4e00 && c <= 0x9fa5) c = Han[c - 0x4e00];
            else if (c < 128 && Char.IsLetterOrDigit(c) && (i == 0 || Boundary(name, i)))
                c = Char.ToLowerInvariant(c);
            else continue;
            if (c == '\0') continue;
            if (first == '\0') { first = c; continue; }
            if (result == null) result = new StringBuilder().Append(first);
            result.Append(c);
        }
        return result == null ? String.Empty : result.ToString();
    }

    // GB 2312 level-one characters are ordered by common Mandarin pronunciation.
    static char[] BuildHanTable()
    {
        const string letters = "abcdefghjklmnopqrstwxyz";
        int[] ends = { 0xb0c4, 0xb2c0, 0xb4ed, 0xb6e9, 0xb7a1, 0xb8c0, 0xb9fd, 0xbbf6,
            0xbfa5, 0xc0ab, 0xc2e7, 0xc4c2, 0xc5b5, 0xc5bd, 0xc6d9, 0xc8ba, 0xc8f5,
            0xcbf9, 0xcdd9, 0xcef3, 0xd1b8, 0xd4d0, 0xd7f9 };
        var table = new char[0x9fa6 - 0x4e00];
        var encoding = Encoding.GetEncoding(936);
        var pair = new byte[2];
        var value = new char[1];
        int letter = 0;
        for (int code = 0xb0a1; code <= 0xd7f9; code++)
        {
            if ((code & 255) < 0xa1 || (code & 255) > 0xfe) continue;
            if (code > ends[letter]) letter++;
            pair[0] = (byte)(code >> 8);
            pair[1] = (byte)code;
            encoding.GetChars(pair, 0, 2, value, 0);
            table[value[0] - 0x4e00] = letters[letter];
        }
        return table;
    }
}
