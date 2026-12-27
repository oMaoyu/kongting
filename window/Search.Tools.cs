using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

internal sealed partial class Search
{
    internal static DateTime ReminderTime(string text, DateTime now, out string title)
    {
        title = "";
        var relative = Regex.Match(text, @"^(?:提醒我?\s*)?(\d{1,5})\s*(分钟|分|小时|天|秒|h|m|s)后\s*(?:提醒我?)?\s*(.+)$", RegexOptions.IgnoreCase);
        if (relative.Success)
        {
            int amount = Int32.Parse(relative.Groups[1].Value);
            if (amount == 0) return DateTime.MinValue;
            string unit = relative.Groups[2].Value.ToLowerInvariant();
            title = relative.Groups[3].Value.Trim();
            return now.AddSeconds((double)amount * (unit == "天" ? 86400 : unit == "小时" || unit == "h" ? 3600 :
                unit == "秒" || unit == "s" ? 1 : 60));
        }
        var clock = Regex.Match(text, @"^(今天|明天|后天)?\s*(上午|下午|晚上)?\s*(\d{1,2})(?:[:：](\d{2})|点(?:(\d{1,2})分?|半)?)\s*提醒我?\s*(.+)$");
        if (!clock.Success) return DateTime.MinValue;
        int hour = Int32.Parse(clock.Groups[3].Value);
        string minutes = clock.Groups[4].Value + clock.Groups[5].Value;
        int minute = minutes.Length > 0 ? Int32.Parse(minutes) : text.Contains("点半") ? 30 : 0;
        if (hour > 23 || minute > 59) return DateTime.MinValue;
        if (hour < 12 && (clock.Groups[2].Value == "下午" || clock.Groups[2].Value == "晚上")) hour += 12;
        int days = clock.Groups[1].Value == "后天" ? 2 : clock.Groups[1].Value == "明天" ? 1 : 0;
        DateTime at = now.Date.AddDays(days).AddHours(hour).AddMinutes(minute);
        if (at <= now && days == 0 && !clock.Groups[1].Success) at = at.AddDays(1);
        title = clock.Groups[6].Value.Trim();
        return at > now ? at : DateTime.MinValue;
    }

    private static readonly Dictionary<string, double> Units = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase) {
        {"mm",.001},{"cm",.01},{"m",1},{"km",1000},{"in",.0254},{"ft",.3048},{"mi",1609.344},
        {"mg",.001},{"g",1},{"kg",1000},{"lb",453.59237},{"斤",500},
        {"ms",.001},{"s",1},{"min",60},{"h",3600},{"d",86400},
        {"B",1},{"KB",1024},{"MB",1048576},{"GB",1073741824},{"TB",1099511627776},
        {"C",1},{"F",1}
    };
    private static readonly string[] Families = { " mm cm m km in ft mi ", " mg g kg lb 斤 ", " ms s min h d ", " b kb mb gb tb ", " c f " };

    private static string ConvertInput(string input)
    {
        var stamp = Regex.Match(input, @"^(?:时间戳\s*)?(\d{10}|\d{13})$");
        if (stamp.Success)
        {
            string digits = stamp.Groups[1].Value;
            return DateTimeOffset.FromUnixTimeMilliseconds(Int64.Parse(digits) * (digits.Length == 10 ? 1000 : 1))
                .ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff zzz");
        }
        DateTime date;
        if (input.StartsWith("时间戳") && DateTime.TryParse(input.Substring(3).Trim(), out date))
            return new DateTimeOffset(date).ToUnixTimeSeconds().ToString();
        if (input == "时间戳") return DateTimeOffset.Now.ToUnixTimeSeconds().ToString();
        var m = Regex.Match(input.Replace("公里","km").Replace("千米","km").Replace("厘米","cm").Replace("毫米","mm")
            .Replace("米","m").Replace("千克","kg").Replace("公斤","kg").Replace("克","g").Replace("磅","lb")
            .Replace("小时","h").Replace("分钟","min").Replace("毫秒","ms").Replace("秒","s").Replace("天","d")
            .Replace("°","").Replace("℃","C").Replace("℉","F"),
            @"^(-?(?:\d+\.?\d*|\.\d+))\s*([a-z]{1,3}|斤)\s*(?:to|到|转成?|换算成|=|→|\s)\s*([a-z]{1,3}|斤)$",RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        string from = m.Groups[2].Value.ToLowerInvariant(), to = m.Groups[3].Value.ToLowerInvariant();
        if (!Array.Exists(Families, f => f.Contains(" " + from + " ") && f.Contains(" " + to + " "))) return null;
        double n;
        if (!Double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out n)) return null;
        double value = from == "c" && to == "f" ? n * 1.8 + 32 : from == "f" && to == "c" ? (n - 32) / 1.8 : n * Units[from] / Units[to];
        return value.ToString("G12",CultureInfo.InvariantCulture) + " " + m.Groups[3].Value;
    }

    private static Result SpecialQuery(string input)
    {
        if (input.Length == 0) return null;
        var content = Regex.Match(input, @"^(?:内容|正文|grep)\s+(.+)$", RegexOptions.IgnoreCase);
        if (content.Success) return new Result { name = "搜索文件内容 · " + content.Groups[1].Value, path = content.Groups[1].Value, kind = "content" };
        if (input[0] == '{' || input[0] == '[' && input.EndsWith("]") || input.StartsWith("json ", StringComparison.OrdinalIgnoreCase))
            return new Result { name = "整理 JSON", path = input[0] == '{' || input[0] == '[' ? input : input.Substring(5), kind = "textTool" };
        string title;
        DateTime at = ReminderTime(input, DateTime.Now, out title);
        if (at != DateTime.MinValue && title.Length > 0)
            return new Result { name = at.ToString("MM-dd HH:mm:ss") + "  " + title, path = input, kind = "reminder" };
        string value = ConvertInput(input);
        return value == null ? null : new Result { name = value, path = input, kind = "calc" };
    }

    public List<Result> FindContent(string query, CancellationToken cancel)
    {
        var hits = new List<Result>();
        foreach (var entry in Files.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            if (entry.IsDirectory || !QuickPreview.TextFiles.Contains("|" + Path.GetExtension(entry.Name).ToLowerInvariant() + "|")) continue;
            string path = Path.Combine(entry.Folder, entry.Name);
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 1024*1024 || (info.Attributes & (FileAttributes.Offline | FileAttributes.ReparsePoint)) != 0) continue;
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(file, Encoding.UTF8, true))
                {
                    int i = 0;
                    for (string line; (line = reader.ReadLine()) != null; )
                    {
                        i++;
                        int index = line.IndexOf(query,StringComparison.OrdinalIgnoreCase);
                        if (index < 0) continue;
                        int start = Math.Max(0,index - 22);
                        hits.Add(new Result { id = hits.Count, path = path, kind = "file",
                            name = entry.Name + "  ·  " + i + "   " + line.Substring(start, Math.Min(108,line.Length-start)).Trim() });
                        break;
                    }
                }
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            if (hits.Count == 40) break;
        }
        return hits;
    }
}
