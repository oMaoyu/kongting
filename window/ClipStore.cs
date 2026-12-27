using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal sealed class ClipStore
{
    private const int PageSize = 25;
    private const int PreviewLength = 360;

    // 索引只留短预览。正文、原图和缩略图按需解密，不随面板一直驻留。
    private sealed class Entry
    {
        public string id, kind, text, digest;
        public long ticks;
        public bool favorite;
    }

    private sealed class Payload
    {
        public readonly string digest;
        public readonly byte[] data, thumbnail;

        public Payload(byte[] content, byte[] thumb = null)
        {
            using (var sha = SHA256.Create())
                digest = Convert.ToBase64String(sha.ComputeHash(content));
            data = Encrypt(content);
            if (thumb != null) thumbnail = Encrypt(thumb);
        }
    }

    private readonly string folder;
    private readonly Func<DateTime> now;
    private readonly List<Entry> entries;
    private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
    private int clearVersion;

    public ClipStore(string folder) : this(folder, () => DateTime.Now) { }

    internal ClipStore(string folder, Func<DateTime> now)
    {
        this.folder = folder;
        this.now = now;
        Directory.CreateDirectory(folder);
        entries = File.Exists(Path.Combine(folder, "index.dat"))
            ? json.Deserialize<List<Entry>>(Encoding.UTF8.GetString(Read("index.dat")))
            : new List<Entry>();
        Expire();
    }

    public Task<bool> CaptureAsync()
    {
        return CaptureDataAsync(Clipboard.GetDataObject());
    }

    internal bool CaptureData(IDataObject data)
    {
        return CaptureDataAsync(data, false).GetAwaiter().GetResult();
    }

    internal async Task<bool> CaptureDataAsync(IDataObject data, bool background = true)
    {
        if (data == null || data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing", false)
            || data.GetDataPresent("Clipboard Viewer Ignore", false)
            || !AllowsHistory(data))
            return false;

        var files = data.GetData(DataFormats.FileDrop) as string[];
        if (files != null && files.Length > 0)
            return StoreText("files", String.Join("\r\n", files));

        using (var image = data.GetData(DataFormats.Bitmap) as Image)
        {
            if (image != null)
            {
                var captured = now();
                int version = clearVersion;
                var payload = background ? await Task.Run(() => EncodeImage(image)) : EncodeImage(image);
                // 编码期间可能已跨日或手动清空，不能把旧截图重新写入。
                if (version != clearVersion || captured.Date != now().Date) return false;
                return Store("image", image.Width + " × " + image.Height, payload, captured);
            }
        }

        var text = data.GetData(DataFormats.UnicodeText) as string;
        return !String.IsNullOrEmpty(text) && StoreText("text", text);
    }

    private static bool AllowsHistory(IDataObject data)
    {
        const string flag = "CanIncludeInClipboardHistory";
        if (!data.GetDataPresent(flag, false)) return true;
        object value = data.GetData(flag, false);
        // Win32 的 DWORD 在 WinForms 中通常以流返回。
        var stream = value as Stream;
        if (stream != null) return stream.ReadByte() == 1;
        var bytes = value as byte[];
        if (bytes != null) return bytes.Length > 0 && bytes[0] == 1;
        return Object.Equals(value, 1) || Object.Equals(value, 1u) || Object.Equals(value, true);
    }

    private bool StoreText(string kind, string value)
    {
        string preview = value.Length <= PreviewLength ? value : value.Substring(0, PreviewLength) + "…";
        return Store(kind, preview, new Payload(Encoding.UTF8.GetBytes(value)), now());
    }

    private static Payload EncodeImage(Image image)
    {
        double scale = Math.Min(1, Math.Min(96.0 / image.Width, 64.0 / image.Height));
        using (var thumb = new Bitmap(image, Math.Max(1, (int)(image.Width * scale)),
                                            Math.Max(1, (int)(image.Height * scale))))
        {
            return new Payload(Png(image), Png(thumb));
        }
    }

    private static byte[] Png(Image image)
    {
        using (var buffer = new MemoryStream())
        {
            image.Save(buffer, ImageFormat.Png);
            return buffer.ToArray();
        }
    }

    private bool Store(string kind, string text, Payload payload, DateTime captured)
    {
        var entry = entries.FirstOrDefault(e => e.kind == kind && e.digest == payload.digest);
        if (entry == null)
        {
            entry = new Entry { id = Guid.NewGuid().ToString("N"), kind = kind, text = text, digest = payload.digest };
            File.WriteAllBytes(Path.Combine(folder, entry.id + ".dat"), payload.data);
            if (payload.thumbnail != null) File.WriteAllBytes(Path.Combine(folder, entry.id + ".thumb"), payload.thumbnail);
        }
        else
        {
            if (entry.ticks > captured.Ticks) return false;
            entries.Remove(entry);
        }

        entry.ticks = captured.Ticks;
        int index = entries.FindIndex(e => e.ticks <= entry.ticks);
        entries.Insert(index < 0 ? entries.Count : index, entry);
        Save();
        return true;
    }

    public object List(string query, bool favorites, int offset)
    {
        var today = now().Date;
        var matches = entries.Where(e => (favorites ? e.favorite : e.ticks >= today.Ticks)
            && Matches(e, query)).ToList();
        var items = matches.Skip(offset).Take(PageSize).Select(e => new {
            e.id, e.kind, e.text, e.favorite,
            thumb = e.kind == "image" ? "data:image/png;base64," + Convert.ToBase64String(Read(e.id + ".thumb")) : null,
            time = new DateTime(e.ticks).ToString(e.ticks >= today.Ticks ? "HH:mm" : "yyyy-MM-dd")
        }).ToArray();
        return new { items, more = offset + items.Length < matches.Count, total = matches.Count };
    }

    private bool Matches(Entry entry, string query)
    {
        if (String.IsNullOrEmpty(query) || entry.text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            return true;
        return entry.text.Length > PreviewLength &&
            Encoding.UTF8.GetString(Read(entry.id + ".dat")).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public string TextForTools(string id)
    {
        var entry = entries.First(e => e.id == id && e.kind != "image");
        return Encoding.UTF8.GetString(Read(entry.id + ".dat"));
    }

    public Bitmap Picture(string id)
    {
        var entry = entries.First(e => e.id == id && e.kind == "image");
        using (var stream = new MemoryStream(Read(entry.id + ".dat")))
        using (var image = Image.FromStream(stream)) return new Bitmap(image);
    }

    public void Copy(string id)
    {
        var entry = entries.First(e => e.id == id);
        if (entry.kind == "image")
        {
            using (var image = Picture(id)) Clipboard.SetImage(image);
            return;
        }
        var bytes = Read(entry.id + ".dat");
        if (entry.kind == "files")
        {
            var paths = new StringCollection();
            paths.AddRange(Encoding.UTF8.GetString(bytes).Split(new[] { "\r\n" }, StringSplitOptions.None));
            Clipboard.SetFileDropList(paths);
        }
        else Clipboard.SetText(Encoding.UTF8.GetString(bytes));
    }

    public bool Toggle(string id)
    {
        var entry = entries.First(e => e.id == id);
        entry.favorite = !entry.favorite;
        if (!entry.favorite && entry.ticks < now().Date.Ticks)
            Remove(id);
        else
            Save();
        return entry.favorite;
    }

    public bool Expire()
    {
        long cutoff = now().Date.Ticks;
        return Delete(e => !e.favorite && e.ticks < cutoff);
    }

    public void Remove(string id) { Delete(e => e.id == id); }
    public void ClearToday()
    {
        clearVersion++;
        Delete(e => !e.favorite);
    }

    private bool Delete(Predicate<Entry> predicate)
    {
        var removed = entries.FindAll(predicate);
        if (removed.Count == 0) return false;
        entries.RemoveAll(predicate);
        Save();
        foreach (var entry in removed)
        {
            File.Delete(Path.Combine(folder, entry.id + ".dat"));
            if (entry.kind == "image") File.Delete(Path.Combine(folder, entry.id + ".thumb"));
        }
        return true;
    }

    private void Save()
    {
        string temp = Path.Combine(folder, "index.tmp");
        string index = Path.Combine(folder, "index.dat");
        File.WriteAllBytes(temp, Encrypt(Encoding.UTF8.GetBytes(json.Serialize(entries))));
        if (File.Exists(index)) File.Replace(temp, index, null);
        else File.Move(temp, index);
    }

    private static byte[] Encrypt(byte[] data)
    {
        return ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    }

    private byte[] Read(string name)
    {
        return ProtectedData.Unprotect(File.ReadAllBytes(Path.Combine(folder, name)),
            null, DataProtectionScope.CurrentUser);
    }
}
